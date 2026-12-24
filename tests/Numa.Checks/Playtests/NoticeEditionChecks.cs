using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class NoticeEditionChecks
{
    internal static async Task RunAsync(PublishedBook edition, string actor, string cue, bool linked = false)
    {
        var book = edition.Book;
        var start = PreviewNavigation.Open(edition, edition.StartReading(null));
        var opening = PovChoices.ForOpening(book, edition.Scene(start.State.SceneId)).Single(o => o.Person.Name == actor);
        var role = await PreviewNavigation.AdvanceAsync(edition, start, opening.Action.Id, null, () => null);

        // Stay on playable same-viewpoint links. Some editions offer a continuation,
        // others advance only through a decision from the current menu.
        async Task<SavedRun> FindAsync(SavedRun run, bool moveFirst)
        {
            for (int step = 0; step < 32; step++)
            {
                var state = run.State;
                var scene = edition.Scene(state.SceneId);
                if (scene.Ending) break;
                if ((!moveFirst || step > 0) && SceneContinuity.Passage(scene, state).Contains(cue, StringComparison.Ordinal))
                    return run;
                var options = StoryEngine.Available(book, state).Where(a => a.To is { } to && to != scene.Id &&
                    edition.Scene(to).ViewpointId == opening.Person.Id && edition.Scene(to).HistoryScope == scene.HistoryScope);
                var next = options.FirstOrDefault(ReadingControls.Continue) ??
                    options.FirstOrDefault(a => run.Moments[^1].Menu!.Any(c => c.Id == a.Id));
                if (next == null) break;
                run = await PreviewNavigation.AdvanceAsync(edition, run, next.Id, null, () => null);
            }
            throw new InvalidOperationException($"Could not reach “{cue}” for {actor} in {book.Title}.");
        }

        var first = await FindAsync(role, moveFirst: false);
        var earlier = PassageLayout.VisibleText(edition, first);
        Check.That(ReaderPlans.For(edition, first)?.CanNotice == true && earlier.Contains(cue, StringComparison.Ordinal),
            "a phrase can be selected in the complete character encounter");
        if (linked)
        {
            var moment = first.Moments[^1];
            Check.That(moment.Narration != null, "the current role opens within linked manuscript narration");
            var outside = moment.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .First(s => s.Length is >= 6 and <= 32 && s.All(char.IsLetter) && !earlier.Contains(s, StringComparison.Ordinal));
            await Check.ThrowsAsync<InvalidOperationException>(() =>
                PreviewNavigation.AdvanceAsync(edition, first, null, "notice: " + outside, () => null),
                "a word from the linked chapter outside the viewpoint's encounter cannot be marked");
        }
        var marked = await PreviewNavigation.AdvanceAsync(edition, first, null, "notice: " + cue, () => null);
        var directive = marked.State.Directives.Single(d => d.Intention?.Cue == cue);
        var evidence = directive.Intention!.Evidence;
        Check.That(evidence.Contains(cue, StringComparison.Ordinal) && earlier.Contains(evidence, StringComparison.Ordinal) &&
            marked.State.Facts.SequenceEqual(first.State.Facts) &&
            StoryEngine.Available(book, marked.State).All(a => a.FulfillsIntention != directive.Revision),
            "the first occurrence records only visible evidence and cannot fulfill itself");

        var resumed = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(marked))!;
        var later = await FindAsync(resumed, moveFirst: true);
        var before = later.State;
        var current = SceneContinuity.Passage(edition.Scene(before.SceneId), before);
        var response = StoryEngine.Available(book, before).SingleOrDefault(a => a.FulfillsIntention == directive.Revision) ??
            throw new InvalidOperationException($"Missing comparison in chapter {edition.Scene(before.SceneId).Chapter} for {actor}.");
        var compared = await PreviewNavigation.AdvanceAsync(edition, later, response.Id, null, () => null);
        var after = compared.State;
        var result = compared.Moments[^1];
        var prefix = $"Earlier passage · {evidence}\n\nCurrent passage · ";
        Check.That(result.Source == Moment.ComparisonSource && result.Text == after.Turns[^1].Passage &&
            result.Text.StartsWith(prefix, StringComparison.Ordinal) && result.Text[prefix.Length..] != evidence &&
            result.Text[prefix.Length..].Contains(cue, StringComparison.Ordinal) &&
            current.Contains(result.Text[prefix.Length..], StringComparison.Ordinal),
            "the comparison contains two distinct literal excerpts from the character's own passages");
        Check.That(before.SceneId != first.State.SceneId && after.SceneId == before.SceneId && before.Minute == after.Minute &&
            after.Facts.SequenceEqual(before.Facts) && after.CharacterMemories.SequenceEqual(before.CharacterMemories) &&
            after.CharacterBeliefs.SequenceEqual(before.CharacterBeliefs) && after.PersonalItems.SequenceEqual(before.PersonalItems) &&
            StoryEngine.Available(book, after).All(a => a.FulfillsIntention != directive.Revision),
            "comparison is a single private action and grants no knowledge, time or possessions");
        Console.WriteLine($"Passed {book.Title} {book.Edition}, {actor} noticed “{cue}” in chapter " +
            $"{first.Moments[^1].Chapter} and compared it in chapter {later.Moments[^1].Chapter} offline.");
    }
}
