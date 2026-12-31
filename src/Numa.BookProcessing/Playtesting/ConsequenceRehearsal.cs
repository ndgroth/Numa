using System.Runtime.CompilerServices;
using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record RehearsalStep(int Turn,string Scene,int Chapter,string Action,string Label,bool Suggested)
{
    public string Method { get; init; }="Menu";
    public int Minute { get; init; }
}
public sealed record RehearsalPath(string Status,IReadOnlyList<RehearsalStep> Steps,string? Passage,string? Effect)
{
    public string? Scenario { get; init; }
    public ConsequenceAssessment? Impact { get; init; }
}
public sealed record ConsequenceTrial(string Status,int? Divergence,RehearsalPath Chosen,RehearsalPath Alternative)
{
    public int Attempts { get; init; }
    public bool SameContinuation { get; init; }
    public string Explanation { get; init; }="";
}

// All paths start at a published opening. Reaching a location in the
// manuscript graph is never sufficient to certify a choice. The ordinary
// Studio reader must accept the move and record its actual result.
public static class ConsequenceRehearsal
{
    private const int MaxAttempts=256,MaxSteps=96,MaxFrontier=32,MaxCandidates=8;
    private sealed record Visit(SavedRun Save,string? Scenario,RehearsalStep[] Steps);
    private sealed record Result(Visit? Site,string Status);
    private sealed record Choice(StoryAction Action,bool Suggested,string Method,int? Cut=null);
    private sealed record Outcome(RehearsalPath Path,bool Contradiction,bool Resolved,HashSet<string> Available,
        string? Opening=null);
    private sealed class Graph
    {
        private readonly ILookup<string,string> incoming;
        internal bool GlobalLinks { get; }
        internal Graph(BookEdition book)
        {
            var moves=book.Scenes.SelectMany(s=>s.Actions.Where(a=>a.To!=null).Select(a=>(s.Id,To:a.To!)));
            // A global action restricted to named scenes is still a real
            // movement. For open-ended rules, conservatively withhold a
            // negative reachability verdict instead of expanding a product.
            var named=book.Rules.Where(r=>r.Action.To!=null && r.Scenes.Count>0)
                .SelectMany(r=>r.Scenes.Select(id=>(Id:id,To:r.Action.To!))).Take(65537).ToArray();
            GlobalLinks=named.Length>65536 || book.Rules.Any(r=>r.Action.To!=null && r.Scenes.Count==0);
            incoming=moves.Concat(named).ToLookup(x=>x.To,x=>x.Id,StringComparer.Ordinal);
        }
        internal Dictionary<string,int> Distance(string destination,CancellationToken token)
        {
            var distances=new Dictionary<string,int>(StringComparer.Ordinal) {[destination]=0};
            var queue=new Queue<string>();
            queue.Enqueue(destination);
            while (queue.TryDequeue(out var here))
            {
                token.ThrowIfCancellationRequested();
                foreach (var source in incoming[here])
                    if (distances.TryAdd(source,distances[here]+1)) queue.Enqueue(source);
            }
            return distances;
        }
    }

    private static readonly ConditionalWeakTable<BookEdition,Graph> Graphs=new();

    public static Task<ConsequenceTrial> RunAsync(PublishedBook book,EditorialConnection link,
        CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if (!ManuscriptAtlas.For(book.Book,token).Connections.Contains(link))
            throw new InvalidDataException("Reopen the connection from the matching compiled revision.");
        return new Trial(book,link,token).RunAsync();
    }

    private sealed class Trial(PublishedBook edition,EditorialConnection link,CancellationToken token)
    {
        private readonly Graph graph=Graphs.GetValue(edition.Book,static book=>new(book));
        private readonly Scene origin=edition.Scene(link.Origin),target=edition.Scene(link.Destination);
        private int attempts;
        private static RehearsalPath Missing(string status)=>new(status,[],null,null);

