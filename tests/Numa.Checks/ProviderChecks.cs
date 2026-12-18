using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal sealed class TestTaskSettings(IReadOnlyDictionary<StoryTask, ModelTaskSettings> settings) : IModelTaskSettings
{
    public Task<ModelTaskSettings> GetAsync(StoryTask task, CancellationToken cancellationToken = default) =>
        Task.FromResult(settings[task]);
}

internal sealed class ProviderStub : HttpMessageHandler
{
    internal Func<string, JsonElement, string> Reply { get; set; } = (_, _) => "{}";
    internal JsonElement LastInput { get; private set; }
    internal string? LastModel { get; private set; }
    internal string? LastEffort { get; private set; }
    internal int Calls { get; private set; }
    internal object? Usage { get; set; }
    internal string? FinishReason { get; set; }
    internal HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;
    internal int LastMaxTokens { get; private set; }
    internal string? ErrorBody { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var body = await request.Content!.ReadAsStringAsync(token);
        using var envelope = JsonDocument.Parse(body);
        LastModel = envelope.RootElement.GetProperty("model").GetString();
        LastMaxTokens = envelope.RootElement.GetProperty("max_tokens").GetInt32();
        LastEffort = envelope.RootElement.TryGetProperty("reasoning", out var reasoning)
            ? reasoning.GetProperty("effort").GetString() : null;
        var messages = envelope.RootElement.GetProperty("messages");
        var instruction = messages[0].GetProperty("content").GetString()!;
        using var input = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
        LastInput = input.RootElement.Clone();
        Calls++;
        var content = Reply(instruction, LastInput);
        var result = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content }, finish_reason = FinishReason } },usage=Usage });
        var responseBody = StatusCode == HttpStatusCode.OK ? result : ErrorBody ?? result;
        return new HttpResponseMessage(StatusCode) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
    }

    internal static (StoryWriter Writer, MenuComposer Menus) Services(HttpClient http, bool enabled,
        AiCreditAccess? creditAccess = null, IAiCreditStore? creditStore = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:Enabled"] = enabled.ToString(),
            ["Numa:Ai:ApiKey"] = "in-memory-test-value",
            ["Numa:Ai:Endpoint"] = "https://numa.invalid/test",
            ["Numa:Ai:Tasks:ActionSelection:Model"] = "test/action",
            ["Numa:Ai:Tasks:ActionSelection:ReasoningEffort"] = "low",
            ["Numa:Ai:Tasks:Reasoning:Model"] = "test/reasoning",
            ["Numa:Ai:Tasks:Reasoning:ReasoningEffort"] = "high",
            ["Numa:Ai:Tasks:Prose:Model"] = "test/prose",
            ["Numa:Ai:Tasks:Prose:ReasoningEffort"] = "medium"
        }).Build();
        var models = new TestTaskSettings(new Dictionary<StoryTask, ModelTaskSettings>
        {
            [StoryTask.ActionSelection] = new("test/action", "low", null),
            [StoryTask.Reasoning] = new("test/reasoning", "high", null),
            [StoryTask.VoiceAnalysis] = new("test/voice", "high", null),
            [StoryTask.Prose] = new("test/prose", "medium", null)
        });
        var provider = new OpenRouterClient(http, config, models, NullLogger<OpenRouterClient>.Instance,
            creditAccess: creditAccess, creditStore: creditStore);
        return (new StoryWriter(provider), new MenuComposer(provider, creditAccess));
    }
}

internal static class ProviderChecks
{
    internal static async Task RunAsync(PublishedBook published)
    {
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, true);
        var initial = StoryEngine.Start(published.Book);
        var scene = published.Scene(initial.SceneId);
        var legal = StoryEngine.Available(published.Book, initial);
        var offline = StoryEngine.Suggest(published.Book, initial).Select(a => a.Id).ToArray();
        var action = legal.Single(a => a.Id == "open-gate");
        Check.That((await menus.GenerateAsync(published,initial)).Select(c=>c.Id).SequenceEqual(offline) &&
            stub.Calls==0,"opening a book cannot send its text to the menu provider");
        var custom=StoryEngine.Apply(published.Book,initial,"recall-photo");
        var local=StoryEngine.Suggest(published.Book,custom).Select(a=>a.Id).ToArray();
        Task<List<ChoiceCard>> AfterPrompt()=>menus.GenerateAsync(published,custom,custom.Turns[^1].Label);

