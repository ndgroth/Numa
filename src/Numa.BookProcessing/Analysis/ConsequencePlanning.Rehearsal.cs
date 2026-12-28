using Numa.Core;

namespace Numa.BookStudio;

internal static partial class ConsequencePlanning
{
    private static StudioDraft Rehearse(StudioDraft draft,ImportedBook source,int considered,int proposed,
        IReadOnlyList<Candidate> approved,CancellationToken token)
    {
        var scenes = draft.Scenes.ToArray();
        var plans = new List<ConsequencePlan>();
        foreach (var row in approved)
        {
            var start = row.Site.Opening;
            scenes[start.Index] = start.Scene with
            {
                Choices=[..start.Scene.Choices,row.First,row.Second],
                Evidence=start.Scene.Evidence.Append(row.First.ChoiceEvidence!).Append(row.Second.ChoiceEvidence!)
                    .Distinct().ToList()
            };
            var target = row.Site.Later;
            if (!target.Scene.Evidence.Contains(target.Evidence))
                scenes[target.Index] = target.Scene with { Evidence=[..target.Scene.Evidence,target.Evidence] };
        }
        // Each candidate belongs to a different viewpoint. One compilation
        // checks the batch with the same rules and opening as publication.
        if (approved.Count > 0)
        {
            var updated = draft with { Scenes=scenes.ToList() };
            var roles = draft.Scenes.Select(s => s.Viewpoint).Where(id => id != FullBookCompiler.BaselineId)
                .Distinct().ToArray();
            var package = ConsequenceEditing.TryCompile(updated,source,roles,token);
            var tester = package == null ? null : new AgencyPlaytest(package);
            foreach (var row in approved)
            {
                token.ThrowIfCancellationRequested();
                var start = row.Site.Opening;
                var later = row.Site.Later;
                int index = start.Scene.Choices.Count;
                var first = start.Action(index);
                var second = start.Action(index+1);
                var trial = tester?.ProvePlan(start.Id,first,second,start.Action(row.Site.Skip),later.Id,
                    EditionCompiler.CallbackId(first),EditionCompiler.CallbackId(second),token);
                if (trial is not { Verified:true } ||
                    trial.FirstWitnessed != (row.First.EmotionalReaction != null) ||
                    trial.SecondWitnessed != (row.Second.EmotionalReaction != null))
                {
                    scenes[start.Index] = start.Scene;
                    scenes[later.Index] = later.Scene;
                    continue;
                }
                var entry = new ConsequencePlan(start.Scene.Viewpoint,start.Scene.Order,later.Scene.Order,
                    row.Design.Compatibility,Describe(row.First,row.Opening.First,trial.FirstSuggested),
                    Describe(row.Second,row.Opening.Second,trial.SecondSuggested),trial.Steps)
                    { EvidenceHash=ConsequencePlan.Fingerprint(scenes[start.Index],later.Scene),
                        SkipLabel=start.Scene.Choices[row.Site.Skip].Label };
                plans.Add(entry);
            }
        }
        var report = new ConsequencePlanReview(1,source.Sha256,considered,proposed,approved.Count,plans.ToArray());
        var result = draft with { Scenes=scenes.ToList(),ConsequencePlans=report };
        return report.Matches(result) ? result : draft;
    }

    private static PlannedPath Describe(SceneChoice choice,Move move,bool suggested) =>
        new(choice.Label,move.Motivation,move.Cost,choice.Outcome,choice.ChoiceEvidence!,choice.CallbackLabel,
            choice.CallbackOutcome,choice.CallbackTarget!.Evidence,choice.EmotionalReaction?.Effect.CharacterId,
            choice.EmotionalReaction?.Effect.LaterBehavior,suggested);
}
