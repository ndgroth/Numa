using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DivergenceChecks
{
    private const string Request = "Consider leaving the station behind";
    private const string Proposal = """
        {"accepted":true,"objectChanges":[],"title":"Consider the last approach","location":"Forward window",
         "passage":"A mechanic waits on the service walk. A brass dial marks the end of the walk.",
         "additions":[
           {"kind":"person","name":"mechanic","evidence":"silent station","observation":"A mechanic waits on the service walk.",
            "recall":"Remember the mechanic","memory":"I remember the mechanic waiting there."},
           {"kind":"place","name":"service walk","evidence":"forward window","observation":"A mechanic waits on the service walk.",
            "recall":"Remember the service walk","memory":"I remember the service walk outside the window."},
           {"kind":"object","name":"brass dial","evidence":"console","observation":"A brass dial marks the end of the walk.",
            "recall":"Remember the brass dial","memory":"I remember the brass dial at the end of the walk."}],
         "choices":[
           {"label":"Leave orbit","outcome":"We pass our last chance to dock.","commitment":"We pass our last chance to dock.",
            "next":[{"label":"Face open space","location":"Outer orbit","outcome":"The station dwindles to a bright dot.",
              "next":[{"label":"Look ahead","outcome":"The route home is clear. I steer for it."},
                      {"label":"Look back","outcome":"The dot fades and I am glad we left."}]}]},
           {"label":"Study the dial","outcome":"Its numbers are narrow."}]}
        """;
    private const string Accepted = """{"opening":true,"additions":[true,true,true],"choices":[true,true,true,true,true]}""";

    internal static async Task RunAsync(IReadingStore? database=null)
    {
        var catalog = new BookCatalog(Program.Fixture());
        var book = catalog.Current("station-at-dawn");
        var start = PreviewNavigation.Open(book,book.StartReading(null));
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(http,true);
        var proposal = Proposal;
        var verdict = Accepted;
        int reviews = 0;
        provider.Reply = (instruction,input) =>
        {
            if (input.TryGetProperty("context",out _) && input.TryGetProperty("choices",out _) &&
                input.TryGetProperty("passage",out _) && input.TryGetProperty("additions",out _))
            {
                reviews++;
                Check.That(provider.LastModel == "test/reasoning" &&
                    !input.GetRawText().Contains("The ship settles",StringComparison.Ordinal),
                    "the independent reviewer receives no future source passage");
                return verdict;
            }
            return instruction.Contains("optional side scene",StringComparison.Ordinal) ? proposal : "{}";
        };
        foreach (var invalid in new[]
        {
            Proposal.Replace("silent station","unseen airlock"),
            Proposal.Replace("brass dial","beacon"),
            Proposal.Replace("brass dial","mechanic"),
            Proposal.Replace("\"commitment\":\"We pass","\"commitment\":\"We never pass")
        })
        {
            proposal = invalid;
            Check.That(await writer.ImagineDetourAsync(book,start,Request) is null && reviews == 0,
                "unsupported, reserved, repeated and ungrounded proposals fail before review");
        }
        proposal = Proposal;
        verdict = Accepted.Replace("[true,true,true]","[true,false,true]");
        Check.That(await writer.ImagineDetourAsync(book,start,Request) is null && reviews == 1,
            "the opening cannot disclose an unapproved addition");
        verdict = Accepted.Replace("true,true,true,true,true","true,true,true,true");
        Check.That(await writer.ImagineDetourAsync(book,start,Request) is null,
            "a partial review cannot authorize a branch");
        verdict = Accepted.Replace("true,true,true,true,true","true,true,false,true,true");
        var filtered = await writer.ImagineDetourAsync(book,start,Request);
        Check.That(filtered?.Choices.Single().Label == "Study the dial","an unsafe descendant removes its entire route");
        verdict = Accepted;
        var offer = await writer.ImagineDetourAsync(book,start,Request) ?? throw new InvalidOperationException();
        var pending = start with { Moments = [start.Moments[0] with
        {
            OfferedDetour = offer, Menu = [new(ReaderDetours.FollowDetour,offer.Title)]
        }]};
        Check.That(pending.State.Additions.Count == 0 && pending.State.Branch is null,
            "a proposal alone changes no state");
        var stale = pending with { Moments = [pending.Moments[0] with { Text = "There is only darkness." }] };
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            PreviewNavigation.AdvanceAsync(book,stale,ReaderDetours.FollowDetour,null,()=>null),
            "a saved offer is checked against the visible passage again on acceptance");
        var accepted = await PreviewNavigation.AdvanceAsync(book,pending,ReaderDetours.FollowDetour,null,()=>null);
        Check.That(accepted.State.Additions.Count == 3 && accepted.Moments[^1].Detour?.Additions is null,
            "taking an offer commits the additions once");
        const string owner = "test-divergence";
        var store = new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync(owner, book.Book.Id), writer, menus);
        var reading = await library.StartAsync(book.Book.Id);
        reading = await library.CustomAsync(reading.Id,reading.Revision,Request);
        var opened = (await store.GetAsync(owner,reading.Id)).Save;
        if (database != null)
        {
            var profile = "branch-" + Guid.NewGuid().ToString("N");
            var restored = new ReaderLibrary(catalog,database,new TestIdentity(profile),writer,menus);
            await database.WriteAsync(profile,book,opened,null);
            try
            {
                var calls = provider.Calls;
                var current = await restored.GetAsync(reading.Id);
                for (int step=0;step<3;step++)
                    current = await restored.ChooseAsync(current.Id,current.Revision,"detour-0",current.SubmissionId);
                var saved = (await database.GetAsync(profile,current.Id)).Save.State;
                var card = (await restored.RunsAsync()).Single();
                Check.That((await restored.GetAsync(current.Id)).Ended && card.Ended && card.SceneTitle==current.SceneTitle &&
                    saved.Branch?.EndingRevision==4 && saved.Additions.Count==3 && calls==provider.Calls,
                    "the shelf and reopened branch agree after a PostgreSQL round trip with no new provider calls");
            }
            finally { await database.DeleteAsync(profile,reading.Id); }
            return;
        }
        Check.That(opened.State.Branch is null && opened.State.Additions.Count == 3 &&
            opened.State.Additions.All(a => a.SceneId == start.State.SceneId && a.Revision == 1 && a.Location == "Forward window") &&
            opened.State.PersonalItems.Count == 0 && reading.Choices.First().Label.EndsWith("(new branch)",StringComparison.Ordinal),
            "the entered opening records each origin without granting custody or committing the branch");
        int requests = provider.Calls;
        Check.That(reading.DecisionHints.Count == 1 &&
            reading.DecisionHints["detour-0"] is { Warning: "New branch", Label: "Leave orbit" },
            "only the committing choice carries a branch warning and its raw prompt");
        var submission = Guid.NewGuid();
        var left = await library.ChooseAsync(reading.Id,reading.Revision,"detour-0",submission);
        var replay = await library.ChooseAsync(reading.Id,reading.Revision,"detour-0",submission);
        Check.That(replay.Revision == left.Revision && left.Choices.Single().Label == "Face open space",
            "a committed divergence replays without a second outcome or return option");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.CustomAsync(left.Id,left.Revision,"return"),
            "a custom return cannot silently undo a commitment");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.ChangeEnvironmentAsync(left.Id,left.Revision,"Rain"),
            "an authored environment action cannot jump out of a branch");
        var far = await library.ChooseAsync(left.Id,left.Revision,"detour-0");
        Check.That(left.DecisionHints.Count == 0 && far.DecisionHints.Count == 2 &&
            far.DecisionHints.Values.All(h => h.Warning == "Ending"),
            "the intermediate route and both terminal choices have distinct review states");
        var end = await library.ChooseAsync(far.Id,far.Revision,"detour-0");
        var persisted = (await store.GetAsync(owner,end.Id)).Save;
        Check.That(end.Ended && end.Location == "Outer orbit" && end.Choices.Count == 0 &&
            persisted.State.Branch is { Revision:2, EndingRevision:4 } &&
            StoryEngine.Available(book.Book,persisted.State).Count == 0 &&
            (await library.GetAsync(end.Id)).Ended,"an independent ending survives reload and closes the original menu");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.CustomAsync(end.Id,end.Revision,"approach"),
            "a terminal route accepts no new actions");
        var fork = await library.ForkAsync(end.Id,3);
        var other = await library.ChooseAsync(fork.Id,fork.Revision,"detour-1");
        Check.That(other.Ended && !other.Paragraphs.SequenceEqual(end.Paragraphs) && provider.Calls == requests,
            "an earlier branch decision and both endings are available offline");
        var earlier = await library.ForkAsync(end.Id,0);
        Check.That((await store.GetAsync(owner,earlier.Id)).Save.State.Additions.Count == 0,
            "forking before discovery removes the additions");
        var original = await library.ForkAsync(end.Id,1);
        original = await library.CustomAsync(original.Id,original.Revision,"return");
        var back = (await store.GetAsync(owner,original.Id)).Save.State;
        Check.That(back.Branch is null && StoryEngine.Available(book.Book,back).Count(a => a.IsWorldRecall) == 3 &&
            original.KnownFacts.Contains("A brass dial marks the end of the walk."),
            "forking before departure preserves discoveries and permits the authored route");
        var chen = StoryEngine.Apply(book.Book,back,"follow-chen");
        Check.That(!ReadingWorld.Observations(book.Scene(chen.SceneId),chen).Any() &&
            !StoryEngine.Available(book.Book,chen).Any(a => a.IsWorldRecall),
            "a different viewpoint cannot inherit observations or recall actions");
        original = await library.CustomAsync(original.Id,original.Revision,"Remember the mechanic");
        Check.That(original.Paragraphs.First().Contains("I remember the mechanic",StringComparison.Ordinal),
            "a reviewed recall is actionable after rejoining");
        original = await library.CustomAsync(original.Id,original.Revision,"Approach the station");
        Check.That(original.Ended && original.SceneTitle == "Docked","the original authored ending remains playable");

        var preview = await PreviewNavigation.AdvanceAsync(book,start,null,Request,()=>writer);
        preview = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(preview))!;
        var departed = await PreviewNavigation.AdvanceAsync(book,preview,"detour-0",null,()=>null);
        preview = departed;
        foreach (var id in new[] { "detour-0", "detour-1" })
            preview = await PreviewNavigation.AdvanceAsync(book,preview,id,null,()=>null);
        Check.That(preview.Moments[^1].Detour?.Ending == true && preview.State.Additions.Count == 3,
            "Studio preserves the same reviewed route offline");

        provider.Reply = (_,input) =>
        {
            bool review = input.TryGetProperty("context",out var context);
            Check.That((review ? context : input).GetProperty("activeCommitment").GetString() == departed.State.Branch!.Commitment &&
                !input.GetRawText().Contains("The route home is clear",StringComparison.Ordinal) &&
                !input.GetRawText().Contains("The ship settles",StringComparison.Ordinal),
                "custom continuation receives the commitment without disclosing any unread ending");
            return review ? """{"opening":true,"choices":[true]}""" : """
                {"accepted":true,"title":"Listen to the hum","location":"Forward window","objectChanges":[],
                 "passage":"Our engines sound different now.","choices":[{"label":"Listen until the noise fades",
                 "outcome":"The last vibration leaves the glass. We are alone on the long journey home."}]}
                """;
        };
        var extended = await PreviewNavigation.AdvanceAsync(book,departed,null,"Listen to the engines",()=>writer);
        Check.That(extended.State.Branch == departed.State.Branch &&
            extended.Moments[^1].Menu!.Single().Label.EndsWith("(ending)",StringComparison.Ordinal),
            "a reviewed custom action can continue the independent route without reopening the book");
        var extendedEnd = await PreviewNavigation.AdvanceAsync(book,extended,"detour-0",null,()=>null);
        Check.That(extendedEnd.State.Branch?.EndingRevision == extendedEnd.State.Revision,
            "the new ending is also available offline");
        Console.WriteLine("Passed reviewed additions, viewpoint-specific recall, divergent endings and earlier forks.");
    }
}