        foreach (var reply in new[]
        {
            "not JSON", """["choice-1"]""", """{"choices":["choice-1","give-master-key"]}""",
            """{"choices":["choice-1","choice-1"]}""", """{"choices":["choice-2","choice-3"]}""",
            """{"choices":["choice-1"]}""", """{"choices":["x","y","z","a","b"]}"""
        })
        {
            stub.Reply = (_, _) => reply;
            var cards = await AfterPrompt();
            Check.That(cards.Select(c => c.Id).SequenceEqual(local), "invalid or stagnant selection falls back to local suggestions");
        }
        stub.Reply = (_, _) => """{"choices":["choice-2","choice-1"]}""";
        var ordered = await AfterPrompt();
        Check.That(stub.LastModel == "test/action" && stub.LastEffort == "low", "menu uses action-selection model and effort");
        Check.That(ordered.Select(c => c.Id).SequenceEqual(["answer-karla", "open-gate"]) &&
            ordered[0].Label == legal.Single(a => a.Id == "answer-karla").Label, "valid provider order retains authored labels");
        var expectedContext = published.ContextFor(scene, initial).ToArray();
        Check.That(stub.LastInput.GetProperty("observations").EnumerateArray().Select(c => c.GetString()).SequenceEqual(published.ContextFor(scene,custom)),
            "model menu receives only the scene's permitted public observations");