        internal async Task<ConsequenceTrial> RunAsync()
        {
            var from=graph.Distance(link.Origin,token);
            var roots=Roots(from).ToArray();
            var common=await FindAsync(roots,origin,from,true,96);
            if (common.Site is not {} start)
                return new(common.Status,null,Missing(common.Status),Missing("Untested"))
                {
                    Explanation=common.Status=="Unreachable" ? "No authored movement path leads to this decision from a matching opening." :
                        "The search did not confirm the starting choice within its limits.",
                    Attempts=attempts
                };
            var moves=Options(start).ToArray();
            var chosen=moves.First(c=>c.Action.Id==link.Action);
            var left=await AdvanceAsync(start,chosen);
            if (left==null)
                return new("Needs review",null,Missing("Not playable"),Missing("Untested"))
                    {Explanation="The reader declined this decision at the saved starting point.",Attempts=attempts};
            var distances=graph.Distance(link.Destination,token);
            var reached=await FindAsync([left],target,distances,false,attempts+80);
            var one=await ReportAsync(start,left,reached);
            var alternatives=moves.Where(c=>c.Action.Id!=link.Action)
                .OrderByDescending(c=>c.Action.To==chosen.Action.To)
                .ThenByDescending(c=>c.Suggested)
                .ThenBy(c=>distances.GetValueOrDefault(c.Action.To ?? origin.Id,int.MaxValue)).Take(4);
            Visit? right=null;
            Result other=new(null,"No alternative");
            foreach (var alternative in alternatives)
            {
                token.ThrowIfCancellationRequested();
                var next=await AdvanceAsync(start,alternative);
                if (next==null) continue;
                var candidate=await FindAsync([next],target,distances,false,attempts+32,excludeOriginal:true);
                if (right==null || candidate.Site!=null)
                {
                    right=next;
                    other=candidate;
                }
                if (candidate.Site!=null && SameSteps(reached,candidate,start.Steps.Length+1)) break;
            }
            var two=right==null ? new Outcome(Missing("No alternative"),false,false,[]) :
                await ReportAsync(start,right,other);
            int? divergence=right==null ? null : start.Steps.Length+1;
            bool aligned=divergence is int fork && SameSteps(reached,other,fork);
            var (status,explanation)=Compare(one,two,aligned);
            return new(status,divergence,one.Path,two.Path)
                {Attempts=attempts,SameContinuation=aligned,Explanation=explanation};
        }

        private static bool SameSteps(Result left,Result right,int after) =>
            left.Site!=null && right.Site!=null &&
            left.Site.Steps.Skip(after).Select(s=>(s.Scene,s.Action))
                .SequenceEqual(right.Site.Steps.Skip(after).Select(s=>(s.Scene,s.Action)));

        private (string Status,string Explanation) Compare(Outcome one,Outcome two,bool same)
        {
            if (one.Contradiction || two.Contradiction)
                return ("Contradictory","A reached sentence conflicts with a fact available to this role. Review the wording in context.");
            if (one.Path.Status!="Reached")
                return (one.Path.Status,one.Path.Status=="Unreachable" ?
                    "The selected route has no authored path to the later site." : "The later consequence was not reached within the search budget.");
            if (link.Resolution=="abandon" && one.Resolved)
                return ("Intentionally unresolved","The rehearsal reached and performed the author’s explicit abandonment.");
            if (two.Path.Status!="Reached")
                return ("Needs review","The chosen path reached the passage. There was no matching playable comparison.");
            if (!same)
                return ("Probable","The two routes reached the same site through different later decisions. The first choice alone cannot explain the difference.");
            if (link.RequiredAction!=null &&
                one.Available.Contains(link.RequiredAction)!=two.Available.Contains(link.RequiredAction))
                return ("Verified","The same later command is available on only one path.");
            if (one.Opening!=null && two.Opening!=null && one.Opening!=two.Opening)
                return ("Verified","The delivered opening differs after the same intervening actions.");
            if (one.Opening==null || two.Opening==null)
                return ("Needs review","A complete opening could not be isolated on both paths.");
            if (!one.Available.SetEquals(two.Available))
                return ("Probable","The eligible choices differ. The cited sentence remained unchanged.");
            return (link.Status=="Inferred" ? "Inferred" : "Needs review",
                "Both paths reached the same wording and choices. Check whether a visible consequence is intended.");
        }

