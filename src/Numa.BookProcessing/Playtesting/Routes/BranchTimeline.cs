using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Persist only names of changed dimensions. Raw states and their fingerprints
// stay inside this comparison. An unreached horizon is never a successful match.
public sealed record BranchCheckpoint(int After,int? LeftTurn,int? RightTurn,string Alignment,
    string[] VisibleDifferences,string[] StateDifferences);

public sealed class BranchTimeline(BookEdition book)
{
    private static readonly int[] Horizons=[5,20,100];
    private sealed record Frame(int Turn,string Scene,string Actor,int Visit,
        Dictionary<string,string> Shown,Dictionary<string,string> State);
    private readonly Dictionary<int,Frame> frames=[];
    private readonly Dictionary<string,int> visits=new(StringComparer.Ordinal);
    private string? last;
    private int count;
    private static string Digest<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    // Call once for each committed turn *after* the fork. Sample eight extra
    // turns to align visits when one reader spent time on a side action.
    public void Observe(SavedRun run,IReadOnlyList<StoryAction> eligible)
    {
        if(++count>108)return;
        Record(run, eligible);
    }

    internal void ObserveStart(SavedRun run, IReadOnlyList<StoryAction> eligible) => Record(run, eligible);

    private void Record(SavedRun run, IReadOnlyList<StoryAction> eligible)
    {
        var state = run.State;
        if(last!=state.SceneId)
        {
            last=state.SceneId;
            visits[last]=visits.GetValueOrDefault(last)+1;
        }
        if(count != 0 && !Horizons.Any(h=>count>=h && count<=h+8))return;
        var scene=book.FindScene(state.SceneId)!.At(state);
        var moment=run.Moments[^1];
        var shown=new Dictionary<string,string>
        {
            ["scene"]=Digest(new {scene.Id,scene.ViewpointId,scene.Ending}),
            ["choices"]=Digest((moment.Menu ?? []).Select(m=>m.Label).Order(StringComparer.Ordinal)),
            ["events reported"]=Digest(state.Turns.LastOrDefault()?.Audit?.Changes
                .Where(c=>c.KnownTo.Contains(scene.ViewpointId)).Select(c=>new {c.Kind,c.Subject,c.Effect})),
            ["narration"]=Digest(moment.Text),
            ["speech"]=Digest(state.Turns.LastOrDefault()?.Speech),
            ["surroundings"]=Digest(state.Environment?.Summary),
            ["visible conditions"]=Digest(Situations.Visible(book,scene,state)),
            ["tracked concepts"]=Digest(ReadingConcepts.Context(scene,state)),
            ["arcs"]=Digest(StoryEngine.CurrentBeats(book,state).Where(b=>b.ReaderVisible).Select(b=>new{b.ArcTitle,b.BeatTitle})),
            ["inventory"]=Digest(state.PersonalItems.Where(i=>!i.Consumed && i.HolderId==scene.ViewpointId)
                .Select(i=>new{i.SourceId,i.Name,i.Container}).OrderBy(i=>i.Name,StringComparer.Ordinal))
        };
        var facts=new Dictionary<string,string>
        {
            ["time"]=Digest(state.Minute),
            ["eligible actions"]=Digest(eligible.Select(a=>a.Id).Order(StringComparer.Ordinal)),
            ["facts"]=Digest(state.Facts.Order(StringComparer.Ordinal)),
            ["situations and balances"]=Digest(SituationsAt(state).Select(s=>new{s.Id,s.Amount})),
            ["new rules"]=Digest(ConceptsAt(state)),
            ["relationships"]=Digest(state.SocialHistory.Select(s=>new{s.ActorId,s.SubjectId,s.Kind,s.Attitude,s.Detail})),
            ["memory"]=Digest(state.CharacterMemories.Select(m=>new{m.CharacterId,m.SubjectId,m.Kind,m.Item,m.Topic})),
            ["pending events"]=Digest(state.Events.Where(e=>e.Outcome is EventOutcome.Pending or EventOutcome.Counting)
                .Select(e=>new {e.RuleId,e.DueMinute,e.Outcome})),
            ["physical adaptation"]=Digest(state.BodyHistory.AsEnumerable().Reverse().DistinctBy(b=>(b.ActorId,b.Key))
                .Select(b=>new{b.ActorId,b.Key,b.Posture,b.Clothing,b.Fatigue,b.Occupied})),
            ["development"]=Digest(state.DevelopmentHistory),
            ["object custody"]=Digest(state.PersonalItems.Select(i=>new{i.SourceId,i.Name,i.HolderId,i.Container,i.Consumed,i.Placement,i.LentBy}))
        };
        if (book.FormatVersion >= BookEdition.PerspectiveFormat)
            facts["viewpoint evidence"]=Digest(ObservedPerspectives(state));
        frames[count]=new(count,scene.Id,scene.ViewpointId,visits[scene.Id],shown,facts);
    }

    // Two paths can have the same menu here but allow different decisions
    // later. Include what each observer actually saw in the private fingerprint.
    internal readonly record struct Observation(string SceneId,ushort Mask);
    internal static IEnumerable<Observation> ObservedPerspectives(Reading state) =>
        state.Turns.Where(t => t.ObservedPassage && t.ObservedPerspectives != 0)
            .Select(t => new Observation(t.FromSceneId,t.ObservedPerspectives)).Distinct();

    internal static IEnumerable<(string Id,decimal? Amount)> SituationsAt(Reading state) =>
        state.SituationHistory.AsEnumerable().Reverse().Where(s=>!s.Observation)
            .DistinctBy(s=>s.SituationId).OrderBy(s=>s.SituationId,StringComparer.Ordinal)
            .Select(s=>(s.SituationId,s.Value));

    internal static IEnumerable<string> ConceptsAt(Reading state) =>
        state.Concepts.GroupBy(c=>c.Origin).Select(g=>JsonSerializer.Serialize(new{g.First().Rule,g.Last().Value}))
            .Order(StringComparer.Ordinal);

    public BranchCheckpoint[] Compare(BranchTimeline other)
    {
        static string[] Diff(Dictionary<string,string> a,Dictionary<string,string> b)=>
            a.Keys.Where(k=>a[k]!=b[k]).ToArray();
        List<BranchCheckpoint> reports=[];
        var start = frames.ContainsKey(0) && other.frames.ContainsKey(0);
        foreach(var h in start ? Horizons.Prepend(0) : Horizons)
        {
            var a=frames.GetValueOrDefault(h);
            var b=other.frames.GetValueOrDefault(h);
            if(a==null || b==null)
            {
                reports.Add(new(h,a?.Turn,b?.Turn,"unreached",[],[]));
                continue;
            }
            static bool Same(Frame x,Frame y)=>x.Scene==y.Scene && x.Actor==y.Actor && x.Visit==y.Visit;
            void Add(Frame x,Frame y,string kind)=>reports.Add(new(h,x.Turn,y.Turn,kind,Diff(x.Shown,y.Shown),Diff(x.State,y.State)));
            Add(a,b,Same(a,b)?"same visit":"different visits");
            if(h==0 || Same(a,b))continue;
            var pair=(from x in frames.Values where x.Turn>=h && x.Turn<=h+8
                      from y in other.frames.Values where y.Turn>=h && y.Turn<=h+8 && Same(x,y)
                      orderby x.Turn+y.Turn,Math.Abs(x.Turn-y.Turn) select (x,y)).FirstOrDefault();
            if(pair.x!=null)Add(pair.x,pair.y,"matched later visit");
        }
        return [..reports];
    }
}
