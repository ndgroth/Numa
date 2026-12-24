using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class EvidenceChecks
{
    private const string Mark = "The berth is four.";
    private const string Topic = "the berth";
    private const string Claim = "The berth is seven.";

    private static BookEdition Fixture(int format = 16) => new()
    {
        Id = "berth", FormatVersion = format, Edition = "1.0", Title = "The boarding card", Author = "Writer",
        Description = "A passenger and two clerks.", StartScene = "office", Cover = "cover.png",
        NarrativeStyle = new() { Perspective = "First person", Tense = "Past", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Facts = [new() { Id = "actual", Kind = "knowledge", Label = "Kit knows to board at berth four.", ReaderVisible = true }],
        Scenes = [
            new()
            {
                Id = "office", Title = "Office", Location = "Quay", PlaceId = "pier", ViewpointName = "Kit",
                Passage = "The card reads as follows. " + Mark, Surfaces = ["shelf"],
                People = [new() { Id = "ren", Name = "Ren", CanConverse = true },
                    new() { Id = "sky", Name = "Sky", CanConverse = true },
                    new() { Id = "deaf", Name = "Lou", HearsSpeech = true }],
                World = new() { WitnessSenses = new Dictionary<string, IReadOnlyList<string>> { ["deaf"] = ["sight"] } },
                Actions = [
                    new() { Id = "read", Label = "Read the card", Passage = "I read the card.", Add = ["actual"],
                        Document = new("original", "card", "read the card") { Name = "Boarding card", Topic = Topic, Text = Mark } },
                    new() { Id = "copy", Label = "Copy the card", Passage = "I take a photograph.",
                        Document = new("copy", "photo", "take a photograph") { SourceId = "card", Name = "Photograph" } },
                    new() { Id = "share", Label = "Send the photograph", Passage = "I send the file.",
                        Document = new("send", "file", "send the file") { SourceId = "photo", RecipientId = "ren", Name = "File" } },
                    new() { Id = "erase", Label = "Delete the photograph", Passage = "I remove my photograph.",
                        Document = new("delete", "photo", "remove my photograph") },
                    new() { Id = "conceal", Label = "Hide the card", Passage = "I slip it under the shelf.",
                        Document = new("hide", "card", "under the shelf") { Surface = "shelf" } },
                    new() { Id = "first", Label = "Tell Ren seven", Passage = "“" + Claim + "”",
                        Account = new("protagonist", Topic, Claim, "cover") { HeardBy = ["ren"], TruthFact = "actual" } },
                    new() { Id = "second", Label = "Tell Sky nine", Passage = "“The berth is nine.”",
                        Account = new("protagonist", Topic, "The berth is nine.", "cover") { HeardBy = ["sky"], TruthFact = "actual" } },
                    new() { Id = "stall", Label = "Take time to reconcile the stories", Minutes = 5, Passage = "I ask for time.",
                        DisclosureRequires = new(Topic, "maintaining") { SubjectId = "ren", MinimumCost = 2 } },
                    new() { Id = "follow", Label = "Follow Ren", Passage = "Ren takes over.", To = "counter" }
                ]
            },
            new()
            {
                Id = "counter", Title = "Counter", Location = "Quay", PlaceId = "pier", Surfaces = ["shelf"],
                ViewpointName = "Ren", ViewpointId = "ren", Passage = "I open the file and look at the shelf.",
                People = [new() { Id = "protagonist", Name = "Kit", CanConverse = true }],
                Actions = [
                    new() { Id = "check", Label = "Check the file", Passage = "I read the file.",
                        Document = new("verify", "file", "read the file") },
                    new() { Id = "find", Label = "Check beneath the shelf", Passage = "I reach under the shelf.",
                        Document = new("find", "card", "under the shelf") { Surface = "shelf", Found = "A card comes loose." } },
                    new() { Id = "object", Label = "Challenge the account", Passage = "I ask about the discrepancy.",
                        DisclosureRequires = new(Topic, "disputed") { SubjectId = "protagonist", Text = Claim } },
                    new() { Id = "wait", Label = "Stay here", Passage = "I wait." }
                ]
            }
        ]
    };

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(() => Fixture(15).Validate(), "evidence additions require format 16");
        var bad = Fixture();
        bad.Scenes[0].Actions.Add(new() { Id = "forge", Label = "Forge a card", Passage = "I fake a copy.",
            Document = new("copy", "forgery", "fake a copy") { Name = "Forgery", SourceId = "photo", Text = Claim } });
        Check.Throws<BookValidationException>(bad.Validate, "a transcript cannot introduce unsupported words");
        var book = Fixture();
        var published = new PublishedBook(book, new(), "checks", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(published, StoryEngine.Start(book));
        Task<SavedRun> Submit(SavedRun parent, string input) =>
            PreviewNavigation.AdvanceAsync(published, parent, null, input, () => null);
        bool Offered(SavedRun run, string id) => StoryEngine.Available(book, run.State).Any(a => a.Id == id);
        static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(run))!;
        var prepared = await Submit(await Submit(start, "Read the card"), "Copy the card");
        var claim = await Submit(prepared, "Tell Ren seven");
        var complicated = await Submit(Reload(claim), "Tell Sky nine");
        Check.That(!Offered(start, "first") && !Offered(claim, "stall") && Offered(complicated, "stall") &&
            SocialDynamics.Expects(complicated.State, "protagonist", new("ren", Topic, Claim) { Aspect = "heard" }) &&
            !SocialDynamics.Expects(complicated.State, "protagonist", new("sky", Topic, Claim) { Aspect = "heard" }) &&
            complicated.State.CharacterMemories.All(m => m.CharacterId != "deaf") &&
            complicated.State.CharacterMemories.All(m => m.CharacterId != "sky" || m.Item != Claim) &&
            complicated.State.CharacterMemories.All(m => m.CharacterId != "ren" || !m.Item.Contains("nine")),
            "a known truth anchors two separate accounts, with a consequence for sustaining both");
        var sent = await Submit(complicated, "Send the photograph");
        var deleted = Reload(await Submit(sent, "Delete the photograph"));
        var hidden = await Submit(deleted, "Hide the card");
        var visit = await Submit(hidden, "Follow Ren");
        var untouched = await Submit(deleted, "Follow Ren");
        var told = PerspectiveTimeline.For(published,Reload(complicated));
        var heard = PerspectiveTimeline.For(published,Reload(visit));
        Check.That(told.Any(n => n is { Kind:"pretends", Other:"Ren", Text:Claim, Current:true }) &&
            told.Any(n => n is { Kind:"pretends", Other:"Sky", Text:"The berth is nine.", Current:true }) &&
            heard.Any(n => n is { Kind:"heard", Other:"Kit", Text:Claim }) &&
            heard.All(n => n.Kind != "pretends" && n.Text != Mark && !n.Text.Contains("nine")),
            "only the speaker sees both cover stories, the listener has one report without the truth flag");
        Check.That(StoryEngine.Available(book, visit.State).Select(a => a.Label)
            .SequenceEqual(StoryEngine.Available(book, untouched.State).Select(a => a.Label)) &&
            !Offered(visit, "object") && !EvidenceHistory.Visible(book, book.Scenes[1], visit.State).Any(x => x.Contains(Mark)),
            "a secret placement and the contents of an unread copy stay private");
        var found = await Submit(visit, "Check beneath the shelf");
        var absent = await Submit(untouched, "Check beneath the shelf");
        Check.That(found.Moments[^1].Text.Contains("card comes loose") && !absent.Moments[^1].Text.Contains("card comes loose"),
            "the same neutral inspection yields evidence only in the branch containing the document");
        var asked = await Submit(visit, "Ask Kit about the berth");
        Check.That(asked.Moments[^1].Text.Contains(Claim) && !asked.Moments[^1].Text.Contains("nine"),
            "an ordinary question preserves the account given to this listener");
        var checkedFile = await Submit(asked, "Check the file");
        var repeated = await Submit(Reload(checkedFile), "Check the file");
        Check.That(PerspectiveTimeline.For(published,Reload(checkedFile)).Any(n =>
            n is { Kind:"knows", Text:Mark, Current:true }), "checking the document gives Ren direct evidence");
        Check.That(checkedFile.Moments[^1].Text.Contains(Mark) && Offered(repeated, "object") && !Offered(asked, "object") &&
            CharacterRecall.Assess(book, checkedFile.State, Topic).Kind == RecollectionKind.Disputed &&
            SocialDynamics.Attitude(repeated.State, "ren", "protagonist").Suspicion == 1 &&
            SocialDynamics.Attitude(repeated.State, "sky", "protagonist").Suspicion == 0 &&
            CharacterAccounts.Matches(repeated.State, new("ren", Topic, Mark)),
            "only a witness who checks the words can challenge the claim, replay cannot increase the cost");
        var receipt = repeated.State.SocialHistory.Last(s => s.Document?.Id == "file").Document;
        Check.That(receipt is { SourceId: "photo", HolderId: "ren", Text: Mark } &&
            deleted.State.SocialHistory.Last(s => s.Document?.Id == "photo").Document?.Deleted == true &&
            sent.State.SocialHistory.Last(s => s.Document?.Id == "photo").Document?.Deleted == false,
            "a sent copy preserves provenance when its sender deletes the photograph");
        await CheckSavedReading();
        PlayEditions();
        Console.WriteLine("Passed audience-specific deception, documentary evidence, forks and cross-book offline playback.");
    }

    private static async Task CheckSavedReading()
    {
        var root = Directory.CreateTempSubdirectory("numa-evidence-");
        try
        {
            var book = Fixture();
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "world.json"), """{"entries":[]}""");
            var assets = root.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station", "assets", "cover.png"),
                Path.Combine(assets.FullName, book.Cover));
            var catalog = new BookCatalog(root.FullName);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (offline, menus) = ProviderStub.Services(http, false);
            ReaderLibrary Reader() => new(catalog, store, new TestIdentity("evidence"), offline, menus);
            var run = await Reader().StartAsync(book.Id);
            foreach (var action in new[] { "Read the card", "Copy the card", "Tell Ren seven" })
                run = await Reader().CustomAsync(run.Id, run.Revision, action);
            var sent = await Reader().CustomAsync(run.Id, run.Revision, "Send the photograph", run.SubmissionId);
            var replay = await Reader().CustomAsync(run.Id, run.Revision, "Send the photograph", run.SubmissionId);
            var deleted = await Reader().CustomAsync(sent.Id, sent.Revision, "Delete the photograph");
            var received = await Reader().CustomAsync(deleted.Id, deleted.Revision, "Follow Ren");
            var seen = await Reader().CustomAsync(received.Id, received.Revision, "Check the file");
            var resumed = await Reader().GetAsync(run.Id);
            var fork = await Reader().ForkAsync(run.Id, run.Revision);
            var without = await Reader().CustomAsync(fork.Id, fork.Revision, "Follow Ren");
            Check.That(sent.Revision == replay.Revision && seen.Paragraphs.SequenceEqual(resumed.Paragraphs) &&
                resumed.Paragraphs.Contains(Mark) && !received.KnownFacts.Any(f => f.Contains(Mark)) &&
                received.KnownFacts.Any(f => f.Contains("File")) && !without.KnownFacts.Any(f => f.Contains("File")) &&
                !without.Choices.Any(c => c.Id == "check") && provider.Calls == 0,
                "send retry, deletion, viewpoint change, reload and a fork before delivery use the exact reading's evidence");
        }
        finally
        {
            root.Delete(true);
        }
    }

    // Exercise the real package codec and original routes with opt-in overlays.
    // These probes do not write into either published edition.
    private static BookEdition Overlay(string relative, Action<JsonObject> revise)
    {
        var path = Program.TestEditionPath(Program.FindBooks(), relative);
        var book = JsonNode.Parse(File.ReadAllBytes(Path.Combine(path, "book.json")))!.AsObject();
        book["formatVersion"] = Math.Max(16, book["formatVersion"]?.GetValue<int>() ?? 0);
        revise(book);
        var modules = Directory.GetFiles(Path.Combine(path, "world"), "*.json")
            .Select(f => (Path.GetFileName(f), File.ReadAllBytes(f))).ToArray();
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book), File.ReadAllBytes(Path.Combine(path, "world.json")), modules).Book;
    }

    private static void PlayEditions()
    {
        static JsonArray Actions(JsonObject book, string id) =>
            book["scenes"]!.AsArray().Single(s => s!["id"]!.GetValue<string>() == id)!["actions"]!.AsArray();
        static JsonNode Node(object value) => JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web)!;
        static void Attach(JsonArray choices, string action, DocumentOperation op)
        {
            var choice = choices.Single(a => a!["id"]!.GetValue<string>() == action)!;
            choice["document"] = Node(op with { Evidence = choice["passage"]!.GetValue<string>() });
        }
        static Reading Play(BookEdition book, params string[] actions) =>
            actions.Aggregate(StoryEngine.Start(book), (state, id) => StoryEngine.Apply(book, state, id));

        if (Program.IncludeGateChecks())
        {
            var gold = Overlay(Path.Combine("gold-rush", Program.GoldRushEdition), book =>
            {
                foreach (var id in new[] { "read-letter", "finish-shelf" })
                    Attach(Actions(book,"charts"), id, new("original","letter","")
                        { Name = "Folded letter", Topic = "the letter", Text = "the books conceal the place where it belongs." });
                Attach(Actions(book,"letter"), "photograph-letter", new("copy","letter-photo","")
                    { Name = "Private photograph of the letter", SourceId = "letter" });
                Attach(Actions(book,"letter"), "write-clue", new("copy","copied-words","")
                    { Name = "The handwritten direction", SourceId = "letter" });
                Attach(Actions(book,"globe"), "send-note-photo", new("send","karla-letter","")
                    { Name = "Photograph of the letter", SourceId = "letter-photo", RecipientId = "karla-reich" });
                Actions(book, "service-path").Add(Node(new StoryAction
                {
                    Id = "withhold-rate", Label = "Tell Graham the room is the whole payment",
                    Passage = "“Just the room,” Max said. “That’s all I get.”",
                    Account = new("protagonist", "the wages", "That’s all I get.", "cover")
                        { TruthFact = "rate", HeardBy = ["graham-pike"] }
                }));
            });
            var letter = Play(gold, "open-gate", "take-room", "reach-thursday", "finish-shelf", "write-clue",
                "photograph-letter", "turn-globe", "send-note-photo");
            Check.That(letter.SocialHistory.Count(s => s.Document != null) == 4 &&
                letter.SocialHistory.Last(s => s.Document != null).Document is { HolderId: "karla-reich", SourceId: "letter-photo" },
                "Nika can distinguish a copied line from the photograph forwarded to a remote recipient");
            var wages = Play(gold, "open-gate", "take-room", "withhold-rate");
            Check.That(wages.Facts.Contains("rate") && wages.SocialHistory.Any(s => s.ActorId == "graham-pike" &&
                s.Kind == "heard" && s.Claim?.TruthFact == null), "the gardener receives the statement without private wages");
        }

        var beacon = Overlay("the-last-beacon/1.2.1", book =>
        {
            Attach(Actions(book,"ticket-window"), "give-time", new("original","ticket","")
                { Name = "Fare receipt", Topic = "the fare", Text = "She has rung up a single outward fare." });
            Actions(book,"counter").Add(Node(new StoryAction
            {
                Id = "withhold", Label = "Say he left his breakfast behind", Passage = "“He left his breakfast behind.”",
                Account = new("protagonist", "the tin", "He left his breakfast behind.", "cover")
                    { TruthFact = "examined-tin-bottom", HeardBy = ["bea-vale"] }
            }));
            Actions(book,"counter").Add(Node(new StoryAction
            {
                Id = "hand-over", Label = "Return the receipt", Passage = "I slide the receipt back to Bea.",
                Document = new("move","ticket","slide the receipt") { RecipientId = "bea-vale" }
            }));
        });
        var receipt = Play(beacon, "give-time", "ask-about-tin", "withhold", "hand-over", "follow-bea");
        Check.That(receipt.SceneId == "under-counter" &&
            EvidenceHistory.Visible(beacon, beacon.FindScene(receipt.SceneId)!, receipt).Any(line => line.Contains("Fare receipt")) &&
            EvidenceHistory.Meets(receipt, "bea-vale", new("the tin","heard") { SubjectId = "protagonist" }),
            "The Last Beacon changes viewpoint with physical custody and the listener's own version");
    }
}
