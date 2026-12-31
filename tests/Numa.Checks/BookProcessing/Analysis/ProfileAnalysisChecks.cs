using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileAnalysisChecks
{
    private static BookEdition Lagoon() => new()
    {
        Id = "lagoon", Edition = "2",
        Characters =
        [
            new() { Id = "ferry", Name = "Mira Vale", Aliases = ["Mira"] },
            new() { Id = "chief", Name = "Lio", Aliases = ["Captain"] },
            new() { Id = "other", Name = "Nell", Aliases = ["Captain"] }
        ],
        Scenes =
        [
            new() { Id = "r", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                Passage = "Mira Vale was strong. Mira was cruel to Lio. Mira trusted Nell. Lio’s contempt for Mira was 85%. " +
                    "Nell might need surgery. Mira said Lio was weak. “Lio was sadistic. Mira was beautiful.” " +
                    "Mira was not wise. Captain was haughty. Nell would be unable to walk after the operation." },
            new() { Id = "t", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                Passage = "Mira’s mobility was 90%. Ten minutes later, after surgery, Mira could barely walk. " +
                    "Mira was in severe pain. Two hours later, Mira could walk unaided again." },
            new() { Id = "u", Chapter = 3, ViewpointId = "chief", Passage = "Nell was exhausted. Lio was angry with Mira." },
            new() { Id = "v", Chapter = 4, ViewpointId = FullBookCompiler.BaselineId,
                Passage = "Mira underwent surgery. Lio was quick-tempered. A dress hung in the doorway." }
        ]
    };

    internal static async Task RunAsync()
    {
        var book = Lagoon();
        var points = ProfileAnalysis.Analyze(book);
        var opening = points.Where(p => p.Chapter == 1).ToArray();
        Check.That(opening.Length == 4 &&
            opening.Any(p => p is { ActorId: "ferry", TargetId: null, Trait: "strength", Value: 75 }) &&
            opening.Any(p => p is { ActorId: "ferry", TargetId: "chief", Trait: "cruelty" }) &&
            opening.Any(p => p is { ActorId: "ferry", TargetId: "other", Trait: "trust" }) &&
            opening.Any(p => p is { ActorId: "chief", TargetId: "ferry", Trait: "contempt", Value: 85 }),
            "named evidence, directional attitudes and stated percentages exclude guesses, dialogue, hearsay and ambiguous names");
        var mobility = points.Where(p => p.Trait == "mobility").ToArray();
        Check.That(mobility is [{ Minute: 0, Value: 90 }, { Minute: 10, Step: true, Value: 25 },
                { Minute: 130, Step: false, Value: 75 }] &&
            ProfileTimeline.Evaluate(mobility, 2, 9) == 90 && ProfileTimeline.Evaluate(mobility, 2, 70) == 50 &&
            points.Any(p => p is { ActorId: "ferry", Trait: "pain", Minute: 10, Value: 75, Step: true }),
            "a documented acute limitation starts immediately and the later recovery can be gradual");
        Check.That(points.Where(p => p.Chapter == 3).All(p => p.SceneId == "u") &&
            points.Any(p => p is { ActorId: "chief", TargetId: "ferry", Trait: "anger", SceneId: "u" }) &&
            points.Where(p => p.Chapter == 4).Single() is { ActorId: "chief", Trait: "quickTemper" } &&
            points.All(p => p.Evidence?.Length > 0),
            "an alternate encounter stays local, a procedure alone supplies no score, and every proposal has a citation");
        await Assessments(book);
        await ProfileCastChecks.RunAsync();
        await Introductions();
        Observations();
        TimedMeasurements();
        LiteraryTraits();
        RiskAndGain();
        Console.WriteLine("Passed cited profile estimates, private cast ratings, role bindings, treatment and recovery checks.");
    }

    private static void LiteraryTraits()
    {
        var defaults = ProfileCharacteristic.Defaults;
        Check.That(defaults.All(t => ProfileCharacteristic.ValidKey(t.Key) && !string.IsNullOrWhiteSpace(t.Description)
                && ProfileCharacteristic.Find(t.Label) == t) &&
            defaults.DistinctBy(t => t.Key, StringComparer.OrdinalIgnoreCase).Count() == defaults.Count &&
            LlamaProfileReader.Candidates(null).Count() <= ProfilePointValidator.EstimateLimit &&
            LlamaProfileReader.Candidates("other").Count() <= ProfilePointValidator.EstimateLimit,
            "Each scope's model candidates fit one batch and each English definition leads back to a unique editable key.");

        var book = Lagoon();
        book.Scenes.Add(new()
        {
            Id = "reef", Chapter = 5, ViewpointId = FullBookCompiler.BaselineId,
            Passage = "Mira was brave. Mira was afraid. Mira was observant. Mira was proud. " +
                "Mira was secretive. Mira resented Lio. Mira forgave Nell. Lio sought revenge on Mira. " +
                "Lio was very curious. Nell was beautiful. Mira was feminine. Nell was not vain. " +
                "Mira might have deceived Nell. Captain was resourceful. Lio was protective of Lio."
        });
        book.Scenes.Add(new()
        {
            Id = "isle", Chapter = 6, ViewpointId = "chief", ViewpointTraits = ["dutiful but mischievous", "ambitious"],
            Passage = "Mira was courageous. Nell was full of remorse. Lio forgave Mira. " +
                "Mira wanted revenge on Nell. Lio was not vain. Nell lied to Lio."
        });
        book.Scenes.Add(new()
        {
            Id = "harbour", Chapter = 7, ViewpointId = FullBookCompiler.BaselineId,
            Passage = "Mira’s self-control was 40%. Nell’s sense of duty was 89%. " +
                "Mira’s desire for revenge against Lio was 0%. Lio’s deduction was high. " +
                "Mira’s courage toward Lio was high. Lio’s deception was high. " +
                "Mira was hopeful. Mira’s vanity was low. Mira’s vanity was high."
        });
        var points = ProfileAnalysis.Analyze(book);
        var reef = points.Where(p => p.Chapter == 5).ToArray();
        Check.That(reef.Where(p => p.ActorId == "ferry" && p.TargetId == null).Select(p => p.Trait).Order()
                .SequenceEqual(["attention", "courage", "fear", "femininity", "pride", "secrecy"]) &&
            reef.Any(p => p is { ActorId: "other", Trait: "beauty" }) &&
            reef.Any(p => p is { ActorId: "chief", Trait: "curiosity", Value: 90 }) &&
            reef.Any(p => p is { ActorId: "ferry", TargetId: "chief", Trait: "resentment" }) &&
            reef.Any(p => p is { ActorId: "chief", TargetId: "ferry", Trait: "revenge" }) &&
            reef.Any(p => p is { ActorId: "ferry", TargetId: "other", Trait: "forgiveness" }) && reef.Length == 11,
            "Fear and courage can coexist. Attention, pride, secrecy, appearance and forgiveness imply no other score.");
        var isle = points.Where(p => p.Chapter == 6).ToArray();
        Check.That(isle.All(p => p.SceneId == "isle") &&
            isle.Select(p => p.Trait).Order().SequenceEqual(
                ["ambition", "courage", "deception", "duty", "forgiveness", "mischief", "remorse", "revenge"]) &&
            isle.Any(p => p is { ActorId: "chief", TargetId: "ferry", Trait: "forgiveness", ThroughChapter: 6 } &&
                p.Evidence!.Contains("Lio forgave Mira.")) &&
            isle.Any(p => p is { ActorId: "other", Trait: "remorse", ThroughChapter: 6 }),
            "Direct evidence keeps its own wording, route, actor and target alongside the viewpoint labels.");
        var harbour = points.Where(p => p.Chapter == 7).ToArray();
        Check.That(harbour.Length == 5 && harbour.Any(p => p is { Trait: "selfControl", Value: 40 }) &&
            harbour.Any(p => p is { Trait: "duty", Value: 89 }) &&
            harbour.Any(p => p is { Trait: "revenge", Value: 0, TargetId: "chief" }) &&
            harbour.Any(p => p is { Trait: "deduction", Value: 75 }) &&
            harbour.Any(p => p is { Trait: "hope", ThroughChapter: 7 }),
            "Measurements use the editor's labels, reject mismatched scopes and leave conflicting values unknown. " +
            string.Join(", ", harbour.Select(p => $"{p.Trait} {p.Value} toward {p.TargetId}")));
    }

    private static void RiskAndGain()
    {
        var book = new BookEdition
        {
            Id = "auction", Edition = "1",
            Characters =
            [
                new() { Id = "bidder", Name = "Iris", PublicDescription = "An avaricious collector." },
                new() { Id = "dealer", Name = "Emil" },
                new() { Id = "owner", Name = "Cleo" }
            ],
            Scenes =
            [
                new() { Id = "opening", Chapter = 1, ViewpointId = "bidder",
                    ViewpointTraits = ["reckless yet resourceful"], Passage = "Emil was ambitious. Cleo was brave." },
                new() { Id = "sale", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Emil was greedy. Iris was foolhardy. Cleo was careless. Cleo was not greedy. " +
                        "Iris’s greed toward Emil was high. Emil’s recklessness was 0%." }
            ]
        };
        var points = ProfileAnalysis.Analyze(book);
        string[] Traits(string id, int chapter) => points.Where(p => p.ActorId == id && p.Chapter == chapter)
            .Select(p => p.Trait).Order().ToArray();
        Check.That(points.All(p => p.TargetId == null && p.Evidence?.Length > 0) &&
            Traits("bidder", 1).SequenceEqual(["greed", "recklessness", "resourcefulness"]) &&
            Traits("dealer", 1).SequenceEqual(["ambition"]) && Traits("owner", 1).SequenceEqual(["courage"]) &&
            Traits("owner", 2).SequenceEqual(["carelessness"]) && Traits("bidder", 2).SequenceEqual(["recklessness"]) &&
            Traits("dealer", 2).SequenceEqual(["greed", "recklessness"]) &&
            points.Any(p => p is { ActorId: "dealer", Trait: "recklessness", Value: 0 }),
            "Greed and recklessness need their own personal evidence, independent of ambition, carelessness and courage.");
    }

    private static async Task Introductions()
    {
        var book = new BookEdition
        {
            Id = "festival", Edition = "1",
            Characters =
            [
                new() { Id = "usher", Name = "Ada", PublicDescription = "Ada knows the route well enough to describe it from memory." },
                new() { Id = "artist", Name = "Jay", PublicDescription = "Jay knows the gesture Ada uses to signal a change." },
                new() { Id = "lead", Name = "Vic", PublicDescription = "An honest musician. Vic will be weary later." }
            ],
            Scenes =
            [
                new() { Id = "r", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Ada instructed Jay to wait outside. Jay laughed aloud. Ada listened until Jay had finished." },
                new() { Id = "a", Chapter = 1, ViewpointId = "usher", People = [new() { Id = "artist", Name = "Jay" }],
                    ViewpointTraits = ["weary yet confident", "not impatient", "Jay was afraid and angry", "haughty"] },
                new() { Id = "b", Chapter = 3, ViewpointId = "lead", Passage = "Vic labelled the equipment." }
            ]
        };
        var points = await ProfileAnalysis.AnalyzeAsync(book, (_, _) => Task.FromResult<byte[]?>(null),
            introductions: new Dictionary<string, CharacterIntro> { ["lead"] = new("A musician", "Vic is intelligent.") });
        Check.That(points.Where(p => p.SceneId == "a").Select(p => p.Trait).Order().SequenceEqual(["confidence", "energy"]) &&
            points.Any(p => p is { ActorId: "usher", Trait: "memory", Chapter: 1 }) &&
            points.Any(p => p is { ActorId: "artist", TargetId: "usher", Trait: "familiarity", Chapter: 1 }) &&
            points.Any(p => p is { ActorId: "usher", TargetId: "artist", Trait: "authority" }) &&
            points.Any(p => p is { ActorId: "usher", Trait: "patience" }) &&
            points.Any(p => p is { ActorId: "artist", Trait: "amusement" }),
            "opening profiles and compound labels stay attached to their own roles, encounters and directions");
        var lead = points.Where(p => p.ActorId == "lead").ToArray();
        Check.That(lead.All(p => p.Chapter == 3 && p.ThroughChapter == 3) &&
            lead.Select(p => p.Trait).Order().SequenceEqual(["honesty", "intelligence", "organisation"]),
            "late-arriving catalogue and role evidence is dated to the introduction and excludes forecasts");
    }

    private static void TimedMeasurements()
    {
        var book = Lagoon();
        book.Scenes.Add(new()
        {
            Id = "dock", Chapter = 5, ViewpointId = FullBookCompiler.BaselineId,
            Passage = "Mira’s strength was 80%. Ten minutes later, the bell rang. " +
                "Mira’s strength fell to 20% after surgery. Two hours later, Mira’s strength was 60%. " +
                "Lio’s coerciveness was high. Nell’s authority was low."
        });
        var points = ProfileAnalysis.Analyze(book).Where(p => p.Chapter == 5).ToArray();
        var values = points.Where(p => p.Trait == "strength").ToArray();
        Check.That(ProfileTimeline.Evaluate(values, 5, 9) == 80 && ProfileTimeline.Evaluate(values, 5, 10) == 20 &&
            ProfileTimeline.Evaluate(values, 5, 70) == 40 && ProfileTimeline.Evaluate(values, 5, 130) == 60 &&
            points.Any(p => p is { ActorId: "chief", Trait: "coerciveness", Value: 75 }) &&
            points.Any(p => p is { ActorId: "other", Trait: "authority", Value: 25 }),
            "the clock advances between observations, abrupt changes never start early and ordinary measurements interpolate. " +
            string.Join(", ", points.Select(p => $"{p.ActorId} {p.Trait} {p.Value} at {p.Minute} (step {p.Step})")));
    }

    private static void Observations()
    {
        var book = Lagoon();
        const string self = "“I’m very tired.”";
        const string complaint = "“I’m tired of waiting.”";
        book.Scenes.Add(new()
        {
            Id = "w", Chapter = 5, ViewpointId = FullBookCompiler.BaselineId,
            Passage = self + "\n" + complaint + "\nLio, however, was very frightened by the noise. " +
                "Mira, who was wise, waited by the door. Nell climbed the stairs. " +
                "Nell was angry, according to Lio. Mira would have walked to the gate. " +
                "Mira was strong. After the operation, Mira was weak.",
            Speech = [new(0, self.Length, "ferry"), new(self.Length + 1, complaint.Length, "other")]
        });
        var points = ProfileAnalysis.Analyze(book).Where(p => p.Chapter == 5).ToArray();
        Check.That(points.Length == 6 &&
            points.Any(p => p is { ActorId: "ferry", Trait: "energy", ThroughChapter: 5 }) &&
            points.Any(p => p is { ActorId: "chief", Trait: "fear", ThroughChapter: 5 }) &&
            points.Any(p => p is { ActorId: "ferry", Trait: "wisdom" }) &&
            points.Any(p => p is { ActorId: "other", Trait: "mobility" }) &&
            points.Any(p => p is { ActorId: "ferry", Trait: "strength", Minute: 1, Step: true, Value: 25 }),
            "attributed self-reports, actual motion, direct descriptions, and sequenced events exclude reported or hypothetical actions. " +
            string.Join(", ", points.Select(p => $"{p.ActorId} {p.Trait} {p.Value} at {p.Minute}")));
    }

    private static async Task Assessments(BookEdition book)
    {
        static byte[] Json(object value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web);
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("Mira Vale")));
        var identity = new CastIdentityReview(1, [new("m", "Mira Vale", [], null), new("n", "Nell", [], null)],
            [new("ferry", "Mira Vale", "m", "bound"), new("other", "Nell", "n", "bound")], [], []);
        var record = new CastRelationship("m", "Mira Vale", "n", "Nell", "Ch. 1-2", 1, 2, [1],
            new Dictionary<string, string> { ["coercion"] = "Low", ["sadism"] = "Unknown",
                ["navigation"] = "High", ["cruelty"] = "None shown" },
            "The tests showed Nell’s strength was low. The results confirmed Mira’s endurance was high.",
            "", "cast/vale.md", digest, "interaction", null, null, null);
        const string report = "authoring/cast-relationships.json";
        var files = new Dictionary<string, byte[]>
        {
            ["references.json"] = Json(new { edition = book.Edition, bookId = book.Id,
                manuscript = new { path = "source.md", sha256 = digest }, cast = Array.Empty<object>() }),
            ["authoring/cast.json"] = Json(new { version = 1,
                files = new Dictionary<string, string> { ["vale.md"] = "cast-" + digest + ".md" },
                characters = new[] { new { name = "Mira Vale", profile = "vale.md", roles = new[] { "ferry" } } } }),
            ["authoring/cast-identity-review.json"] = Json(identity),
            [report] = Json(new { version = 1, records = new[] { record } })
        };
        async Task<ProfilePoint[]> Read() =>
            (await ProfileAnalysis.AnalyzeAsync(book, (name, _) => Task.FromResult(files.GetValueOrDefault(name))))
            .Where(p => p.Evidence!.StartsWith("Cast ", StringComparison.Ordinal)).ToArray();
        var cast = await Read();
        var ratings = cast.Where(p => p.TargetId != null).ToArray();
        Check.That(cast.Single(p => p.TargetId == null) is
            { ActorId: "other", Trait: "strength", Value: 25, Chapter: 1, ThroughChapter: 1 },
            "a measured condition requires the named subject and stays in the cited chapter");
        Check.That(ratings.Length == 3 && ratings.All(p => p is
                { ActorId: "ferry", TargetId: "other", Chapter: 1, ThroughChapter: 2, Step: true }) &&
            ratings.Any(p => p is { Trait: "cruelty", Value: 0 }) &&
            ratings.Any(p => p is { Trait: "navigation", Value: 75 }) &&
            ratings.Any(p => p is { Trait: "coerciveness", Value: 25 }) &&
            ProfileTimeline.Evaluate(ratings.Where(p => p.Trait == "cruelty").ToArray(), 3, 0) == null,
            "private profile assessments retain the edition's scales, names, direction and expiry, leaving unknown distinct from zero");
        files[report] = Json(new { version = 1, records = new[] { record with { SourceSha256 = new string('0', 64) } } });
        Check.That((await Read()).Length == 0, "a different source profile cannot authorize a rating");

        const string imported = "authoring/" + BookProjectImporter.ReceiptName;
        var profile = new BookProjectReference("Crew/Pilots/Vale/Profile.md", digest.ToUpperInvariant());
        var register = new BookProjectReference("Crew/Pilots/index.json", new string('b', 64));
        var project = new BookProjectReceipt(1, "source.md", [profile, register], 1, 0, 0, 0, 0);
        var original = record with
        {
            SourcePath = profile.Path, RegisterPath = register.Path, RegisterSha256 = register.Sha256
        };
        files[report] = Json(new { version = 1, records = new[] { original } });
        Check.That((await Read()).Length == 0, "an alternate source path needs the published project's receipt");
        files[imported] = Json(project);
        Check.That((await Read()).SequenceEqual(cast),
            "a verified project source retains the same assessments as its archived profile");
        foreach (var invalid in new[]
        {
            project with { Version = 2 },
            project with { Manuscript = "different.md" },
            project with { References = [profile with { Path = profile.Path.ToLowerInvariant() }, register] },
            project with { References = [profile with { Sha256 = new string('c', 64) }, register] },
            project with { References = [profile, register with { Sha256 = new string('c', 64) }] },
            project with { References = [profile, register, profile] }
        })
        {
            files[imported] = Json(invalid);
            Check.That((await Read()).Length == 0,
                "mismatched or ambiguous project references cannot authorize a rating");
        }
        var forged = profile with { Sha256 = new string('c', 64) };
        files[imported] = Json(project with { References = [forged, register] });
        files[report] = Json(new { version = 1, records = new[] { original with { SourceSha256 = forged.Sha256 } } });
        Check.That((await Read()).Length == 0, "a receipt cannot override the actor's archived profile digest");
    }

    internal static async Task PublishedAsync(BookEdition book, string directory,
        IReadOnlyDictionary<string, CharacterIntro>? introductions = null)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var result = await ProfileAnalysis.LoadAsync(book, async (relative, token) =>
        {
            BookProjectFiles.CheckPath(relative);
            var path = Path.Combine(directory, relative);
            return File.Exists(path) ? await File.ReadAllBytesAsync(path, token) : null;
        }, introductions: introductions);
        var points = result.Points;
        var cast = book.Characters.Select(c => c.Id).Concat(result.Cast.People.Select(p => p.Id)).ToHashSet();
        var identityPath = Path.Combine(directory, "authoring", CastIdentityReview.FileName);
        if (File.Exists(identityPath))
        {
            var review = JsonSerializer.Deserialize<CastIdentityReview>(await File.ReadAllBytesAsync(identityPath),
                JsonSerializerOptions.Web)!;
            Check.That(review.People.Select(p => p.ActorId).Order()
                .SequenceEqual(result.Cast.People.Select(p => p.ActorId).Order()) &&
                result.Cast.People.DistinctBy(p => p.Id).Count() == review.People.Count,
                "every published identity has one distinct private profile, including people with no viewpoint");
            Console.WriteLine($"{result.Cast.People.Count} registered profiles · " +
                $"{result.Cast.People.Count(p => book.Characters.All(c => c.Id != p.Id))} without stable play roles.");
        }
        var chapters = book.Scenes.Select(s => s.Chapter).ToHashSet();
        Check.That(points.All(p => p.Value is >= 0 and <= 100 && p.Minute is >= 0 and < ProfileTimeline.MinutesPerChapter &&
            p.Evidence?.Length > 0 && p.ActorId != p.TargetId && chapters.Contains(p.Chapter) &&
            (p.SceneId == null || book.FindScene(p.SceneId)?.Chapter == p.Chapter)),
            "all profile points use cited, bounded values and matching chapters");
        var directed = points.Where(p => p.Evidence!.StartsWith("Cast assessment", StringComparison.Ordinal)).ToArray();
        if (File.Exists(Path.Combine(directory, "authoring", CastRelationshipReport.FileName)))
            Check.That(directed.Length != 0 && directed.All(p => cast.Contains(p.ActorId) &&
                p.TargetId is { } target && cast.Contains(target) && p.ThroughChapter >= p.Chapter),
                "current published assessments resolve to reader roles or registered private identities");
        Console.WriteLine($"{book.Title} {book.Edition} · {directed.Length} cast ratings and {points.Count - directed.Length} other points in {elapsed.ElapsedMilliseconds} ms.");
        foreach (var role in book.Scenes.Where(s => s.ViewpointId != FullBookCompiler.BaselineId)
            .CountBy(s => s.ViewpointId).OrderByDescending(p => p.Value).Take(4))
        {
            var personal = points.Where(p => p.ActorId == role.Key && p.TargetId == null).ToArray();
            var traits = personal.Select(p => p.Trait).Distinct().Order();
            var name = book.Characters.Find(c => c.Id == role.Key)?.Name ?? role.Key;
            Console.WriteLine($"{name} · {personal.Length} personal points · {string.Join(", ", traits)}");
        }
        ProfileTimelineChecks.PublishedDialogue(book.WithProfileBaseline(points));
    }
}
