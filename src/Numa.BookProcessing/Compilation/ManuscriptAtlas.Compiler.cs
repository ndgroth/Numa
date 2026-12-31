using Numa.Core;
using Numa.Intelligence;

namespace Numa.BookStudio;

public sealed partial class ManuscriptAtlas
{
    private sealed class Compiler(BookEdition book,CancellationToken token)
    {
        internal readonly Dictionary<string,Site> Sites=new(StringComparer.Ordinal);
        internal readonly HashSet<(string Scene,string Thread)> Paired=[];
        internal readonly List<EditorialConnection> Connections=[];
        internal readonly HashSet<string> Structural=new(StringComparer.Ordinal),Cited=new(StringComparer.Ordinal);
        internal readonly SortedSet<string> Limits=new(StringComparer.Ordinal);
        private readonly Dictionary<Key,List<Origin>> origins=[];
        private readonly HashSet<Key> partialSources=[];
        private readonly Dictionary<(string,string),Origin> actions=[];
        private readonly Dictionary<string,(int Start,string Text)[]> sentences=new(StringComparer.Ordinal);
        private readonly HashSet<(string,string,string,string,string,string?,string?)> seen=[];
        private readonly HashSet<PassageDependency> approved=(book.AuthorPolicy?.PassageDependencies ?? []).ToHashSet();
        private readonly Dictionary<string,FactDefinition> facts=book.Facts.ToDictionary(f=>f.Id,StringComparer.Ordinal);
        private readonly Dictionary<string,SituationDefinition> quantities=book.Situations.ToDictionary(s=>s.Id,StringComparer.Ordinal);
        private int probes;

        private void Remember(Key key,Origin source)
        {
            if (!origins.TryGetValue(key,out var list)) origins.Add(key,list=[]);
            if (list.Count>0 && list[^1]==source) return;
            if (list.Count<128) list.Add(source);
            else partialSources.Add(key);
        }

        internal void Index()
        {
            foreach (var scene in book.Scenes)
            {
                token.ThrowIfCancellationRequested();
                if (!ManuscriptEvidence.IsAuthority(book,scene)) continue;
                var choices=scene.Actions.Where(a=>!a.IsReaderControl && !ReadingControls.Utility(a)).ToArray();
                Sites.Add(scene.Id,new(scene,scene.ViewpointName ?? "Viewpoint",
                    ViewpointDepth.For(book,scene.ViewpointId),choices));
                foreach (var action in choices)
                {
                    var source=new Origin(scene,action);
                    actions[(scene.Id,action.Id)]=source;
                    foreach (var id in action.Add.Concat(ManuscriptEvidence.Removes(action)).Distinct())
                    {
                        Remember(new("fact",id),source);
                        if (facts.GetValueOrDefault(id)?.Relationship is {} relation &&
                            FactVisibility.ForViewpoint(facts[id],scene))
                            Remember(new("relationship",relation.To),source);
                    }
                    foreach (var change in action.SituationChanges.Where(c=>!c.Observe))
                        Remember(new("quantity",change.SituationId),source);
                    if (action.Handoff is {} handoff) Remember(new("custody",handoff.ItemId),source);
                    if (action.Exchange is {} exchange)
                    {
                        Remember(new("custody",exchange.GiveId),source);
                        Remember(new("custody",exchange.ReceiveId),source);
                    }
                    if (action.Account is {} account && (account.SpeakerId==scene.ViewpointId ||
                        account.HeardBy.Contains(scene.ViewpointId))) Remember(new("account",account.Topic),source);
                    if (action.EmotionalEffect is {} feeling) Remember(new("response",feeling.CharacterId),source);
                    foreach (var change in action.ArcChanges) Remember(new("arc",change.ArcId,change.Stage),source);
                }
                foreach (var seed in (scene.World?.Narrative ?? []).Where(r=>r.Kind=="seed"))
                    if (actions.TryGetValue((scene.Id,seed.ActionId),out var source))
                        Remember(new("thread",seed.Key),source);
            }
        }

