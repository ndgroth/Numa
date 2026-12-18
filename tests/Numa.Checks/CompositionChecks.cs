using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CompositionChecks
{
    private const string Approved = "I pressed my ear to the brass door. There was no sound.";
    private const string Good = "I put my ear to the cold brass. Nothing.";
    private const string Bad = "The brass door swung open. I stepped inside.";
    private const string Secret = "The clerk hid the emerald in the attic.";
    private const string PrivateReaction = "The clerk thought of the unpaid bill.";
    private const string Claim = "The note still lay on the mat.";
    private const string Absent = "The mat was bare.";
    private const string Arrival = "The rug was worn to the backing. ";
    private const string Accepted = WritingQualityChecks.Literary;

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-composition-");
        try
        {
            var book = Build();
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName,"assets"));
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,"cover.png"));
            var catalog = new BookCatalog(root.FullName);
            var edition = catalog.Current(book.Id);
            var preview = PreviewNavigation.Open(edition,edition.StartReading(null));
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,true);
            var draft = Bad;
            var verdict = Accepted;
            var reviews = 0;
            var drafts = 0;
            JsonElement evidence = default;
            provider.Reply = (instruction,input) =>
            {
                if (input.TryGetProperty("candidatePassage",out _))
                {
                    reviews++;
                    return verdict;
                }
                if (input.TryGetProperty("approvedOutcome",out _))
                {
                    drafts++;
                    evidence = input;
                    return JsonSerializer.Serialize(new { passage=draft });
                }
                return "{}";
            };
            var prepared = await PreviewNavigation.AdvanceAsync(edition,preview,"listen",null,
                ()=>throw new InvalidOperationException("An ordinary choice requested a writer."));
            Check.That(prepared.Moments[^1] is {Text:Approved, Source:"authored"} && provider.Calls==0,
                "Studio shows the edition outcome immediately for a prepared choice");
            Task<SavedRun> Listen() => PreviewNavigation.AdvanceAsync(edition,preview,null,"Listen at the door",()=>writer);
            var denied = await Listen();
            Check.That(denied.Moments[^1] is { Text: Approved, Source:"authored", GeneratedSpeech:null } &&
                denied.State.Facts.Contains("door-locked") && denied.State.Turns.Single().Passage == Approved,
                "a generated passage opening a still-locked door must be discarded before display");
            Check.That(drafts == 2 && reviews == 0,"neither a physical contradiction nor a contradictory repair reaches provider review");
            Check.That(evidence.GetProperty("result").GetProperty("conditions").EnumerateArray().Single().GetString() == "The brass door is locked." &&
                !evidence.GetRawText().Contains(Secret) && !evidence.GetRawText().Contains(Arrival) &&
                !evidence.GetRawText().Contains(PrivateReaction) &&
                denied.State.CharacterMemories.Single(m => m.CharacterId == "clerk").Item == PrivateReaction,
                "drafting sees only the acting viewpoint's established local conditions");
            foreach (var invalid in new[]{ "I opened the door.", "The door stood wide open.", "The door was unlocked.",
                "The lock clicked open.", "I turned the handle. It swung open.", Secret, PrivateReaction })
            {
                draft = invalid;
                Check.That((await Listen()).Moments[^1].Text == Approved,"a conflicting claim or a private disclosure cannot reach the journal");
            }
            Check.That(reviews == 0,"forbidden claims are filtered locally before review");
            draft = Good;
            foreach (var failed in new[] { "{}", """{"outcome":true}""", """{"outcome":true,"continuity":true,"disclosure":true,"add":["door-open"]}""",
                """{"outcome":false,"continuity":true,"disclosure":true}""",
                """{"outcome":true,"continuity":false,"disclosure":true}""", """{"outcome":true,"continuity":true,"disclosure":false}""" })
            {
                verdict = failed;
                Check.That((await Listen()).Moments[^1].Text == Approved,"all three independent checks must explicitly approve the draft");
            }
            verdict = Accepted;
            var accepted = await Listen();
            Check.That(accepted.Moments[^1] is { Text:Good, Source:"ai" } &&
                accepted.State.Turns[^1].Passage == Approved && accepted.State.Revision == 1,
                "reviewed wording changes only the displayed immediate consequence");
            provider.StatusCode = System.Net.HttpStatusCode.ServiceUnavailable;
            var unavailable = await Listen();
            Check.That(unavailable.Moments[^1] is { Text:Approved, Source:"authored" } &&
                unavailable.State.Turns.Single().ActionId == "listen","a provider outage preserves the prepared result");
            provider.StatusCode = System.Net.HttpStatusCode.OK;
            var picked = await PreviewNavigation.AdvanceAsync(edition,preview,null,"pick up the note from the mat",()=>null);
            draft = "I laid the note on the mat and listened at the door.";
            var falseMove = await PreviewNavigation.AdvanceAsync(edition,picked,null,"Listen at the door",()=>writer);
            Check.That(falseMove.Moments[^1] is { Source:"authored", Text:Approved } &&
                falseMove.State.PersonalItems.Single().HolderId == "protagonist",
                "a rewrite cannot move an object that the resolved action leaves in hand");
            draft = "I turned the key. The brass door opened.";
            var entered = await PreviewNavigation.AdvanceAsync(edition,picked,null,"use the key",()=>writer);
            Check.That(entered.Moments[^1].Text == $"{draft}\n\n{Arrival}{Absent}" &&
                evidence.GetProperty("result").GetProperty("conditions").EnumerateArray().Single().GetString() == "The brass door is open." &&
                !evidence.GetRawText().Contains(Arrival) && !evidence.GetRawText().Contains(Secret),
                "opening a door legitimately changes access and selects the adapted arrival without handing the next scene to the writer");
            draft = Claim;
            var stale = await PreviewNavigation.AdvanceAsync(edition,picked,null,"Use the key",()=>writer);
            Check.That(stale.Moments[^1].Source == "authored" && !stale.Moments[^1].Text.Contains(Claim) &&
                stale.Moments[^1].Text.EndsWith(Absent,StringComparison.Ordinal),
                "drafting cannot reinstate a contradicted location claim from the next scene");
            draft = "I turned the key. The brass door opened.";
            var untouched = await PreviewNavigation.AdvanceAsync(edition,preview,null,"Use the key",()=>writer);
            Check.That(untouched.Moments[^1].Text == $"{draft}\n\n{Arrival}{Claim}",
                "the original location claim survives when the object was left in place");
            var sent = provider.Calls;
            await Check.ThrowsAsync<InvalidOperationException>(() => ReaderActions.RenderAsync(edition,preview,
                edition.Scene("hall").Actions.Single(a => a.Id == "enter"),denied.State,null,()=>writer),
                "a substituted action cannot be composed over another resolution");
            Check.That(provider.Calls == sent,"mismatched effects fail before the prose call");
            var store = new MemoryStore();
            var library = new ReaderLibrary(catalog,store,new TestIdentity("reader"),writer,menus);
            var run = await library.StartAsync(book.Id);
            draft = Bad;
            run = await library.CustomAsync(run.Id,run.Revision,"listen at the door");
            var calls = provider.Calls;
            var replay = await library.GetAsync(run.Id);
            Check.That(replay.History[^1].Text == Approved && provider.Calls == calls && replay.Choices.SequenceEqual(run.Choices),
                "a typed action follows the same checks and replays its exact prepared fallback and menu without generation");
            Console.WriteLine("Passed locked-door rejection, disclosure, independent prose review and combined arrival conditions.");
        }
        finally { root.Delete(true); }
    }

    private static BookEdition Build() => new()
    {
        Id="brass-door", Edition="1.0", Title="The Brass Door", Author="Writer", Description="A hotel at dusk.",
        Cover="cover.png", StartScene="hall",
        NarrativeStyle=new() { Perspective="First person", Tense="Past", Tone="Restrained" },
        Scenarios=[new() { Id="opening",Title="The hall",Scene="hall",InitialFacts=["door-locked","secret"] }],
        Facts=[
            new() { Id="door-locked",Kind="condition",Fixture="brass-door",Label="The brass door is locked." },
            new() { Id="door-open",Kind="condition",Fixture="brass-door",Label="The brass door is open." },
            new() { Id="secret",Kind="knowledge",Label=Secret,ReaderVisible=true,KnownTo=["clerk"] }
        ],
        Scenes=[
            new() { Id="hall",Title="The hall",Location="Hotel",ViewpointName="Alix",Fixtures=["brass-door"],PlaceId="threshold",
                AllowIncidentalItems=true,Surfaces=["mat"],InitialPlacements=[new("note","note","mat")],
                People=[new() { Id="clerk",Name="The clerk" }],
                Passage="A brass door faced the stairs.", Actions=[
                    new() { Id="listen",Label="Listen at the door",Passage=Approved,Requires=["door-locked"],
                        EmotionalEffect=new("clerk","uneasy",PrivateReaction,"The clerk lowered his eyes.") },
                    new() { Id="enter",Label="Use the key",Passage="I turned the key and opened the door.",To="room",Add=["door-open"] },
                    new() { Id="wait",Label="Wait in the hall",Passage="I waited." }
                ] },
            new() { Id="room",Title="The room",Location="Hotel",ViewpointName="Alix",Fixtures=["brass-door"],Ending=true,PlaceId="threshold",
                Passage=Claim,LocationClaims=[new("note","threshold","mat","p1",0,Claim,Absent)],
                Arrivals=[new() { Requires=["door-open"],Passage=Arrival + Claim }] }
        ]
    };
}
