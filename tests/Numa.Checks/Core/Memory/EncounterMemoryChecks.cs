using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EncounterMemoryChecks
{
    private const string First = "role.cast-porter.1", Next = "role.cast-porter.2";
    private const string Link = First + ".choice.2", Keep = Link + ".knowledge", Cue = Link + ".consequence";
    private const string Pause = "consider-" + Link, Recall = Link + ".recall";

    private static BookEdition Station(string words, bool visible = true, string? recall = null,
        bool onward = true, bool ordinary = false, string? context = null, string name = "Jo")
    {
        Scene Stop(string id, int chapter, string passage, bool ending = false) => new()
        {
            Id = id, Title = "The platform", Location = "Station", Chapter = chapter,
            ViewpointId = "porter", ViewpointName = name, Passage = passage, Ending = ending
        };
        var first = Stop(First, 1, context ?? words);
        var next = Stop(Next, 2, "The doors close.");
        if (onward) first.Actions.Add(new() { Id = First + ".choice.1", Label = "Continue as Jo",
            Passage = "The moment passes.", To = Next });
        first.Actions.Add(new() { Id = Link, Label = ordinary ? "Promise to return" : "Commit this moment to memory",
            Passage = "Jo remembers.", Add = [Keep, Cue], To = Next });
        next.Actions.Add(new() { Id = Recall, Label = "Recall the earlier encounter", Passage = recall ?? words,
            Requires = [Cue], Remove = [Cue] });
        next.Actions.Add(new() { Id = "leave", Label = "Board the train", Passage = "Jo steps aboard.", To = "end" });
        return new()
        {
            Id = "porter", Title = "Night train", Author = "Writer", Cover = "cover.png",
            Description = "A journey through the hills.", Edition = "1.0", StartScene = First,
            Facts = [new() { Id = Keep, Kind = "knowledge", Label = words, KnownTo = ["porter"], ReaderVisible = visible },
                new() { Id = Cue, Kind = "event", Label = "Previous choice" }],
            Scenes = [first, next, Stop("end", 3, "The train leaves.", true)]
        };
    }

    internal static void Run()
    {
        CheckLocalOffers();
        foreach (var (words, label, detail) in new[]
        {
            ("Jo paused. “Which platform?”", "Pause over the question", "“Which platform?”"),
            ("A voice called, « À demain ! »", "Consider the exact words", "« À demain ! »"),
            ("A suitcase stood by the bench.", "Look again at this detail", "A suitcase stood by the bench.")
        })
        {
            var book = Station(words);
            var start = StoryEngine.Start(book);
            var choice = StoryEngine.Suggest(book, start).Single(a => a.Id == Pause);
            Check.That(choice.Label == label && choice.Passage == detail, "consider a complete local detail");
            var paused = StoryEngine.Apply(book, start, Pause);
            Check.That(!ReaderActions.CanPersonalize(choice.Label, choice),
                "typing the reflection cannot change the remembered words");
            var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(paused))!;
            var menu = StoryEngine.Suggest(book, restored);
            Check.That(restored.SceneId == First && restored.Minute == start.Minute && restored.Facts.SequenceEqual(start.Facts)
                && menu.Count <= 4 && menu.Any(a => a.Id == Link && !ReadingControls.Utility(a)) &&
                !menu.Any(a => a.Id == Pause), "the pause carries neither the fact nor the later benefit");
            var skipped = StoryEngine.Apply(book, restored, First + ".choice.1");
            Check.That(!skipped.Facts.Contains(Keep) && !StoryEngine.Available(book, skipped).Any(a => a.Id == Recall),
                "continuing skips the recollection");
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, skipped, Recall), "no unearned recall");
            var kept = StoryEngine.Apply(book, restored, Link);
            var original = StoryEngine.Apply(book, start, Link);
            Check.That(kept.SceneId == skipped.SceneId && kept.Facts.SequenceEqual(original.Facts) &&
                StoryEngine.Suggest(book, kept).Any(a => a.Id == Recall && a.Label.Contains("chapter 1") &&
                    !ReaderActions.CanPersonalize(a.Label, a)) &&
                ReadingControls.Memory(book.Scenes[0].Actions.Single(a => a.Id == Link)),
                "the eligible link still performs the authored transition without rewriting the book");
            var after = StoryEngine.Apply(book, kept, Recall);
            Check.That(after.Turns[^1].Passage == words && after.Facts.Contains(Keep) && !after.Facts.Contains(Cue) &&
                !StoryEngine.Available(book, after).Any(a => a.Id == Recall), "consume the callback once");
            var incomplete = kept with { Facts = [Cue] };
            Check.That(!StoryEngine.Suggest(book, incomplete).Any(a => a.Id == Recall), "the cue alone discloses nothing");
        }
        const string text = "The train was early.";
        var extended = Station(text, context: $"The light turned green.\n\n{text} Jo came closer.");
        var observed = StoryEngine.Apply(extended, StoryEngine.Start(extended), Pause);
        var onward = StoryEngine.Apply(extended, observed, Link);
        Check.That(observed.Turns[^1].Passage == text &&
            StoryEngine.Suggest(extended, onward).Single(a => a.Id == Recall).Passage == text,
            "a longer scene can still cite the precise public observation and nothing else");
        foreach (var book in new[] { Station(text, visible: false), Station(text, recall: "A private explanation."),
            Station(text, context: $"Jo imagined this. {text}"), Station(text, context: $"{text}\n\n{text}"),
            Station(text, context: "The train was late."), Station("The train", context: text),
            Station(text, onward: false), Station(text, ordinary: true), Station("Which platform?”") })
        {
            var start = StoryEngine.Start(book);
            Check.That(!StoryEngine.Available(book, start).Any(a => a.Id == Pause), "no fabricated choice");
        }
        foreach (var book in new[] { Station(text, visible: false), Station(text, recall: "A private explanation."),
            Station(text, ordinary: true) })
        {
            var oldPath = StoryEngine.Apply(book, StoryEngine.Start(book), Link);
            Check.That(!StoryEngine.MenuPool(book, oldPath).Any(a => a.Id == Recall),
                "a hidden fact, a different passage or an unrelated promise cannot be promoted to recall");
        }
        Console.WriteLine("Passed encounter detail, quotation, paired routes, single-use recall, privacy and reload.");
    }

    private static void CheckLocalOffers()
    {
        const string words = "After the pilot offered a lumen spool, Jo chose amber resin.";
        BookEdition WithAlias(string passage, bool shared = false)
        {
            var edition = Station(passage, name: "Jo Mercer");
            edition.Characters.Add(new() { Id = "porter", Name = "Jo Mercer", Aliases = ["Jo"] });
            if (shared) edition.Characters.Add(new() { Id = "pilot", Name = "Jo Bell", Aliases = ["Jo"] });
            return edition;
        }
        var named = WithAlias(words);
        var opening = StoryEngine.Start(named);
        var pauseChoice = StoryEngine.Suggest(named, opening).Single(a => a.Label == "Let the offer hang for a moment");
        var waiting = StoryEngine.Apply(named, opening, pauseChoice.Id);
        Check.That(!waiting.Facts.Contains(Keep) && StoryEngine.Suggest(named, waiting).Any(a => a.Id == Link) &&
            StoryEngine.Apply(named, waiting, Link).Facts.Contains(Keep),
            "An unambiguous cast alias supports the offer and a separate, explicit decision to remember it.");
        foreach (var ambiguous in new[] { WithAlias(words, shared: true), WithAlias(words.Replace("the pilot", "Jo")) })
            Check.That(StoryEngine.Available(ambiguous, StoryEngine.Start(ambiguous)).All(a => a.Id != pauseChoice.Id),
                "A shared alias or the viewpoint's own offer cannot be attributed to someone else.");

        var book = Station(words, ordinary: true);
        var start = StoryEngine.Start(book);
        var pause = "focus-" + Link;
        var decline = "resolve-" + Link;
        var follow = "follow-" + pause;
        var choices = StoryEngine.Suggest(book, start);
        Check.That(choices.Any(a => a.Id == decline && a.Label == "Decline the lumen spool and stick to amber resin") &&
            choices.Any(a => a.Id == pause) && !choices.Any(a => a.Id == follow),
            "an offer uses this character's actual alternatives, including unfamiliar objects");
        var delayed = StoryEngine.Apply(book, start, pause);
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(delayed))!;
        var closed = StoryEngine.Apply(book, restored, follow);
        var refused = StoryEngine.Apply(book, start, decline);
        Check.That(!restored.Facts.Contains(Keep) && !restored.Facts.Contains(Cue) &&
            new[] { closed, refused }.All(state =>
                !StoryEngine.Available(book, state).Any(EncounterChoices.IsResponse) &&
                state.Facts.SequenceEqual(start.Facts) && state.PersonalItems.Count == 0) &&
            StoryEngine.Available(book, start).Any(a => a.Id == decline),
            "offers evolve per reading, survive reload and cannot award an unrelated choice's benefits");

        foreach (var other in new[]
        {
            Station(words, visible: false, ordinary: true),
            Station(words.Replace("Jo chose", "Rin chose"), ordinary: true),
            Station(words.Replace("After", "If"), ordinary: true),
            Station(words.Replace("offered", "never offered"), ordinary: true),
            Station(words.Replace("the pilot", "Jo"), ordinary: true),
            Station(words.Replace("the pilot", "nobody"), ordinary: true),
            Station(words, ordinary: true, context: words + " That was yesterday."),
            Station("Jo had breakfast at the restaurant.", ordinary: true)
        })
            Check.That(!StoryEngine.Available(other, StoryEngine.Start(other)).Any(EncounterChoices.IsResponse),
                "private, unrelated and hypothetical details cannot trigger a scripted encounter");
    }

    internal static async Task GoldRushAsync(BookCatalog catalog)
    {
        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, new TestIdentity("reader-a", registered: true), writer, menus);
        var book = catalog.Current(Program.NikaId);
        var scenario = NikaPlaytest.Opening(book, NikaPlaytest.Richard);
        var start = await reader.StartAsync(book.Book.Id, scenario.Id);
        var consider = start.Choices.Single(c => c.Label == "Look again at this detail");
        var paused = await reader.ChooseAsync(start.Id, start.Revision, consider.Id, start.SubmissionId);
        var fork = await reader.ForkAsync(paused.Id, paused.History.Count - 1);
        var next = fork.ContinueReading!;
        var skipped = await reader.ChooseAsync(fork.Id, fork.Revision, next.Id, fork.SubmissionId);
        var keep = paused.Choices.Single(c => c.Label == "Keep this detail in mind and continue");
        var remembered = await reader.ChooseAsync(paused.Id, paused.Revision, keep.Id, paused.SubmissionId);
        var reopened = await reader.GetAsync(remembered.Id);
        var origin = book.Scene(scenario.Scene);
        var destination = book.Scene(origin.Actions.Single(a => a.Id == next.Id).To!);
        var recall = reopened.Choices.Single(c => c.Label == $"Recall the moment from chapter {start.Chapter}");
        Check.That(start.Chapter == 1 && next.Label.Contains("without keeping") && reopened.Chapter == skipped.Chapter &&
            reopened.Chapter == destination.Chapter && reopened.Chapter > start.Chapter &&
            reopened.ViewpointId == origin.ViewpointId && skipped.ViewpointId == origin.ViewpointId &&
            !skipped.Choices.Any(c => c.Id == recall.Id),
            "Richard can take either route into the next chapter and retain a distinct memory");
        var recalled = await reader.ChooseAsync(reopened.Id, reopened.Revision, recall.Id, reopened.SubmissionId);
        var preview = PreviewNavigation.Open(book, book.StartReading(scenario.Id));
        foreach (var id in new[] { consider.Id, keep.Id, recall.Id })
        {
            Check.That(preview.Moments[^1].Menu!.Any(c => c.Id == id), "Studio offers the same action " + id);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, id, null, () => null);
        }
        var saved = (await store.GetAsync("reader-a", recalled.Id)).Save.State;
        Check.That(saved.Facts.SequenceEqual(preview.State.Facts) && saved.Turns[^1].Passage == preview.State.Turns[^1].Passage &&
            !recalled.Choices.Any(c => c.Id == recall.Id), "Richard's callback agrees across reader, reload and Studio");
        Console.WriteLine($"Passed Nika reflection in chapter 1, skip, fork, chapter {reopened.Chapter} recall, reload and Studio parity.");
        CheckCoverage(book);
    }

    private static void CheckCoverage(PublishedBook published)
    {
        var book = published.Book;
        var tested = new HashSet<string>();
        var roles = new HashSet<string>();
        int questions = 0, statements = 0, details = 0;
        foreach (var opening in book.Scenarios.Where(s => published.Scene(s.Scene).ViewpointId != "source-narrator"))
        {
            var state = published.StartReading(opening.Id);
            while (tested.Add(state.SceneId) && !published.Scene(state.SceneId).Ending)
            {
                var scene = published.Scene(state.SceneId);
                var moves = StoryEngine.Available(book, state);
                var forward = moves.FirstOrDefault(ReadingControls.Continue) ??
                    StoryEngine.Suggest(book, state).FirstOrDefault(a => a.To != null && a.To != scene.Id &&
                        published.Scene(a.To).ViewpointId == scene.ViewpointId);
                if (forward == null) break;
                var skipped = StoryEngine.Apply(book, state, forward.Id);
                if (moves.FirstOrDefault(a => EncounterMemory.IsReflection(a) &&
                    a.Label is "Pause over the question" or "Consider the exact words" or "Look again at this detail") is { } pause)
                {
                    var label = pause.Label;
                    if (label == "Pause over the question") questions++;
                    else if (label == "Consider the exact words") statements++;
                    else details++;
                    roles.Add(scene.ViewpointId);
                    Check.That(StoryEngine.Suggest(book, state).Any(a => a.Id == pause.Id), "offered pause in " + scene.Id);
                    var paused = StoryEngine.Apply(book, state, pause.Id);
                    var keep = StoryEngine.Suggest(book, paused).Single(a => EncounterMemory.IsReflection(a) &&
                        book.Encounters.Observation(scene, a) is { Paired: true });
                    var kept = StoryEngine.Apply(book, paused, keep.Id);
                    var link = book.Encounters.Observation(scene, keep)!;
                    var later = published.Scene(kept.SceneId);
                    var recall = later.Actions.Single(a => book.Encounters.Callback(later, a) == link);
                    Check.That(kept.SceneId == skipped.SceneId && !StoryEngine.Available(book, skipped).Any(a => a.Id == recall.Id),
                        "same destination without the memory for " + scene.Id);
                    Check.That(StoryEngine.Suggest(book, kept).Any(a => a.Id == recall.Id), "earned recall for " + scene.Id);
                }
                state = skipped;
            }
        }
        Check.That(questions > 0 && statements > 0 && details > 0 && roles.Count > 1, "varied cast encounters");
        Console.WriteLine($"Nika reflection checks across {roles.Count} viewpoints and {questions + statements + details} scenes " +
            $"({questions} questions, {statements} other quotations, {details} details).");
    }
}
