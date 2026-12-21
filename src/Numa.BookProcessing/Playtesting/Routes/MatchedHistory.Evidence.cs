using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class MatchedHistory
{
    private sealed class EvidenceMismatch(string phase, int? reading, int? step, string message) : Exception(message)
    {
        internal RouteReplayFailure Failure => new(phase, reading, step, Message);
    }

    internal static async Task<RouteReplayResult> ReplayEvidenceAsync(PublishedBook edition, RouteEvidenceDocument evidence,
        CancellationToken token)
    {
        var book = edition.Book;
        try
        {
            token.ThrowIfCancellationRequested();
            if (evidence.ScenarioId != null && !book.Scenarios.Any(s => s.Id == evidence.ScenarioId))
                throw new EvidenceMismatch("opening", null, null, "The recorded opening is unavailable.");
            var common = PreviewNavigation.Open(edition, edition.StartReading(evidence.ScenarioId));
            for (var i = 0; i < evidence.Approach.Length; i++)
                common = await PlayEvidenceAsync(edition, common, evidence.Approach[i], "approach", null, i + 1, token);
            var decision = edition.Scene(common.State.SceneId).At(common.State);
            if (decision.ViewpointId != evidence.Role || evidence.Decision != new RouteDestination(decision.Id, decision.Title, decision.Chapter))
                throw new EvidenceMismatch("decision", null, null, "The approach reached a different decision.");

            var left = await Branch(evidence.First, 1);
            var right = await Branch(evidence.Second, 2);
            var commands = evidence.First.Shared.Select(step => step.ActionId).ToArray();
            var result = await CompareRunsAsync(edition, left, right, commands, token, forkMinute: common.State.Minute,
                evidence: evidence);
            if (!result.Reloaded || !evidence.Reloaded)
                throw new EvidenceMismatch("reload", null, null, "Both readings must survive a save and reload.");
            if (result.Elapsed?.First != evidence.First.ElapsedMinutes)
                throw new EvidenceMismatch("duration", 1, null, "Elapsed story time differs from the evidence.");
            if (result.Elapsed?.Second != evidence.Second.ElapsedMinutes)
                throw new EvidenceMismatch("duration", 2, null, "Elapsed story time differs from the evidence.");
            return new(book.Id, book.Edition, result.Steps.Count, result.VerifiedChoices.Count, null);

            async Task<SavedRun> Branch(RouteEvidenceBranch branch, int number)
            {
                var run = await PlayEvidenceAsync(edition, Reload(common), branch.Decision, "decision", number, 0, token);
                for (var i = 0; i < branch.Return.Length; i++)
                    run = await PlayEvidenceAsync(edition, run, branch.Return[i], "return", number, i + 1, token);
                return Reload(run);
            }
        }
        catch (EvidenceMismatch ex)
        {
            return new(book.Id, book.Edition, 0, 0, ex.Failure);
        }
    }

    private static async Task<SavedRun> PlayEvidenceAsync(PublishedBook edition, SavedRun run, RouteInstruction instruction,
        string phase, int? reading, int step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scene = edition.Scene(run.State.SceneId).At(run.State);
        if (!VisibleChoices(edition, run, scene).Any(a => a.Id == instruction.ActionId))
            throw new EvidenceMismatch(phase, reading, step, "The recorded action is unavailable in this menu.");
        SavedRun next;
        try { next = await PlayAsync(edition, run, instruction.ActionId, token); }
        catch (InvalidOperationException)
        {
            throw new EvidenceMismatch(phase, reading, step, "The recorded action could not be applied.");
        }
        if (RouteInstruction.From(next.State.Turns[^1]) != instruction)
            throw new EvidenceMismatch(phase, reading, step, "The applied action or its recorded label differs.");
        return next;
    }

    private static int ReadingNumber(string branch) => branch == "control" ? 1 : 2;

    private static void VerifyCheckpoint(RouteEvidenceDocument evidence, MatchedStep step, List<MatchedOpportunity> probes)
    {
        var expected = evidence.Checkpoints[step.Step];
        if (step.Destination?.First != expected.First)
            throw new EvidenceMismatch("checkpoint", 1, step.Step, "The destination differs.");
        if (step.Destination?.Second != expected.Second)
            throw new EvidenceMismatch("checkpoint", 2, step.Step, "The destination differs.");
        if (!step.Differences.SequenceEqual(expected.Differences))
            throw new EvidenceMismatch("checkpoint", null, step.Step, "The visible differences changed.");
        foreach (var choice in evidence.VerifiedChoices.Where(p => p.Step == step.Step))
            if (!probes.Any(p => p.Step == step.Step && p.ActionId == choice.ActionId && ReadingNumber(p.Branch) == choice.Reading &&
                p.Verified && p.Label == choice.Label && p.Offered == choice.Offered))
                throw new EvidenceMismatch("opportunity", choice.Reading, step.Step, "The exclusive choice could not be reproduced.");
    }
}
