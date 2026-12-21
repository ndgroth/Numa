using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class HistoryDiscoveryChecks
{
    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Follow(PublishedBook book, SavedRun start, params string[] requests)
    {
        foreach (var request in requests)
            start = await PreviewNavigation.AdvanceAsync(book, start, null, request, () => null);
        return start;
    }

    private static bool Offered(PublishedBook book,SavedRun run,string id) =>
        StoryEngine.Available(book.Book,run.State).Any(a => a.Id == id);

    internal static async Task RunAsync()
    {
        var root = Path.Combine(Program.FindBooks(),"the-last-beacon");
        string path = Path.Combine(root,"1.2.1");
        JsonObject Book() => JsonNode.Parse(File.ReadAllBytes(Path.Combine(path,"book.json")))!.AsObject();
        StoryPackage Package(JsonObject data) => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),
            File.ReadAllBytes(Path.Combine(path,"world.json")),Directory.GetFiles(Path.Combine(path,"world"),"*.json")
                .Select(file => (Path.GetFileName(file),File.ReadAllBytes(file))).ToArray());
        static JsonArray Choices(JsonObject data,string scene) =>
            data["scenes"]!.AsArray().Single(s => s!["id"]!.ToString() == scene)!["actions"]!.AsArray();

        // Start with the actual old proposals, with no route or test commands
        // supplied to the explorer. Reproduce the failure on a fresh package.
        var old = Book();
        old["formatVersion"] = 17;
        var legacy = JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,"adaptations","2.2.1-interactions.json")))!;
        foreach (var addition in legacy["choices"]!.AsArray())
            Choices(old,addition!["scene"]!.ToString()).Add(addition["action"]!.DeepClone());
        var report = await VirtualReaders.DiscoverAsync(Package(old));
        var first = report.Paths.Single();
        Check.That(first.Failure is { Code:"contradiction", SceneId:"landing" } &&
            (await VirtualReaders.ReplayAsync(Package(old),report,first.Id)).Failure == first.Failure,
            "An independent search and replay rediscover the inaccessible tin on the earlier branch.");

        var data = Book();
        data["formatVersion"] = 18;
        void Add(StoryAction action) => Choices(data,"counter").Add(JsonSerializer.SerializeToNode(action,JsonSerializerOptions.Web));
        const string topic = "window latch";
        Add(new() { Id="inspect-window", Label="Check the window latch", Passage="The latch is closed.",
            Account=new("protagonist",topic,"The latch is closed.","observed") { ValidForMinutes=2 } });
        Add(new() { Id="open-window", Label="Open the window", Passage="The latch is open.", Minutes=1,
            Account=new("protagonist",topic,"The latch is open.","observed") { ValidForMinutes=2 } });
        Add(new() { Id="use-check", Label="Rely on the last check", Passage="I leave it alone.",
            BeliefRequires=new("protagonist",topic,"The latch is closed.") });
        Add(new() { Id="notice-change", Label="Notice the difference", Passage="It has moved.",
            KnowledgeRequires=new(topic,"changed") });
        Add(new() { Id="doubt-check", Label="Reconsider the old check", Passage="I need a fresh look.",
            KnowledgeRequires=new(topic,"stale") });
        var package = Package(data);
        var book = new PublishedBook(package.Book,package.Guide,"check",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(book,package.StartReading());
        var fresh = Reload(await Follow(book,opening,"give-time","inspect-window"));
        var changed = Reload(await Follow(book,fresh,"open-window"));
        Check.That(Offered(book,fresh,"use-check") && !Offered(book,fresh,"notice-change") &&
            Offered(book,changed,"notice-change") && !Offered(book,changed,"use-check") &&
            CharacterRecall.Assess(book.Book,changed.State,topic).Kind == RecollectionKind.Direct,
            "A later inspection replaces a timed observation without creating an unresolved dispute.");
        var expired = Reload(await Follow(book,fresh,"wait 2 minutes"));
        Check.That(Offered(book,expired,"doubt-check") && !Offered(book,expired,"use-check") &&
            CharacterRecall.Assess(book.Book,expired.State,topic).Kind == RecollectionKind.Historical &&
            EvidenceLineage.IndependentSources(expired.State,"protagonist",topic,"The latch is closed.") == 0,
            "An expired observation is dated, cannot gate a current action and cannot corroborate it.");
        var tomorrow = await Follow(book,changed,"wait 24 hours");
        var history = CharacterRecall.Assess(book.Book,tomorrow.State,topic + " yesterday");
        var other = await Follow(book,tomorrow,"follow-bea");
        Check.That(history.Kind == RecollectionKind.Historical && history.Evidence.Count == 2 &&
            history.Evidence[0].Contains("closed") && history.Evidence[1].Contains("open") &&
            CharacterRecall.Assess(book.Book,other.State,topic + " yesterday").Kind == RecollectionKind.Unknown &&
            Offered(book,await Follow(book,expired,"inspect-window"),"use-check"),
            "A dated question retrieves both observations in sequence for the correct observer only.");
        Console.WriteLine("Passed dated knowledge, changed observations, private recall and automatic discovery with replay.");
    }

    internal static async Task CandidateAsync(PublishedBook gold)
    {
        var start = PreviewNavigation.Open(gold,gold.StartReading(null));
        var gate = await Follow(gold,start,"open-gate","take-room","learn-the-gate","try-latch-yourself");
        var ask = Reload(await Follow(gold,gate,"test-gate-weight"));
        var again = await Follow(gold,ask,"test-gate-weight","test-gate-weight","test-gate-weight","test-gate-weight");
        var heavy = await Follow(gold,ask,"The rail is heavy.");
        var catchReply = await Follow(gold,ask,"The catch is sticking.");
        Check.That(again.State.SocialHistory.Count(h => h.Interpretations != null) == 1 &&
            heavy.Moments[^1].Text.Contains("leverage") && catchReply.Moments[^1].Text.Contains("binds"),
            "The staged gate accepts the two spoken answers and scores the repeated test only once.");
        var job = Reload(await Follow(gold,gate,"offer-gate"));
        var done = await Follow(gold,job,"hold-gate");
        var declined = await Follow(gold,job,"withdraw-gate");
        Check.That(Cooperation.Meets(done.State,"protagonist",new("barrow","gate","completed")) &&
            Cooperation.Meets(declined.State,"protagonist",new("barrow","gate","withdrawn")) &&
            !Offered(gold,declined,"hold-gate"),"The same undertaking can be completed or withdrawn on independent branches.");
        var check = await Follow(gold,gate,"check-catch-seat");
        var later = await Follow(gold,check,"wait 5 minutes");
        var moved = await Follow(gold,check,"leave-side-gate-ajar","check-catch-gap");
        Check.That(Offered(gold,later,"recall-catch") && !Offered(gold,later,"compare-catch") &&
            Offered(gold,moved,"compare-catch"),"A changed condition needs a second inspection.");
        var post = await Follow(gold,gate,"back-to-back-steps","prepare-gate-text","send-gate-text");
        var nextDay = Reload(await Follow(gold,post,"wait 24 hours"));
        var read = await Follow(gold,nextDay,"open-gate-reply","consider-gate-reply");
        Check.That(Correspondence.Status(read.State,"gate-question","protagonist") == "answered",
            "Graham answered off-screen.");
        Check.That(read.State.CharacterMemories.Single(m => m.Topic == "The barrow wheel").ValidUntil <= read.State.Minute,
            "Graham's directions are dated the next day.");
        var beforeOpening = CharacterRecall.Assess(gold.Book,read.State,"barrow wheel yesterday");
        Check.That(!beforeOpening.Evidence.Any(line => line.Contains("Give me room for the wheel")),
            "A message first read today cannot be attributed to yesterday's knowledge.");
        Check.That(read.State.CharacterMemories.Any(m => m.CharacterId == "graham-pike" && m.Topic == "latch wear"),
            "Graham investigated the catch after Max closed the gate.");
        var first = await Follow(gold,post,"learn-the-gate","follow-graham-on-drive","open-gate-text","consider-gate-text");
        var reread = await Follow(gold,Reload(first),"put-gate-text-aside","open-gate-text","consider-gate-text");
        Check.That(reread.State.CharacterMemories.Count(m => m.EvidenceSource == "message/gate-question") == 1,
            "Reopening an ignored message shows it again without creating a second report.");
        Console.WriteLine("Passed staged verbal answers, repeated hints, joint work, timed checks, off-screen mail and rereading.");
    }
}
