using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class NarrativeRecoveryChecks
{
    private const string Owner = "reader-a";
    private const string Motive = "Lin had meant to keep the missing coin.";
    private const string Draft = "The latch rose under my thumb.";

    internal static async Task RunAsync()
    {
        var harbour = Harbour();
        await CheckFailuresAsync(harbour);
        await CheckOptionalRequestsAsync();
        await CheckClockAsync();
        await CheckQuotationAsync();
        await CheckRepliesAsync(harbour);
        await CheckIdentityMemoryAsync(harbour);
        await CheckReplyLoopsAsync(harbour);
        await CheckSideSceneAsync(harbour);
        await CheckPaidReplayAsync(new BookCatalog(Program.Fixture()));
        await CheckLinkedReturnAsync(new BookCatalog(Program.LatestBookPath(Program.NikaId)));
        Console.WriteLine("Passed bounded narration, speaker reactions, private motives, timeouts, paid replay and linked chapter recovery.");
    }

    private static PublishedBook Harbour(string outcome = "I raised the latch.")
    {
        var harbour = WritingQualityChecks.Edition(25, outcome);
        harbour.Book.Characters.Add(new() { Id = "lin", Name = "Lin", ViewpointTraits = [Motive] });
        var pier = harbour.Scene("pier");
        pier.People.AddRange([
            new() { Id = "lin", Name = "Lin", CanConverse = true, SubjectName = "Jo", SpeechCue = "Short, wary answers." },
            new() { Id = "rae", Name = "Rae", CanConverse = true, SubjectName = "Jo", SpeechCue = "An easy, unhurried voice." }
        ]);
        harbour.Book.Validate();
        return harbour;
    }

    private sealed class Script(Func<StoryTask, JsonElement, JsonElement> respond) : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            Check.That(++Calls <= 4 && !data.ToString().Contains(Motive, StringComparison.Ordinal) &&
                !instruction.Contains(Motive, StringComparison.Ordinal) &&
                !data.ToString().Contains("A sail appeared in the channel.", StringComparison.Ordinal),
                "private motives, rejected disclosures and the next scene stay outside all prompts");
            return Task.FromResult<JsonElement?>(respond(task, data));
        }
    }

    private static async Task CheckFailuresAsync(PublishedBook book)
    {
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        async Task Fallback(Script script, string stage, string reason, int calls)
        {
            var decisions = new List<WritingDiagnostic>();
            var writer = new StoryWriter(script, diagnostics: decisions.Add);
            var result = await PreviewNavigation.AdvanceAsync(book, start, null, "Raise the latch", () => writer);
            var last = result.Moments[^1];
            Check.That(last.Source == "authored" && last.Text == "I raised the latch.\n\n" + book.Scene("channel").Passage &&
                result.State.Turns.Single().Passage == "I raised the latch." && script.Calls == calls &&
                decisions.Single(d => d.Final) == new WritingDiagnostic(1, stage, reason, true),
                $"a {stage} {reason} commits one prepared result and stops before another request");
        }

        await Fallback(new((_, _) => JsonSerializer.SerializeToElement(new { passage = Draft + " " + Motive })),
            "compose", "disclosure", 1);
        await Fallback(new((_, _) => throw new TimeoutException()), "compose", "no-response", 1);
        await Fallback(new((task, _) => task == StoryTask.Prose
            ? JsonSerializer.SerializeToElement(new { passage = Draft }) : throw new TaskCanceledException()),
            "review", "no-response", 2);
    }

    private static async Task CheckOptionalRequestsAsync()
    {
        var pier = new Scene
        {
            Id = "pier", Title = "Early", Location = "The pier", ViewpointName = "Jo",
            Passage = "My thumb rested on the latch.", World = new() { Senses = ["sight", "hearing"] },
            Actions = [
                new() { Id = "raise", Label = "Raise the latch", Passage = "I raised the latch.", To = "end" },
                new() { Id = "wait", Label = "Wait a moment", Passage = "I waited." }
            ]
        };
        var edition = new BookEdition
        {
            Id = "latch", FormatVersion = 25, Edition = "1.0", Title = "The pier", Author = "Writer",
            Description = "A day at the quay.", StartScene = pier.Id, Cover = "cover.png", IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "First person", Tense = "Past", Tone = "Measured",
                PickupTemplate = "I took {item}. " + Motive },
            Scenes = [pier, new() { Id = "end", Title = "Home", Location = "Home", Passage = "I left.", Ending = true }]
        };
        var book = new PublishedBook(edition, new WorldGuide(), "test", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        var timeout = new Script((task, data) =>
        {
            Check.That(task == StoryTask.Reasoning, "an unverified request cannot proceed to prose");
            if (data.TryGetProperty("item", out _))
                Check.That(data.GetProperty("style").GetProperty("tone").GetString() == "Measured" &&
                    !data.GetProperty("style").TryGetProperty("pickupTemplate", out _),
                    "the pickup prompt receives the public style without outcome templates");
            throw new TimeoutException();
        });
        var writer = new StoryWriter(timeout);
        Check.That(await writer.InterpretAsync(pier, pier.Actions, "Lift it") is null &&
            !await writer.IsPlausiblePickupAsync(book, start.State, new("pebble", null)) &&
            await writer.ImagineDetourAsync(book, start, "Look at the latch") is null &&
            timeout.Calls == 3 && start.State.Revision == 0,
            "a timeout cannot authorize a choice, an object or a side scene");

        foreach (var review in new[] { false, true })
        {
            var study = new Script((task, data) => review && !data.TryGetProperty("inference", out _)
                ? JsonSerializer.SerializeToElement(new { evidence = "latch", inference = "It might feel cool." })
                : throw new TaskCanceledException());
            var result = await ReaderActions.CustomTurnAsync(book, start, pier.Actions, "study:latch", () => new StoryWriter(study));
            Check.That(study.Calls == (review ? 2 : 1) &&
                result.State?.Studies.Single() is { Interpretation: null, Evidence: var excerpt } && excerpt == pier.Passage,
                "a study timeout at either stage retains the exact visible excerpt alone");
        }

        var state = StoryEngine.Apply(edition, start.State, "wait");
        var local = MenuComposer.Local(book, state);
        const string request = "Wait a moment";
        const string valid = """{"choices":["choice-2","choice-1"]}""";
        var reordered = new Script((_, _) => JsonSerializer.Deserialize<JsonElement>(valid));
        Check.That((await new MenuComposer(reordered).GenerateAsync(book, state, request)).Select(c => c.Id)
            .SequenceEqual(["wait", "raise"]) && local[0].Id == "raise", "a valid response can reorder eligible actions");
        foreach (var malformed in new string?[] { null, "[]", """{"choices":["choice-2","choice-1"],"extra":1}""" })
        {
            var script = new Script((_, _) => malformed == null ? throw new TimeoutException() :
                JsonSerializer.Deserialize<JsonElement>(malformed));
            var menu = await new MenuComposer(script).GenerateAsync(book, state, request);
            Check.That(script.Calls == 1 && menu.SequenceEqual(local), "a timeout or malformed menu uses local choices in order");
        }
        var cancelled = new Script((_, _) => throw new OperationCanceledException(new CancellationToken(canceled: true)));
        await Check.ThrowsAsync<OperationCanceledException>(() => new MenuComposer(cancelled).GenerateAsync(book, state, request),
            "explicit cancellation must interrupt menu composition");
        await Check.ThrowsAsync<OperationCanceledException>(() => new StoryWriter(cancelled).InterpretAsync(pier, pier.Actions, request),
            "explicit cancellation must interrupt interpretation");
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            ReaderActions.CustomTurnAsync(book, start, pier.Actions, "study:latch", () => new StoryWriter(cancelled)),
            "explicit cancellation must interrupt a study before recording evidence");
    }

    private static async Task CheckClockAsync()
    {
        const string timed = "I raised the latch at 8:17.";
        const string drift = "At 8:19 my thumb lifted the latch.";
        var book = WritingQualityChecks.Edition(25, timed);
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        var decisions = new List<WritingDiagnostic>();
        var script = new Script((task, _) => task == StoryTask.Prose
            ? JsonSerializer.SerializeToElement(new { passage = drift }) : WritingQualityChecks.Approval);
        var writer = new StoryWriter(script, diagnostics: decisions.Add);
        var result = await PreviewNavigation.AdvanceAsync(book, start, null, "Raise the latch", () => writer);
        Check.That(result.Moments[^1].Source == "authored" && result.State.Turns.Single().Passage == timed &&
            result.Moments[^1].Text == timed + "\n\n" + book.Scene("channel").Passage && script.Calls == 3 &&
            decisions.SequenceEqual([new WritingDiagnostic(1, "review", "outcome", false),
                new WritingDiagnostic(2, "compose", "unchanged-repair", true)]),
            "a positive review cannot move a fixed event, and an unchanged repair needs no second review");
    }

    private static async Task CheckQuotationAsync()
    {
        var book = Harbour("Lin said, “Wait.”");
        var scene = book.Scene("pier");
        var decisions = new List<WritingDiagnostic>();
        var script = new Script((task, data) =>
        {
            Check.That(task == StoryTask.Prose && data.GetProperty("previous").GetString() == scene.Passage &&
                data.GetProperty("fixedQuotes")[0].GetProperty("speaker").GetString() == "Lin",
                "the resolved speaker and visible passage take precedence over a caller's unverified sample");
            var passage = decisions.Count == 0 ? "Rae said, “Wait.”" : "Lin said, “Go.”";
            return JsonSerializer.SerializeToElement(new { passage });
        });
        var writer = new StoryWriter(script, diagnostics: decisions.Add);
        var result = await writer.NarrateAsync(book, book.StartReading(null), scene.Actions.Single(), Motive, Motive);
        Check.That(result is null && script.Calls == 2 &&
            decisions.SequenceEqual([new WritingDiagnostic(1, "compose", "speech", false),
                new WritingDiagnostic(2, "compose", "speech", true)]),
            "neither the speaker nor the words of a fixed line may change, even without speech metadata");
    }

    private static async Task CheckRepliesAsync(PublishedBook book)
    {
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        const string question = "Shall I lift it?";
        foreach (var (id, line) in new[] { ("lin", "Wait."), ("rae", "Go on, Jo. Take as long as you like.") })
        {
            var partner = book.Scene("pier").People.Single(p => p.Id == id);
            var script = new Script((task, data) =>
            {
                Check.That(data.GetProperty("addressee").GetString() == partner.Name &&
                    data.GetProperty("words").GetString() == question, "the reply addresses the resolved exchange");
                if (task == StoryTask.Prose)
                {
                    Check.That(data.GetProperty("speechCue").GetString() == partner.SpeechCue &&
                        data.TryGetProperty("delivery", out _), "the speaker's audible register guides the reply");
                    return JsonSerializer.SerializeToElement(new { reply = line });
                }
                Check.That(data.GetProperty("proposedReply").GetString() == line, "review the exact spoken reply");
                return JsonSerializer.SerializeToElement(new { approved = true });
            });
            var spoken = await ReaderActions.SpeakAsync(book, start, id, question, () => new StoryWriter(script));
            var speech = spoken.Action.Speech;
            Check.That(script.Calls == 2 && speech.Count == 2 && speech[0].CharacterId == book.Scene("pier").ViewpointId &&
                speech[1].CharacterId == id && spoken.Action.Passage.Substring(speech[1].Start + 1, speech[1].Length - 2) == line &&
                spoken.State.Turns.Single().Passage == spoken.Action.Passage,
                "a reviewed reaction keeps the reader's speech, the chosen speaker and a single turn");
        }
    }

    private static async Task CheckIdentityMemoryAsync(PublishedBook book)
    {
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        var scene = book.Scene(start.State.SceneId);
        const string old = "The berth was cobalt.";
        const string current = "The latch is here.";
        var first = await PreviewNavigation.AdvanceAsync(book, start, null, old, () => null, "lin");
        foreach (var (observer, subject) in new[] { (scene.ViewpointId, "lin"), ("lin", scene.ViewpointId) })
        {
            var change = new CharacterExperience(first.State.Revision, first.State.Minute, scene.Id, observer,
                subject, "identity", "mistaken", "The visitor") { SubjectId = subject };
            var hidden = first with { State = first.State with { ExperienceHistory = [change] } };
            var second = await PreviewNavigation.AdvanceAsync(book, hidden, null, current, () => null, "lin");
            var save = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(second))!;
            var script = new Script((task, data) =>
            {
                var shared = data.GetProperty("sharedMemories").ToString();
                Check.That(shared.Contains(current) && !data.ToString().Contains("cobalt"),
                    "the writer and reviewer share only speech since the last change of identity");
                return task == StoryTask.Prose ? JsonSerializer.SerializeToElement(new { reply = "I see." }) :
                    JsonSerializer.SerializeToElement(new { approved = true });
            });
            var turn = await ReaderActions.SpeakAsync(book, save, "lin", "Can you see it?", () => new StoryWriter(script));
            Check.That(script.Calls == 2 && turn.Action.Speech.Count == 2 &&
                CharacterRecall.For(scene.At(save.State), save.State, "cobalt").Any(line => line.Contains(old)),
                "a mistaken identity allows new dialogue without erasing a personal memory");
            var known = save.State with { ExperienceHistory = [change, change with
                { Revision = save.State.Revision, State = "recognized", Detail = subject == "lin" ? "Lin" : "Jo" }] };
            Check.That(CharacterRecall.For(scene.At(known), known, "cobalt", "lin").Any(line => line.Contains(old)),
                "recognition restores the earlier shared conversation");
        }
    }

    private static async Task CheckReplyLoopsAsync(PublishedBook book)
    {
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        foreach (var (original, listener, request, answer, accepted) in new[]
        {
            ("I already told you.", "lin", "Where is the latch?", "I ALREADY told you!", false),
            ("I already told you.", "lin", "Could you say that again?", "I already told you.", true),
            ("I already told you.", "rae", "Where is the latch?", "I already told you.", true),
            ("No.", "lin", "May I wait?", "No.", true)
        })
        {
            var previous = CharacterDialogue.Speak(book.Book, start.State, "lin", "Who was here?", original);
            var script = new Script((task, _) => task == StoryTask.Prose
                ? JsonSerializer.SerializeToElement(new { reply = answer })
                : JsonSerializer.SerializeToElement(new { approved = true }));
            var turn = await ReaderActions.SpeakAsync(book, start with { State = previous.State }, listener, request,
                () => new StoryWriter(script));
            Check.That(script.Calls == (accepted ? 2 : 1) && turn.Action.Speech.Count == (accepted ? 2 : 1) &&
                turn.State.Revision == previous.State.Revision + 1 && turn.Action.Passage.Contains(request) &&
                turn.State.CharacterMemories.Any(m => m.Revision == turn.State.Revision &&
                    m.Kind == "heard-from" && m.CharacterId == listener && m.Item == request),
                "a repeated reply to a new question stops before paid review and preserves the reader's own words");
        }
    }

    private static async Task CheckSideSceneAsync(PublishedBook book)
    {
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        const string passage = "Under my thumb the iron was smooth. At the edges I could see a fine line of rust.";
        const string outcome = "The line tapered to a point.";
        var script = new Script((task, data) =>
        {
            var context = task == StoryTask.Prose ? data : data.GetProperty("context");
            Check.That(context.GetProperty("transition").GetString() == "side-scene" &&
                context.TryGetProperty("localStyle", out _) && context.TryGetProperty("rhythm", out _),
                "draft and review share the current voice and a local return point");
            if (task == StoryTask.Prose)
                return JsonSerializer.SerializeToElement(new
                {
                    accepted = true, title = "The edge of the latch", location = "The pier", passage,
                    objectChanges = Array.Empty<string>(), choices = new[] { new { label = "Follow the line with my eyes", outcome } }
                });
            Check.That(data.GetProperty("passage").GetString() == passage &&
                data.GetProperty("choices")[0].GetProperty("outcome").GetString() == outcome,
                "review both the side scene and its follow-up before showing the choice");
            return JsonSerializer.SerializeToElement(new { opening = true, choices = new[] { true } });
        });
        var side = await new StoryWriter(script).ImagineDetourAsync(book, start, "Look closely at the latch");
        Check.That(script.Calls == 2 && side?.Passage == passage && side.Choices.Single().Outcome == outcome &&
            start.State.Turns.Count == 0, "an optional side scene leaves the actual decision open");
    }

    // Let the production adapter make and settle reservations against an in-memory balance.
    private sealed class Balance(Guid submission) : IAiCreditStore, IAsyncDisposable
    {
        private Guid? pending;
        private int reserved;
        public int Settlements { get; private set; }
        public int Charged { get; private set; }
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner, Guid operation) =>
            Task.FromResult<IAsyncDisposable?>(this);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<Guid?> ReserveAiCreditsAsync(string owner, Guid operation, int maximumCents, int reservationCents,
            CancellationToken token)
        {
            Check.That(owner == Owner && operation == submission && maximumCents == AiCreditAccess.PromptLimitCents &&
                pending is null && reservationCents > 0 && Charged + reservationCents <= maximumCents,
                "repairs share one prompt allowance and settle before the next request");
            reserved = reservationCents;
            pending = Guid.NewGuid();
            return Task.FromResult(pending);
        }
        public Task SettleAiCreditsAsync(Guid reservation, int chargedCents, string? generationId, decimal? providerCostUsd)
        {
            Check.That(reservation == pending && chargedCents <= reserved && chargedCents > 0 && providerCostUsd == .001m,
                "the actual response cost settles once against its own reservation");
            Charged += chargedCents;
            Settlements++;
            pending = null;
            return Task.CompletedTask;
        }
    }

    private static async Task CheckPaidReplayAsync(BookCatalog catalog)
    {
        var book = catalog.Current("station-at-dawn");
        var action = book.Scene("flight-deck").Actions.Single(a => a.Id == "approach");
        var arrival = book.Scene("docked").Passage;
        const string prose = "I ease the ship closer to the station.";
        const string confession = "Chen said, “I sabotaged the receiver.”";
        const string strained = "How gloriously I sweep the ship towards the station!";
        foreach (var (first, second, calls, accepted) in new[]
        {
            (prose, prose, 2, true),
            (confession, prose, 3, true),
            (strained, strained, 4, false)
        })
        {
            var store = new MemoryStore();
            await store.GrantBookAsync(Owner, book.Book.Id, default);
            var token = Guid.NewGuid();
            var balance = new Balance(token);
            var access = new AiCreditAccess(balance);
            using var provider = new ProviderStub { Usage = new { cost = .001m } };
            using var http = new HttpClient(provider);
            ReaderLibrary Reader()
            {
                var (writer, menus) = ProviderStub.Services(http, true, access, balance);
                return new(catalog, store, new TestIdentity(Owner, registered: true), writer, menus, access);
            }
            int drafts = 0, reviews = 0;
            string? resolution = null;
            provider.Reply = (prompt, input) =>
            {
                Check.That(!input.ToString().Contains(arrival, StringComparison.Ordinal) &&
                    !input.ToString().Contains("sabotaged", StringComparison.Ordinal) &&
                    !prompt.Contains("sabotaged", StringComparison.Ordinal),
                    "the next scene and an invented confession never reach a reviewer or a repair");
                if (input.TryGetProperty("approvedOutcome", out var outcome))
                {
                    resolution ??= input.GetRawText();
                    Check.That(++drafts <= 2 && provider.LastMaxTokens is >= 420 and <= 1800 &&
                        outcome.GetString() == action.Passage && input.GetRawText() == resolution &&
                        input.GetProperty("previous").GetString() == book.Scene("flight-deck").Passage &&
                        input.GetProperty("currentPublishedPassage").ValueKind == JsonValueKind.Null &&
                        input.GetProperty("transition").GetString() == "departure" &&
                        input.GetProperty("fixedQuotes").GetArrayLength() == 0 && input.TryGetProperty("localStyle", out _),
                        "each draft uses the same resolved action and exactly one copy of the visible opening");
                    return JsonSerializer.Serialize(new { passage = drafts == 1 ? first : second });
                }
                Check.That(++reviews <= 2 && provider.LastMaxTokens == 350 &&
                    input.GetProperty("resolution").GetRawText() == resolution &&
                    input.GetProperty("candidatePassage").GetString() == (accepted ? prose : strained),
                    "the independent review is bounded and sees exactly the candidate and original evidence");
                return accepted ? WritingQualityChecks.Literary :
                    WritingQualityChecks.Literary.Replace("\"voice\":true", "\"voice\":false", StringComparison.Ordinal);
            };
            var reader = Reader();
            var start = await reader.StartAsync(book.Book.Id);
            Task<ReadingView> Submit(ReaderLibrary service) =>
                service.CustomAsync(start.Id, start.Revision, action.Label, token, paidAi: true);
            var result = await Submit(reader);
            var expected = (accepted ? prose : action.Passage) + "\n\n" + arrival;
            var saved = (await store.GetAsync(Owner, start.Id)).Save;
            Check.That(saved.State.Turns.Single().Passage == action.Passage && saved.Moments[^1].Text == expected &&
                saved.Moments[^1].Source == (accepted ? "ai" : "authored") && provider.Calls == calls &&
                balance.Settlements == calls && balance.Charged == calls && access.Current is null,
                "accepted wording or the exact fallback is saved separately from the fixed action and arrival");
            var cold = Reader();
            var reopened = await cold.GetAsync(start.Id);
            var retry = await Submit(cold);
            Check.That(new[] { result, reopened, retry }.All(v => v.Revision == 1 && v.History[^1].Text == expected) &&
                provider.Calls == calls && balance.Settlements == calls && balance.Charged == calls,
                "a fresh reader and a repeated submission return the original prose without another call or charge");
        }
    }

    private static async Task CheckLinkedReturnAsync(BookCatalog catalog)
    {
        var book = catalog.Current(Program.NikaId);
        var store = new MemoryStore();
        var provider = new Script((_, _) => throw new InvalidOperationException("A saved return must stay local."));
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(Owner, registered: true),
            new StoryWriter(provider), new MenuComposer(provider));
        var picker = await reader.StartAsync(book.Book.Id);
        var role = picker.Personas.Single(p => p.Name == "Karla");
        var selected = await reader.ChoosePersonaAsync(picker.Id, picker.Revision, role.ActionId, picker.SubmissionId);
        var row = await store.GetAsync(Owner, selected.Id);
        var source = row.Save.Moments[^1];
        Check.That(source.Narration is not null && source.SourceOffset is > 0,
            "the trial begins inside a linked chapter, after the viewpoint's opening cut");
        var side = new ReaderDetour("A pause", source.Location, "One breath, then another.",
            [new("Count the seconds", "Three seconds went by.")]);
        var visit = await ReaderDetours.RecordAsync(row.Save, book, (b, r) => Task.FromResult(MenuComposer.Local(b, r)),
            side, side.Title, side.Passage, "Pause for a breath", false);
        var stored = await store.WriteAsync(Owner, book, visit, row.Revision);
        var away = await reader.GetAsync(selected.Id);
        Check.That(away.History[^1].Text == side.Passage && away.Revision == stored.Revision,
            "the saved side scene resumes at its own prose");
        var returned = await reader.CustomAsync(away.Id, away.Revision, "return to the story", away.SubmissionId);
        var restored = (await store.GetAsync(Owner, away.Id)).Save.Moments[^1];
        var reopened = await reader.GetAsync(away.Id);
        Check.That(provider.Calls == 0 && restored.Detour is null && restored.Narration == source.Narration &&
            restored.SourceOffset == source.SourceOffset && restored.Text == source.Text &&
            reopened.Passage.SequenceEqual(selected.Passage) && reopened.Insets.SequenceEqual(selected.Insets) &&
            returned.Minute == selected.Minute && returned.ViewpointId == selected.ViewpointId,
            "returning preserves the exact authorized excerpt, speech, inset anchors, viewpoint and chapter time");
    }
}
