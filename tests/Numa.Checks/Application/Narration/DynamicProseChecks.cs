using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DynamicProseChecks
{
    internal static async Task Run()
    {
        await CheckHarbourAsync();
        await CheckVoiceEditionAsync(new BookCatalog(Program.LatestBookPath(Program.NikaId)).Current(Program.NikaId));
        Console.WriteLine("Passed dynamic prose, protected choices, linked chapters and later consequences.");
    }

    private sealed class Composer(string draft, bool approve = true) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public JsonElement Evidence { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            if (++Calls == 1)
            {
                Check.That(task == StoryTask.Prose && data.TryGetProperty("approvedOutcome", out _),
                    "the writer starts with the engine outcome");
                Evidence = data;
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { passage = draft }));
            }
            Check.That(Calls == 2 && task == StoryTask.Reasoning && data.GetProperty("candidatePassage").GetString() == draft &&
                JsonElement.DeepEquals(Evidence, data.GetProperty("resolution")), "the reviewer sees the same evidence");
            return Task.FromResult<JsonElement?>(approve ? WritingQualityChecks.Approval :
                JsonSerializer.SerializeToElement(new { outcome = true, continuity = true, disclosure = false,
                    literary = WritingQualityChecks.Approval.GetProperty("literary") }));
        }
    }

    private static Task<SavedRun> Advance(PublishedBook edition, SavedRun reading, StoryAction action,
        Composer composer, bool typed = false, GenerationMode? automatic = GenerationMode.FullyDynamic)
    {
        var writer = new StoryWriter(composer);
        var turn = new ReaderTurn(() => writer, (book, state, _) => Task.FromResult(MenuComposer.Local(book, state)),
            (_, _, _) => writer);
        var submission = new TurnSubmission(Guid.NewGuid(), reading.State.Revision, typed ? null : action.Id, false, null, null);
        return turn.AdvanceAsync(edition, reading, submission, typed ? action.Label : null, automatic);
    }

    private static async Task CheckHarbourAsync()
    {
        var book = WritingQualityChecks.Edition(25);
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        var action = book.Scene(start.State.SceneId).Actions.Single();
        const string draft = "The latch rose under my thumb.";
        var offline = new Composer(draft);
        var prepared = await Advance(book, start, action, offline, automatic: null);
        var hybrid = await Advance(book, start, action, offline, typed: true, automatic: GenerationMode.Hybrid);
        var faithful = await PreviewNavigation.AdvanceAsync(book, start, null, "freedom: faithful", () => null);
        var protectedTurn = await Advance(book, faithful, action, offline);
        var original = prepared.Moments[^1].Text;
        Check.That(offline.Calls == 0 && hybrid.Moments[^1].Text == original && protectedTurn.Moments[^1].Text == original,
            "saved choices, prepared matches in Hybrid and Faithful stay local");

        var declined = new Composer(draft, approve: false);
        var fallback = await Advance(book, start, action, declined);
        Check.That(declined.Calls == 2 && fallback.Moments[^1].Source == "authored" && fallback.Moments[^1].Text == original,
            "a rejected rewrite keeps the original outcome and arrival");
        foreach (var typed in new[] { false, true })
        {
            var composer = new Composer(draft);
            var run = await Advance(book, start, action, composer, typed);
            Check.That(composer.Calls == 2 && run.Moments[^1].Source == "ai" &&
                run.Moments[^1].Text == draft + "\n\n" + book.Scene(run.State.SceneId).Passage &&
                run.State.Turns.Single().Passage == action.Passage && run.State.Turns.Single().Typed == typed,
                "clicking and typing both replace only the wording of the immediate outcome");
        }
    }

    private static async Task CheckVoiceEditionAsync(PublishedBook edition)
    {
        SavedRun Open(string name) => PreviewNavigation.Open(edition,
            edition.StartReading(edition.Book.Scenarios.Single(s => s.Title == "Play as " + name).Id));
        var start = Open("Max");
        var origin = edition.Scene(start.State.SceneId);
        var action = origin.Actions.Single(a => a.Id == "max-last-bus-begin");
        var draft = action.Passage.Replace("He saved", "He stored", StringComparison.Ordinal);
        var offline = new Composer(draft);
        var baseline = await Advance(edition, start, action, offline, automatic: null);
        var once = await Advance(edition, start, action, offline, typed: true, automatic: null);
        await Advance(edition, start, origin.Actions.Single(ReadingControls.Continue), offline);
        var other = Open("Karla");
        var fixedLine = edition.Scene(other.State.SceneId).Actions.Single(a => a.Speech.Count > 0);
        var spoken = await Advance(edition, other, fixedLine, offline);
        Check.That(offline.Calls == 0 && once.Moments[^1].Source == "authored" &&
            spoken.Moments[^1].Text.StartsWith(fixedLine.Passage, StringComparison.Ordinal),
            "ordinary voice-profile actions, chapter navigation and fixed dialogue stay exact");

        var composer = new Composer(draft);
        var result = await Advance(edition, start, action, composer);
        var typed = await Advance(edition, start, action, new Composer(draft), typed: true);
        var saved = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(result))!;
        var last = saved.Moments[^1];
        var role = edition.Scene(saved.State.SceneId);
        var evidence = composer.Evidence;
        Check.That(typed.Moments[^1].Source == "ai" && typed.Moments[^1].Text.StartsWith(draft, StringComparison.Ordinal) &&
            typed.State.Facts.SequenceEqual(saved.State.Facts), "the same typed request can use the voice profile");
        Check.That(composer.Calls == 2 && last.Source == "ai" && evidence.GetProperty("previous").GetString() == origin.Passage &&
            evidence.GetProperty("style").GetProperty("voice").GetProperty("diction").GetString() ==
                edition.Book.NarrativeStyle!.Voice!.Diction && !evidence.ToString().Contains(role.Passage, StringComparison.Ordinal),
            "the writer uses the edition voice and current encounter without sending the next chapter");
        Check.That(last.Narration?.PrefixLength == draft.Length + 2 &&
            last.Text == draft + baseline.Moments[^1].Text[action.Passage.Length..] &&
            PassageLayout.VisibleText(edition, saved) == role.Passage &&
            PassageLayout.CurrentIllustration(edition, saved) is { } plate &&
            plate == PassageLayout.CurrentIllustration(edition, baseline) &&
            PassageLayout.Current(edition.Book, saved).Any(b => b.BeginsArrival && b.TextStart == draft.Length + 2),
            "the linked chapter, plate and encounter resume at the new paragraph boundary after reload");
        var state = saved.State;
        for (var i = 0; i < 32; i++)
        {
            var choices = StoryEngine.Available(edition.Book, state);
            if (choices.Any(a => a.Id == "max-last-bus")) return;
            var chapter = edition.Scene(state.SceneId).Chapter;
            var next = choices.First(a => a.To is { } id && edition.Scene(id).ViewpointId == origin.ViewpointId &&
                edition.Scene(id).Chapter > chapter);
            state = StoryEngine.Apply(edition.Book, state, next.Id);
        }
        throw new InvalidOperationException("The choice should still unlock its later consequence.");
    }
}
