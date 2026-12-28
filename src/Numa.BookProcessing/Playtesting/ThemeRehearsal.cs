using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

// A small, version-bound authoring input. It cannot replace a passage or
// alter the matched publication, and it carries no approval status.
internal sealed record EncounterProposal(string Title,string ActorId,string SubjectId,string Trait,int Chapter,
    string Choice,string WitnessEvidence,string Reaction,int LaterChapter,string LaterCue,string Label,
    string Reflection,string Alternative);

internal sealed record RehearsalResult(string Actor,string Subject,string Rating,string? Control,
    ResponseRehearsal Proof);

// Distinguish the editorial register from an article currently being worn.
// Placement, memory and mention alone must never allocate inventory or enable movement.
internal sealed record WardrobeReference(string SceneId,string Use,Wearable Article,string Basis,string Context)
{
    public bool Unlinked { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByClass { get; init; }
    [JsonIgnore] public bool Identified => !Unlinked && !ByClass;
    public MaterialSignal? Signal { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public MaterialEcho? Echo { get; init; }
}

internal sealed record ThemeRehearsal(int Version,string BookId,string Edition,string ManuscriptSha256,
    IReadOnlyList<EncounterProposal> Proposals)
{
    public IReadOnlyList<WardrobeReference> WardrobeNotes { get; init; }=[];
    public IReadOnlyList<PairedInterpretation> Comparisons { get; init; }=[];
    public string? ChapterFile { get; init; }
    [JsonIgnore] public IReadOnlyList<ThemeAnnotation> Chapters { get; init; }=[];
    [JsonIgnore] public IReadOnlyList<VoiceProposal> Voices { get; init; }=[];
    internal const int Limit=48;
    private static readonly JsonSerializerOptions Options=new(StudioWorkspace.Json)
        { UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow };

    internal static async Task<ThemeRehearsal> LoadAsync(string path,BookEdition book,string manuscript,CancellationToken token)
    {
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,
            bufferSize:4096,FileOptions.Asynchronous|FileOptions.SequentialScan);
        if (stream.Length>1024*1024) throw new InvalidDataException("A theme rehearsal can use up to 1 MiB.");
        var plans=await JsonSerializer.DeserializeAsync<ThemeRehearsal>(stream,Options,token);
        if (plans is not {Version:1,Proposals.Count:<=Limit,ManuscriptSha256.Length:64} ||
            plans.Proposals.Count==0 && plans.WardrobeNotes is not {Count:>0} && plans.Comparisons is not {Count:>0} &&
                plans.ChapterFile==null ||
            plans.Comparisons is not {Count:<=256} ||
            plans.BookId!=book.Id || plans.Edition!=book.Edition ||
            !plans.ManuscriptSha256.Equals(manuscript,StringComparison.OrdinalIgnoreCase) ||
            plans.Proposals.Any(p=>p==null || !Valid(p)) ||
            plans.Proposals.DistinctBy(p=>(p.ActorId,p.SubjectId,p.Chapter,p.Choice)).Count()!=plans.Proposals.Count)
            throw new InvalidDataException("Check the source, edition and unique decisions in the theme rehearsal.");
        MaterialRegister.Validate(book,plans.WardrobeNotes,token);
        foreach (var (index,pair) in plans.Comparisons.Index())
        {
            token.ThrowIfCancellationRequested();
            if (pair==null || !pair.Valid(book))
                throw new InvalidDataException($"Check the chapter, quotation and authored action in comparison {index+1}.");
        }
        if (plans.Comparisons.DistinctBy(c=>(c.First,c.Second)).Count()!=plans.Comparisons.Count)
            throw new InvalidDataException("A comparison was included twice.");
        if (plans.ChapterFile is {} file)
        {
            var study=await ChapterThemeRegister.LoadStudyAsync(Path.GetDirectoryName(Path.GetFullPath(path))!,file,book,manuscript,token);
            plans=plans with {Chapters=study.Readings,Voices=study.Voices};
        }
        return plans;
    }

    private static bool Valid(EncounterProposal p) =>
        p.Chapter>0 && p.LaterChapter>p.Chapter && p.LaterChapter<=5000 &&
        new[]{p.ActorId,p.SubjectId,p.Trait,p.Title,p.Label,p.Choice}.All(t=>StudioSource.Short(t,160)) &&
        StudioSource.Short(p.WitnessEvidence,240) && p.WitnessEvidence.Length>=8 &&
        StudioSource.Short(p.LaterCue,240) && p.LaterCue.Length>=6 && StudioSource.Short(p.Alternative,400) &&
        StudioSource.Short(p.Reaction,500) && StudioSource.Short(p.Reflection,600);

    internal static RehearsalResult Run(EncounterProposal plan,BookEdition book,Func<string?,Reading> start,
        CastRelationshipReport report,CastIdentityReview identities,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var profile=report.RelationshipAt(plan.ActorId,plan.SubjectId,plan.Chapter);
        var review=new ResponseReview(report);
        var rating=profile?.Levels.GetValueOrDefault(plan.Trait);
        RehearsalResult Fail(string status)=>new(profile?.Actor ?? "",profile?.Subject ?? "",rating ?? "",null,new(status));
        if (profile==null || !Valid(plan) || ResponseReview.Strength(rating)==0 ||
            new[]{plan.Reaction,plan.Label,plan.Reflection}.Any(text=>review.ExposesPrivateText(profile,text)))
            return Fail("profile or evidence unavailable");
        var matches=RelationshipOpportunity.Find(book,identities,report,token).Where(o=>o.Period==profile &&
            o.Scene.Chapter==plan.Chapter && o.Scene.Actions.Any(a=>a.Label==plan.Choice)).Take(2).ToArray();
        if (matches is not [var site]) return Fail("no unique encounter");
        var scene=site.Scene;
        var actors=scene.People.Where(p=>identities.ActorFor(p.Id,scene.Chapter)==plan.ActorId).ToArray();
        var actions=scene.Actions.Where(a=>a.Label==plan.Choice && RouteReview.IsSceneChoice(a)).ToArray();
        if (actors is not [var actor] || actions is not [var action] ||
            !action.Passage.Contains(plan.WitnessEvidence,StringComparison.Ordinal))
            return Fail("check the observed action");
        var destinations=book.Scenes.Where(s=>s.ViewpointId==scene.ViewpointId && s.HistoryScope==scene.HistoryScope &&
            s.Chapter==plan.LaterChapter && identities.ActorFor(s.ViewpointId,s.Chapter)==plan.SubjectId &&
            s.Passage.Contains(plan.LaterCue,StringComparison.Ordinal)).Take(2).ToArray();
        if (destinations is not [var later]) return Fail("check the later cue");
        var key=new StoryTrigger(scene.Id,action.Id);
        var proposal=new CharacterResponse("proposal-"+ManuscriptCast.Hash(plan)[..24],actor.Id,scene.ViewpointId,
            key,key,plan.Reaction,ResponseReview.Strength(rating))
        {
            NoticesCue=!actor.ObservesActions,
            Recall=new(later.Id,plan.LaterCue,plan.Label,plan.Reflection)
        };
        var probe=new AgencyPlaytest(book,start);
        var result=probe.TryResponse(scene,action,later,proposal,token);
        return new(profile.Actor,profile.Subject,rating!,result.Control,result.Proof);
    }
}

internal sealed partial class AgencyPlaytest
{
    internal (string? Control,ResponseRehearsal Proof) TryResponse(Scene scene,StoryAction choice,Scene later,
        CharacterResponse proposal,CancellationToken token)
    {
        var failure=new ResponseRehearsal("unreached");
        foreach (var origin in DecisionVisits(scene,choice,token))
        {
            var menu=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,origin));
            if (StoryEngine.MatchAction(menu,choice.Label)!=choice.Id || Play(book,origin,choice) is not {} state)
            { failure=new("unavailable"); continue; }
            var control=menu.Where(a=>a.Id!=choice.Id && scene.Actions.Any(original=>original.Id==a.Id) &&
                (ReadingControls.Continue(a) || Decision(a)) && !ReadingControls.AtIntervention(scene,a.Id) &&
                (a.To==null || book.FindScene(a.To) is {} next && SameRoute(scene,next)))
                .OrderByDescending(a=>a.To==choice.To).ThenByDescending(ReadingControls.Continue).FirstOrDefault();
            if (control==null) {failure=new("no control"); continue;}
            var onward=new List<string>();
            var seen=new HashSet<string>();
            while (state.SceneId!=later.Id && onward.Count<128 && seen.Add(state.SceneId))
            {
                token.ThrowIfCancellationRequested();
                var current=book.FindScene(state.SceneId)!;
                if (current.Ending || !SameRoute(scene,current) ||
                    Forward(book,current,StoryEngine.Available(book,state),null,later.Id) is not {} next ||
                    Play(book,state,next) is not {} advanced) break;
                onward.Add(next.Id);
                state=advanced;
            }
            if (state.SceneId!=later.Id) { failure=new("later scene not reached"); continue; }
            return (control.Label,ResponseRehearsal.Test(book,origin,proposal,control.Id,onward,token));
        }
        return (null,failure);
    }

    // Two actions can belong to the same visit, such as listening before
    // identifying a sound. Try a local prerequisite before walking back.
    private IEnumerable<Reading> DecisionVisits(Scene scene,StoryAction choice,CancellationToken token)
    {
        foreach (var visit in Visits(scene,token).Take(2))
        {
            yield return visit;
            if (choice.Requires.Count==0 || choice.Requires.All(visit.Facts.Contains)) continue;
            var pool=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,visit));
            foreach(var prerequisite in pool.Where(a=>a.Id!=choice.Id && (a.To==null || a.To==scene.Id) &&
                Decision(a) && a.Add.Any(choice.Requires.Contains)).Take(4))
            {
                token.ThrowIfCancellationRequested();
                if (Offered(pool,prerequisite) && VisibleLabel(book,scene,visit,prerequisite,true) &&
                    Play(book,visit,prerequisite) is {} next && next.SceneId==scene.Id)
                    yield return next;
            }
        }
        if (choice.Requires.Count==0) yield break;
        var sources=book.Scenes.Where(s=>s.Chapter<=scene.Chapter && s.Id!=scene.Id && SameRoute(scene,s))
            .SelectMany(s=>s.Actions.Where(a=>a.Add.Any(choice.Requires.Contains) && Decision(a) &&
                !ReadingControls.AtIntervention(s,a.Id)).Select(a=>(Site:s,Choice:a))).Take(4);
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            if (Visits(source.Site,token).FirstOrDefault() is not {} start ||
                Play(book,start,source.Choice) is not {} state) continue;
            var seen=new HashSet<string>();
            while (state.SceneId!=scene.Id && seen.Count<ApproachLimit(book) && seen.Add(state.SceneId))
            {
                token.ThrowIfCancellationRequested();
                var here=book.FindScene(state.SceneId)!;
                if (!SameRoute(scene,here) || here.Ending ||
                    Forward(book,here,StoryEngine.Available(book,state),null,scene.Id) is not {} next ||
                    Play(book,state,next) is not {} advanced) break;
                state=advanced;
            }
            if (state.SceneId==scene.Id) yield return state;
        }
    }
}