        private IEnumerable<Visit> Roots(Dictionary<string,int> distance)
        {
            var starts=edition.Book.Scenarios.Where(s=>edition.Book.FindScene(s.Scene) is {} scene &&
                ManuscriptEvidence.SameRole(edition.Book,origin,scene))
                .OrderBy(s=>distance.GetValueOrDefault(s.Scene,int.MaxValue)).Take(4).Select(s=>(string?)s.Id);
            foreach (var scenario in starts.Prepend(null))
            {
                token.ThrowIfCancellationRequested();
                var initial=edition.StartReading(scenario);
                if (!graph.GlobalLinks && !distance.ContainsKey(initial.SceneId)) continue;
                yield return new(PreviewNavigation.Open(edition,initial),scenario,[]);
            }
        }

        private Choice[] Options(Visit node)
        {
            var save=node.Save;
            var at=edition.Scene(save.State.SceneId);
            var available=StoryEngine.Available(edition.Book,save.State);
            var active=ReadingControls.AfterInterventions(at,available);
            var menu=save.Moments[^1].Menu?.Select(m=>m.Id).ToHashSet(StringComparer.Ordinal) ?? [];
            var cuts=SourceReading.VisibleInterventions(edition,save);
            var choices=new List<Choice>();
            foreach (var a in available)
            {
                if (cuts.TryGetValue(a.Id,out int cut)) choices.Add(new(a,true,"Paragraph choice",cut));
                else if (ReadingControls.AtIntervention(at,a.Id)) continue;
                else if (ReaderTurn.OffersViewpoint(edition,save,a.Id)) choices.Add(new(a,menu.Contains(a.Id),"Viewpoint"));
                else if (ReadingControls.PassageLink(a)) choices.Add(new(a,false,"Continue"));
                else if (!ReadingControls.Utility(a) && menu.Contains(a.Id)) choices.Add(new(a,true,"Menu"));
                else if (at.Actions.Contains(a) && !a.IsReaderControl && !ReadingControls.Utility(a) &&
                    a.Label.Length is >0 and <=600 && StoryEngine.MatchAction(active,a.Label)==a.Id)
                    choices.Add(new(a,false,"Typed label"));
            }
            return choices.ToArray();
        }

        private async Task<Visit?> AdvanceAsync(Visit node,Choice choice)
        {
            token.ThrowIfCancellationRequested();
            if (attempts>=MaxAttempts || node.Steps.Length>=MaxSteps) return null;
            attempts++;
            var action=choice.Action;
            var current=edition.Scene(node.Save.State.SceneId);
            bool typed=choice.Method=="Typed label";
            try
            {
                var next=await PreviewNavigation.AdvanceAsync(edition,node.Save,typed ? null : action.Id,
                    typed ? action.Label : null,()=>null,intervention:choice.Cut,
                    sourcePart:typed ? SourceReading.FinalPart(edition,node.Save) : null);
                var receipt=next.State.Turns.LastOrDefault();
                if (receipt==null || receipt.Revision!=node.Save.State.Revision+1 ||
                    receipt.FromSceneId!=current.Id || receipt.ActionId!=action.Id || ManuscriptEvidence.Interrupted(receipt) ||
                    receipt.Attempt?.Result is "failure" or "partial" ||
                    !ManuscriptEvidence.SameRole(edition.Book,origin,edition.Scene(next.State.SceneId))) return null;
                var entry=new RehearsalStep(receipt.Revision,current.Id,current.Chapter,action.Id,action.Label,choice.Suggested)
                    {Method=choice.Method,Minute=receipt.Minute};
                return new(next,node.Scenario,[..node.Steps,entry]);
            }
            catch (InvalidOperationException) { return null; }
        }

