using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ProfileJourneyChecks
{
    // Counterfactuals start at genuine dialogue opportunities along a normal
    // route. Keep them out of the parent journal and out of route coverage.
    internal sealed class StrategyTrials(PublishedBook edition, ReaderTurn runner, int limit = 12)
    {
        private sealed record Observation(int Chapter, int Site, string Policy, int Step, string Result,
            bool Heard = false, bool Answered = false, string? Rule = null, string? Tactic = null,
            int Options = 0, int Blocked = 0, int Forecasts = 0, int Correct = 0, int Subjects = 0,
            bool Public = false, int? Stress = null, string? Response = null, bool? WordingChanged = null);
        private readonly List<Observation> rows = [];
        private readonly HashSet<(string Scene, string Actor, string Other)> visited = [];
        private readonly StrategySites sample = new(edition.Book, limit);
        private readonly QualityAudit audit = new(edition.Book);

        // The encounters audit is in chapter order. Filling the budget as it
        // walks would systematically exclude later chapters and viewpoints.
        internal Task Probe(SavedRun original, string listener, string? mode, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var scene = edition.Scene(original.State.SceneId).At(original.State);
            var target = CharacterDialogue.Partners(scene).FirstOrDefault(p => !p.Masked && !p.LocalAddress &&
                CharacterReality.ContactId(scene, p) == listener);
            if (target != null) sample.Offer(original, scene, target, listener, mode);
            return Task.CompletedTask;
        }

        private async Task Exercise(TrialSite trial, CancellationToken token)
        {
            var book = edition.Book;
            var original = trial.Run;
            var scene = trial.Scene;
            var target = trial.Target;
            var listener = trial.Listener;
            var mode = trial.Mode;
            if (!visited.Add((scene.Id, scene.ViewpointId, target.Id))) return;
            int site = visited.Count;
            audit.Overrides(trial);
            bool fr = trial.Channel == "fr" || trial.Channel != "en" && StoryEnvironment.French(book);
            string probe = fr ? "Que voulez-vous dire ?" : "What do you mean?";
            string thanks = fr ? "Merci." : "Thank you.";
            string pressure = fr ? "J’insiste." : "I insist.";
            string sorry = fr ? "Je suis désolé." : "I'm sorry.";
            string claim = fr ? "Je le sais." : "I know that.";
            string correction = fr ? "Je retire ce que j’ai dit." : "I take that back.";
            Dictionary<string, string[]> approaches = new()
            {
                ["control"] = [probe],
                ["familiar"] = [thanks, fr ? "Merci !" : "Thanks.", thanks, probe],
                ["pressure"] = [pressure, pressure, probe],
                ["repair"] = [pressure, sorry, probe],
                ["retraction"] = [claim, correction, probe],
                ["paraphrase"] = fr
                    ? ["Qu’en est-il de ma paie ?", "Qu’en est-il de mon salaire ?", "Quand allez-vous me payer ?", probe]
                    : ["What about my pay?", "When will you pay me?", "What about my wages?", probe]
            };
            int originalRevision = original.State.Revision;
            string? control = null;
            foreach (var (policy, script) in approaches)
            {
                var run = Reload(original);
                for (int i = 0; i < script.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var here = edition.Scene(run.State.SceneId).At(run.State);
                    if (here.Id != scene.Id || here.ViewpointId != scene.ViewpointId || here.Ending ||
                        !CharacterDialogue.Partners(here).Any(p => p.Id == target.Id && !p.Masked && !p.LocalAddress) ||
                        !CharacterDialogue.Modes(here, target.Id).Any(m => !m.Signal && m.Id == mode))
                    {
                        rows.Add(new(scene.Chapter, site, policy, i, "unavailable"));
                        break;
                    }
                    var submission = new TurnSubmission(default, run.State.Revision, null, false, listener, null)
                        { DialogueMode = mode };
                    var before = run;
                    try
                    {
                        run = await runner.AdvanceAsync(edition, run, submission, script[i]);
                    }
                    catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal))
                    {
                        rows.Add(new(scene.Chapter, site, policy, i, "rejected"));
                        break;
                    }
                    var state = run.State;
                    Check.That(state.Revision == originalRevision + i + 1 &&
                        run.Moments[^1].Menu?.Count <= StoryEngine.MaximumSuggestions,
                        "A behaviour probe must commit exactly one real turn through the reader.");
                    bool heard = DeliveredTo(here, state, listener, script[i])?.Id == target.Id;
                    var reply = SocialDynamics.Transcript(state);
                    bool answered = heard && reply != null && reply.ActorId == target.Id &&
                        reply.SubjectId == here.ViewpointId && ExchangeReceipt.Received(state, reply);
                    var reaction = answered ? reply!.ProfileReaction : null;
                    var strategy = reaction?.Strategy;
                    if (strategy != null)
                        Check.That(strategy.Alternatives is [var first, ..] && first.Block == null &&
                            first.Tactic == strategy.Immediate && strategy.Alternatives.Count <= 8 &&
                            strategy.Alternatives.All(a => a.Block != null || a.Priority <= first.Priority),
                            "A lower-ranked or blocked tactic was chosen.");
                    var forecasts = new[] { (here.ViewpointId, target.Id), (target.Id, here.ViewpointId) }
                        .SelectMany(p => ProfileTimeline.Expectations(book, state, p.Item1, p.Item2))
                        .Where(e => e.Revision == state.Revision).ToArray();
                    var subjects = ProfileTimeline.Subjects(book, state, target.Id, here.ViewpointId);
                    bool final = i == script.Length - 1;
                    if (policy == "control" && answered) control = reply?.Detail;
                    bool? changed = final && policy != "control" && answered && control != null && reply?.Detail != null
                        ? !string.Equals(control, reply.Detail, StringComparison.Ordinal) : null;
                    rows.Add(new(scene.Chapter, site, policy, i, final ? "probe" : "history",
                        heard, answered, reaction?.Rule, strategy?.Immediate, strategy?.Alternatives.Count ?? 0,
                        strategy?.Alternatives.Count(a => a.Block != null) ?? 0, forecasts.Length,
                        forecasts.Count(f => f.Expected == f.Actual), subjects.Count,
                        subjects.Any(s => s.LastRevision == state.Revision && s.InCompany),
                        ProfileTimeline.Strain(book, state, target.Id).Stress, answered ? reply!.Response : null, changed));
                    var restored = Reload(run);
                    bool consistent = ProfileTimeline.Subjects(book, restored.State, target.Id, here.ViewpointId).SequenceEqual(subjects) &&
                        JsonSerializer.Serialize(SocialDynamics.Transcript(restored.State)?.ProfileReaction) ==
                        JsonSerializer.Serialize(reply?.ProfileReaction);
                    audit.Observe(trial, site, policy, i, final, before.State, run, restored, answered, consistent);
                    Check.That(consistent, "Reload changed the recorded decision or its subjects.");
                    if (policy == "control" && answered)
                    {
                        // Rerun one identical input per site, independently of
                        // reconstructing a decision that is already in a save.
                        try
                        {
                            var replay = await runner.AdvanceAsync(edition, Reload(before), submission, script[i]);
                            audit.Replay(run, replay);
                        }
                        catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal))
                        {
                            audit.Replay(run, null);
                        }
                    }
                    if (!heard) break;
                    run = restored;
                }
            }
            Check.That(original.State.Revision == originalRevision && original.State.Turns.Count == originalRevision,
                "A probe altered its parent journal.");
        }

        internal async Task Report(string path, CancellationToken token)
        {
            foreach (var trial in sample.Selected)
            {
                token.ThrowIfCancellationRequested();
                await Exercise(trial, token);
            }
            var comparisons = rows.Where(r => r.Result == "probe" && r.Answered).GroupBy(r => r.Site)
                .Where(g => g.Count() >= 2 && g.Any(r => r.Policy == "control")).ToArray();
            var scoredPairs = comparisons.Where(g => g.Any(r => r.Policy == "control" && r.Tactic != null) &&
                g.Any(r => r.Policy != "control" && r.Tactic != null)).ToArray();
            var totals = new
            {
                sites = visited.Count, viewpoints = visited.Select(v => v.Actor).Distinct().Count(),
                listeners = visited.Select(v => v.Other).Distinct().Count(), heard = rows.Count(r => r.Heard), replies = rows.Count(r => r.Answered),
                scored = rows.Count(r => r.Options > 0), blocked = rows.Sum(r => r.Blocked),
                unavailable = rows.Count(r => r.Result is "rejected" or "unavailable"),
                comparisons = comparisons.Length,
                changed = comparisons.Count(g => g.Select(r => (r.Rule, r.Tactic)).Distinct().Count() > 1),
                changedResponse = comparisons.Count(g => g.Select(r => r.Response).Distinct().Count() > 1),
                pairedWording = comparisons.Count(g => g.Any(r => r.WordingChanged.HasValue)),
                changedWording = comparisons.Count(g => g.Any(r => r.WordingChanged == true)),
                pairedTactics = scoredPairs.Length,
                switches = scoredPairs.Count(g => g.Where(r => r.Tactic != null).Select(r => r.Tactic).Distinct().Count() > 1),
                publicExchanges = rows.Count(r => r.Public), retractions = rows.Count(r => r.Policy == "retraction" && r.Result == "probe" && r.Heard),
                forecasts = rows.Sum(r => r.Forecasts), correct = rows.Sum(r => r.Correct)
            };
            var coverage = sample.Coverage(rows.Where(r => r.Answered).Select(r => r.Site).ToHashSet());
            var evaluation = audit.Results();
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { version = 1, edition = edition.Book.Edition,
                totals, rows, coverage, evaluation },
                new JsonSerializerOptions { WriteIndented = true }), token);
            Console.WriteLine($"Behaviour trials · {JsonSerializer.Serialize(totals)}");
            Console.WriteLine($"Profile evaluation · {JsonSerializer.Serialize(audit.Results(detailed: false))}");
        }
    }
}
