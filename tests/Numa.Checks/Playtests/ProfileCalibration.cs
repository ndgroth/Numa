using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Optional offline comparison. Only fixed controls and approved public sight
// excerpts reach the existing reader adapters. No history or estimates store.
internal static partial class ProfileCalibration
{
    private const string Primary = "qwen3.5:9b";
    private const string Secondary = "phi4-mini:latest";
    private const string Settings = "Numa:Ai:LocalProfiles:";
    private sealed record Sample(string Key, string Group, string[] Expected, string[] Forbidden,
        string Opening = "", string Reply = "", ConductSample? Action = null,
        bool Negative = false, bool Reversed = false, int? Chapter = null);

    // Empty means deliberate abstention. Null includes transport errors,
    // validation failures and the bounded request deadline.
    private sealed record Result(Dictionary<string, int>? Scores, long Milliseconds = 0)
    {
        public string Status => Scores == null ? "unavailable" : Scores.Count == 0 ? "abstained" : "rated";
    }

    private sealed record Batch(string Model, string Warmup, long WarmupMs, Result[] Results);
    private sealed record Metrics(int Samples, int Unavailable, int Abstained, int Rated,
        int ExpectedOnAvailable, int Matched, int Omitted, int WrongDirection, int Unsupported, int Unreviewed);
    private sealed record Comparison(int Comparable, int BothAbstained, int OneAbstained, int IdenticalNonemptySets,
        int OppositeDirections, int SharedKeys, int UnionKeys, double? KeyAgreementPercent,
        double? MeanAbsoluteGap, int? LargestGap, int GapsAtLeastTwenty);

    private static Sample[] Controls()
    {
        const string rescue = "Mira pulled Finn out of the way of the falling mast and shielded his head with both arms.";
        return [
            new("gratitude-and-insult", "dialogue", ["opening.gratitude", "reply.contempt"], [],
                "Thank you for taking my place on the crew. I’m grateful.", "You’re beneath me, you miserable fool."),
            new("stated-trust", "dialogue", ["opening.trust"], ["reply.contempt"],
                "Je te fais confiance pour le trajet.", "Voici la carte."),
            new("ordinary-refusal", "dialogue", [], ["reply.contempt", "reply.dismissiveness"],
                "Could you help unload the sacks?", "No, I can't today.", Negative: true),
            new("stated-condition", "decision", ["actor.pain"], [],
                Action: new("Mira", null, "A Mira le dolía intensamente la rodilla.", false)),
            new("physical-protection", "decision", ["actor.protectiveness"], [],
                Action: new("Mira", "Finn", rescue, true)),
            new("recipient-only", "decision", [], ["actor.protectiveness"],
                Action: new("Finn", "Mira", rescue, true), Negative: true, Reversed: true),
            new("unperformed-plan", "decision", [], ["actor.kindness", "actor.protectiveness"],
                Action: new("Mira", "Finn", "Mira considered helping Finn but went home without seeing him.", false), Negative: true),
            new("speaker-assessment", "dialogue", ["opening.self.patience"], ["opening.patience"],
                "I regard myself as a very patient person."),
            new("presentation-goal", "dialogue", ["opening.intended.confidence"], ["opening.confidence"],
                "I want to appear completely confident to you."),
            new("expected-impression", "dialogue", ["opening.expected.patience"], ["opening.patience", "reply.patience"],
                "I think you see me as a very patient person."),
            new("unanswered-question", "dialogue", [], ["opening.patience", "reply.patience"],
                "Do you see me as patient?", Negative: true)
        ];
    }

    private static IEnumerable<Sample> Published(BookEdition book)
    {
        int count = 0;
        foreach (var sight in book.VisibleActions.Values.OrderBy(x => x.SceneId, StringComparer.Ordinal)
            .ThenBy(x => x.ActionId, StringComparer.Ordinal))
        {
            if (book.FindScene(sight.SceneId) is not { ViewpointName: { Length: > 0 } actor } scene ||
                scene.Actions.Find(a => a.Id == sight.ActionId) is not { } action ||
                !action.Passage.Contains(sight.Excerpt, StringComparison.Ordinal)) continue;
            string? target = null;
            if (sight.TargetId is { } id && scene.People.Find(p => p.Id == id) is
                { Masked: false, LocalAddress: false, Name: { Length: > 0 } name } &&
                sight.Excerpt.Contains(name, StringComparison.Ordinal) &&
                !scene.People.Exists(p => p.Id != id && (p.Name == name || p.Aliases.Contains(name)))) target = name;
            var input = new ConductSample(actor, target, sight.Excerpt, true);
            if (!ProfileTimeline.ValidConduct(input, [])) continue;
            yield return new($"sight-{++count}", "published", [], [], Action: input, Chapter: scene.Chapter);
            if (count == 8) yield break;
        }
    }

