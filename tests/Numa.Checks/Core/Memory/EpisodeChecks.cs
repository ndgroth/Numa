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

    private static async Task GateAsync(string root)
    {
        var original = StoryPackage.Load(Program.HistoricalGoldRushPath(root));
        var gold = new PublishedBook(original.Book,original.Guide,"test",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(gold,original.StartReading());
        var table = await Follow(gold, opening, "open-gate","take-room","reach-thursday","read-letter");
        var picture = Reload(await Follow(gold, table, "photograph-letter"));
        var moment = await Follow(gold, picture, "recall: photograph of the letter");
        var label = gold.Scene("letter").Actions.Single(a => a.Id == "photograph-letter").Label;
        Check.That(moment.Moments[^1].Text.Contains(label) && moment.Moments[^1].Text.Contains("Library table") &&
            moment.State.Minute == picture.State.Minute && moment.State.Facts.SequenceEqual(picture.State.Facts),
            "the photograph is an experienced action in the current edition");
        var sent = Reload(await Follow(gold, picture, "turn-globe","send-note-photo"));
        var history = EpisodeMemory.Find(gold.Book,sent.State,"letter photo");
        Check.That(history.Any(e => e.Action == label) &&
            history.Any(e => e.Consequences.Contains("Karla has seen the letter photograph")) &&
            !EpisodeMemory.Find(gold.Book,picture.State,"letter photo").Any(e => e.Action.Contains("Send")) &&
            !EpisodeMemory.Find(gold.Book,table.State,"letter photo").Any(e => e.Action == label),
            "private and delivered copies have different histories and no future event reaches the parent");
        var other = await Follow(gold, opening, "open-gate","take-room","learn-the-gate","try-latch-yourself","switch to Graham");
        Check.That(!EpisodeMemory.Find(gold.Book,other.State,"latch").Any(e => e.Action.Contains("let you work")),
            "a witness has their own evidence, without the actor's private episode");
    }

    internal static async Task RunAsync()
    {
        var root = Program.FindBooks();
        if (Program.IncludeGateChecks()) await GateAsync(root);
        var path = Path.Combine(root,"the-last-beacon","1.2.1");
        var copy = Directory.CreateTempSubdirectory("numa-episode-");
        try
        {
            var result = await EditionUpgrade.CreateAsync(path,copy.FullName,"2.2.0",reanalyse:true);
            var upgraded = new BookCatalog(result.Directory).Current("the-last-beacon");
            var chapter = PreviewNavigation.Open(upgraded,upgraded.StartReading(null));
            var kit = Reload(await Follow(upgraded,chapter,"give-time","ask-about-tin"));
            var recalled = await Follow(upgraded,kit,"recall: inside the tin");
            var bea = await Follow(upgraded,kit,"follow-bea");
            var action = upgraded.Scene("counter").Actions.Single(a => a.Id == "ask-about-tin");
            Check.That(upgraded.Book.FormatVersion == 16 && recalled.Moments[^1].Text.Contains(action.Passage) &&
                !EpisodeMemory.Find(upgraded.Book,bea.State,"inside the tin").Any(e => e.Action == action.Label),
                "Kit can recall the tin after reload while Bea keeps her own perspective");
            var report = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(
                Path.Combine(result.Directory,"authoring","reanalysis.json")));
            Check.That(report.GetProperty("comparisons").EnumerateArray().Any(p =>
                p.GetProperty("action").GetString() == "press-for-name" && p.GetProperty("result").GetString() == "same route"),
                "the offline upgrade compares an evidenced speech request with its original route");
            await Check.ThrowsAsync<InvalidDataException>(() => EditionUpgrade.CreateAsync(path,copy.FullName,"2.2.1",
                reanalyse:true,proposalsFile:Path.Combine(root,"gold-rush","adaptations","2.5.4-format22.json")),
                "proposals cannot cross editions or source digests");
        }
        finally { copy.Delete(true); }
        Console.WriteLine("Passed personal episodes, old readings, causal recall, branch privacy and cross-genre reanalysis.");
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
