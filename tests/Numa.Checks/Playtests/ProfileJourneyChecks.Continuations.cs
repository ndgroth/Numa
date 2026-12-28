using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ProfileJourneyChecks
{
    // Targeted replays are separate from the independent policy walks. The
    // register names the decisions to try, never a state or facts to install.
    private sealed record Trial(string Id, int Chapter, bool Ending, int Completed, string Status,
        int Turns, bool OnMenu, bool Verified);

    private static async Task CheckContinuations(PublishedBook edition, ReaderTurn runner, string path, CancellationToken token)
    {
        var book = edition.Book;
        var results = new List<Trial>();
        int budget = 8192;
        foreach (var choice in book.Continuations!.Choices)
        {
            token.ThrowIfCancellationRequested();
            var site = edition.Scene(choice.SceneId);
            SavedRun? run = null;
            int completed = 0;
            bool onMenu = false;
            var stage = "opening";
            async Task<string> Play()
            {
                foreach (var step in choice.After.Append(new(choice.SceneId, choice.Id)))
                {
                    if (budget <= 0) return "turn budget";
                    var target = edition.Scene(step.SceneId);
                    if (run == null)
                    {
                        run = await ChapterReading.ReplayAsync(edition, target.Chapter, target.ViewpointId, token, target.Id);
                        budget -= run.State.Revision;
                    }
                    else if (run.State.SceneId != target.Id)
                    {
                        // Plan from the actual committed checkpoint. The plan
                        // includes its prefix, which must not be played twice.
                        stage = "route";
                        var checkpoint = run;
                        var route = ChapterReplay.Plan(book, target.Chapter, target.ViewpointId, _ => checkpoint.State, token,
                            (s, actions) => MenuComposer.Decisions(book, s, MenuComposer.Local(edition, s), actions)
                                .Select(c => c.Id).ToArray(), target.Id);
                        if (route == null) return "no verified route";
                        foreach (var id in route.Actions.Skip(checkpoint.State.Revision))
                        {
                            token.ThrowIfCancellationRequested();
                            if (--budget < 0) return "turn budget";
                            run = await runner.AdvanceAsync(edition, run, new(default, run.State.Revision, id,
                                ReaderTurn.OffersViewpoint(edition, run, id), null, null), null);
                        }
                    }
                    if (run.State.SceneId != target.Id) return "wrong arrival";
                    var before = run;
                    var state = before.State;
                    var available = StoryEngine.Available(book, state);
                    var action = available.FirstOrDefault(a => a.Id == step.ActionId);
                    bool final = completed == choice.After.Count;
                    if (action == null)
                        return final ? Restriction(book, site, state, choice, available) : "prerequisite unavailable";
                    var menu = MenuComposer.Decisions(book, state, before.Moments[^1].Menu ?? MenuComposer.Local(edition, state),
                        ReadingControls.AfterInterventions(target, available));
                    bool suggested = menu.Any(c => c.Id == action.Id);
                    var extra = suggested ? null : ReaderSubjects.AdditionalChoices(book, target.At(state), state, available, menu)
                        .FirstOrDefault(c => c.Id == action.Id);
                    if (!suggested && extra == null) return final ? "not offered" : "prerequisite not offered";
                    stage = final ? "continuation" : "prerequisite";
                    onMenu = final && suggested;
                    int count = ChoiceWindow.WordCount(before.Moments[^1].Text);
                    if (--budget < 0) return "turn budget";
                    run = await runner.AdvanceAsync(edition, before, new(default, state.Revision, action.Id, false, null, null)
                        { RelatedLabel = extra?.Label }, null, page: final ? new(count - 1, count) : null);
                    var turn = run.State.Turns[^1];
                    if (turn.ActionId != step.ActionId || !PersonalSignal.Performed(target, action, turn))
                        return "incomplete decision";
                    if (!final)
                    {
                        completed++;
                        continue;
                    }
                    stage = "saved outcome";
                    if (action.IsAlternateEnding)
                    {
                        var finish = await InspectEnding(edition, runner, before, run, token);
                        if (finish.Check.SavedResolution.Action != choice.Id || finish.Check.Replayed != true)
                            return "unconfirmed ending";
                    }
                    else
                    {
                        var restored = Reload(run);
                        if (restored.State.SceneId != site.Id || restored.Moments[^1].Title != choice.Label ||
                            !PassageLayout.VisibleText(edition, restored).Contains(choice.Passage, StringComparison.Ordinal) ||
                            StoryEngine.Available(book, restored.State).Any(a => a.Id == choice.Id))
                            return "unconfirmed local outcome";
                    }
                    return "verified";
                }
                return "missing choice";
            }
            string status;
            try { status = await Play(); }
            catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal))
            {
                status = $"blocked during {stage}";
            }
            results.Add(new(choice.Id, site.Chapter, choice.Finish != null, completed, status,
                run?.State.Revision ?? 0, onMenu, status == "verified"));
            Console.WriteLine($"Continuation {choice.Id} · {completed}/{choice.After.Count} earlier decisions · {status}");
        }
        var report = new { version = 1, edition = book.Edition, edition.Digest, total = results.Count,
            verified = results.Count(r => r.Verified), choices = results };
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(report,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), token);
    }

    private static string Restriction(BookEdition book, Scene scene, Reading state, StoryContinuation choice,
        IReadOnlyList<StoryAction> available)
    {
        int matched = 0;
        foreach (var turn in state.Turns)
        {
            var decision = choice.After[matched];
            var from = book.FindScene(decision.SceneId)!;
            if (PersonalSignal.Performed(from, from.Actions.First(a => a.Id == decision.ActionId), turn) &&
                ++matched == choice.After.Count) break;
        }
        if (matched < choice.After.Count) return $"decision {matched + 1} missing";
        if (choice.Requires?.Any(f => !state.Facts.Contains(f)) == true) return "required fact missing";
        if (choice.Finish != null && !available.Any(a => a.Id == choice.Finish)) return "closing link unavailable";
        if (PassageSafety.Check(book, scene, state, choice.Label) is { } label) return $"label {label}";
        if (PassageSafety.Check(book, scene, state, choice.Passage) is { } prose)
        {
            var sentences = choice.Passage.Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int sentence = Array.FindIndex(sentences, s => PassageSafety.Check(book, scene, state, s) == prose);
            return sentence < 0 ? $"outcome {prose}" : $"outcome {prose} in sentence {sentence + 1}";
        }
        if (StoryEngine.NamesPreparedAction(book, state, choice.Label) || StoryEngine.NamesPreparedAction(book, state, choice.Id))
            return "reserved command";
        var proposed = new StoryAction { Id = choice.Id, Label = choice.Label, Passage = choice.Passage,
            To = scene.Actions.Find(a => a.Id == choice.Finish)?.To };
        if (!WorldRules.Eligible(book, scene, state, proposed)) return "world constraint";
        if (!SocialDynamics.Eligible(scene, state, proposed)) return "social constraint";
        if (!CharacterReality.Eligible(scene, state, proposed)) return "cast constraint";
        if (!Embodiment.Eligible(scene, state, proposed)) return "physical constraint";
        if (ReadingConcepts.Denied(scene, state, proposed)) return "reading constraint";
        if (PhysicalItems.NamesUse(book, scene, choice.Label)) return "physical item command";
        return "not eligible";
    }
}