        stub.Reply = (_, _) => """{"action":"confirm-unsupported"}""";
        Check.That(await writer.InterpretAsync(scene, legal, "Something impossible") is null, "interpreter cannot select a different scene's outcome");
        stub.Reply = (_, _) => """{"action":"choice-1","add":["invented-effect"]}""";
        Check.That(await writer.InterpretAsync(scene, legal, "Use Eleanor's gate key") is null,
            "a valid choice ID cannot smuggle an additional effect into the turn");
        stub.Reply = (_, _) => """{"action":"choice-1"}""";
        Check.That(await writer.InterpretAsync(scene, legal, "Use Eleanor's gate key") == action.Id, "model resolves a legal intention");
        Check.That(stub.LastModel == "test/reasoning" && stub.LastEffort == "high", "custom intent uses reasoning model and effort");
        stub.Reply = (_, _) => """{"passage":17}""";
        Check.That(await writer.NarrateAsync(published, initial, action, null, scene.Passage) is null, "invalid prose falls back");
        const string returnedProse = "The key turned. Max felt the salt from the latch on the heel of his hand.";
        JsonElement draftInput = default;
        stub.Reply = (instruction,input) =>
        {
            if (input.TryGetProperty("candidatePassage",out var candidate))
            {
                Check.That(stub.LastModel == "test/reasoning" && stub.LastEffort == "high" && candidate.GetString() == returnedProse &&
                    input.GetProperty("resolution").GetRawText() == draftInput.GetRawText(),
                    "the independent reviewer receives the actual draft and the same approved visible evidence");
                return WritingQualityChecks.Literary;
            }
            Check.That(stub.LastModel == "test/prose" && stub.LastEffort == "medium", "narration uses prose model and effort");
            draftInput = input;
            return JsonSerializer.Serialize(new { passage = returnedProse });
        };
        Check.That(await writer.NarrateAsync(published, initial, action, null, scene.Passage) == returnedProse, "prose response is accepted");
        var context = draftInput.GetProperty("context").EnumerateArray().Select(e => e.GetString());
        Check.That(context.SequenceEqual(expectedContext) &&
            !draftInput.TryGetProperty("detail", out _) && !draftInput.TryGetProperty("continuity", out _),
            "writer gets the same disclosure boundary as menu composition");
        stub.Reply = (_, _) => "{}";
        var sent = stub.Calls;
        var (offlineWriter, offlineMenu) = ProviderStub.Services(http, false);
        Check.That(await offlineWriter.NarrateAsync(published, initial, action, null, scene.Passage) is null &&
            (await offlineMenu.GenerateAsync(published, initial)).Select(c => c.Id).SequenceEqual(offline) &&
            stub.Calls == sent, "keyless mode requires no HTTP requests");
        var legacyConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:Enabled"] = "true",
            ["Numa:Ai:ApiKey"] = "in-memory-test-value",
            ["Numa:Ai:Endpoint"] = "https://numa.invalid/test",
            ["Numa:Ai:Model"] = "test/legacy"
        }).Build();
        var legacySettings = new TestTaskSettings(new Dictionary<StoryTask, ModelTaskSettings>
        {
            [StoryTask.Prose] = new("test/legacy", null, null)
        });
        var legacy = new OpenRouterClient(http, legacyConfig, legacySettings, NullLogger<OpenRouterClient>.Instance);
        await legacy.AskAsync(StoryTask.Prose, "test", new { }, 10);
        Check.That(stub.LastModel == "test/legacy" && stub.LastEffort is null,
            "database settings can omit a reasoning level");
        var mutable = new Dictionary<StoryTask, ModelTaskSettings>
        {
            [StoryTask.Prose] = new("test/first", "low", null),
            [StoryTask.VoiceAnalysis] = new("test/voice", "high", null)
        };
        var dynamicProvider = new OpenRouterClient(http, legacyConfig, new TestTaskSettings(mutable), NullLogger<OpenRouterClient>.Instance);
        await dynamicProvider.AskAsync(StoryTask.VoiceAnalysis, "test", new { }, 10);
        Check.That(stub.LastModel == "test/voice" && stub.LastEffort == "high", "voice analysis uses its own database route");
        await dynamicProvider.AskAsync(StoryTask.Prose, "test", new { }, 10);
        Check.That(stub.LastModel == "test/first" && stub.LastEffort == "low", "provider reads current task settings");
        mutable[StoryTask.Prose] = new("test/updated", "high", null);
        await dynamicProvider.AskAsync(StoryTask.Prose, "test", new { }, 10);
        Check.That(stub.LastModel == "test/updated" && stub.LastEffort == "high", "settings changes take effect on the next request");
        stub.StatusCode = HttpStatusCode.PaymentRequired;
        await Check.ThrowsAsync<ModelPaymentRequiredException>(
            () => dynamicProvider.ForManuscriptPreparation().AskAsync(StoryTask.Prose, "test", new { }, 10),
            "a declined paid preparation request leaves the manuscript available for retry");
        Check.That(await dynamicProvider.AskAsync(StoryTask.Prose, "test", new { }, 10) is null,
            "the reader can still use the published passage when payment is declined");
        var manuscript = dynamicProvider.ForManuscriptPreparation();
        stub.ErrorBody = JsonSerializer.Serialize(new { error = new { code = 402, message =
            "This request requires more credits, or fewer max_tokens. You requested up to 2000 tokens, but can only afford 1,200. To increase, check billing." } });
        var limits = new List<int>();
        stub.Reply = (_,_) =>
        {
            limits.Add(stub.LastMaxTokens);
            stub.StatusCode = stub.LastMaxTokens == 1200 ? HttpStatusCode.OK : HttpStatusCode.PaymentRequired;
            return """{"accepted":true}""";
        };
        var recovered = await manuscript.AskAsync(StoryTask.Prose, "test", new { }, 2000);
        Check.That(recovered?.GetProperty("accepted").GetBoolean() == true && limits.SequenceEqual([2000,1200]) &&
            stub.LastModel == "test/updated" && stub.LastEffort == "high",
            "an explicit affordable token limit recovers the same request on its configured model and effort");
        stub.Reply = (_,_) => "{}";
        stub.StatusCode = HttpStatusCode.PaymentRequired;
        var beforeDecline = stub.Calls;
        await Check.ThrowsAsync<ModelPaymentRequiredException>(() => manuscript.AskAsync(StoryTask.Prose, "test", new { }, 2000),
            "a second declined attempt stops preparation");
        Check.That(stub.Calls - beforeDecline == 2, "affordability allows just one smaller request");
        foreach (var reason in new[] { "Account balance too low.", "You can only afford 0 tokens.", "You can only afford 2000 tokens.",
            "You can only afford 0.75 tokens.", "You can only afford 35 credits.", new string('x', 8192) + " can only afford 50 tokens." })
        {
            stub.ErrorBody = JsonSerializer.Serialize(new { error = new { code = 402, message = reason } });
            beforeDecline = stub.Calls;
            await Check.ThrowsAsync<ModelPaymentRequiredException>(() => manuscript.AskAsync(StoryTask.Prose, "test", new { }, 2000),
                "billing failures without a usable smaller token limit are reported");
            Check.That(stub.Calls == beforeDecline + 1, "an ambiguous or unusable limit does not cause a retry");
        }
        await CheckReservationRecoveryAsync();
        Console.WriteLine("Passed offline and in-memory provider composition, interpretation and narration.");
    }

    private static async Task CheckReservationRecoveryAsync()
    {
        static HttpResponseMessage Reserved(int waitSeconds = 0)
        {
            const string detail = "This request would exceed your available credits given your current in-flight requests. Retry after in-flight requests settle, or add credits.";
            var response = new HttpResponseMessage(HttpStatusCode.PaymentRequired)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { error = new { code = 402, message = detail } }))
            };
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(waitSeconds));
            return response;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var clock = new ModelSettingsTestClock();
        var gate = new OpenRouterRequestGate(clock);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRetry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retrying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0, laterCalls = 0;
        var first = gate.SendAsync(async (_,token) =>
        {
            await releaseFirst.Task.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, 256, 4096, timeout.Token);
        var second = gate.SendAsync(async (limit,token) =>
        {
            Check.That(limit == 256, "a reservation conflict preserves the requested token count");
            if (++calls == 1) return Reserved();
            retrying.SetResult();
            await releaseRetry.Task.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, 256, 4096, timeout.Token);
        Check.That(calls == 1 && !second.IsCompleted, "a rejected parallel request waits for the admitted call to finish");
        releaseFirst.SetResult();
        await retrying.Task.WaitAsync(timeout.Token);
        using var cancelled = new CancellationTokenSource();
        var abandoned = gate.SendAsync((_,_) => throw new InvalidOperationException("Cancelled request reached the provider."),0,4096,cancelled.Token);
        cancelled.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(() => abandoned, "a waiting request can be cancelled");
        var third = gate.SendAsync((_,_) =>
        {
            laterCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        },0,4096,timeout.Token,TimeSpan.FromMilliseconds(20));
        Check.That(laterCalls == 0, "subsequent text and image requests cannot compete with the retried reservation");
        await Task.Delay(TimeSpan.FromMilliseconds(75), timeout.Token);
        releaseRetry.SetResult();
        foreach (var response in await Task.WhenAll(first,second,third)) response.Dispose();
        Check.That(calls == 2 && laterCalls == 1, "the authoring timeout begins after admission, including waits longer than the request timeout");

        calls = 0;
        await Check.ThrowsAsync<ModelReservationException>(() => gate.SendAsync((_,_) =>
        {
            calls++;
            return Task.FromResult(Reserved());
        },0,4096,timeout.Token), "persistent contention has its own resumable outcome");
        Check.That(calls == 3, "contention allows two retries");
        calls = 0;
        await Check.ThrowsAsync<ModelReservationException>(() => gate.SendAsync((_,_) =>
        {
            calls++;
            return Task.FromResult(Reserved(waitSeconds:60));
        },0,4096,timeout.Token), "a long provider cooldown is surfaced without waiting or resubmitting");
        Check.That(calls == 1, "the Retry-After limit prevents a premature second request");
        clock.Advance(TimeSpan.FromMinutes(2));
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        calls = 0;
        async Task<HttpResponseMessage> SlowRequest(int _, CancellationToken token)
        {
            calls++;
            await waiting.Task.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
        var next = gate.SendAsync(SlowRequest, 100, 4096, timeout.Token);
        var other = gate.SendAsync(SlowRequest, 100, 4096, timeout.Token);
        Check.That(calls == 2, "a drained gate restores parallel preparation after the cooldown");
        waiting.SetResult();
        foreach (var response in await Task.WhenAll(next,other)) response.Dispose();
    }
}
