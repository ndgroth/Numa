using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileConductChecks
{
    internal static void Run()
    {
        const string speech = "“Ren, I order you to wait.”\n“Thank you, Jules.”\n“Thanks, Avery.”\n" +
            "“I won't obey you,” Mira said to Ren.\nMira told Ren,“I’ll protect you.”\n" +
            "“I’m sorry I broke my promise.”\n“Ren asked about Avery.”\n“I trust you.”\n" +
            "“Ren, I trust you.”\n“Ren, I don’t trust you.”";
        const string second = "Mira helped Ren to stand. Ren thanked Mira for the help. Mira helped Ren to stand.\n" +
            "Mira dismissed Ren’s objection. Mira double-checked the rope.\n" +
            "Ten minutes later, Mira tried again. Ren forgot to lock the gate.";
        const string unsafeAct = "Mira knew the bridge was unsafe but crossed it anyway. " +
            "Mira pocketed more than her fair share of the gold. Ren refused to take an unnecessary risk. " +
            "Ren declined to take more than his share of the profits.";
        const string excluded = "Mira asked whether the bridge was unsafe. Ren took the gold to the bank. " +
            "Mira might have pocketed more than her share of the gold. " +
            "If Mira threatened Ren with expulsion, he would leave. Mira wanted another slice of bread.\n" +
            "“Ren thanked Mira for the help.”\n“Thanks for telling me about Ren.”\nNo one knew the risk.";
        var book = new BookEdition
        {
            Characters = [new() { Id = "navigator", Name = "Mira" }, new() { Id = "a", Name = "Ren" },
                new() { Id = "duty", Name = "Avery" }],
            Scenes = [Passage("s", 1, speech), Passage("act", 2, second), Passage("r", 3, unsafeAct),
                Passage("negative", 4, excluded), Passage("route", 2, "Ren forced Mira to sign.", true)]
        };
        var identity = new CastIdentityReview(1, [
            new("one", "Mira", [], null), new("two", "Ren", [], null),
            new("east", "East", ["Jules"], null), new("west", "West", ["Jules"], null)
        ], [new("navigator", "Mira", "one", "bound"), new("a", "Ren", "two", "bound"),
            new("duty", "Avery", null, "scoped", new Dictionary<int, string> { [1] = "east", [2] = "west" })], [], []);
        var cast = ProfileCast.Create(book, identity);
        var points = ProfileConduct.Analyse(book, cast, default);
        int? At(int chapter, string actor, string trait, string? target = null) =>
            points.SingleOrDefault(p => p.Chapter == chapter && p.ActorId == actor &&
                p.Trait == trait && p.TargetId == target)?.Value;
        var first = points.Where(p => p.Chapter == 1).ToArray();
        Check.That(At(1, "navigator", "authority", "a") >= 75 && At(1, "navigator", "submissiveness", "a") <= 25 &&
            At(1, "navigator", "protectiveness", "a") >= 75 && At(1, "navigator", "remorse") > 0 &&
            At(1, "navigator", "gratitude", cast.IdFor("duty", 1)) >= 75 &&
            first.All(p => p.Trait != "trust" && p.TargetId != cast.IdFor("duty", 2)) && first.Length == 5,
            "Explicit addresses and speech tags respect chapter-local identities. Mere mentions, ambiguous aliases and contradictory claims supply no rating.");
        Check.That(At(2, "navigator", "kindness", "a") > 0 && At(2, "a", "gratitude", "navigator") >= 75 &&
            At(2, "navigator", "dismissiveness", "a") >= 75 && At(2, "navigator", "carelessness") < 25 &&
            At(2, "a", "carelessness") > 75 && points.Single(p => p.Trait == "determination").Minute == 10 &&
            points.Single(p => p.Trait == "coerciveness") is { ActorId: "a", TargetId: "navigator", SceneId: "route" },
            "Assistance, thanks, objections and caution are directional, timed and restricted to the cited route.");
        Check.That(At(3, "navigator", "greed") >= 75 && At(3, "navigator", "recklessness") >= 75 &&
            At(3, "a", "greed") <= 25 && At(3, "a", "recklessness") <= 25 && points.All(p => p.Chapter != 4),
            "Greed and recklessness require conduct with explicit stakes or restraint, beyond money or risk vocabulary.");
        Check.That(points.All(p => p.Step && p.ThroughChapter == p.Chapter && p.Evidence is { Length: > 0 and <= 600 } &&
            ProfileCharacteristic.Find(p.Trait)?.Directed == (p.TargetId != null) &&
            book.Scenes.Any(s => s.Chapter == p.Chapter && s.Passage.Contains(p.Evidence.Split(" · ")[^1], StringComparison.Ordinal))),
            "Every estimate has a literal, chapter-local citation and a matching characteristic scope.");
        Check.Throws<OperationCanceledException>(() => ProfileConduct.Analyse(book, cast, new CancellationToken(true)),
            "A cancelled book scan must stop immediately.");
        Console.WriteLine("Passed attributed conduct, explicit listeners, personal decisions and contrary evidence.");
    }

    private static Scene Passage(string id, int chapter, string text, bool alternate = false) => new()
    {
        Id = id, Chapter = chapter, ViewpointId = alternate ? "a" : FullBookCompiler.BaselineId, Passage = text,
        Speech = SpeechAttribution.QuotationRanges(text).Select(r =>
            new SpokenSpan(r.Start.Value, r.End.Value - r.Start.Value, "navigator")).ToList()
    };
}