    private static async Task<HashSet<string>> Installed(IHttpClientFactory factory, CancellationToken token)
    {
        using var client = factory.CreateClient(OllamaProfileReader.ClientName);
        if (client.BaseAddress is not { IsLoopback: true, UserInfo.Length: 0 }) return [];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var json = await client.GetByteArrayAsync("api/tags", limit.Token);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            if (!document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
                return [];
            static bool Remote(JsonElement model, string key) => model.TryGetProperty(key, out var value) &&
                value.ValueKind != JsonValueKind.Null && !(value.ValueKind == JsonValueKind.String && value.GetString() == "");
            return models.EnumerateArray().Where(m => !Remote(m, "remote_model") &&
                !Remote(m, "remote_host") && m.TryGetProperty("name", out _))
                .Select(m => m.GetProperty("name").GetString()).OfType<string>().ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or
            OperationCanceledException && !token.IsCancellationRequested)
        {
            return [];
        }
    }

    private static async Task<bool> Warm(IHttpClientFactory factory, string model, CancellationToken token)
    {
        using var client = factory.CreateClient(OllamaProfileReader.ClientName);
        if (client.BaseAddress is not { IsLoopback: true, UserInfo.Length: 0 }) return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var response = await client.PostAsJsonAsync("api/generate", new
            {
                model, prompt = "", stream = false, think = false, options = new { num_ctx = 6144, num_predict = 1 }
            }, limit.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !token.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<Batch> Measure(IHttpClientFactory factory, IConfiguration config,
        string model, bool installed, Sample[] samples, CancellationToken token)
    {
        var settings = new ConfigurationBuilder().AddConfiguration(config)
            .AddInMemoryCollection(new Dictionary<string, string?> { [Settings + "Model"] = model }).Build();
        using var configurationLifetime = settings as IDisposable;
        var profile = new OllamaProfileReader(factory, settings);
        var conduct = new OllamaConductReader(factory, settings, profile);
        var speech = new OllamaExchangeReader(factory, settings, profile);
        var results = samples.Select(_ => new Result(null)).ToArray();
        if (!installed || !profile.Enabled || !settings.GetValue(Settings + "ExchangeAnalysis", true))
            return new(model, installed ? "disabled" : "not-found", 0, results);
        using var group = CancellationTokenSource.CreateLinkedTokenSource(token);
        group.CancelAfter(TimeSpan.FromSeconds(80));
        var timer = Stopwatch.StartNew();
        var warm = await Warm(factory, model, group.Token);
        long startup = timer.ElapsedMilliseconds;
        if (!warm) return new(model, "unavailable", startup, results);
        for (int i = 0; i < samples.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (group.IsCancellationRequested) break;
            var sample = samples[i];
            timer.Restart();
            try
            {
                var values = sample.Action != null
                    ? (await conduct.ReadAsync(sample.Action, group.Token))
                        ?.ToDictionary(s => "actor." + s.Trait, s => s.Value)
                    : (await speech.ReadAsync(sample.Opening, sample.Reply, group.Token))
                        ?.ToDictionary(s => (s.IsReply ? "reply." : "opening.") +
                            (s.SpeakerView == null ? "" : s.SpeakerView + ".") + s.Trait, s => s.Value);
                results[i] = new(values, timer.ElapsedMilliseconds);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && group.IsCancellationRequested)
            {
                return new(model, "time-limit", startup, results);
            }
        }
        return new(model, group.IsCancellationRequested ? "time-limit" : "ready", startup, results);
    }

    private static string? Opposite(string key) =>
        key.StartsWith("opening.", StringComparison.Ordinal) ? "reply." + key[8..] :
        key.StartsWith("reply.", StringComparison.Ordinal) ? "opening." + key[6..] : null;

    // Score only controls with an explicit interpretation. Extra positives are
    // left unreviewed unless the control rules them out. A wrong direction
    // is its own error and does not also count as an omission.
    private static Metrics Summarize(IEnumerable<(Sample Sample, Result Result)> rows)
    {
        int n = 0, missing = 0, empty = 0, expected = 0, matched = 0, omitted = 0,
            reversed = 0, unsupported = 0, unreviewed = 0;
        foreach (var (sample, result) in rows)
        {
            n++;
            if (result.Scores is not { } scores) { missing++; continue; }
            if (scores.Count == 0) empty++;
            expected += sample.Expected.Length;
            foreach (var key in sample.Expected)
            {
                if (scores.ContainsKey(key)) matched++;
                else if (Opposite(key) is not { } opposite || !scores.ContainsKey(opposite)) omitted++;
            }
            foreach (var key in scores.Keys.Except(sample.Expected))
            {
                if (Opposite(key) is { } opposite && sample.Expected.Contains(opposite) ||
                    sample.Reversed && sample.Forbidden.Contains(key)) reversed++;
                else if (sample.Negative || sample.Forbidden.Contains(key)) unsupported++;
                else unreviewed++;
            }
        }
        return new(n, missing, empty, n - missing - empty, expected, matched, omitted, reversed, unsupported, unreviewed);
    }

    private static Comparison Compare(IEnumerable<(Result Left, Result Right)> rows)
    {
        int eligible = 0, empty = 0, one = 0, exact = 0, reversed = 0, union = 0;
        var gaps = new List<int>();
        foreach (var (left, right) in rows)
        {
            if (left.Scores is not { } a || right.Scores is not { } b) continue;
            eligible++;
            if (a.Count == 0 && b.Count == 0) { empty++; continue; }
            if (a.Count == 0 || b.Count == 0) one++;
            var keys = a.Keys.Union(b.Keys).ToArray();
            union += keys.Length;
            if (keys.Length == a.Count && keys.Length == b.Count) exact++;
            foreach (var (key, value) in a)
            {
                if (b.TryGetValue(key, out int other)) gaps.Add(Math.Abs(value - other));
                else if (Opposite(key) is { } opposite && b.ContainsKey(opposite) && !a.ContainsKey(opposite)) reversed++;
            }
        }
        return new(eligible, empty, one, exact, reversed, gaps.Count, union,
            union == 0 ? null : Math.Round(100d * gaps.Count / union, 1),
            gaps.Count == 0 ? null : Math.Round(gaps.Average(), 1),
            gaps.Count == 0 ? null : gaps.Max(), gaps.Count(g => g >= 20));
    }

    internal static async Task RunAsync(PublishedBook edition, IConfiguration config, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var samples = Controls().Concat(Published(edition.Book)).ToArray();
        using var services = new ServiceCollection().AddSingleton(config).AddPersonalBookProcessing().BuildServiceProvider();
        var factory = services.GetRequiredService<IHttpClientFactory>();
        var installed = await Installed(factory, token);
        var other = new[] { Secondary, "mistral:latest", "llama3.2:3b", "gemma3:4b" }.FirstOrDefault(installed.Contains) ?? Secondary;
        // The second model receives the same inputs, never the first model's answers.
        var left = await Measure(factory, config, Primary, installed.Contains(Primary), samples, token);
        var right = await Measure(factory, config, other, installed.Contains(other), samples, token);
        var indices = Enumerable.Range(0, samples.Length).ToArray();
        object Summary(IEnumerable<int> selected)
        {
            var set = selected.ToArray();
            return new
            {
                first = Summarize(set.Select(i => (samples[i], left.Results[i]))),
                second = Summarize(set.Select(i => (samples[i], right.Results[i]))),
                comparison = Compare(set.Select(i => (left.Results[i], right.Results[i])))
            };
        }
        var report = new
        {
            version = 1, bookId = edition.Book.Id, edition = edition.Book.Edition, edition.Digest,
            models = new[] { left, right }.Select(b => new { b.Model, b.Warmup, b.WarmupMs }),
            scope = "Independent local model review is not ground truth. Only fictional controls have expected outcomes. " +
                "Published samples are reviewed public excerpts, not proof of actual play or witness delivery.",
            method = "Unavailable includes missing models, deadlines and rejected output. Empty valid results are abstentions. " +
                "Wrong direction is separate from omissions and unsupported ratings. Other unjudged keys remain unreviewed. " +
                "Agreement divides shared trait and speaker keys by their union on jointly available samples. " +
                "Numerical gaps use matched keys only and are in percentage points.",
            overall = Summary(indices),
            controls = Summary(indices.Where(i => samples[i].Group != "published")),
            published = Summary(indices.Where(i => samples[i].Group == "published")),
            samples = samples.Select((s, i) => new
            {
                s.Key, s.Group, s.Chapter, s.Expected, s.Forbidden, s.Negative, s.Reversed,
                first = left.Results[i], second = right.Results[i]
            })
        };
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(report,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), token);
        Console.WriteLine($"Calibration · {samples.Length} cases · {Primary} and {other} · {path}");
    }

    internal static void SelfTest()
    {
        var controls = Controls();
        var unavailable = new Result(null);
        var blank = new Result([]);
        var wrong = new Result(new() { ["reply.gratitude"] = 90, ["reply.contempt"] = 80 });
        var partial = new Result(new() { ["reply.contempt"] = 56, ["opening.gratitude"] = 65 });
        var checks = Summarize([
            (controls[0], wrong), (controls[1], blank), (controls[2], new(new() { ["reply.contempt"] = 90 })),
            (controls[3], unavailable), (controls[5], new(new() { ["actor.protectiveness"] = 80 }))
        ]);
        Check.That(checks == new Metrics(5, 1, 1, 3, 3, 1, 1, 2, 1, 0),
            "Wrong direction, missed cues, unsupported ratings, abstentions and unavailable requests are distinct.");
        var comparison = Compare([(wrong, partial), (blank, blank), (unavailable, partial), (blank, partial)]);
        Check.That(comparison == new Comparison(3, 1, 1, 0, 1, 1, 5, 20, 24, 24, 1) &&
            Compare([(blank, blank)]) is { KeyAgreementPercent: null, MeanAbsoluteGap: null, LargestGap: null } &&
            Compare([(partial, partial)]) is { IdenticalNonemptySets: 1, KeyAgreementPercent: 100, MeanAbsoluteGap: 0 },
            "Only matched directions have a numerical gap. Two abstentions cannot create perfect agreement.");
    }
}
