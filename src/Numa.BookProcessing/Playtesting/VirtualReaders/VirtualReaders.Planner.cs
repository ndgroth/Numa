using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    private const string Source="source", Explore="explore", Challenge="challenge", Relationships="relationships",
        Objects="objects", Switch="switch", Custom="custom", Weather="weather", Events="events", Markers="intervention";

    private static readonly Dictionary<string,string> Labels = new()
    {
        [Source]="Follow the source", [Explore]="Explore the surroundings", [Challenge]="Challenge prerequisites",
        [Relationships]="Pursue a relationship", [Objects]="Move or use an object", [Switch]="Change viewpoint",
        [Custom]="Type story actions", [Weather]="Change the environment", [Events]="Wait for events",
        [Markers]="Act at a source decision"
    };
    private static IEnumerable<string> Strategies => Labels.Keys;

    private sealed class Planner
    {
        private readonly BookEdition book;
        public readonly Dictionary<string,Scene> Scenes;
        private readonly Scenario[] entries;
        private readonly ILookup<string,string> incoming;
        private readonly Dictionary<string,Dictionary<string,int>> distances = new();
        public readonly Dictionary<string,FactDefinition> Facts;
        public readonly ILookup<string,FactDefinition> Fixtures;
        public readonly Dictionary<string,StoryEventRule> EventRules;

        public Planner(PublishedBook edition)
        {
            book = edition.Book;
            Scenes = book.Scenes.ToDictionary(s=>s.Id,StringComparer.Ordinal);
            Facts = book.Facts.ToDictionary(f=>f.Id,StringComparer.Ordinal);
            Fixtures = book.Facts.Where(f=>f.Fixture!=null).ToLookup(f=>f.Fixture!,StringComparer.Ordinal);
            EventRules = book.EventRules.ToDictionary(e=>e.Id,StringComparer.Ordinal);
            entries = book.Scenarios.Take(256).ToArray();
            incoming = book.Scenes.SelectMany(s=>Routes(s).Where(a=>a.To!=null && a.To!=s.Id)
                .Select(a=>(From:s.Id,To:a.To!))).ToLookup(e=>e.To,e=>e.From,StringComparer.Ordinal);
        }

        private IEnumerable<StoryAction> Routes(Scene scene) => scene.Actions.Concat(
            book.Rules.Where(r=>r.Action.To!=null && r.AppliesTo(scene)).Select(r=>r.Action));

        // A graph distance guides the reader towards an opportunity. Only
        // live engine eligibility determines whether any edge may be taken.
        private Dictionary<string,int> Distance(string strategy)
        {
            if (distances.TryGetValue(strategy,out var found)) return found;
            bool Relevant(Scene scene) => !scene.Ending && scene.Id!="choose-viewpoint" && strategy switch
            {
                Relationships => scene.People.Any(p=>p.CanConverse) || scene.Actions.Any(IsSocial),
                Objects => scene.ItemUses is { Count:>0 } || scene.InitialPlacements.Count>0 ||
                    scene.IncidentalItems.Count>0 || scene.Actions.Any(a=>a.Handoff!=null || a.Exchange!=null),
                Markers => scene.Interventions.Count>0,
                Switch => Routes(scene).Any(a=>a.To!=null && Scenes[a.To].ViewpointId!=scene.ViewpointId),
                Challenge => scene.Actions.Any(a=>a.Requires.Count+a.Forbids.Count>0 || a.Object!=null || a.Held!=null) ||
                    CharacterDialogue.Contacts(scene).Any(p=>CharacterDialogue.Modes(scene,p.Id).All(m=>m.Signal)),
                Events => book.EventRules.Any(r=>r.Trigger?.SceneId==scene.Id || r.OnEntry.Contains(scene.Id) ||
                    r.AlsoTriggeredBy.Any(t=>t.SceneId==scene.Id)),
                _ => scene.ViewpointId!="source-narrator"
            };
            var distance = Scenes.Values.Where(Relevant).ToDictionary(s=>s.Id,_=>0,StringComparer.Ordinal);
            var pending = new Queue<string>(distance.Keys);
            while (pending.TryDequeue(out var target))
            {
                if (distance[target] >= ProbeLimit) continue;
                foreach (var from in incoming[target])
                    if (distance.TryAdd(from,distance[target]+1)) pending.Enqueue(from);
            }
            return distances[strategy] = distance;
        }

        public string? Start(string strategy)
        {
            if (strategy == Source) return entries.FirstOrDefault(e=>Scenes[e.Scene].ViewpointId=="source-narrator")?.Id;
            var distance = Distance(strategy);
            var best = entries.OrderBy(s=>distance.GetValueOrDefault(s.Scene,int.MaxValue))
                .ThenByDescending(s=>strategy==Weather && Scenes[s.Scene].World is not null).FirstOrDefault();
            return best != null && distance.GetValueOrDefault(best.Scene,int.MaxValue) <=
                distance.GetValueOrDefault(book.StartScene,int.MaxValue) ? best.Id : null;
        }

        private bool IsSocial(StoryAction action) => action.EmotionalEffect != null || action.Account != null ||
            action.IsEmotionalFollowup || action.Add.Any(id=>Facts[id].Relationship!=null);

        public VirtualStep? Next(Run run)
        {
            if (run.Strategy==Source) return Onward(run);
            if (run.Strategy==Custom)
            {
                var advance = Onward(run);
                if (advance?.Kind == "custom") run.Probed = true;
                return advance;
            }
            if (!run.Probed)
            {
                if (Distance(run.Strategy).Count==0 && run.Strategy is not (Explore or Challenge or Objects)) return null;
                if (Probe(run) is { } probe)
                {
                    run.Probed = true;
                    return probe;
                }
                var seek = Onward(run);
                if (seek is null) return null;
                return seek;
            }
            if (run.Strategy == Challenge) return null;
            if (run.Strategy == Objects && run.Save.State.Turns[^1].ActionId is "take-incidental-item" or "retrieve-incidental-item" &&
                run.Save.State.PersonalItems.LastOrDefault(i=>i.HolderId==run.Scene.ViewpointId) is { } held &&
                run.Scene.Surfaces.FirstOrDefault() is { } surface && run.Scene.Capabilities?.CanCarry != false)
            {
                var input = $"put the {held.Name} on the {surface}";
                // A full or unreachable surface is not a failed playtest.
                try
                {
                    if (IncidentalActions.TryPlace(book,run.Scene,run.Save.State,input) != null)
                        return new(run.Scene.Id,"custom",input);
                }
                catch (InvalidOperationException) { }
            }
            if (run.Strategy==Relationships && run.Options.FirstOrDefault(a=>a.IsEmotionalFollowup) is { } response)
                return Command(run,response);
            if (run.Strategy==Events && Wait(run) is { } wait) return wait;
            return Onward(run);
        }

        public VirtualStep? Probe(Run run)
        {
            var scene = run.Scene;
            var state = run.Save.State;
            if (scene.Id=="choose-viewpoint") return null;
            switch (run.Strategy)
            {
                case Explore:
                    if (scene.ViewpointId!="source-narrator") return new(scene.Id,"custom","what do I notice");
                    break;
                case Challenge:
                    var unavailable = scene.Actions.FindIndex(a=>run.Options.All(x=>x.Id!=a.Id) &&
                        StoryEngine.ResolveCustom(book,state,a.Label)==null && a.Label.Length<=600);
                    if (unavailable>=0) return new(scene.Id,"reject-gate","unavailable",Offset:unavailable);
                    if (CharacterDialogue.Contacts(scene).FirstOrDefault(p=>CharacterDialogue.Modes(scene,p.Id).All(m=>m.Signal)) is {} contact)
                        return new(scene.Id,"reject-dialogue","Hello",CharacterReality.ContactId(scene,contact),Mode:"speech");
                    if (state.PersonalItems.Any(i=>i.Consumed) && scene.ItemUses?.FirstOrDefault(u=>
                        state.PersonalItems.Any(i=>i.SourceId==u.ItemId && i.Consumed)) is {} consumed)
                        return new(scene.Id,"reject",consumed.Label);
                    break;
                case Relationships:
                    if (run.Options.FirstOrDefault(IsSocial) is { } interaction) return Command(run,interaction);
                    if (CharacterDialogue.Partners(scene).FirstOrDefault() is { } partner)
                        return new(scene.Id,"dialogue","Hello",partner.Id,Mode:CharacterDialogue.Modes(scene,partner.Id)[0].Id);
                    break;
                case Switch:
                    if (run.Options.FirstOrDefault(a=>a.To!=null && Scenes[a.To].ViewpointId!=scene.ViewpointId) is { } switchRole)
                        return Command(run,switchRole);
                    break;
                case Markers:
                    var marker = scene.Interventions.FirstOrDefault(i=>run.Options.Any(a=>a.Id==i.ActionId));
                    if (marker != null) return new(scene.Id,"intervention",marker.ActionId,Offset:marker.Offset);
                    break;
                case Objects:
                    if (scene.ViewpointId=="source-narrator") break;
                    foreach (var use in scene.ItemUses ?? [])
                        if (StoryEngine.ResolveCustom(book,state,use.Label) != null) return new(scene.Id,"custom",use.Label);
                    foreach (var name in IncidentalActions.SurfaceObjects(scene,state).Select(o=>o.Name)
                        .Concat(scene.IncidentalItems).Distinct(StringComparer.OrdinalIgnoreCase).Take(20))
                    {
                        var input = $"pick up the {name}";
                        if (IncidentalActions.ParsePickup(input) is { } intent &&
                            IncidentalActions.CanAttempt(book,scene,state,intent) &&
                            (IncidentalActions.CanRetrieve(scene,state,intent) ||
                             IncidentalActions.IsLocallyPlausible(book,scene,intent,state) && !IncidentalActions.IsProtected(book,intent)))
                            return new(scene.Id,"custom",input);
                    }
                    if (run.Options.FirstOrDefault(a=>a.Handoff!=null || a.Exchange!=null) is { } exchange) return Command(run,exchange);
                    break;
                case Weather:
                    if (scene.ViewpointId!="source-narrator" && scene.Interventions.Count == 0 &&
                        StoryEnvironment.Available(scene) && ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful &&
                        state.Environment == null)
                        return new(scene.Id,"environment","Rain and thunder");
                    break;
                case Events:
                    if (Wait(run) is {} due) return due;
                    var trigger = run.Options.FirstOrDefault(a=>book.EventRules.Any(r=>
                        r.Trigger?.SceneId==scene.Id && r.Trigger.ActionId==a.Id ||
                        r.AlsoTriggeredBy.Any(t=>t.SceneId==scene.Id && t.ActionId==a.Id)));
                    if (trigger!=null) return Command(run,trigger);
                    break;
            }
            return null;
        }

        private static VirtualStep? Wait(Run run)
        {
            var next = run.Save.State.Events.Where(e=>e.Outcome==EventOutcome.Pending).MinBy(e=>e.DueMinute);
            return next != null && next.DueMinute > run.Save.State.Minute
                ? new(run.Scene.Id,"custom",$"wait {Math.Min(1440,next.DueMinute-run.Save.State.Minute)} minutes") : null;
        }

        public VirtualStep? Onward(Run run) => OnwardCandidates(run).FirstOrDefault();

        public VirtualStep? CommonOnward(Run left, Run right)
        {
            if (left.Scene.Id != right.Scene.Id) return null;
            var other = OnwardCandidates(right).ToHashSet();
            return OnwardCandidates(left).FirstOrDefault(other.Contains);
        }

        private IEnumerable<VirtualStep> OnwardCandidates(Run run)
        {
            var scene = run.Scene;
            var visited = StoryEngine.Visited(run.Save.State);
            var seek = run.Probed || run.Strategy is Source or Custom ? null : Distance(run.Strategy);
            if (seek!=null && seek.TryGetValue(scene.Id,out var remaining))
            {
                // A faster route can require a local action before the next
                // edge becomes available. Never force the gated action itself.
                var gates = Routes(scene).Where(a=>a.To!=null && seek.GetValueOrDefault(a.To,int.MaxValue)<remaining)
                    .OrderBy(a=>seek[a.To!]).ToArray();
                if (gates.Length>0 && !gates.Any(a=>run.Options.Any(o=>o.Id==a.Id)))
                {
                    var missing = gates.SelectMany(a=>a.Requires).Except(run.Save.State.Facts).ToHashSet();
                    var unlock = run.Options.FirstOrDefault(a=>(a.To==null || a.To==scene.Id) && a.Add.Any(missing.Contains));
                    if (unlock!=null && Command(run,unlock) is {} localStep) yield return localStep;
                }
            }
            var candidates = run.Options.Where(a=>a.To!=null && a.To!=scene.Id)
                .OrderBy(a=>seek!=null ? seek.GetValueOrDefault(a.To!,int.MaxValue) : 0)
                .ThenBy(a=>visited.Contains(a.To!))
                .ThenBy(a=>Scenes[a.To!].ViewpointId!=scene.ViewpointId)
                .ThenByDescending(a=>Scenes[a.To!].Chapter>scene.Chapter);
            foreach (var action in candidates)
                if (Command(run,action) is { } step) yield return step;
            // A local step may reveal the only way forward.
            foreach (var choice in run.Save.Moments[^1].Menu ?? [])
                if (run.Options.FirstOrDefault(a=>a.Id==choice.Id && (a.To==null || a.To==scene.Id)) is {} local &&
                    Command(run,local) is {} step) yield return step;
        }

        public VirtualStep? Command(Run run, StoryAction action)
        {
            var scene = run.Scene;
            if (ReadingControls.AtIntervention(scene,action.Id))
            {
                var marker=scene.Interventions.FirstOrDefault(i=>i.ActionId==action.Id &&
                    i.Offset >= (run.Save.Moments[^1].SourceOffset ?? 0));
                return run.Strategy==Custom || marker==null ? null : new(scene.Id,"intervention",action.Id,Offset:marker.Offset);
            }
            if (ReadingControls.PassageLink(action)) return new(scene.Id,"choice",action.Id);
            if (run.Strategy != Custom && !action.IsIncidental &&
                (run.Save.Moments[^1].Menu!.Any(c=>c.Id==action.Id) ||
                SourceReading.SectionViewpoints(book,scene).Any(p=>p.Action.Id==action.Id) ||
                PovChoices.ForOpening(book,scene).Any(p=>p.Action.Id==action.Id)))
                return new(scene.Id,"choice",action.Id);
            return !ReadingControls.Utility(action) && action.Label.Length<=600 &&
                StoryEngine.MatchAction(run.Options.Where(a=>!ReadingControls.Utility(a)).ToArray(),action.Label)==action.Id
                ? new(scene.Id,"custom",action.Label) : null;
        }
    }
}
