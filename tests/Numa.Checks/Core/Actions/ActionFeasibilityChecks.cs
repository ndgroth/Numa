using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ActionFeasibilityChecks
{
    internal static async Task RunAsync(IReadingStore? database = null)
    {
        const string ability = "Senses vibrations through the roots";
        var profile = new ViewpointCapabilities
        {
            Abilities=[ability], Limits=["Rooted to one stone"], CanCarry=false, CanUseStorage=false, CanExchange=false
        };
        var book = new BookEdition
        {
            Id="grove", Edition="1.0", FormatVersion=7, Title="Grove", Description="A living grove.",
            Author="Writer", StartScene="bank", Cover="cover.png", IncidentalPolicy=new(),
            NarrativeStyle=new() { Perspective="First person", Tense="Present", Tone="Quiet" },
            Scenes=[
                new() {
                    Id="bank", Title="The bank", Location="Brook", ViewpointName="The grove", Passage="The ground quivers.",
                    Capabilities=profile, AllowIncidentalItems=true, IncidentalItems=["pebble"],
                    Communication=new() { ["protagonist"]=new() { Speaks=[], Signal="rustles" } },
                    People=[new() { Id="visitor", Name="A traveller", CanConverse=true }],
                    InitialPlacements=[new("dew","morning dew","stone")], Surfaces=["stone"],
                    ItemUses=[new("dew","Absorb the morning dew","The roots draw the water in.")],
                    Actions=[new() { Id="rest", Label="Rest", Passage="Another moment passes.",To="night" }]
                },
                new() { Id="night", Title="Evening", Location="Brook", Passage="A private future clue.", Ending=true }
            ]
        };
        book.Validate();
        if (database is not null)
        {
            await CheckPersistenceAsync(book,database);
            return;
        }
        var published = new PublishedBook(book,new WorldGuide(),"test",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(published,published.StartReading(null));
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,_) = ProviderStub.Services(http,true);
        Task<SavedRun> Try(string prompt) => PreviewNavigation.AdvanceAsync(published,opening,null,prompt,()=>writer);
        var consumed = await Try("I absorb the morning dew.");
        Check.That(consumed.State.PersonalItems.Single().Consumed && provider.Calls == 0,
            "a known use is a real transition with no remote generation");
        await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(published,consumed,null,
            "I absorb the morning dew.",()=>writer), "a consumed object cannot be restored by a model");
        await Check.ThrowsAsync<InvalidOperationException>(() => Try("Pick up the pebble"), "a carry restriction applies to local objects");
        Check.That(provider.Calls == 0, "unavailable exact actions skip the model");
        var verdict = """{"local":false}""";
        var permitReview = true;
        provider.Reply = (instruction,input) =>
        {
            Check.That(!input.ToString().Contains("private future clue"),"action review is local to the active character");
            if (input.TryGetProperty("context",out var context))
            {
                Check.That(context.GetProperty("capabilities").GetProperty("abilities")[0].GetString() == ability,
                    "the independent prose review sees the same capabilities");
                return permitReview ? """{"opening":true,"choices":[true]}""" : """{"opening":false,"choices":[false]}""";
            }
            Check.That(input.GetProperty("capabilities").GetProperty("canCarry").ValueKind == JsonValueKind.False &&
                instruction.Contains("active viewpoint"),"both review and prose receive the acting role's limitations");
            if (input.TryGetProperty("signalOnly",out _)) return verdict;
            return """
                {"accepted":true,"title":"Listen","location":"Brook","passage":"A faint tremor reaches the roots.",
                "objectChanges":[],"choices":[{"label":"Listen again","outcome":"The vibration fades."}]}
                """;
        };
        const string impossible = "I cross the city, buy a bicycle and pay with my watch.";
        await Check.ThrowsAsync<InvalidOperationException>(() => Try(impossible),"reject an unsupported request before prose");
        Check.That(provider.Calls == 1 && opening.State.Revision == 0 && opening.State.CharacterMemories.Count == 0,
            "the denied attempt commits no turn or memory");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            PreviewNavigation.AdvanceAsync(published,opening,null,impossible,()=>writer,"visitor",mode:"signal"),
            "a free-form signal cannot bypass the character's limitations");
        verdict = """{"local":true,"evidence":"invented permission"}""";
        await Check.ThrowsAsync<InvalidOperationException>(() => Try(impossible),"unverified permissions fail closed");
        verdict = """{"action":"choice-99"}""";
        await Check.ThrowsAsync<InvalidOperationException>(() => Try(impossible),"a hallucinated engine action fails closed");
        verdict = JsonSerializer.Serialize(new { local=true, evidence=ability });
        var accepted = await Try("Feel for movement in the ground.");
        Check.That(accepted.Moments[^1].Detour != null && accepted.State.PersonalItems.Count==0,
            "an unusual supported sense can be used without introducing equipment");
        permitReview = false;
        await Check.ThrowsAsync<InvalidOperationException>(() => Try("Feel for movement in the ground."),
            "the prose and follow-ups must themselves pass review");
        Console.WriteLine("Passed viewpoint capability checks, rejected requests and grounded novel actions.");
    }

    private static async Task CheckPersistenceAsync(BookEdition book,IReadingStore store)
    {
        var root = Directory.CreateTempSubdirectory("numa-capability-replay-");
        var owner = "capability-check-" + Guid.NewGuid().ToString("N");
        var created = new List<Guid>();
        try
        {
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName,"assets"));
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var catalog = new BookCatalog(root.FullName);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            ReaderLibrary Reader() => new(catalog,store,new TestIdentity(owner),writer,menu);
            var first = await Reader().StartAsync(book.Id);
            created.Add(first.Id);
            const string intent = "I absorb the morning dew.";
            var action = await Reader().CustomAsync(first.Id,first.Revision,intent,first.SubmissionId);
            var again = await Reader().CustomAsync(first.Id,first.Revision,intent,first.SubmissionId);
            await Check.ThrowsAsync<InvalidOperationException>(() => Reader().CustomAsync(first.Id,action.Revision,intent),
                "reloading cannot consume a second copy of the object");
            var alternate = await Reader().ForkAsync(first.Id,0);
            created.Add(alternate.Id);
            var before = await store.GetAsync(owner,alternate.Id);
            var after = await store.GetAsync(owner,first.Id);
            Check.That(again.Revision == 1 && after.Revision == 1 && after.Save.State.PersonalItems.Single().Consumed &&
                before.Save.State.PersonalItems.Count == 0 &&
                StoryEngine.ResolveCustom(catalog.Current(book.Id).Book,before.Save.State,intent) != null,
                "a consumed placement persists once, while an earlier fork can still use it");
            Console.WriteLine("Passed PostgreSQL replay and fork isolation for direct item use.");
        }
        finally
        {
            foreach (var id in created) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }
}
