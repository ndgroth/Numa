using System.Runtime.CompilerServices;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Intentionally public diagnostics contain counts and revision numbers only.
// A diagnostic is never part of a prompt or of the reader's saved story.
public sealed record ContinuitySignal(string Kind, int Revision, int? EarlierRevision = null);

public sealed record CharacterReview(int Memories, int EmotionalEncounters, int RelationshipChanges,
    int ChangedJudgments, int SocialChanges, int Developments, int Experiences, int CrossChapterRevisits,
    int Reports=0, int DispositionChanges=0);

public sealed record VoiceReview(int GeneratedMoments, int ComparedPassages, int Windows,
    int ChangedWindows, int SustainedShifts, int DistantRepetitions,
    PassageStyle? LastReference, PassageStyle? LastCandidate)
{
    public VoiceSubset Dialogue { get; init; } = new();
    public VoiceSubset Detours { get; init; } = new();
}

public sealed record VoiceSubset(int GeneratedMoments=0, int ComparedPassages=0, int Windows=0,
    int ChangedWindows=0, int SustainedShifts=0, int DistantRepetitions=0,
    PassageStyle? LastReference=null, PassageStyle? LastCandidate=null);

public sealed record LongRunReport(int Turns, int Chapters, int Viewpoints, CharacterReview Characters,
    VoiceReview Voice, ContinuitySignal? Conflict, int ReviewCount, IReadOnlyList<ContinuitySignal> Review);

/// <summary>Observe one opening and each committed result on a single branch, before the next Studio compaction.</summary>
public sealed class LongRunEvaluation
{
    private static readonly ConditionalWeakTable<BookEdition,Dictionary<string,FactDefinition>> Definitions=new();
    private readonly BookEdition book;
    private readonly Dictionary<string,FactDefinition> definitions;
    private readonly HashSet<int> chapters=[];
    private readonly HashSet<string> actors=new(StringComparer.Ordinal);
    private readonly HashSet<string> expected=new(StringComparer.Ordinal);
    private readonly Dictionary<RelationshipAspect,string> attitudes=[];
    private readonly Dictionary<string,int> cleared=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> lastPersonalChapter=new(StringComparer.Ordinal);
    private readonly Dictionary<(string? Scope,string Actor,string Key),(int Level,int Revision)> growth=[];
    private readonly Dictionary<(string,string),string> judgments=[];
    private readonly Dictionary<(string Actor,string Key),CharacterExperience> observations=[];
    private readonly List<ContinuitySignal> review=[];
    private readonly VoiceEvaluation voice;
    private Guid? reading;
    private int start,last,reviewCount,memories,emotional,relationships,revisions,social,developments,experiences,revisits;
    private int reports,dispositions;
    private Scene? previousScene;
    private ResolvedOpening? previousPassage;

    public ContinuitySignal? Conflict { get; private set; }

    public LongRunEvaluation(BookEdition book)
    {
        this.book=book;
        definitions=Definitions.GetValue(book,b=>b.Facts.ToDictionary(f=>f.Id,StringComparer.Ordinal));
        voice=new VoiceEvaluation(Flag);
    }

    private void Flag(string kind,int revision,int? earlier)
    {
        reviewCount++;
        if (review.Count<16) review.Add(new(kind,revision,earlier));
    }

    private void Fail(string kind,int revision,int? earlier=null) =>
        Conflict ??= new(kind,revision,earlier);

    internal static string Excerpt(string text,int limit)=>text.Length<=limit ? text :
        text[..(char.IsHighSurrogate(text[limit-1]) ? limit-1 : limit)];

    public void Observe(SavedRun run)
    {
        var state=run.State;
        if (state.BookId!=book.Id || state.Edition!=book.Edition || run.Moments.Count==0 ||
            book.FindScene(state.SceneId) is not { } scene)
            throw new ArgumentException("Expected a saved moment from this edition.",nameof(run));
        var revision=state.Revision;
        if (reading==null)
        {
            reading=state.Id;
            start=revision;
            foreach (var id in state.Facts) Establish(id,revision);
        }
        else
        {
            if (state.Id!=reading || revision!=last+1 || state.Turns.Count==0 ||
                state.Turns[^1].FromSceneId!=previousScene!.Id || state.Turns[^1].Revision!=revision)
                throw new ArgumentException("Observe each accepted turn in order on one branch.",nameof(run));
            var turn=state.Turns[^1];
            // Track the whole chain independently of the 48 recent display moments.
            // A superseded fact may return only through another recorded change.
            foreach (var change in turn.Audit?.Changes ?? [])
            {
                if (change.Kind!="fact") continue;
                if (change.Effect=="established") Establish(change.Subject,revision);
                else if (change.Effect=="cleared")
                {
                    expected.Remove(change.Subject);
                    if (definitions.TryGetValue(change.Subject,out var fact) &&
                        (fact.Relationship!=null || fact.Fixture!=null)) cleared[change.Subject]=revision;
                }
            }
            if (!expected.SetEquals(state.Facts))
            {
                var old=state.Facts.FirstOrDefault(cleared.ContainsKey);
                Fail("fact-history",revision,old==null ? null : cleared[old]);
            }
            var moment=run.Moments[^1];
            if (moment.Source=="ai")
                voice.Compare(book,previousScene,scene,previousPassage,state,moment);
            if (cleared.Count>0 && scene.Id!=previousScene.Id && scene.Interventions.Count==0 &&
                moment.Detour==null && moment.SourceOffset==null)
                CheckOldAssertions(scene,state,moment);
        }
        ObserveCharacters(scene,state);
        last=revision;
        if (scene.Chapter>0) chapters.Add(scene.Chapter);
        actors.Add(scene.ViewpointId);
        var current=run.Moments[^1];
        // Use the exact same edition opening and adjusted speech offsets for
        // a main-route passage, its side scene and any short continuation.
        if (scene.Interventions.Count!=0 || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            current.Detour!=null && previousScene?.Id!=scene.Id)
            previousPassage=null;
        else if (current.Detour==null)
            previousPassage=StoryEnvironment.Adapt(scene,SceneContinuity.SavedOpening(scene,
                current.ArrivalIndex,current.ChangedClaims),state.Environment);
        previousScene=scene.At(state);
    }

