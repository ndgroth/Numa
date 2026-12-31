using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CommittedProfileChecks
{
    private sealed class Model : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        internal int Calls { get; private set; }
        internal JsonElement Input { get; private set; }
        internal string? Answer { get; set; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Bypassed reading model.");

        public Task<JsonElement?> AskStoryAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Input = (JsonElement)input;
            Calls++;
            Check.That(task == StoryTask.Reasoning && maxTokens <= 384 && Input.EnumerateObject().Count() == 1 &&
                WritingContract.Schema(task, Input) is { } schema && !schema.GetProperty("additionalProperties").GetBoolean() &&
                schema.GetProperty("properties").GetProperty("scores").GetProperty("maxItems").GetInt32() is 3 or 4,
                "The observation needs a bounded closed schema on the selected reasoning route.");
            return Task.FromResult(Answer == null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(Answer));
        }
    }

    internal static async Task RunAsync()
    {
        var model = new Model();
        var writer = new StoryWriter(model);
        var reader = new CommittedProfileReader(writer);
        const string opening = "Will you come?";
        const string reply = "I trust you.";
        const string trust = """{"isReply":true,"trait":"trust","evidence":"I trust you.","value":75,"confidence":90}""";
        const string question = """{"isReply":false,"trait":"trust","evidence":"Will you come?","value":70,"confidence":90}""";
        model.Answer = "{\"scores\":[" + question + "," + trust + "]}";
        var expressions = await reader.ReadAsync(opening, reply, default);
        var data = model.Input.GetProperty("deliveredExchange");
        Check.That(expressions is [{ Trait:"trust", IsReply:true, Evidence:reply }] &&
            data.EnumerateObject().Count() == 2 && data.GetProperty("opening").GetString() == opening &&
            data.GetProperty("reply").GetString() == reply, "Only the delivered speaker's evidence may be scored.");
        foreach (var invalid in new[] { trust.Replace("I trust you.", "New words."), trust.Replace("true", "false"),
            trust.Replace("75", "105"), trust.Replace("75", "\"75\""), trust.Replace("75", "75,\"value\":66"),
            trust.Replace("trust\"", "pain\""), trust + "," + trust, "null", "{}" })
        {
            model.Answer = "{\"scores\":[" + invalid + "]}";
            Check.That(await reader.ReadAsync(opening, reply, default) == null, "Unsupported dialogue score was accepted.");
        }
        const string evidence = "Nora held the shield over Sen.";
        var sample = new ConductSample("Nora", "Sen", "The wind rose. " + evidence, true);
        const string action = """{"performer":"Nora","trait":"protectiveness","line":2,"value":77,"confidence":95}""";
        model.Answer = "{\"scores\":[" + action + "]}";
        var cues = await reader.ReadAsync(sample, default);
        var conduct = model.Input.GetProperty("deliveredConduct");
        Check.That(cues is [{ Trait:"protectiveness", Evidence:evidence }] && conduct.EnumerateObject().Count() == 4 &&
            conduct.GetProperty("passage").GetProperty("2").GetString() == evidence, "Conduct needs a supplied line.");
        foreach (var invalid in new[] { action.Replace("Nora", "Sen"), action.Replace(":2", ":1"),
            action.Replace(":2", ":3"), action.Replace("77", "77,\"extra\":1"), action.Replace("protectiveness", "pain") })
        {
            model.Answer = "{\"scores\":[" + invalid + "]}";
            Check.That(await reader.ReadAsync(sample, default) == null, "Rejected conduct altered a score.");
        }
        model.Answer = """{"scores":[]}""";
        Check.That(await reader.ReadAsync(sample, default) is { Count:0 }, "Abstention was treated as a failed assessment.");
        var count = model.Calls;
        var speculative = new CommittedProfileReader(writer.ForPreparation(new(), default));
        Check.That(await speculative.ReadAsync(sample, default) == null &&
            await reader.ReadAsync(new string('x', 601), reply, default) == null &&
            await reader.ReadAsync(sample with { Target = sample.Actor }, default) == null &&
            model.Calls == count, "A speculative or invalid observation reached the model.");
        await Check.ThrowsAsync<OperationCanceledException>(() => reader.ReadAsync(sample, new CancellationToken(true)),
            "Cancellation must stop a pending observation.");
        await CommittedObservationChecks.RunAsync();
    }
}
