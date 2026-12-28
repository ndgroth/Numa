using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// A preserved encounter retains the reviewed passage, not the original
// scene's conditions, scheduled actions, inventory transitions or navigation.
public sealed record HistoryEncounter(int Chapter, int Order, StudioEvidence Evidence, string Treatment,
    string Title, string Passage, PreparedTurn Forward, PreparedTurn? Investigate, int Minutes)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public HistoryChoice? Choice { get; init; }
}

public sealed record HistoryChoice(PreparedTurn Decision, int ConsequenceChapter, string Consequence, PreparedTurn Followup);
public sealed record ReconstructionPlan(int Version, IReadOnlyList<ChapterPlan> Chapters, int ReviewedBatches, int UnverifiedBatches)
{
    public int SectionLimit { get; init; } = AlternativeHistories.ChapterLimit;
}

public sealed record HistoryContinuation(IReadOnlyList<HistoryEncounter> Encounters, PreparedTurn? CarryOn,
    CitedEnding? Settle, CitedEnding? Recall, string Fingerprint, string? Closing = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ReconstructionPlan? Reconstruction { get; init; }
}

internal static partial class AlternativeHistories
{
    internal const int ContinuationVersion = 2;
    private const int EncounterLimit = 6;
    private sealed record Opportunity(AdaptedScene Episode, StudioEvidence Evidence, string Treatment, int Importance);
    private sealed record Stage(int Position, PreparedTurn Forward, string? Title = null, string? Passage = null,
        PreparedTurn? Investigate = null, int Minutes = 0);
    private sealed record Outline(List<Stage> Stages, PreparedTurn? CarryOn = null, string? Closing = null,
        CitedEnding? Settle = null, CitedEnding? Recall = null);
    private sealed record Revision(Outline? Trail);
    private sealed record Assessment(bool Independence, bool Continuity, bool Chronology,
        bool Viewpoint, bool Choices, bool Voice);

