using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SpeakerModelChecks
{
    private static readonly SpeakerInput Input = new("YesNoQuestion", "Agreement", 1, 2,
    [
        new(1, 1, "opening", "Named", 0), new(2, 2, "reply", "Address", 0),
        new(3, 3, "either", "Nearby", 2), new(4, 1, "reply", "Turn", 1),
        new(5, 2, "opening", "Subject", 1)
    ]);
    private static readonly SpeakerDecision Valid = new(1, 2, 1, 2);
    private static JsonElement Json(SpeakerDecision decision) => JsonSerializer.SerializeToElement(decision, JsonSerializerOptions.Web);

    private sealed class Stub : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        internal int Calls { get; private set; }
        internal Func<CancellationToken, JsonElement?> Send { get; set; } = _ => Json(Valid);
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Check.That(Enabled && task == StoryTask.Reasoning && maxTokens is > 0 and <= 256 &&
                instruction.Contains("STUDIO_SPEAKER_REVIEW") && input is SpeakerInput &&
                !JsonSerializer.Serialize(input).Contains("private-revision"), "bounded anonymous speaker request");
            return Task.FromResult(Send(cancellationToken));
        }
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-speaker-model-");
        try
        {
            var cache = Path.Combine(root.FullName, "checkpoints");
            const string revision = "private-revision";
            var stub = new Stub { Enabled = false };
            Task<SpeakerDecision?> Ask(SpeakerInput input, CancellationToken token = default) =>
                SpeakerModel.AskAsync(stub, cache, revision, input, token);
            Check.That(await Ask(Input) == null && !Directory.Exists(cache) && stub.Calls == 0,
                "offline review neither calls the provider nor writes an empty checkpoint");
            stub.Enabled = true;
            Check.That(await Ask(Input with { Opening = "Raw private passage." }) == null &&
                await Ask(Input with { Clues = [Input.Clues[0], Input.Clues[1] with { Kind = "PrivateName" }] }) == null &&
                await Ask(Input with { Clues = [Input.Clues[0], Input.Clues[0]] }) == null &&
                await Ask(Input with { FixedReply = 1 }) == null && stub.Calls == 0, "reject malformed local inputs");
            foreach (var invalid in new JsonElement?[]
            {
                null, Json(new(0, 0, 1, 2)), Json(new(1, 1, 1, 4)), Json(new(1, 2, 2, 1)),
                Json(new(1, 2, 4, 5)), Json(new(3, 2, 3, 2)), Json(new(1, 3, 1, 3)), Json(new(1, 2, 1, 99)),
                JsonSerializer.Deserialize<JsonElement>("""{"first":1,"second":2,"firstClue":1}"""),
                JsonSerializer.Deserialize<JsonElement>("""{"first":1,"second":2,"firstClue":1,"secondClue":2,"other":0}"""),
                JsonSerializer.Deserialize<JsonElement>("""{"first":"1","second":2,"firstClue":1,"secondClue":2}"""),
                JsonSerializer.Deserialize<JsonElement>("""{"first":1,"first":1,"second":2,"firstClue":1,"secondClue":2}""")
            })
            {
                stub.Send = _ => invalid;
                var previous = stub.Calls;
                Check.That(await Ask(Input) == null && stub.Calls == previous + 1 &&
                    await SpeakerModel.CachedAsync(cache, revision, Input, default) == null,
                    "reject incorrect identities, citations and JSON types without retrying or poisoning the cache");
            }
            stub.Send = _ => throw new HttpRequestException("Temporary failure");
            Check.That(await Ask(Input) == null, "provider errors preserve the local suggestion");
            stub.Send = _ => throw new OperationCanceledException();
            Check.That(await Ask(Input) == null, "provider timeout preserves the local suggestion");
            using var cancel = new CancellationTokenSource();
            stub.Send = _ => { cancel.Cancel(); return Json(Valid); };
            await Check.ThrowsAsync<OperationCanceledException>(() => Ask(Input, cancel.Token), "propagate caller cancellation");
            await Check.ThrowsAsync<OperationCanceledException>(() => SpeakerModel.CachedAsync(cache, revision, Input, cancel.Token),
                "cancel a cache-only request");
            stub.Send = _ => Json(Valid);
            var calls = stub.Calls;
            Check.That(await Ask(Input) == Valid && await Ask(Input) == Valid && stub.Calls == calls + 1,
                "an explicit retry succeeds and reuses the validated checkpoint");
            stub.Enabled = false;
            Check.That(await Ask(Input) == Valid && await Ask(Input with { Reply = "Refusal" }) == null &&
                await SpeakerModel.CachedAsync(cache, "different-revision", Input, default) == null,
                "only exact inputs and revisions replay offline");
            var file = Directory.GetFiles(cache, "*.json").Single();
            var padded = Json(Valid).GetRawText().PadLeft(1024);
            await File.WriteAllTextAsync(file, padded);
            Check.That(await Ask(Input) == Valid, "accept a valid speaker checkpoint at the byte limit");
            await File.WriteAllTextAsync(file, " " + padded);
            Check.That(await Ask(Input) == null, "count leading whitespace in the speaker checkpoint byte limit");
            await File.WriteAllTextAsync(file, Json(new(1, 2, 4, 5)).GetRawText());
            Check.That(await Ask(Input) == null, "revalidate checkpoint citations");
            await File.WriteAllTextAsync(file, "{");
            Check.That(await Ask(Input) == null, "ignore a truncated checkpoint");
            stub.Enabled = true;
            var abstain = new SpeakerDecision(0, 0, 0, 0);
            stub.Send = _ => Json(abstain);
            Check.That(await Ask(Input) == abstain, "distinguish deliberate abstention from a provider error");
            stub.Enabled = false;
            Check.That(await Ask(Input) == abstain, "abstention replays offline");
            stub.Enabled = true;
            stub.Send = _ => Json(new(1, 3, 1, 3));
            Check.That(await Ask(Input with { FixedReply = null }) == new SpeakerDecision(1, 3, 1, 3),
                "an either-side clue can support the speaker in an open slot");
            Console.WriteLine("Passed anonymous speaker requests, strict citations, retry, cancellation and scoped offline replay.");
        }
        finally { root.Delete(true); }
    }
}