        private (int Start,string Text)[] Lines(Scene scene)
        {
            if (!sentences.TryGetValue(scene.Id,out var cache))
                sentences[scene.Id]=cache=ManuscriptEvidence.Sentences(scene).ToArray();
            return cache;
        }

        private string? Anchor(Scene scene,string? phrase)
        {
            if (string.IsNullOrWhiteSpace(phrase) || phrase.Length>360) return null;
            int at=ManuscriptEvidence.Locate(scene.Passage,phrase);
            if (at<0) return null;
            var line=Lines(scene).FirstOrDefault(s=>s.Start<=at && at<s.Start+s.Text.Length);
            return line.Text ?? (scene.Passage.Contains(phrase,StringComparison.Ordinal) ? phrase : null);
        }

        private void Link(Origin source,Scene destination,string dimension,string basis,string reason,
            string? quote,int confidence,string? required=null,bool propose=false,string? thread=null,string? resolution=null)
        {
            token.ThrowIfCancellationRequested();
            if (source.Scene.Id==destination.Id || source.Scene.Chapter>destination.Chapter ||
                !ManuscriptEvidence.SameRole(book,source.Scene,destination) ||
                !Sites.TryGetValue(destination.Id,out var target)) return;
            if (quote is not {Length:>=4 and <=360} || quote.Any(char.IsControl) ||
                !destination.Passage.Contains(quote,StringComparison.Ordinal)) quote=null;
            bool anchored=quote!=null && destination.Passage.IndexOf(quote,StringComparison.Ordinal)==
                destination.Passage.LastIndexOf(quote,StringComparison.Ordinal);
            // A published precondition can be certain even when the author's
            // wording supplies no unique sentence to nominate for editing.
            if (dimension!="Story" && confidence>=70 && source.Scene.Chapter<destination.Chapter)
            {
                Structural.Add(source.Scene.Id);
                if (anchored) Cited.Add(source.Scene.Id);
            }
            var key=(source.Scene.Id,source.Action.Id,destination.Id,dimension,quote ?? "",required,thread);
            if (Connections.Count>=ConnectionLimit)
            {
                if (!seen.Contains(key)) Limits.Add("The map holds 4,096 connections. Decision dependencies take priority over direct routes.");
                return;
            }
            if (!seen.Add(key)) return;
            var evidence=new PassageDependency(source.Scene.Id,source.Action.Id,destination.Id,quote ?? "");
            bool accepted=anchored && approved.Contains(evidence);
            bool allowed=propose && anchored && !accepted && source.Scene.Chapter<destination.Chapter &&
                source.Scene.Interventions.Count==0 && destination.Interventions.Count==0 &&
                AuthorialIntegrity.CanRewrite(book,source.Scene) && AuthorialIntegrity.CanRewrite(book,destination);
            var outcome=source.Action.Passage;
            if (outcome.Length>360) outcome=outcome[..(char.IsHighSurrogate(outcome[359]) ? 359 : 360)]+"…";
            Connections.Add(new(dimension,source.Scene.Id,source.Action.Id,destination.Id,evidence.Quote,
                reason,accepted ? 100 : anchored ? confidence : Math.Min(50,confidence))
            {
                Status=!anchored ? "Needs review" : confidence<70 ? "Inferred" : "Probable",
                Approved=accepted,Anchored=anchored,CanPropose=allowed,Basis=basis,
                SourceChapter=source.Scene.Chapter,DestinationChapter=destination.Chapter,
                SourceTitle=source.Scene.Title,DestinationTitle=destination.Title,
                Decision=source.Action.Label,Outcome=outcome,Viewpoint=target.Name,
                RequiredAction=required,Thread=thread,Resolution=resolution
            });
        }

        private IEnumerable<Origin> Sources(Key key,Scene target)
        {
            if (!origins.TryGetValue(key,out var list)) yield break;
            if (partialSources.Contains(key)) Limits.Add("One or more relations had more than 128 possible origins.");
            int count=0;
            foreach (var source in list)
            {
                token.ThrowIfCancellationRequested();
                if (++probes>160_000) { Limits.Add("The dependency search reached 160,000 source checks."); yield break; }
                if (source.Scene.Chapter>=target.Chapter || !ManuscriptEvidence.SameRole(book,source.Scene,target))
                    continue;
                if (count==16) { Limits.Add("One or more target conditions had more than 16 matching origins."); yield break; }
                count++;
                yield return source;
            }
        }

