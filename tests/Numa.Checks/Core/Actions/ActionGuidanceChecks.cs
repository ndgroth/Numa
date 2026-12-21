using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ActionGuidanceChecks
{
    public static async Task RunAsync()
    {
        await CheckLettersAsync(false);
        await CheckLettersAsync(true);
        await CheckAlternativeQuestionsAsync();
        await CheckAudienceAsync();
        await CheckWaitExpressionsAsync();
        var give = new StoryAction { Id="give", Label="Hand over the letter to Ren", Aliases=["Ask Ren about the letter"] };
        var ask = new StoryAction { Id="ask", Label="Ask Ren about the blue letter" };
        var second = new StoryAction { Id="ask-other", Label="Ask Ren about the red letter" };
        Check.That(ReaderIntentions.RequestGuidance([give],"Ask Ren about the letter")?.Options.Single() == give.Label,
            "A mistaken alias cannot turn a request for information into a transfer.");
        Check.That(ReaderIntentions.RequestGuidance([ask,second],"Ask Ren about the letter")?.Options
            .SequenceEqual([ask.Label,second.Label]) == true,
            "The same listener can answer questions about two separate objects.");
        foreach (var request in new[] { "Ask Pat about the letter", "Ask Ren about the green letter",
            "Ask Ren about the letter without giving it away", "Ask Ren, Where is the letter?", "Tell Ren, “Give it away.”" })
            Check.That(ReaderIntentions.RequestGuidance([ask,second,give],request) == null,
                "A changed addressee, qualifier, restriction or quotation cannot become a different option.");
        Console.WriteLine("Passed bilingual questions, ambiguous letters, revised commands and explicit transfer consent.");
    }

    private static async Task CheckAudienceAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-audience-");
        try
        {
            var catalog = CommunicationChecks.WriteCatalog(root.FullName);
            var book = catalog.Current("landing");
            var scene = book.Scene("dock");
            using var provider = new ProviderStub();
            using var client = new HttpClient(provider);
            var (writer, menu) = ProviderStub.Services(client, false);
            var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("audience"), writer, menu);
            var run = await reader.StartAsync(book.Book.Id);
            var preview = PreviewNavigation.Open(book, book.StartReading(null));
            async Task<IReadOnlyList<string>> Options(string request)
            {
                try { await reader.CustomAsync(run.Id, run.Revision, request); }
                catch (ClarificationNeeded query)
                {
                    Check.That((await reader.GetAsync(run.Id)).Revision == run.Revision && provider.Calls == 0,
                        "A suggested line spends neither a turn nor a provider call.");
                    return query.Options;
                }
                throw new InvalidDataException("A suggested question was spoken without confirmation.");
            }
            foreach (var request in new[] { "Ask for help", "Ask about the ferry" })
            {
                var options = await Options(request);
                var targets = options.Select(label => CharacterDialogue.QuotedRequest(scene, label)?.Target).ToHashSet();
                Check.That(options.Count is >= 2 and <= StoryEngine.MaximumSuggestions &&
                    targets.Contains("echo") && targets.Contains("watch") && !targets.Contains("visitor") &&
                    !targets.Contains(null), "Only compatible, addressable listeners appear among the possible speakers.");
            }
            var line = (await Options("Ask Echo to check the door.")).Single();
            const string question = "Could you check the door?";
            Check.That(CharacterDialogue.QuotedRequest(scene, line) is { Target: "echo", Words: question },
                "The proposed request names the correct listener and preserves the task.");
            var spoken = await reader.CustomAsync(run.Id, run.Revision, line);
            var studio = await PreviewNavigation.AdvanceAsync(book, preview, null, line, () => null);
            Check.That(spoken.Revision == run.Revision + 1 && studio.State.Turns.Single().ActionId == "speak-to-character" &&
                studio.State.SceneId == preview.State.SceneId && studio.State.Facts.SequenceEqual(preview.State.Facts) &&
                studio.Moments[^1].Text == spoken.Paragraphs.Single() &&
                studio.State.CharacterMemories.Any(m => m.Kind == "heard-from" && m.CharacterId == "echo" && m.Item == question),
                "Confirming an indirect request speaks once without completing the requested task.");
            foreach (var invalid in new[] { "Ask Rei to come here", "Ask Echo to leave if the door opens",
                "Ask Echo to check the door and leave", "Ask Echo to wait unless I leave" })
            {
                try { CharacterDialogue.ClarifyIndirect(scene, invalid); }
                catch (InvalidOperationException ex) when (ex is not ClarificationNeeded) { continue; }
                throw new InvalidDataException("An unsupported indirect request became speech.");
            }
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckWaitExpressionsAsync()
    {
        var book = UnseenIntentHarbour.Edition(false);
        var edition = new PublishedBook(book, new(), "durations", new Dictionary<string, string>());
        var opening = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        foreach (var (request, minutes) in new (string, int)[]
        {
            ("Wait a quarter of an hour", 15), ("I wait for half an hour.", 30),
            ("Wait three quarters of an hour", 45), ("Wait 1 hour and 15 minutes", 75),
            ("Wait an hour and a half", 90), ("Wait two and a half hours", 150),
            ("Wait twenty-three hours and fifty-nine minutes", 1439),
            ("Wait for 1h30", 90), ("I wait 1 h 05 min.", 65), ("Wait 24h00", 1440), ("Wait 90min", 90)
        })
        {
            Check.That(PhysicalItems.WaitMinutes(request, out var inFrench) == minutes && !inFrench,
                "English wait duration for " + request);
            var next = await AdvanceWait(edition, opening, request);
            Check.That(next.State.Turns.Single().ActionId == "wait-in-place" &&
                next.State.Minute - opening.State.Minute == minutes, "One precise timed wait for " + request);
        }
        var harbour = UnseenIntentHarbour.Edition(true);
        var french = new PublishedBook(harbour, new(), "durations-fr", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(french, StoryEngine.Start(harbour));
        var available = StoryEngine.MenuPool(harbour, start.State);
        foreach (var (request, minutes) in new (string, int)[]
        {
            ("Attendre un quart d’heure", 15), ("J'attends une demi-heure.", 30),
            ("Attendez pendant trois quarts d'heure !", 45), ("Attends une heure et quart", 75),
            ("J’attends deux heures et demie", 150), ("Attendre deux heures et trois quarts", 165),
            ("Attendre 1 heure 15 minutes", 75), ("Attendre une heure et vingt et une minutes", 81),
            ("Attendre une heure trente", 90), ("Attendre 1\u202fh\u202f5\u00a0min", 65),
            ("Attends 0h05", 5), ("J’attends 1 h 30 min.", 90), ("Attends 23h59", 1439),
            ("Attendre vingt et une minutes", 21), ("J’attends quarante-cinq minutes", 45),
            ("Attendez soixante et onze minutes", 71), ("Attendre soixante-quinze minutes", 75),
            ("Attendre quatre-vingts minutes", 80), ("Attends quatre-vingt-dix-neuf minutes", 99)
        })
        {
            Check.That(PhysicalItems.WaitMinutes(request, out var inFrench) == minutes && inFrench,
                "French wait duration for " + request);
            var next = await AdvanceWait(french, start, request);
            var turn = await ReaderActions.CustomTurnAsync(french, start, available, request, () => null);
            Check.That(turn.Action is { Id: "wait-in-place" } && turn.Action.Label == $"Attendre {minutes} minutes" &&
                turn.State?.Minute == start.State.Minute + minutes && next.State.Minute == turn.State.Minute &&
                next.State.Turns.Single().ActionId == turn.Action.Id, "One French wait in reader and Studio for " + request);
        }
        foreach (var invalid in new[] { "Wait 24 hours and 1 minute", "Wait 1 hour and 60 minutes",
            "Wait half an hour unless the bell rings", "Wait half an hour and open the shutter", "Wait half an hour?",
            "Wait 1h60", "Wait 1h30 or 2h30", "Attendre 0h00", "Attends 24h01", "Attendre 1:15",
            "Attends une heure et soixante minutes", "Attendre vingt et cinq minutes", "J’attends 3 hours",
            "Attendre une demi-heure si elle arrive", "Attends 1h30 et sonne la cloche", "Attends 1h30 ?",
            "Attends trois quarts d'heure sauf si Nina revient", "Attendre 2h30\nouvrir la porte" })
            Check.That(PhysicalItems.Wait(book, opening.State, invalid) == null, "Do not shorten or guess a wait for " + invalid);
        Console.WriteLine("Passed bilingual duration, compact hour, French fraction and compound number waits.");

        static async Task<SavedRun> AdvanceWait(PublishedBook edition, SavedRun start, string request)
        {
            try { return await PreviewNavigation.AdvanceAsync(edition, start, null, request, () => null); }
            catch (InvalidOperationException failure) { throw new InvalidDataException("Unable to wait for " + request, failure); }
        }
    }

    private static async Task CheckAlternativeQuestionsAsync()
    {
        var book = UnseenIntentHarbour.Edition(false);
        var edition = new PublishedBook(book, new(), "questions", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        var before = JsonSerializer.SerializeToUtf8Bytes(start);
        foreach (var (request, expected) in new (string, string[])[]
        {
            ("Which letter should I read, the captain's or the pilot's?", ["pilot", "captain"]),
            ("I read one of the letters.", ["pilot", "captain"]),
            ("Should I follow Nina or Ada?", ["follow-ada", "follow-nina"]),
            ("Follow one of them.", ["follow-ada", "follow-nina"]),
            ("I want to examine it.", ["seal", "compass", "ticket"])
        })
        {
            try
            {
                await PreviewNavigation.AdvanceAsync(edition, start, null, request, () => null);
                throw new InvalidDataException("A question selected an alternative.");
            }
            catch (ClarificationNeeded question)
            {
                var ids = question.Options.Select(label => StoryEngine.MatchAction(book.Scenes[0].Actions, label)).ToHashSet();
                Check.That(ids.SetEquals(expected) && before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),
                    $"Only eligible alternatives appear without committing a turn for {request}");
            }
        }
        var visible = book.Scenes[0].Actions.Where(a => a.Id != "follow-nina").ToArray();
        ReaderIntentions.CheckReferences(book.Scenes[0], start.State, visible, "Should I follow Ada or Nina?");
        ReaderIntentions.CheckReferences(book.Scenes[0], start.State, visible, "I read one of the letters unless she objects.");
        var held = await PreviewNavigation.AdvanceAsync(edition, start, null, "Pick up the ribbon from the desk", () => null);
        foreach (var request in new[] { "Give her the ribbon.", "Hand the ribbon to them." })
        {
            var snapshot = JsonSerializer.SerializeToUtf8Bytes(held);
            try
            {
                await PreviewNavigation.AdvanceAsync(edition, held, null, request, () => null);
                throw new InvalidDataException("A pronoun alone chose a recipient.");
            }
            catch (ClarificationNeeded query)
            {
                Check.That(query.Options.ToHashSet().SetEquals(["Give the ribbon to Ada", "Give the ribbon to Nina"]) &&
                    snapshot.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(held)),
                    "A recipient question offers only available transfers and keeps the item with its owner.");
                var gift = await PreviewNavigation.AdvanceAsync(edition, held, null,
                    query.Options.Single(label => label.EndsWith("Nina", StringComparison.Ordinal)), () => null);
                Check.That(gift.State.PersonalItems.Single().HolderId == "nina", "Selecting a recipient transfers the right item.");
            }
        }
        ReaderIntentions.CheckReferences(book.Scenes[0], held.State, StoryEngine.MenuPool(book, held.State),
            "Give her the ribbon if she asks.");
        try
        {
            await PreviewNavigation.AdvanceAsync(edition, held, null, "Put the ribbon away", () => null);
            throw new InvalidDataException("A storage request chose a container without asking.");
        }
        catch (ClarificationNeeded query)
        {
            Check.That(query.Options.Count == 2 && held.State.PersonalItems.Single().Container == null,
                "Only the owner can select where to put away a held item.");
            foreach (var name in new[] { "bag", "pocket" })
            {
                var label = query.Options.Single(s => s.EndsWith(name, StringComparison.Ordinal));
                var stored = await PreviewNavigation.AdvanceAsync(edition, held, null, label, () => null);
                Check.That(stored.State.PersonalItems.Single().Container == name, "A confirmed storage choice is usable.");
            }
        }
    }

    private static async Task CheckLettersAsync(bool french)
    {
        string L(string english,string translated) => french ? translated : english;
        var book = IntentCorpus.Edition(french);
        var scene = book.Scenes[0];
        scene.People.Add(new() { Id="ren", Name="Ren" });
        scene.Possessions.Add(new("blue",L("blue letter","lettre bleue"),scene.ViewpointId));
        scene.Possessions.Add(new("red",L("red letter","lettre rouge"),scene.ViewpointId));
        scene.Possessions.Add(new("hidden",L("private letter","lettre privée"),"ren"));
        var read = new StoryAction { Id="read-red", Label=L("Read the red letter","Lire la lettre rouge"),
            Passage=L("I read the date.","Je lis la date.") };
        scene.Actions.Add(read);
        var edition = new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var before = JsonSerializer.SerializeToUtf8Bytes(start);
        var unnamed = ReaderIntentions.Capture(scene,start.State,StoryEngine.Available(book,start.State),
            L("Ask about the letter.","Parler de la lettre."));
        Check.That(unnamed is { Target:null, TargetId:null } && unnamed.Purpose == L("about the letter","de la lettre"),
            "The topic cannot be used as the name of an omitted listener.");
        async Task<ClarificationNeeded> Clarify(string input)
        {
            try
            {
                await PreviewNavigation.AdvanceAsync(edition,start,null,input,() =>
                    throw new InvalidDataException("A local clarification requested a writer."));
                throw new InvalidDataException("A clarification executed an action: " + input);
            }
            catch (ClarificationNeeded result)
            {
                Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),
                    "Dismissing a question keeps the clock, history and custody intact.");
                return result;
            }
        }

        var which = await Clarify(L("Hand the letter to Ren.","Donner la lettre à Ren."));
        Check.That(which.Message.Contains(L("Which letter","quelle lettre")) && which.Options.Count == 2 && which.Options.All(label =>
            label.Contains(L("blue letter","lettre bleue")) || label.Contains(L("red letter","lettre rouge"))),
            "Two held letters are distinguishable. A third letter outside the viewpoint's custody is not offered.");
        var about = await Clarify(L("Ask Ren about the blue letter.","Parler à Ren de la lettre bleue."));
        Check.That(about.Options.Single() == which.Options.Single(label => label.Contains(L("blue letter","lettre bleue"))) &&
            about.Message.Contains(L("hand","remettre"),StringComparison.Ordinal),
            "The reader can see the difference between asking about an item and handing it over.");
        var possible = await Clarify(L("Can I read the red letter?","Puis-je lire la lettre rouge ?"));
        Check.That(possible.Options.Single() == read.Label && possible.Message.Contains(L("available","possible")),
            "A question about a possible action is not consent.");
        var revision = await PreviewNavigation.AdvanceAsync(edition,start,null,read.Label,() => null);
        Check.That(revision.State.Turns.Single().ActionId == read.Id &&
            revision.State.PersonalItems.SequenceEqual(start.State.PersonalItems),
            "Only the revised action runs and the reader keeps both letters.");
        var approved = await PreviewNavigation.AdvanceAsync(edition,start,null,about.Options.Single(),() => null);
        Check.That(approved.State.Revision == 1 &&
            approved.State.PersonalItems.Single(i => i.SourceId == "blue").HolderId == "ren" &&
            approved.State.PersonalItems.Single(i => i.SourceId == "red").HolderId == scene.ViewpointId &&
            before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),
            "Explicit consent transfers exactly the named letter on the approved branch.");
    }
}
