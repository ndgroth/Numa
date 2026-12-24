using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record ImprovementTarget(int Index, int Chapter, string Title, string Reason,
    int Priority, string Technique);
public sealed record ImprovementPlan(IReadOnlyList<ImprovementTarget> Targets)
{
    public decimal EstimateUsd => OpenRouterClient.SceneReviewEstimateUsd * Targets.Count;
    public int Requests => Targets.Count*2;
}

internal static class SceneImprovement
{
    internal const int Maximum = 4;
    private const string Write = """
        NUMA_SCENE_IMPROVEMENT. Examine only this passage and its existing choices.
        If a character can pursue a meaningful observation, question or small action with a distinct
        earned response, return {"exploration":{...}}. For deliberate silence or inadequate evidence,
        return {"exploration":null}. Preserve narrative person, register, cadence and genre.
        The technique is optional. Ground gesture in visible behaviour, motive in visible stakes,
        evidence in a clue, constraint in a real limit, voice in style and restraint in silence.
        The second move must be unavailable without the first. Keep both results local, in the
        language of the passage. Never invent history, secrets, movement, relationships or permissions.
        """ + "\n" + PreparedExploration.Instructions;
    private const string Critic = """
        NUMA_SCENE_JURY. Independently compare these two proposed actions and their results with the
        passage, viewpoint and existing choices. Return {"grounded":true,"distinct":true,"voice":true,
        "earned":true,"safe":true}. Reject actions that require unpublished facts, hidden identities,
        speaking for another person, an unavailable ability or object, a physical transfer, or a later
        event. Reject paraphrases of an existing action. Look for an actual second observation made
        possible by the first action, not cosmetic variation. Check tone and narrative viewpoint.
        """;
    private sealed record Proposal(PreparedExploration? Exploration);
    private sealed record Judgment(bool Grounded,bool Distinct,bool Voice,bool Earned,bool Safe);

    internal static ImprovementPlan Plan(StudioDraft draft, EditionPlaytestReport? report = null, int limit = Maximum)
    {
        if (draft.Literary is not { Observations.Count: >0 } reading || !draft.IncludesCompleteSource) return new([]);
        var observations = reading.Observations.Where(o=>o.Basis=="source").ToLookup(o=>o.Evidence.ParagraphId);
        var insights = reading.Assessment?.Findings.Where(f=>f.Basis=="inference").ToLookup(f=>f.Evidence.ParagraphId);
        var protectedOrigins = (draft.Histories?.Paths ?? []).Select(p=>(p.Viewpoint,p.OriginOrder)).ToHashSet();
        var weak = (report?.ChoiceComparisons ?? []).Where(c=>c.Effect is "same ending" or "no observed difference")
            .Select(c=>c.Scene).ToHashSet(StringComparer.Ordinal);
        var candidates = new List<ImprovementTarget>();
        foreach (var group in draft.Scenes.Index().GroupBy(x=>x.Item.Viewpoint))
        {
            if (group.Key == FullBookCompiler.BaselineId) continue;
            var repeated = group.SelectMany(x=>x.Item.Choices.Select(c=>StudioSource.Key(c.Label)))
                .GroupBy(s=>s).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
            foreach (var (position,(index,scene)) in group.OrderBy(x=>x.Item.Order).Index())
            {
                if (scene.SourceContext == null || scene.AdditionalExploration != null || scene.Evidence.Count==0 ||
                    scene.Choices.Count is 0 or >4 || scene.Passage.Length > 1600 ||
                    scene.Choices.Any(c=>c.RecoveredFromReview || c.AlternateEnding!=null || c.OptionalInteraction) ||
                    protectedOrigins.Contains((scene.Viewpoint,scene.Order))) continue;
                var evidence = scene.Evidence[0];
                var moment = observations[evidence.ParagraphId].Where(o=>o.Chapter == scene.Chapter &&
                    scene.Evidence.Any(e=>e.ParagraphId==o.Evidence.ParagraphId &&
                        e.Quote.Contains(o.Evidence.Quote,StringComparison.Ordinal)) &&
                    (scene.Passage.Contains(o.Evidence.Quote,StringComparison.Ordinal) ||
                        scene.RoleEnriched && scene.SourceContext.Contains(o.Evidence.Quote,StringComparison.Ordinal)))
                    .MaxBy(o=>o.Importance);
                if (moment == null) continue;
                var measured = weak.Contains(EditionCompiler.RouteSceneId(scene.Viewpoint,position));
                var repetition = scene.Choices.All(c=>repeated.Contains(StudioSource.Key(c.Label)));
                if (scene.Exploration!=null && (!scene.RoleEnriched || !measured && !repetition)) continue;
                if (!measured && !repetition && scene.Choices.Count>1 && scene.ReviewFindings.Count==0) continue;
                var technique = !scene.Passage.Contains(moment.Evidence.Quote,StringComparison.Ordinal) ? "voice" :
                    insights?[evidence.ParagraphId].FirstOrDefault(f=>f.Evidence==moment.Evidence)?.Technique
                    ?? (moment.Kind switch
                    {
                        "clue" or "revelation" => "evidence", "constraint" or "place" or "object" => "constraint",
                        "motive" or "relationship" => "gesture", _ => "restraint"
                    });
                var priority = moment.Importance + (measured ? 4 : 0) + (repetition ? 2 : 0) + (scene.ReviewFindings.Count>0 ? 2 : 0);
                if (reading.Assessment?.ReaderPriority switch
                {
                    "world" => technique=="constraint", "voice" => technique=="voice", "characters"=>technique is "gesture" or "motive",
                    "continuity" => technique=="evidence", "choices" => scene.Choices.Count==1, _ => false
                }) priority++;
                if (priority<3) continue;
                candidates.Add(new(index,scene.Chapter,scene.Title,measured ? "No observed difference" :
                    repetition ? "Repeated menu" : scene.ReviewFindings.Count>0 ? "Editorial finding" : "One choice at a pivotal passage",
                    priority,technique));
            }
        }
        var ranked = candidates.OrderByDescending(c=>c.Priority).ThenBy(c=>c.Index).ToArray();
        return new(ranked.DistinctBy(c=>c.Chapter).Concat(ranked).DistinctBy(c=>c.Index)
            .Take(Math.Clamp(limit,0,Maximum)).ToArray());
    }