    internal static async Task<StudioDraft> ContinueAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string cache, IProgress<StudioProgress>? progress, CancellationToken token, int sectionLimit=ChapterLimit)
    {
        token.ThrowIfCancellationRequested();
        if (draft.Histories is not { Version: Version, Paths.Count: >0 } plan ||
            draft.Literary?.SourceHash != source.Sha256 || !draft.IncludesCompleteSource) return draft;
        if (plan.Paths.Any(p=>p.RetainedEvent!=null))
        {
            plan=RecheckEvents(draft,source,plan);
            draft=draft with { Histories=plan };
        }
        var paths = plan.Paths.ToArray();
        var directory = Directory.CreateDirectory(Path.Combine(cache,"continuations-v2")).FullName;
        var writer = new StudioModelCalls(provider,directory);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),directory);
        int failed=0, considered=0, unusedSections=0, unusedBatches=0;
        foreach (var (index,path) in paths.Index())
        {
            token.ThrowIfCancellationRequested();
            if (path.RetainedEvent!=null) continue;
            var chapters = sectionLimit>EncounterLimit ? PlanChapters(draft,source,path,token) : [];
            if (chapters.Count(c=>c.Treatment!="unknown")>EncounterLimit &&
                chapters.Any(c=>c.Chapter>path.LaterChapter && c.Treatment!="unknown"))
            {
                considered++;
                unusedSections+=chapters.Count;
                try
                {
                    var (reconstruction,unverified)=await ReconstructAsync(draft,path,chapters,writer,critic,progress,token,
                        Math.Min(ChapterLimit,sectionLimit));
                    if (reconstruction!=null)
                    {
                        paths[index]=path with { Continuation=reconstruction };
                        unusedSections-=chapters.Count;
                    }
                    else unusedBatches+=unverified;
                }
                catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { failed++; }
                continue;
            }
            var options = Opportunities(draft,path);
            if (options.Length==0) continue;
            considered++;
            progress?.Report(new("Tracing consequences",index,paths.Length,
                "Checking which later encounters can still happen on each path."));
            var story = path.Story;
            var input = new
            {
                path.Chapter, path.LaterChapter, story.Goal, committed=story.Commit.Passage, story.Dilemma,
                pursued=story.Pursue.Passage, relented=story.Relent.Passage,
                beforeMinutes=Math.Min(story.PursueMinutes,story.RelentMinutes), story.Reckoning,
                prevented=path.Later.Quote, exits=new[] { story.Close.Label, story.Fulfil.Label, story.Combine.Label },
                opportunities=options.Select((o,i) => new
                {
                    position=i+1,o.Episode.Chapter,o.Treatment,o.Episode.Title,o.Episode.Passage,o.Evidence.Quote
                }).ToArray()
            };
            // The input is private to authoring. It never becomes a turn prompt.
            if (System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(input,StudioModelCalls.Options).Length>44*1024)
            {
                failed++;
                continue;
            }
            try
            {
                var response = await writer.ReadAsync<Revision>("alternative continuation",StoryTask.Prose,
                    ContinuePrompt,input,value =>
                    {
                        if (value.Trail is {} trail) _=BindContinuation(path,options,trail);
                    },token);
                if (response.Trail is not {} proposal) continue;
                var bound = BindContinuation(path,options,proposal);
                var critique = await critic.ReadAsync<Assessment>("alternative continuation review",StoryTask.Reasoning,
                    ContinueReview,new { input,proposal },_=>{},token,maxTokens:650);
                if (critique is { Independence:true, Continuity:true, Chronology:true, Viewpoint:true, Choices:true, Voice:true })
                    paths[index]=path with { Continuation=bound };
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { failed++; }
        }
        if (considered==0) return draft;
        progress?.Report(new("Consequences checked",paths.Length,paths.Length,
            $"{paths.Count(p=>p.Continuation!=null)} extended routes. {failed} invalid continuation groups withheld."));
        var version=unusedSections>0 || paths.Any(p=>p.Continuation?.Reconstruction!=null) ? ReconstructionVersion : ContinuationVersion;
        return draft with { Histories=plan with { Version=version,Paths=paths,
            ContinuationsExamined=considered, InvalidContinuations=failed,UnusedSections=unusedSections,UnusedBatches=unusedBatches } };
    }

    private static Opportunity[] Opportunities(StudioDraft draft,AlternativeHistory path)
    {
        var route = draft.Scenes.Where(s=>s.Viewpoint==path.Viewpoint).OrderBy(s=>s.Order).ToArray();
        var origin = route.FirstOrDefault(s=>s.Order==path.OriginOrder);
        if (origin == null || string.IsNullOrWhiteSpace(origin.PlaceId) &&
            (string.IsNullOrWhiteSpace(origin.Location) || origin.Location==FullBookCompiler.UnspecifiedLocation)) return [];
        var roles = ManuscriptCast.UniqueNames(draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId));
        var affected = CausalDescendants(draft,path).ToHashSet();
        var uncertain = path.Dependencies.Concat(CausalReading.Uncertain(draft,path)).Select(d=>d.ParagraphId).ToHashSet(StringComparer.Ordinal);
        var evidence = CausalReading.Observations(draft).Where(o=>o.Basis=="source" && o.Kind!="belief" &&
            TryActor(o,path.Viewpoint,roles,out _)).ToLookup(o=>o.Evidence.ParagraphId);
        var eligible = new List<Opportunity>();
        foreach (var scene in route)
        {
            if (scene.Order<=origin.Order || scene.Chapter<=origin.Chapter || scene.Chapter==path.LaterChapter ||
                !StudioSource.Short(scene.Passage,780) || !StudioSource.Short(scene.Title,140) ||
                scene.PlaceId!=origin.PlaceId || scene.PlaceId==null && scene.Location!=origin.Location ||
                scene.InterventionAfter!=null || scene.Speech.Count>0) continue;
            var local = scene.Evidence.SelectMany(e=>evidence[e.ParagraphId].Where(o=>o.Chapter==scene.Chapter &&
                    e.Quote.Contains(o.Evidence.Quote,StringComparison.Ordinal)))
                .OrderByDescending(o=>affected.Contains(o.Evidence)).ThenByDescending(o=>o.Importance).FirstOrDefault();
            if (local==null) continue;
            var replace = affected.Contains(local.Evidence);
            if (replace && scene.Chapter<path.LaterChapter) continue;
            if (!replace && (scene.Evidence.Any(e=>uncertain.Contains(e.ParagraphId)) ||
                scene.SituationChanges is { Count:>0 } || scene.Possessions.Count!=0 ||
                scene.LocationClaims.Count!=0 || scene.Participants.Count!=0 || scene.Present.Any(p=>p!=path.Viewpoint) ||
                !scene.Passage.Contains(local.Evidence.Quote,StringComparison.Ordinal))) continue;
            eligible.Add(new(scene,local.Evidence,replace ? "replace" : "preserve",local.Importance));
        }
        // Cover both sides of the turning point before filling in repeated moments.
        var ranked = eligible.OrderByDescending(c=>c.Treatment=="replace").ThenByDescending(c=>c.Importance)
            .DistinctBy(c=>c.Episode.Chapter).ToArray();
        return ranked.DistinctBy(c=>c.Episode.Chapter<path.LaterChapter).Concat(ranked)
            .DistinctBy(c=>c.Episode.Order).Take(EncounterLimit).OrderBy(c=>c.Episode.Chapter).ToArray();
    }
}
