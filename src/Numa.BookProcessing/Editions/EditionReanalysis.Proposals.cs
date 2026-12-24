using Numa.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

internal sealed partial class EditionReanalysis
{
    // Private author inputs are deliberately separate from automatic inferences.
    // They can append a local option, qualify a motive or add a scheduled plan.
    private sealed record ProposedChoice(string Scene, string Evidence, StoryAction Action, string? Reopens)
    {
        public string? Once { get; init; }
        public ConversationRule[] Replies { get; init; } = [];
    }
    private sealed record ProposedIntent(string Scene, string Action, EpisodeIntent Intent);
    private sealed record ProposedPlacement(string Scene, string Evidence, string PlaceId, InitialPlacement Item);
    private sealed record ProposedBinding(string Scene, string Action, string Evidence, string? CarrierId, string? Once);
    private sealed record ProposedApproach(string Scene,string Action,string Passage,int Minutes,
        string Destination,string Inspection,string[] Aliases);
    private sealed record ProposedReasoning(string Scene,string Evidence,Impression[] Impressions,Deduction[] Deductions)
    {
        public Calculation[] Calculations { get; init; } = [];
        public CompoundClaim[] Claims { get; init; } = [];
        public Investigation[] Investigations { get; init; } = [];
        public ExperienceGate[] Gates { get; init; } = [];
    }
    private sealed record ProposedContact(string Scene,string Evidence,string ActorId,string Name);
    private sealed record ProposedAlias(string Scene,string Action,string Label,string Phrase);
    private sealed record ProposedMethod(string Scene,string Action,GoalMethod Method);
    private sealed record ProposedSchedule(string Event,string Evidence,PlanSchedule Schedule);
    private sealed record ProposedExtension(string Scene,string Action,string Evidence)
    {
        public string? Intent { get; init; }
        public string? Topic { get; init; }
        public MessageReply[]? Replies { get; init; }
        public MessageCommitment? Commitment { get; init; }
        public WorkRule? Work { get; init; }
        public int? ValidForMinutes { get; init; }
    }
    private sealed record Proposals(int Version, string BookId, string Edition, string BookSha256, string WorldDigest,
        StoryEventRule[] Events, ProposedChoice[] Choices, ProposedIntent[] Motives)
    {
        public ProposedPlacement[] Placements { get; init; } = [];
        public ProposedBinding[] Bindings { get; init; } = [];
        public ProposedApproach[] Approaches { get; init; } = [];
        public ProposedReasoning[] Reasoning { get; init; } = [];
        public ObservationRule[] Observations { get; init; } = [];
        public ProposedContact[] Contacts { get; init; } = [];
        public ProposedAlias[] Aliases { get; init; } = [];
        public ProposedMethod[] Methods { get; init; } = [];
        public ProposedSchedule[] Schedules { get; init; } = [];
        public ProposedExtension[] Extensions { get; init; } = [];
    }
    private Proposals? proposals;

    internal void LoadProposals(StoryPackage original, byte[] bytes)
    {
        if (bytes.Length > 1024 * 1024) throw new InvalidDataException("A proposal must fit in one MiB.");
        var options = new JsonSerializerOptions(Json)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true,
            AllowDuplicateProperties = false
        };
        var proposed = JsonSerializer.Deserialize<Proposals>(bytes,options);
        if (proposed is not { Version: >= 1 and <= 8, Events.Length: <= 128, Choices.Length: <= 128, Motives.Length: <= 128,
                Observations.Length: <= 256, Contacts.Length: <= 64, Extensions.Length: <= 128, Schedules.Length: <= 128,
                Approaches.Length: <= 32, Reasoning.Length: <= 64, Aliases.Length: <= 128, Methods.Length: <= 256,
                Placements.Length: <= 128, Bindings.Length: <= 128 } ||
            proposed.Version < 6 && proposed.Observations.Length+proposed.Contacts.Length+proposed.Extensions.Length+proposed.Schedules.Length > 0 ||
            proposed.Version < 7 && proposed.Aliases.Length!=0 ||
            proposed.Version < 8 && proposed.Methods.Length!=0 ||
            proposed.Version < 5 && proposed.Approaches.Length + proposed.Reasoning.Length != 0 ||
            proposed.Version < 3 && proposed.Placements.Length + proposed.Bindings.Length != 0 ||
            proposed.BookId != source.Id || proposed.Edition != source.Edition ||
            proposed.BookSha256 != Convert.ToHexStringLower(original.BookDigest.Span) ||
            proposed.WorldDigest != Convert.ToHexStringLower(original.WorldDigest.Span))
            throw new InvalidDataException("These proposals need their exact source edition and world modules.");