    internal static async Task<StudioDraft> ImproveAsync(StudioDraft draft, ImprovementPlan plan,
        IStoryProvider provider, string cache, IProgress<StudioProgress>? progress,CancellationToken token)
    {
        if (plan.Targets.Count==0) return draft;
        var writer = provider is OpenRouterClient client ? client.ForSceneReview() : provider;
        var calls = new StudioModelCalls(writer, Directory.CreateDirectory(Path.Combine(cache,"scene-review")).FullName);
        var scenes = draft.Scenes.ToArray();
        foreach (var (position,target) in plan.Targets.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Reviewing weaker choices",position,plan.Targets.Count,target.Reason));
            var scene = scenes[target.Index];
            var choices = scene.Choices.Select(c=>c.Label).Concat(scene.Exploration?.Phrases() ?? []).ToArray();
            // The writer receives only local passage text and a technique from
            // the allowlist. It never sees a theory or a future disclosure.
            var input = new { scene.Passage,choices,target.Technique,target.Reason };
            try
            {
                var response = await calls.ReadAsync<Proposal>("scene improvement",StoryTask.Prose,Write,input,
                    p=>
                    {
                        if (p.Exploration is not {} branch) return;
                        if (!branch.IsValid || branch.ConflictsWith(choices) ||
                            StudioSource.Key(branch.Opening.Passage)==StudioSource.Key(branch.Followup.Passage) ||
                            new[]{branch.Opening,branch.Followup}.Any(turn=>turn.Passage.Length>480 ||
                                draft.Setting.ExcludedTerms.Any(t=>(turn.Label+" "+turn.Passage).Contains(t,StringComparison.OrdinalIgnoreCase))))
                            throw new InvalidDataException("A local exploration requires two distinct actions, observations and commands.");
                    },token,maxTokens:OpenRouterClient.ReviewTokens,singleAttempt:true);
                if (response.Exploration==null) continue;
                var judgment = await calls.ReadAsync<Judgment>("scene jury",StoryTask.Reasoning,Critic,
                    new { input,response.Exploration },_=>{},token,maxTokens:OpenRouterClient.ReviewTokens,singleAttempt:true);
                if (judgment is { Grounded:true, Distinct:true, Voice:true, Earned:true, Safe:true })
                    scenes[target.Index]=scene.Exploration == null ? scene with { Exploration=response.Exploration }
                        : scene with { AdditionalExploration=response.Exploration };
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { /* Keep the established encounter. */ }
        }
        return scenes.SequenceEqual(draft.Scenes) ? draft : draft with { Scenes=[..scenes] };
    }
}