    private void Establish(string id,int revision)
    {
        expected.Add(id);
        cleared.Remove(id);
        if (!definitions.TryGetValue(id,out var fact) || fact.Relationship is not { } key) return;
        if (attitudes.TryGetValue(key,out var prior) && prior!=id) revisions++;
        attitudes[key]=id;
        if (revision>start) relationships++;
    }

    private void CheckOldAssertions(Scene scene,Reading state,Moment moment)
    {
        // Only check the destination opening. A prefix can be a previous
        // character's reaction. Even an exact match could be a recollection.
        var text=SceneContinuity.Passage(scene,state);
        if (!moment.Text.Contains(text,StringComparison.Ordinal)) return;
        string? normalized=null;
        foreach (var (id,prior) in cleared.TakeLast(128))
        {
            var fact=definitions[id];
            if (fact.Relationship?.From!=scene.ViewpointId &&
                !(fact.Fixture!=null && scene.Fixtures.Contains(fact.Fixture))) continue;
            normalized ??= " "+StoryEngine.MatchText(Excerpt(text,8000))+" ";
            foreach (var phrase in (fact.Assertions ?? []).Prepend(fact.Label))
            {
                if (phrase.Length<12 || !normalized.Contains(" "+StoryEngine.MatchText(phrase)+" ",StringComparison.Ordinal)) continue;
                if (PassageSafety.Check(book,scene,state,phrase,visiblePassage:"")==PassageIssue.Condition)
                {
                    Flag(fact.Relationship==null ? "prior-condition" : "prior-relationship",state.Revision,prior);
                    return;
                }
            }
        }
    }

    private void ObserveCharacters(Scene scene,Reading state)
    {
        int now=state.Revision;
        if (state.CharacterMemories.Count<memories || state.SocialHistory.Count<social ||
            state.DevelopmentHistory.Count<developments || state.ExperienceHistory.Count<experiences)
            Fail("lost-history",now);
        for (int i=memories;i<state.CharacterMemories.Count;i++)
        {
            var memory=state.CharacterMemories[i];
            if (memory.Revision>now) Fail("future-memory",now);
            if (memory.Kind=="emotional-encounter") emotional++;
            if (memory.Topic!=null)
            {
                var key=(memory.CharacterId,memory.Topic);
                if (judgments.TryGetValue(key,out var former) && former!=memory.Item) revisions++;
                judgments[key]=memory.Item;
            }
            Remember(memory.CharacterId);
        }
        for (int i=developments;i<state.DevelopmentHistory.Count;i++)
        {
            var change=state.DevelopmentHistory[i];
            var key=(book.FindScene(change.SceneId)?.HistoryScope,change.ActorId,change.Key);
            if (growth.TryGetValue(key,out var prior) && change.Previous!=prior.Level)
                Fail("development-gap",now,prior.Revision);
            growth[key]=(change.Level,change.Revision);
            Remember(change.ActorId);
        }
        for (int i=social;i<state.SocialHistory.Count;i++) Remember(state.SocialHistory[i].ActorId);
        for (int i=experiences;i<state.ExperienceHistory.Count;i++)
        {
            var entry=state.ExperienceHistory[i];
            if (entry.Revision>now || entry.SourceRevision>entry.Revision || entry.Minute>state.Minute)
                Fail("future-experience",now);
            if (entry.Kind=="report")
            {
                reports++;
                if (entry.SubjectId==null || !observations.TryGetValue((entry.SubjectId,entry.Key),out var origin) ||
                    origin.Revision>=entry.Revision || !origin.Shareable || origin.SourceRevision!=entry.SourceRevision ||
                    entry.Hops!=origin.Hops+1 || origin.Expires<=entry.Minute)
                    Fail("report-source",now,entry.SourceRevision);
            }
            if (entry.Kind is "report" or "impression" or "disposition" or "deduction" or "group")
            {
                var key=(entry.ActorId,entry.Key);
                if (entry.Kind=="disposition" && observations.TryGetValue(key,out var prior) &&
                    prior.Kind=="disposition" && prior.Level!=entry.Level) dispositions++;
                observations[key]=entry;
            }
            Remember(entry.ActorId);
        }
        memories=state.CharacterMemories.Count;
        experiences=state.ExperienceHistory.Count;
        social=state.SocialHistory.Count;
        developments=state.DevelopmentHistory.Count;
        if (lastPersonalChapter.TryGetValue(scene.ViewpointId,out int chapter) && scene.Chapter>0 && chapter!=scene.Chapter)
        {
            revisits++;
            lastPersonalChapter[scene.ViewpointId]=scene.Chapter;
        }

        void Remember(string actor)
        {
            if (scene.Chapter>0) lastPersonalChapter.TryAdd(actor,scene.Chapter);
        }
    }

    public LongRunReport Report()=>new(last-start,chapters.Count,actors.Count,
        new(memories,emotional,relationships,revisions,social,developments,experiences,revisits,reports,dispositions),
        voice.Report(),Conflict,reviewCount,review.ToArray());
}
