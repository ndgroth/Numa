using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class EpisodeChecks
{
    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Follow(PublishedBook book, SavedRun start, params string[] requests)
    {
        foreach (var request in requests)
            start = await PreviewNavigation.AdvanceAsync(book, start, null, request, () => null);
        return start;
    }

    internal static async Task RunAsync()
    {
        var edition=ExperienceChecks.Mail();
        edition.Scenes[0].Actions.Add(new() { Id="concert", Label="Take the stage",
            Passage="They called my name twice.", Episode=new("Collect the award","called my name") { Importance=3 } });
        var book=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(edition,JsonSerializerOptions.Web))
            .Latest.Single();
        var opening=PreviewNavigation.Open(book,book.StartReading(null));
        var first=Reload(await Follow(book,opening,"Take the stage"));
        var other=await Follow(book,first,"Visit office");
        Check.That(EpisodeMemory.Find(book.Book,first.State,"stage").Any(e=>e.Outcome.Contains("twice")) &&
            !EpisodeMemory.Find(book.Book,other.State,"stage").Any(e=>e.Outcome.Contains("twice")),
            "An episode survives a reload and stays private to its observer.");
        Console.WriteLine("Passed personal recall after reload and viewpoint privacy.");
    }

    internal static async Task CandidateAsync(BookCatalog catalog)
    {
        var gold = catalog.Current("gold-rush");
        if (gold.Book.FormatVersion >= 19 && gold.Scene("gate-lesson").Actions.Any(a => a.Id == "gate-ask-wear"))
            await WatchChecks.CandidateAsync(gold);
        if (gold.Book.FormatVersion >= 18 && gold.Scene("gate-lesson").Actions.Any(a => a.Id == "offer-gate"))
            await HistoryDiscoveryChecks.CandidateAsync(gold);
        var opening = PreviewNavigation.Open(gold,gold.StartReading(null));
        var table = await Follow(gold,opening,"open-gate","take-room","reach-thursday","finish-shelf");
        var copy = Reload(await Follow(gold,table,"photograph-letter"));
        var recalled = EpisodeMemory.Find(gold.Book,copy.State,"photograph of the letter");
        Check.That(recalled.Any(e => e.Purpose != null && e.Expectation != null && e.Outcome.Contains("signature")),
            "the candidate binds the camera's purpose, expectation and actual outcome");
        var sent = await Follow(gold,copy,"turn-globe","send-note-photo");
        Check.That(EpisodeMemory.Find(gold.Book,sent.State,"letter photograph")
            .Any(e => e.Audience.Contains("Karla")), "the sent photograph has a known recipient");
        var deleted = Reload(await Follow(gold,sent,"delete-letter-photo"));
        Check.That(deleted.State.SocialHistory.Last(h => h.Document?.Id == "letter-photo").Document!.Deleted &&
            deleted.State.SocialHistory.Last(h => h.Document?.Id == "sent-note-photo").Document?.HolderId == "karla-reich" &&
            !deleted.State.Facts.Contains("letter-photo") && sent.State.Facts.Contains("letter-photo"),
            "deleting a private photograph preserves the sent copy and the earlier reading");

        var gate = await Follow(gold,opening,"open-gate","take-room","learn-the-gate");
        var good = await Follow(gold,gate,"latch-side-gate","back-to-back-steps","learn-the-gate");
        var poor = await Follow(gold,gate,"leave-side-gate-ajar","back-to-back-steps","learn-the-gate");
        Check.That(good.State.SocialHistory.Last(h => h.Strategy != null).Strategy?.RuleId == "gate-rely" &&
            poor.State.SocialHistory.Last(h => h.Strategy != null).Strategy?.RuleId == "gate-check" &&
            good.Moments[^1].Text != poor.Moments[^1].Text, "a witnessed choice changes the next encounter");
        var cover = Reload(await Follow(gold,gate,"try-latch-yourself","withhold-rate"));
        var witness = await Follow(gold,cover,"switch to Graham","consider-wages");
        var corrected = await Follow(gold,cover,"correct-rate","switch to Graham");
        Check.That(witness.State.Turns[^1].ActionId == "consider-wages" &&
            StoryEngine.Available(gold.Book,corrected.State).All(a => a.Id != "consider-wages"),
            "the recipient's account changes only after receiving the correction");
        var desk = PreviewNavigation.Open(gold,gold.StartReading("away-dependent"));
        var delayed = Reload(await Follow(gold,desk,"wait 24 hours"));
        Check.That(StoryEngine.Available(gold.Book,delayed.State).All(a => a.Id != "ask-for-return") &&
            (await Follow(gold,delayed,"check-ride","ask-for-return")).State.SceneId == "house-return",
            "the expired offer needs a fresh observation before the original return becomes possible");
        if (gold.Book.FormatVersion >= 17 && gold.Scene("service-path").Actions.Any(a => a.Id == "prepare-gate-text"))
            await CheckMailboxAsync(catalog);
        Console.WriteLine("Passed the staged gate, letter, deception, disclosure, deletion and motel routes.");
    }

    private static async Task CheckMailboxAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        ReaderLibrary Reader() => new(catalog,store,new TestIdentity("reader-a", registered:true),writer,menus);
        var reader = Reader();
        var run = await reader.StartAsync("gold-rush");
        async Task FollowReader(params string[] actions)
        {
            foreach (var action in actions)
                run = await reader.CustomAsync(run.Id,run.Revision,action,run.SubmissionId);
        }
        await FollowReader("open-gate","take-room","learn-the-gate","try-latch-yourself","back-to-back-steps",
            "prepare-gate-text","change-gate-text");
        var draft = run;
        await FollowReader("send-gate-text","learn-the-gate","follow-graham-on-drive","open-gate-text");
        reader = Reader();
        run = await reader.GetAsync(run.Id);
        await FollowReader("consider-gate-text");
        Check.That(run.Paragraphs.Any(line => line.Contains("brought the barrow through")),
            "the recipient reads the revised wording after reload");
        await FollowReader("send-gate-reply","rejoin-max-at-steps");
        Check.That(!run.Choices.Any(c => c.Id == "open-gate-reply"), "the return to Max takes no story time");
        await FollowReader("wait 1 minute","open-gate-reply","consider-gate-reply");
        var answered = (await store.GetAsync("reader-a",run.Id)).Save.State;
        Check.That(Correspondence.Status(answered,"gate-question","protagonist") == "answered" &&
            run.Paragraphs.Any(line => line.Contains("room for the wheel")), "a separate answer returns to the sender");
        run = await reader.ForkAsync(run.Id,draft.History.Count - 1);
        await FollowReader("discard-gate-text","learn-the-gate","follow-graham-on-drive");
        var other = (await store.GetAsync("reader-a",run.Id)).Save.State;
        Check.That(Correspondence.Status(other,"gate-question","graham-pike") == null && provider.Calls == 0,
            "a discarded draft never reached the recipient on the fork");
    }
}