        private void Facts(Scene target,IEnumerable<string> guards,string basis,string? action=null,string? cue=null)
        {
            foreach (var id in guards.Distinct())
            {
                if (!facts.TryGetValue(id,out var fact) || !FactVisibility.ForViewpoint(fact,target) ||
                    book.AuthorPolicy?.ProtectedFacts.Contains(id)==true) continue;
                foreach (var source in Sources(new("fact",id),target))
                    Link(source,target,fact.Relationship!=null ? "Relationship" : basis=="Plot beat" ? "Narrative" :
                        fact.Kind=="item" ? "Physical" : "Causal",basis,
                        "A published condition tests a fact changed by the earlier choice.",
                        cue ?? Anchor(target,fact.Label),90,action,true);
            }
        }

        internal void Connect()
        {
            foreach (var pair in approved)
                if (actions.TryGetValue((pair.Origin,pair.Action),out var source) &&
                    Sites.TryGetValue(pair.Destination,out var target))
                    Link(source,target.Scene,"Causal","Author link","The author linked this decision to this exact passage.",
                        pair.Quote,100);
            foreach (var candidate in EditionCoverage.Suggestions(book,token))
            {
                var pair=candidate.Link;
                if (actions.TryGetValue((pair.Origin,pair.Action),out var source) &&
                    Sites.TryGetValue(pair.Destination,out var target))
                    Link(source,target.Scene,"Causal","Guard and passage",candidate.Reason,pair.Quote,
                        candidate.Confidence,propose:true);
            }
            foreach (var site in Sites.Values)
            {
                token.ThrowIfCancellationRequested();
                var scene=site.Scene;
                foreach (var rule in (scene.World?.Narrative ?? []).Where(r=>r.Kind is "resolve" or "abandon" or "ending"))
                    foreach (var source in Sources(new("thread",rule.Key),scene))
                    {
                        Paired.Add((source.Scene.Id,rule.Key));
                        Link(source,scene,"Narrative",rule.Kind=="abandon" ? "Deliberate abandonment" : "Setup and payoff",
                            "The same story thread has a later authored resolution or abandonment.",
                            rule.Evidence,95,rule.ActionId,true,rule.Key,rule.Kind);
                    }
                if (scene.Direction is {Return:{} change} direction &&
                    actions.TryGetValue((change.Earlier.SceneId,change.Earlier.ActionId),out var earlier))
                    Link(earlier,scene,"Literary voice","Narrative return",
                        "An earlier decision changes the authored delivery of this passage.",direction.Cue,95,change.ActionId);
                foreach (var claim in scene.SituationClaims)
                    foreach (var source in Sources(new("quantity",claim.SituationId),scene))
                        Link(source,scene,"Physical","Condition claim",
                            "The earlier decision changes a quantity checked at this exact quotation.",claim.Quote,95,propose:true);
                foreach (var claim in scene.LocationClaims)
                    foreach (var source in Sources(new("custody",claim.ItemId),scene))
                        Link(source,scene,"Physical","Object location",
                            "A transfer changes custody of the object in this location claim.",claim.Quote,95,propose:true);
                foreach (var arrival in scene.Arrivals)
                {
                    Facts(scene,arrival.Requires,"Conditional opening");
                    if (arrival.Held is {} guard) Custody(scene,guard.ItemId,null);
                }
                foreach (var person in scene.People)
                {
                    if (AuthorialIntegrity.CharacterProtected(book,person.Id)) continue;
                    foreach (var source in Sources(new("relationship",person.Id),scene))
                        Link(source,scene,"Relationship","Reunion",
                            "A prior relationship change and a later encounter concern the same person. Check the effect.",
                            Anchor(scene,person.Name),60);
                    foreach (var source in Sources(new("response",person.Id),scene))
                        Link(source,scene,"Emotional","Observable reaction",
                            "An authored emotional response may surface at a later encounter. Rehearse the reunion.",
                            Anchor(scene,person.Name),65);
                }
                foreach (var action in site.Decisions)
                {
                    Facts(scene,action.Requires.Concat(action.Forbids),"Choice prerequisite",action.Id);
                    if (action.Held is {} held) Custody(scene,held.ItemId,action.Id);
                    if (action.Object is {} obj) Custody(scene,obj.ItemId,action.Id);
                    foreach (var needed in action.SituationRequires)
                        foreach (var source in Sources(new("quantity",needed.SituationId),scene))
                            Link(source,scene,"Physical","Quantity prerequisite",
                                "A later decision tests the changed quantity.",
                                Anchor(scene,quantities.GetValueOrDefault(needed.SituationId)?.Label),85,action.Id,true);
                    foreach (var arc in action.ArcRequires)
                        foreach (var source in Sources(new("arc",arc.ArcId,arc.Stage),scene))
                            Link(source,scene,"Narrative","Plot stage","A later choice requires the stage reached earlier.",
                                Anchor(scene,action.Label),85,action.Id,true);
                    if ((action.KnowledgeRequires?.Topic ?? action.BeliefRequires?.Topic) is {} topic)
                        foreach (var source in Sources(new("account",topic),scene))
                            Link(source,scene,"Knowledge","Account and belief",
                                "A report and a later decision share a topic. Check the speaker and the evidence available then.",
                                Anchor(scene,topic),65,action.Id);
                }
            }
            foreach (var arc in book.Arcs.Where(a=>a.ReaderVisible))
            foreach (var beat in arc.Beats)
            foreach (var id in beat.Scenes)
                if (Sites.TryGetValue(id,out var site))
                    Facts(site.Scene,beat.Requires.Concat(beat.Forbids),"Plot beat",cue:beat.Evidence);
            foreach (var rule in book.EventRules)
            foreach (var trigger in rule.Trigger==null ? rule.AlsoTriggeredBy : rule.AlsoTriggeredBy.Append(rule.Trigger))
            {
                if (!actions.TryGetValue((trigger.SceneId,trigger.ActionId),out var source)) continue;
                if (Sites.TryGetValue(rule.SiteSceneId,out var location))
                    Link(source,location.Scene,"Character","Character initiative",
                        "The decision can activate a character’s scheduled work at this site.",rule.Evidence,85);
                foreach (var discovery in rule.Discoveries)
                    if (Sites.TryGetValue(discovery.SceneId,out var site))
                        Link(source,site.Scene,"Chronological","Scheduled discovery",
                            "After story time advances, the reader may encounter a result of this decision.",
                            Anchor(site.Scene,discovery.Text),85);
            }
            // Fill spare capacity with ordinary navigation only after the
            // evidence pass. Interleave roles so early long routes cannot
            // crowd out an entire cast in a large edition.
            var routes=Sites.Values.Where(s=>s.Decisions.Length>1).GroupBy(s=>s.Scene.ViewpointId)
                .SelectMany(group=>group.Select((site,rank)=>(site,rank))).OrderBy(x=>x.rank);
            foreach (var (site,_) in routes)
            {
                token.ThrowIfCancellationRequested();
                foreach (var action in site.Decisions)
                    if (action.To is string id && Sites.TryGetValue(id,out var next))
                        Link(new(site.Scene,action),next.Scene,"Story","Authored route",
                            "This action points directly to a different scene.",Lines(next.Scene).FirstOrDefault().Text,80);
            }
        }

        private void Custody(Scene scene,string item,string? action)
        {
            foreach (var source in Sources(new("custody",item),scene))
            {
                var name=source.Scene.Possessions.Find(p=>p.Id==item)?.Name ??
                    source.Scene.InitialPlacements.Find(p=>p.Id==item)?.Name;
                Link(source,scene,"Physical","Custody prerequisite","A later choice or opening checks who holds the transferred item.",
                    Anchor(scene,name),85,action,true);
            }
        }
    }
}