        foreach (var method in proposed.Methods)
            if (method?.Method==null || string.IsNullOrWhiteSpace(method.Scene) ||
                source.FindScene(method.Scene) is not { } site || !Playable(site) ||
                string.IsNullOrWhiteSpace(method.Method.Evidence) ||
                !site.Passage.Contains(method.Method.Evidence,StringComparison.Ordinal) ||
                !site.Actions.Any(a=>a.Id==method.Action && a.Method==null))
                throw new InvalidDataException("A goal method needs an existing action and an exact passage excerpt.");
        if (proposed.Methods.DistinctBy(m=>(m.Scene,m.Action)).Count()!=proposed.Methods.Length)
            throw new InvalidDataException("An action cannot have multiple goal declarations.");
        foreach (var alias in proposed.Aliases)
            if (alias==null || string.IsNullOrWhiteSpace(alias.Label) || string.IsNullOrWhiteSpace(alias.Phrase) ||
                alias.Phrase.Length>120 || alias.Phrase.Any(char.IsControl) ||
                !(alias.Scene=="rule" ? source.Rules.Select(r=>r.Action) :
                    source.FindScene(alias.Scene)?.Actions ?? []).Any(a=>a.Id==alias.Action && a.Label==alias.Label))
                throw new InvalidDataException("A new phrase needs a matching action and exact source label.");
        foreach (var choice in proposed.Choices)
        {
            if (choice?.Action == null || string.IsNullOrEmpty(choice.Scene) ||
                choice.Once != null && (proposed.Version<6 || string.IsNullOrWhiteSpace(choice.Once)) ||
                source.FindScene(choice.Scene) is not { } scene || !Playable(scene) ||
                choice.Replies is not { Length: <= 8 } || choice.Replies.Any(c => c == null ||
                    c.ActionId != choice.Action.Id && !(proposed.Version >= 4 && c.WhenAddressed && c.ActionId == null)) ||
                choice.Action.To is { } next && (proposed.Version < 3 || source.FindScene(next) is not { } target ||
                    !Playable(target) || target.ViewpointId != scene.ViewpointId || choice.Action.Minutes < 1) ||
                string.IsNullOrWhiteSpace(choice.Evidence) ||
                !scene.Passage.Contains(choice.Evidence,StringComparison.Ordinal) ||
                StoryEngine.MatchAction(scene.Actions,choice.Action.Label) != null)
                throw new InvalidDataException("A proposed local action needs an unused label and exact passage evidence.");
        }
        foreach (var route in proposed.Approaches)
        {
            if (route == null || string.IsNullOrWhiteSpace(route.Scene) || string.IsNullOrWhiteSpace(route.Destination) ||
                source.FindScene(route.Scene) is not { } site || !Playable(site) ||
                site.Actions.Find(a => a.Id == route.Action) is not { To:not null, Requires:[var fact], Minutes:0,
                    Speech.Count:0, Add.Count:0, Remove.Count:0, Forbids.Count:0, Timing:null, PerspectiveRequires:null } prior ||
                source.FindScene(route.Destination) is not { } at || !Playable(at) || site.ViewpointId != at.ViewpointId ||
                route.Aliases is not { Length:<=12 } || route.Minutes is <1 or >1440 ||
                string.IsNullOrWhiteSpace(route.Passage) || route.Passage.Length > 800 ||
                !proposed.Choices.Any(c => c.Scene == at.Id && c.Action.Id == route.Inspection &&
                    c.Action.Inspection is { } test && test.Fact == fact && test.Found == prior.Passage && test.FoundTo == prior.To))
                throw new InvalidDataException("A return trip must preserve its original guard, outcome and destination at inspection.");
        }
        if (proposed.Approaches.DistinctBy(r => (r.Scene,r.Action)).Count() != proposed.Approaches.Length)
            throw new InvalidDataException("A journey can be split only once.");
        foreach (var thought in proposed.Reasoning)
            if (thought == null || string.IsNullOrWhiteSpace(thought.Scene) ||
                source.FindScene(thought.Scene) is not { } place || !Playable(place) ||
                string.IsNullOrWhiteSpace(thought.Evidence) || !place.Passage.Contains(thought.Evidence,StringComparison.Ordinal) ||
                thought.Impressions is not { Length:<=24 } || thought.Deductions is not { Length:<=12 } ||
                thought.Calculations is not { Length:<=12 } || thought.Claims is not { Length:<=6 } ||
                thought.Gates is not { Length:<=32 } || thought.Investigations is not { Length:<=4 } ||
                proposed.Version<8 && thought.Investigations.Length>0 ||
                thought.Deductions.Length+thought.Calculations.Length+thought.Claims.Length+thought.Investigations.Length==0 &&
                    (proposed.Version<7 || thought.Impressions.Length==0) ||
                proposed.Version<6 && thought.Calculations.Length+thought.Claims.Length+thought.Gates.Length>0)
                throw new InvalidDataException("A proposed deduction needs local evidence and a bounded set of clues.");
        foreach (var contact in proposed.Contacts)
            if (contact==null || string.IsNullOrWhiteSpace(contact.Scene) || string.IsNullOrWhiteSpace(contact.Name) ||
                source.FindScene(contact.Scene) is not { } site || !Playable(site) ||
                site.People.Find(p=>p.Id==contact.ActorId) is not { } person ||
                person.Name!=contact.Name && !person.Aliases.Contains(contact.Name,StringComparer.Ordinal) ||
                string.IsNullOrWhiteSpace(contact.Evidence) || !site.Passage.Contains(contact.Evidence,StringComparison.Ordinal) ||
                !contact.Evidence.Contains(contact.Name,StringComparison.Ordinal))
                throw new InvalidDataException("A discussion needs someone already named in the visible passage.");
        foreach (var schedule in proposed.Schedules)
            if (schedule?.Schedule==null || string.IsNullOrWhiteSpace(schedule.Evidence) ||
                source.EventRules.Find(e=>e.Id==schedule.Event) is not { Forecast:{ Schedule:null } } rule ||
                source.FindScene(rule.SiteSceneId)?.Passage.Contains(schedule.Evidence,StringComparison.Ordinal)!=true)
                throw new InvalidDataException("An estimated duration needs an existing forecast and site evidence.");
        foreach (var update in proposed.Extensions)
            if (update==null || string.IsNullOrWhiteSpace(update.Scene) ||
                source.FindScene(update.Scene) is not { } site || !Playable(site) ||
                site.Actions.Find(a=>a.Id==update.Action) is not { } prior ||
                string.IsNullOrWhiteSpace(update.Evidence) || !prior.Passage.Contains(update.Evidence,StringComparison.Ordinal) ||
                (update.Intent != null || update.Topic != null || update.Replies != null || update.Commitment != null
                    ? prior.Message == null || update.Work != null || update.ValidForMinutes != null
                    : update.Work != null ? prior.Timing?.Activity==null || update.ValidForMinutes!=null :
                        update.ValidForMinutes==null || prior.Team?.Kind!="offer"))
                throw new InvalidDataException("A proposal must extend an existing message, activity or assignment using its own evidence.");
        foreach (var placement in proposed.Placements)
            if (placement?.Item == null || string.IsNullOrWhiteSpace(placement.Scene) ||
                source.FindScene(placement.Scene) is not { } place || !Playable(place) ||
                string.IsNullOrWhiteSpace(placement.PlaceId) || string.IsNullOrWhiteSpace(placement.Evidence) ||
                !place.Passage.Contains(placement.Evidence,StringComparison.Ordinal))
                throw new InvalidDataException("A placement needs a local scene, place and exact passage evidence.");
        foreach (var binding in proposed.Bindings)
            if (binding == null || string.IsNullOrWhiteSpace(binding.Scene) || string.IsNullOrWhiteSpace(binding.Action) ||
                source.FindScene(binding.Scene) is not { } place || !Playable(place) ||
                place.Actions.Find(a => a.Id == binding.Action) is not { } action ||
                string.IsNullOrWhiteSpace(binding.Evidence) || !action.Passage.Contains(binding.Evidence,StringComparison.Ordinal) ||
                (binding.CarrierId == null) == (binding.Once == null) ||
                binding.Once != null && (string.IsNullOrWhiteSpace(binding.Once) || action.To == null))
                throw new InvalidDataException("A binding needs an existing action, a single condition and an exact outcome excerpt.");
        foreach (var plan in proposed.Events)
            if (plan == null || string.IsNullOrEmpty(plan.SiteSceneId) || string.IsNullOrWhiteSpace(plan.Evidence) ||
                source.FindScene(plan.SiteSceneId) is not { } site || !Playable(site) ||
                !site.Passage.Contains(plan.Evidence,StringComparison.Ordinal))
                throw new InvalidDataException("A proposed plan needs exact local evidence.");
        foreach (var motive in proposed.Motives)
            if (motive?.Intent == null || string.IsNullOrEmpty(motive.Scene) ||
                source.FindScene(motive.Scene)?.Actions.Any(a => a.Id == motive.Action && a.Episode == null) != true)
                throw new InvalidDataException("A proposed motive needs an existing choice without an authored motive.");
        if (proposed.Motives.DistinctBy(m => (m.Scene,m.Action)).Count() != proposed.Motives.Length)
            throw new InvalidDataException("A choice can have one proposed motive.");
        proposals = proposed;
    }

    internal int ProposedFormat => proposals?.Version switch { 8 => 23, 7 => 22, 6 => 21, 5 => 20, 4 => 19, 3 => 18, 2 => 17, _ => 16 };

    internal bool AddAliases(JsonObject document)
    {
        if (proposals?.Aliases is not { Length:>0 } additions) return false;
        bool changed=false;
        foreach (var entry in additions)
        {
            var actions=entry.Scene=="rule"
                ? document["rules"]?.AsArray().Select(r=>r!["action"])
                : document["scenes"]?.AsArray().FirstOrDefault(s=>s!["id"]!.ToString()==entry.Scene)?["actions"]?.AsArray();
            if (actions?.SingleOrDefault(a=>a!["id"]!.ToString()==entry.Action && a["label"]!.ToString()==entry.Label)
                is not { } target) continue;
            (target["aliases"] ??=new JsonArray()).AsArray().Add(entry.Phrase);
            changed=true;
        }
        return changed;
    }

    internal bool PreservedByInspection(string scene,StoryAction original,StoryAction revised,BookEdition book) =>
        proposals?.Approaches.FirstOrDefault(r => r.Scene == scene && r.Action == original.Id) is { } trip &&
        original.Id == revised.Id && original.Label == revised.Label && revised.To == trip.Destination &&
        revised.Passage == trip.Passage && book.FindScene(trip.Destination)?.Actions
            .Find(a => a.Id == trip.Inspection)?.Inspection is { } check &&
        original.Passage == check.Found && original.To == check.FoundTo && original.Requires.SequenceEqual([check.Fact]);

    internal void AddProposedEvents(JsonObject book)
    {
        if (proposals == null) return;
        foreach (var observation in proposals.Observations)
            (book["observations"] ??= new JsonArray()).AsArray().Add(JsonSerializer.SerializeToNode(observation,Json));
        foreach (var entry in proposals.Schedules)
        {
            var forecast=book["eventRules"]?.AsArray().FirstOrDefault(e=>e!["id"]!.ToString()==entry.Event)?["forecast"];
            if (forecast==null || forecast["schedule"]!=null)
                throw new InvalidDataException("A scheduling proposal must bind one unscheduled main-book forecast.");
            forecast["schedule"]=JsonSerializer.SerializeToNode(entry.Schedule,Json);
        }
        var completions=proposals.Bindings.Select(b=>(b.Once,b.Evidence))
            .Concat(proposals.Choices.Select(c=>(c.Once,c.Evidence)));
        foreach (var binding in completions.Where(b => b.Once != null))
            (book["facts"] ??= new JsonArray()).AsArray().Add(new JsonObject
                { ["id"] = binding.Once, ["kind"] = "event", ["readerVisible"] = false, ["label"] = binding.Evidence });
        if (proposals.Events.Length == 0) return;
        var events = (book["eventRules"] ??= new JsonArray()).AsArray();
        foreach (var plan in proposals.Events)
            events.Add(JsonSerializer.SerializeToNode(plan, Json));
    }

    internal bool AddProposedChoices(string file, JsonObject node)
    {
        if (proposals == null) return false;
        var scene = source.FindScene(node["id"]!.GetValue<string>())!;
        int previous = citations.Count;
        void Link(string feature,string target,string quote,string? actionId = null, string? field = null)
        {
            var text = field == null ? scene.Passage : scene.Actions.Single(a => a.Id == actionId).Passage;
            citations.Add(new(file,scene.Id,field ?? "passage",actionId,text.IndexOf(quote,StringComparison.Ordinal),
                quote.Length,Digest(quote),feature,"proposal",target));
        }
        foreach (var plan in proposals.Events.Where(p => p.SiteSceneId == scene.Id))
            Link("proposed-event",plan.Id,plan.Evidence!);
        foreach (var entry in proposals.Methods.Where(m=>m.Scene==scene.Id))
        {
            var action=node["actions"]!.AsArray().Single(a=>a!["id"]!.ToString()==entry.Action)!;
            action["method"]=JsonSerializer.SerializeToNode(entry.Method,Json);
            Link("proposed-method",entry.Action,entry.Method.Evidence);
        }
        foreach (var estimate in proposals.Schedules.Where(s=>source.EventRules.Any(e=>e.Id==s.Event && e.SiteSceneId==scene.Id)))
            Link("proposed-schedule",estimate.Event,estimate.Evidence);
        foreach (var update in proposals.Extensions.Where(p=>p.Scene==scene.Id))
        {
            var action=node["actions"]!.AsArray().Single(a=>a!["id"]!.ToString()==update.Action)!;
            void Set<T>(string field,string property,T? value)
            {
                if (value==null) return;
                if (action[field] is not JsonObject target || target[property]!=null)
                    throw new InvalidDataException($"Cannot replace a prior {property} on '{update.Action}'.");
                target[property]=JsonSerializer.SerializeToNode(value,Json);
            }
            Set("message","intent",update.Intent);
            Set("message","topic",update.Topic);
            Set("message","replies",update.Replies);
            Set("message","commitment",update.Commitment);
            Set("timing","work",update.Work);
            Set("team","validForMinutes",update.ValidForMinutes);
            Link("proposed-extension",update.Action,update.Evidence,update.Action,"action.passage");
        }
        foreach (var contact in proposals.Contacts.Where(p=>p.Scene==scene.Id))
        {
            var person=node["people"]!.AsArray().Single(p=>p!["id"]!.ToString()==contact.ActorId)!;
            person["name"]=contact.Name;
            person["canConverse"]=true;
            person["hearsSpeech"]=true;
            Link("proposed-contact",contact.ActorId,contact.Evidence);
        }
        foreach (var trip in proposals.Approaches.Where(p => p.Scene == scene.Id))
        {
            var action = node["actions"]!.AsArray().Single(a => a!["id"]!.GetValue<string>() == trip.Action)!;
            Link("proposed-approach",trip.Inspection,action["passage"]!.GetValue<string>(),trip.Action,"action.passage");
            action["requires"] = new JsonArray();
            action["to"] = trip.Destination;
            action["passage"] = trip.Passage;
            action["minutes"] = trip.Minutes;
            foreach (var alias in trip.Aliases) (action["aliases"] ??= new JsonArray()).AsArray().Add(alias);
        }
        foreach (var thought in proposals.Reasoning.Where(p => p.Scene == scene.Id))
        {
            var world = (node["world"] ??= new JsonObject()).AsObject();
            var reality = (world["reality"] ??= new JsonObject()).AsObject();
            foreach (var impression in thought.Impressions)
            {
                (reality["impressions"] ??= new JsonArray()).AsArray().Add(JsonSerializer.SerializeToNode(impression,Json));
                if (proposals.Version>=7) Link("proposed-observation",impression.Key,thought.Evidence);
            }
            void Bind<T>(string field,T[] entries,Func<T,string> key)
            {
                foreach (var value in entries)
                {
                    if (value==null) throw new InvalidDataException("Empty reasoning entry.");
                    (reality[field] ??= new JsonArray()).AsArray().Add(JsonSerializer.SerializeToNode(value,Json));
                    Link("proposed-"+field,key(value),thought.Evidence);
                }
            }
            Bind("calculations",thought.Calculations,c=>c.Key);
            Bind("claims",thought.Claims,c=>c.Key);
            Bind("investigations",thought.Investigations,c=>c.Key);
            Bind("gates",thought.Gates,g=>g.ActionId);
            foreach (var deduction in thought.Deductions)
            {
                (reality["deductions"] ??= new JsonArray()).AsArray().Add(JsonSerializer.SerializeToNode(deduction,Json));
                Link("proposed-deduction",deduction.Key,thought.Evidence);
            }
        }
        foreach (var placement in proposals.Placements.Where(p => p.Scene == scene.Id))
        {
            if (node["placeId"]?.GetValue<string>() is { } existing && existing != placement.PlaceId)
                throw new InvalidDataException("A proposed placement cannot relocate the scene.");
            node["placeId"] = placement.PlaceId;
            var surfaces = (node["surfaces"] ??= new JsonArray()).AsArray();
            if (!surfaces.Any(s => s?.GetValue<string>() == placement.Item.Surface)) surfaces.Add(placement.Item.Surface);
            (node["initialPlacements"] ??= new JsonArray()).AsArray().Add(JsonSerializer.SerializeToNode(placement.Item,Json));
            Link("proposed-placement",placement.Item.Id,placement.Evidence);
        }
        static void Once(JsonNode action,string key)
        {
            (action["forbids"] ??= new JsonArray()).AsArray().Add(key);
            (action["add"] ??= new JsonArray()).AsArray().Add(key);
        }
        foreach (var binding in proposals.Bindings.Where(b => b.Scene == scene.Id))
        {
            var action = node["actions"]!.AsArray().Single(a => a!["id"]!.GetValue<string>() == binding.Action)!;
            if (binding.CarrierId != null)
            {
                if (action["document"] is not JsonObject document || document["carrierId"] != null)
                    throw new InvalidDataException("A carrier binding needs a document without a carrier.");
                document["carrierId"] = binding.CarrierId;
            }
            else Once(action,binding.Once!);
            Link("proposed-binding",binding.Action,binding.Evidence,binding.Action,"action.passage");
        }
        foreach (var motive in proposals.Motives.Where(c => c.Scene == scene.Id))
        {
            var action = node["actions"]!.AsArray().Single(a => a!["id"]!.GetValue<string>() == motive.Action)!;
            var evidence = motive.Intent.Evidence;
            if (string.IsNullOrWhiteSpace(evidence) || !action["passage"]!.GetValue<string>().Contains(evidence,StringComparison.Ordinal))
                throw new InvalidDataException("A proposed motive needs an exact excerpt of the chosen outcome.");
            action["episode"] = JsonSerializer.SerializeToNode(motive.Intent, Json);
            Link("proposed-motive",motive.Action,evidence,motive.Action,"action.passage");
        }
        foreach (var option in proposals.Choices.Where(c => c.Scene == scene.Id))
        {
            if (option.Reopens != null)
            {
                var window = node["world"]?["opportunities"]?.AsArray().FirstOrDefault(w =>
                    w!["actionId"]!.GetValue<string>() == option.Reopens);
                if (window == null || window["reopenAction"] != null)
                    throw new InvalidDataException($"Missing or already bound offer '{option.Reopens}'.");
                window["reopenAction"] = option.Action.Id;
            }
            var choice=JsonSerializer.SerializeToNode(option.Action,Json)!;
            if (option.Once is { } key) Once(choice,key);
            node["actions"]!.AsArray().Add(choice);
            if (option.Replies.Length != 0)
            {
                var world = (node["world"] ??= new JsonObject()).AsObject();
                var social = (world["social"] ??= new JsonObject()).AsObject();
                var exchanges = (social["conversations"] ??= new JsonArray()).AsArray();
                foreach (var reply in option.Replies) exchanges.Add(JsonSerializer.SerializeToNode(reply,Json));
            }
            Link("proposed-choice",option.Action.Id,option.Evidence);
        }
        if (previous == citations.Count) return false;
        changed.Add(scene.Id);
        return true;
    }
}
