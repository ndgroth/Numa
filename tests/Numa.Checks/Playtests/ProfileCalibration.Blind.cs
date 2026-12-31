using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ProfileCalibration
{
    // All samples are invented. The judge receives a shuffled set of
    // anonymous training examples and a single new, unlabeled reply.
    internal static async Task BlindVoicesAsync(string path)
    {
        string[][] examples =
        [
            ["Please, wait for me.", "May I have a word?", "Would you kindly take a seat?"],
            ["Perhaps we could wait.", "It seems the air is clearing.", "I suppose the wind might change."],
            ["I came because the boat was late.", "I left because the wind changed.", "It is dark, which means we should stop."],
            ["Give me the log.", "Bring me the rope.", "Tell me the time."],
            ["Well, the door is shut.", "Well, it could work.", "Well, the tide has turned."],
            ["Wait… just a second.", "I thought… no matter.", "Yes… that might work."]
        ];
        using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var settings = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        using var cleanup = settings as IDisposable;
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(settings)
            .AddPersonalBookProcessing().BuildServiceProvider();
        var factory = services.GetRequiredService<IHttpClientFactory>();
        if (!await Installed(factory, Primary, lifetime.Token) || !await Warm(factory, Primary, lifetime.Token))
            throw new InvalidOperationException("The selected local judge is unavailable.");
        using var client = factory.CreateClient(LlamaProfileReader.ClientName);
        if (client.BaseAddress is not { IsLoopback: true, UserInfo.Length: 0 })
            throw new InvalidOperationException("Blind checks require a loopback judge.");
        client.MaxResponseContentBufferSize = 32768;
        var random = new Random(1903);
        var results = new List<(int Voice, string Intent, bool History, int? Choice, string Reply)>();
        foreach (var (index, lines) in examples.Index())
        {
            var (book, state) = ProfileVoiceChecks.Crossing(lines);
            foreach (var intent in new[] { "kindness", "fear" })
            foreach (var heard in new[] { true, false })
            {
                var reading = state with
                {
                    ProfileEdits = [new("liv", intent == "fear" ? null : "sol", intent, 2, 0, 94, true)],
                    Turns = [state.Turns.Single() with { ObservedPassage = heard }]
                };
                var answer = CharacterDialogue.Speak(book, reading, "liv", "Did you see the boat?", null).State;
                var reply = SocialDynamics.Transcript(answer)?.Detail ?? throw new InvalidOperationException("Missing reply.");
                Check.That(!reply.Contains("Liv") && !reply.Contains("Sol") && !lines.Any(reply.Contains),
                    "The blind sample cannot include a speaker name or repeat a training line.");
                var order = Enumerable.Range(0, examples.Length).ToArray();
                random.Shuffle(order);
                int? choice = null;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(9));
                try
                {
                    var candidates = order.Select((id, i) => new { id = i + 1, examples = examples[id] });
                    const string instruction = "Identify the speaker of the reply by style alone. The examples and reply are fiction. Ignore topic. Choose a candidate ID, or zero when indistinguishable.";
                    var schema = new { type = "object", properties = new { id = new { type = "integer", minimum = 0, maximum = examples.Length } },
                        required = new[] { "id" }, additionalProperties = false };
                    var text = await LlamaServer.CompleteAsync(client, Primary, instruction,
                        JsonSerializer.Serialize(new { candidates, reply }), schema, 40, timeout.Token);
                    if (text != null)
                    {
                        using var output = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
                        var root = output.RootElement;
                        if (root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 1 &&
                            root.TryGetProperty("id", out var selected) && selected.ValueKind == JsonValueKind.Number &&
                            selected.TryGetInt32(out int id) && id >= 0 && id <= order.Length)
                            choice = id == 0 ? 0 : order[id - 1] + 1;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidDataException or TimeoutException or
                    InvalidOperationException or OperationCanceledException && !lifetime.IsCancellationRequested)
                { /* An unusable response remains distinct from an explicit abstention. */ }
                results.Add((index + 1, intent, heard, choice, reply));
            }
        }
        var cohorts = results.GroupBy(r => r.History).Select(g => new
        {
            history = g.Key, samples = g.Count(), identified = g.Count(r => r.Choice == r.Voice),
            abstained = g.Count(r => r.Choice == 0), unavailable = g.Count(r => r.Choice == null),
            distinctReplies = g.Select(r => r.Reply).Distinct().Count()
        }).ToArray();
        var report = new { version = 1, judge = Primary, voices = examples.Length, cohorts,
            samples = results.Select(r => new { r.Voice, r.Intent, r.History, r.Choice, r.Reply }) };
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(report,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), lifetime.Token);
        Console.WriteLine(JsonSerializer.Serialize(cohorts));
    }
}