        private async Task<Result> FindAsync(Visit[] starts,Scene destination,Dictionary<string,int> distance,
            bool requireSource,int budget,bool excludeOriginal=false)
        {
            // Spend one attempt at a time. Leave the siblings at the parent's
            // priority so a successful step towards a distant chapter gets
            // its turn before trying every alternative at the same fork.
            var queue=new PriorityQueue<(Visit Node,Choice[]? Moves,int Index),(int Rank,int Order)>();
            int index=0;
            foreach (var node in starts)
                if (graph.GlobalLinks || distance.ContainsKey(node.Save.State.SceneId))
                    queue.Enqueue((node,null,0),(distance.GetValueOrDefault(node.Save.State.SceneId,MaxSteps+1),index++));
            if (queue.Count==0) return new(null,"Unreachable");
            while (queue.TryDequeue(out var entry,out var priority))
            {
                token.ThrowIfCancellationRequested();
                var (node,pending,slot)=entry;
                var scene=edition.Scene(node.Save.State.SceneId);
                if (pending==null && scene.Id==destination.Id && (!requireSource || Options(node).Any(c=>c.Action.Id==link.Action)))
                    return new(node,"Reached");
                if (node.Steps.Length>=MaxSteps || attempts>=Math.Min(MaxAttempts,budget)) continue;
                var moves=pending ?? Options(node).Where(c=>
                    (!excludeOriginal || scene.Id!=origin.Id || c.Action.Id!=link.Action) &&
                    !node.Steps.Any(s=>s.Scene==scene.Id && s.Action==c.Action.Id) &&
                    (c.Action.To==null || graph.GlobalLinks || distance.ContainsKey(c.Action.To)))
                    .OrderBy(c=>c.Action.To!=null && !ManuscriptEvidence.SameRole(edition.Book,origin,edition.Scene(c.Action.To)))
                    .ThenBy(c=>distance.GetValueOrDefault(c.Action.To ?? scene.Id,MaxSteps+1))
                    .ThenByDescending(c=>c.Suggested).Take(MaxCandidates).ToArray();
                if (moves.Length==0) continue;
                if (await AdvanceAsync(node,moves[slot]) is {} next)
                {
                    var id=next.Save.State.SceneId;
                    queue.Enqueue((next,null,0),(distance.GetValueOrDefault(id,MaxSteps+1),index++));
                }
                if (slot+1<moves.Length && queue.Count<MaxFrontier)
                    queue.Enqueue((node,moves,slot+1),(priority.Rank,index++));
            }
            return new(null,"Untested");
        }

        private async Task<Outcome> ReportAsync(Visit source,Visit decision,Result reached)
        {
            var impact=ConsequenceSimulator.Compare(edition.Book,source.Save.State,decision.Save.State,token);
            var arrival=reached.Site ?? decision;
            string? passage=null,description=null,completeOpening=null;
            bool contradiction=false,resolved=false;
            var available=new HashSet<string>(StringComparer.Ordinal);
            if (reached.Site!=null)
            {
                var state=arrival.Save.State;
                var opening=SceneContinuity.Passage(target,state);
                var delivered=arrival.Save.Moments[^1].JournalText;
                if (delivered.Contains(opening,StringComparison.Ordinal))
                {
                    completeOpening=opening;
                    passage=Excerpt(opening,link.Quote);
                    if (link.Anchored && opening.Contains(link.Quote,StringComparison.Ordinal))
                        contradiction=FactVisibility.ForPrompt(edition.Book,target,state)
                            .Any(f=>StatementMeaning.Contradicts(f.Label,link.Quote));
                }
                var options=Options(arrival);
                available.UnionWith(options.Select(c=>c.Action.Id));
                if (link.RequiredAction is {} required)
                {
                    var action=options.FirstOrDefault(c=>c.Action.Id==required);
                    description=action==null ? "Later action unavailable." : "Later action available.";
                    if (action!=null && link.Resolution!=null && link.Thread!=null &&
                        await AdvanceAsync(arrival,action) is {} finish &&
                        ManuscriptEvidence.RecordedResolution(finish.Save.State,target.ViewpointId,link.Thread,link.Resolution))
                    {
                        arrival=finish;
                        resolved=true;
                        description=link.Resolution=="abandon" ? "The author’s abandonment was performed." :
                            "The resolution was performed.";
                    }
                }
                description??=passage==null ? "No complete opening could be isolated." :
                    link.Anchored && !opening.Contains(link.Quote,StringComparison.Ordinal) ?
                        "A different opening was delivered." : "Opening reached.";
            }
            var path=new RehearsalPath(reached.Status,Array.AsReadOnly(arrival.Steps),passage,description)
                {Scenario=arrival.Scenario,Impact=impact};
            return new(path,contradiction,resolved,available,completeOpening);
        }

        private static string Excerpt(string text,string anchor)
        {
            if (text.Length<=800) return text;
            int start=Math.Max(0,text.IndexOf(anchor,StringComparison.Ordinal)-180);
            if (char.IsLowSurrogate(text[start])) start--;
            int end=Math.Min(text.Length,start+800);
            if (char.IsHighSurrogate(text[end-1])) end--;
            return (start>0 ? "…" : "")+text[start..end]+(end<text.Length ? "…" : "");
        }
    }
}
