using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// The private plan is a proposal for a route away from the source. Its
// explanation and later evidence are never copied to the initial decision.
public sealed record HistoryPreparation(int Version, int Examined, int InvalidReplies, IReadOnlyList<AlternativeHistory> Paths)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ContinuationsExamined { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int InvalidContinuations { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int UnusedSections { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int UnusedBatches { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SeparatesEvents { get; init; }
}
public sealed record AlternativeHistory(string ThreadId, string Viewpoint, int OriginOrder, int Chapter, int LaterChapter,
    StudioEvidence Earlier, StudioEvidence Later, IReadOnlyList<StudioEvidence> Dependencies, string? Counterpart,
    HistoryStory Story, string Fingerprint)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HistoryContinuation? Continuation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HistoryFuture? Future { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StudioEvidence? RetainedEvent { get; init; }
}
public sealed record HistoryStory(string Dependency, string Goal, PreparedTurn Prepare, PreparedTurn Withdraw,
    PreparedTurn Commit, string Dilemma, PreparedTurn Pursue, PreparedTurn Relent, string Reckoning,
    CitedEnding Close, CitedEnding Fulfil, CitedEnding Combine, string? PursueStance=null, string? RelentStance=null,
    int PursueMinutes=0, int RelentMinutes=0);

internal static partial class AlternativeHistories
{
    private const int Version = 1;
    private const int MaximumPaths = 3;
    private sealed record Candidate(string ThreadId, AdaptedScene Origin, string Actor, int LaterChapter,
        StudioEvidence Earlier, StudioEvidence Later, IReadOnlyList<StudioEvidence> Dependencies,
        string? Counterpart, string? Other, int Score,Preservation? Preserve=null);
    private sealed record Proposal(HistoryStory? Story);
    private sealed record Critique(bool Causal, bool Possible, bool LocalKnowledge, bool Distinct,
        bool Compatible, bool Language,bool? Independent=null,bool? Preserved=null);
    private sealed record SourceInput(string Actor, string? Counterpart, string Passage, string Earlier,
        string Consequence, int From, int To, IReadOnlyList<string> ExistingChoices)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public KeptSentence? Retained { get; init; }
    }
    private sealed record KeptSentence(string Text,bool Before);

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string cache, IProgress<StudioProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary == null ||
            draft.Histories is { Paths.Count:>0 } || !CausalReading.Valid(draft,source)) return draft;
        draft=draft with { Histories=null };
        var candidates = Select(draft,source);
        if (candidates.Length == 0) return draft with { Histories=null };
        var directory = Directory.CreateDirectory(Path.Combine(cache,"histories-v1")).FullName;
        var writer = new StudioModelCalls(provider,directory);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),directory);
        var paths = new List<AlternativeHistory>();
        var invalid = 0;
        foreach (var (index,candidate) in candidates.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Considering alternative histories",index,candidates.Length,
                "Checking which later events would change if a character intervened."));
            try
            {
                var evidence = Input(candidate);
                var proposal = await writer.ReadAsync<Proposal>("alternative history",StoryTask.Prose,
                    candidate.Preserve==null ? WritePrompt : WriteEvent,evidence,result =>
                    {
                        if (Assemble(candidate,result.Story) is { } story && Problem(candidate,story) is { } reason)
                            throw new InvalidDataException(reason);
                    },token,singleAttempt:candidate.Preserve!=null);
                if (Assemble(candidate,proposal.Story) is not { } proposed) continue;
                var critique = await critic.ReadAsync<Critique>("alternative history review",StoryTask.Reasoning,
                    candidate.Preserve==null ? ReviewPrompt : ReviewEvent,
                    candidate.Preserve is {} retained ? new { evidence,proposed,prior=retained.Cause.Quote } :
                        new { evidence,proposed },_ => { },token,maxTokens:750,singleAttempt:candidate.Preserve!=null);
                if (critique is not { Causal:true, Possible:true, LocalKnowledge:true, Distinct:true,
                    Compatible:true, Language:true } || candidate.Preserve!=null &&
                    critique is not { Independent:true,Preserved:true }) continue;
                paths.Add(Bind(candidate,proposed));
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { invalid++; }
        }
        progress?.Report(new("Alternative histories checked",candidates.Length,candidates.Length,
            $"{paths.Count} optional routes retained. The source remains available."));
        return draft with { Histories=new(Version,candidates.Length,invalid,paths)
            { SeparatesEvents=CausalReading.MixedPassages(draft).Count!=0 } };
    }

    private static SourceInput Input(Candidate c) => new(c.Actor,c.Other,c.Origin.Passage,
        c.Earlier.Quote,c.Later.Quote,c.Origin.Chapter,c.LaterChapter,c.Origin.Choices.Select(choice => choice.Label).Take(12).ToArray())
    {
        Retained=c.Preserve is {} retained ? new(retained.Evidence.Quote,retained.Before) : null
    };

    private static AlternativeHistory Bind(Candidate c, HistoryStory story) =>
        new(c.ThreadId,c.Origin.Viewpoint,c.Origin.Order,c.Origin.Chapter,c.LaterChapter,c.Earlier,c.Later,c.Dependencies,
            c.Counterpart,story,ManuscriptCast.Hash(new { Version, c.ThreadId, c.Origin.Viewpoint, c.Origin.Order,
                c.Actor, c.Other, c.Origin.Passage, c.Earlier, c.Later, c.Dependencies, story }))
            { RetainedEvent=c.Preserve?.Evidence };

    internal static IReadOnlyList<string> Problems(StudioDraft draft, ImportedBook source)
    {
        if (!CausalReading.Valid(draft,source))
            return ["Review the causal readings against the current source passages and viewpoints."];
        if (draft.Histories is not { } plan) return [];
        const string invalid = "Rebuild the alternative histories from the current manuscript and character routes.";
        if (!draft.IncludesCompleteSource || draft.Literary == null || plan.Version is not (Version or ContinuationVersion or ReconstructionVersion) ||
            plan.Examined is < 1 or > MaximumPaths || plan.InvalidReplies < 0 || plan.Paths == null ||
            plan.Paths.Count > plan.Examined || plan.InvalidReplies > plan.Examined-plan.Paths.Count ||
            plan.ContinuationsExamined < 0 || plan.ContinuationsExamined > plan.Paths.Count ||
            plan.UnusedSections<0 || plan.UnusedSections>(long)source.Chapters.Count*plan.ContinuationsExamined ||
            plan.UnusedBatches<0 || plan.UnusedBatches>plan.UnusedSections ||
            plan.Version!=ReconstructionVersion && plan.UnusedSections!=0 ||
            plan.InvalidContinuations < 0 || plan.InvalidContinuations + plan.Paths.Count(p=>p?.Continuation!=null)>plan.ContinuationsExamined ||
            plan.Version==Version && plan.ContinuationsExamined!=0 ||
            draft.Scenes == null || draft.Scenes.Any(s => s?.Evidence == null || s.Choices == null || s.Present == null ||
                s.Evidence.Contains(null!) || s.Choices.Contains(null!) || s.Passage == null) ||
            draft.Cast == null || draft.Cast.Any(p => p?.Id == null || p.Name == null || p.Aliases == null || p.Aliases.Contains(null!)))
            return [invalid];
        var candidates = Select(draft,source);
        var used = new HashSet<(string,int)>();
        foreach (var path in plan.Paths)
        {
            if (path?.Story == null || !used.Add((path.Viewpoint,path.OriginOrder)) ||
                candidates.FirstOrDefault(c => c.ThreadId == path.ThreadId && c.Origin.Viewpoint == path.Viewpoint &&
                    c.Origin.Order == path.OriginOrder) is not { } candidate ||
                path.Dependencies == null || !path.Dependencies.SequenceEqual(candidate.Dependencies) ||
                candidate.Preserve!=null && (!plan.SeparatesEvents || path.Future!=null || path.Continuation!=null) ||
                path with { Dependencies=candidate.Dependencies, Continuation=null, Future=null } != Bind(candidate,path.Story) ||
                Problem(candidate,path.Story) != null ||
                path.Future is {} future && !ValidFuture(draft,source,path,future) ||
                path.Continuation is {} trail && (plan.Version == Version ||
                    (trail.Reconstruction!=null
                        ? plan.Version!=ReconstructionVersion || !ValidReconstruction(draft,source,path,trail)
                        : trail.Encounters?.Any(e=>e?.Choice!=null)==true || !ValidContinuation(draft,path,trail))))
                return [invalid];
        }
        return [];
    }

    private static string? Problem(Candidate candidate, HistoryStory story)
    {
        static bool Text(string? text,int max) => StudioSource.Short(text,max) && text!.Any(char.IsLetterOrDigit) &&
            !text!.Any(char.IsControl);
        static bool Action(PreparedTurn? turn) => PreparedExploration.Usable(turn) && Text(turn!.Label,150) &&
            turn.Aliases.All(a => Text(a,150)) && Text(turn.Passage,550);
        static bool Ending(CitedEnding? end) => end != null && Text(end.Title,140) && Text(end.Label,150) &&
            Text(end.Outcome,450) && Text(end.Passage,900);
        if (!Text(story.Dependency,300) || !Text(story.Goal,140) || !Action(story.Prepare) || !Action(story.Withdraw) ||
            !Action(story.Commit) || !Text(story.Dilemma,850) || !Action(story.Pursue) || !Action(story.Relent) ||
            !Text(story.Reckoning,850) || !Ending(story.Close) || !Ending(story.Fulfil) || !Ending(story.Combine) ||
            story.PursueMinutes is < 0 or > 1440 || story.RelentMinutes is < 0 or > 1440)
            return "Use compact, complete, single-paragraph actions and endings with distinct commands.";
        if (candidate.Counterpart == null ? story.PursueStance != null || story.RelentStance != null :
            !Text(story.PursueStance,160) || !Text(story.RelentStance,160) ||
            StudioSource.Key(story.PursueStance!) == StudioSource.Key(story.RelentStance!))
            return "Provide distinct visible attitudes only toward the supplied counterpart.";
        if (candidate.Preserve is {} kept && !Preserved(candidate,story,kept))
            return "The other event must occur exactly once in its original position. Leave it out of the replacement.";
        // A review can reject a paraphrased spoiler. Also reject verbatim copying
        // of a later-only phrase before sending a proposal to that review.
        var future = StudioSource.Key(candidate.Later.Quote);
        if (future.Length >= 20 && !StudioSource.Key(candidate.Origin.Passage).Contains(future,StringComparison.Ordinal) &&
            new[] { story.Prepare,story.Withdraw,story.Commit }.SelectMany(t => t.Aliases.Append(t.Label).Append(t.Passage))
                .Append(story.Goal).Any(s => StudioSource.Key(s).Contains(future,StringComparison.Ordinal)))
            return "A command or early outcome copies words available only in the later source.";
        var opening = candidate.Origin.Choices.Where(c => !c.OptionalInteraction).Select(c => c.Label).ToArray();
        if (new PreparedExploration(story.Prepare,story.Commit).ConflictsWith(opening) ||
            new PreparedExploration(story.Withdraw,story.Commit).ConflictsWith(opening) ||
            !new PreparedExploration(story.Prepare,story.Commit).IsValid ||
            !new PreparedExploration(story.Withdraw,story.Commit).IsValid ||
            !new PreparedExploration(story.Prepare,story.Withdraw).IsValid ||
            !new PreparedExploration(story.Pursue,story.Relent).IsValid ||
            new[] {story.Close.Label,story.Fulfil.Label,story.Combine.Label}.DistinctBy(StoryEngine.MatchText).Count() != 3 ||
            new[] {story.Prepare.Passage,story.Withdraw.Passage,story.Commit.Passage,story.Dilemma,story.Pursue.Passage,
                story.Relent.Passage,story.Reckoning,story.Close.Passage,story.Fulfil.Passage,story.Combine.Passage}
                .DistinctBy(StudioSource.Key).Count() != 10)
            return "All actions, alternatives and outcomes must be distinct from each other and the original choices.";
        return null;
    }
}
