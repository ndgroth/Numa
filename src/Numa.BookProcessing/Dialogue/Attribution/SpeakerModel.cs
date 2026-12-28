using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed record SpeakerFeature(int Number, int Person, string Side, string Kind, int Distance);
internal sealed record SpeakerInput(string Opening, string Reply, int? FixedOpening, int? FixedReply, SpeakerFeature[] Clues);
internal sealed record SpeakerDecision(int First, int Second, int FirstClue, int SecondClue);

internal static class SpeakerModel
{
    private const string Stage = "speaker review";
    private const string Prompt = """
        STUDIO_SPEAKER_REVIEW. Evaluate two adjacent English dialogue turns using only these numbered clues.
        Opening and reply describe the kind of turn. Person numbers are local to this exchange.
        Side says which turn a clue supports. Distance counts paragraphs back from the exchange.
        Preserve both fixed identities whenever supplied. Require two different speakers.
        Named or Confirmed is a source or editor identity. Address supports the person addressed.
        EarlierSpeech indicates previous speech. Nearby is only an action. Turn and Order are tentative sequences.
        Subject is an action followed by a pronoun. Introduction is a claimed name, which can be false.
        Prefer direct address and speech or action evidence over proximity. A person nearby may be silent.
        If the same clues support either order equally, abstain. Never use a smaller number as a tie breaker.
        For each proposed speaker cite one clue number for that person on the correct side or either side.
        If the order or either voice is uncertain, return four zeros. Do not invent people or clues.
        Return exactly one JSON object with integer fields {"first":0,"second":0,"firstClue":0,"secondClue":0}.
        """;
    private static readonly JsonSerializerOptions Strict = new(StudioModelCalls.Options)
    {
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false
    };
    private static readonly JsonElement LocalSchema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            first = new { type = "integer", minimum = 0, maximum = 6 },
            second = new { type = "integer", minimum = 0, maximum = 6 },
            firstClue = new { type = "integer", minimum = 0, maximum = 24 },
            secondClue = new { type = "integer", minimum = 0, maximum = 24 }
        },
        required = new[] { "first", "second", "firstClue", "secondClue" },
        additionalProperties = false
    });

    internal static async Task<SpeakerDecision?> CachedAsync(string cache, string revisionKey, SpeakerInput input,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ValidInput(input)) return null;
        try
        {
            var calls = new StudioModelCalls(StudioModelCalls.CacheOnly, cache, revisionKey);
            using var saved = await calls.ReadCheckpointAsync<JsonDocument>(Stage, StoryTask.Reasoning, Prompt, input,
                token, maxBytes: 1024);
            return saved == null ? null : Decode(input, saved.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static Task<SpeakerDecision?> AskAsync(IStoryProvider provider, string cache, string revisionKey,
        SpeakerInput input, CancellationToken token) =>
        AskAsync(cache, revisionKey, input, token, () => provider.Enabled
            ? provider.AskAsync(StoryTask.Reasoning, Prompt, input, 160, token)
            : Task.FromResult<JsonElement?>(null));

    internal static Task<SpeakerDecision?> AskAsync(OllamaTextClient local, string cache, string revisionKey,
        SpeakerInput input, CancellationToken token) =>
        AskAsync(cache, revisionKey, input, token,
            () => local.AskAsync(LocalTextTask.SpeakerReview, Prompt, input, 160, token, LocalSchema));

    private static async Task<SpeakerDecision?> AskAsync(string cache, string revisionKey, SpeakerInput input,
        CancellationToken token, Func<Task<JsonElement?>> request)
    {
        token.ThrowIfCancellationRequested();
        if (!ValidInput(input)) return null;
        var saved = await CachedAsync(cache, revisionKey, input, token);
        if (saved != null) return saved;
        try
        {
            // ReadAsync(singleAttempt: true) would memoize a rejected response.
            // Only a valid answer or deliberate abstention should survive this request.
            var reply = await request();
            token.ThrowIfCancellationRequested();
            if (reply == null || Decode(input, reply.Value) is not { } decision) return null;
            var calls = new StudioModelCalls(StudioModelCalls.CacheOnly, Directory.CreateDirectory(cache).FullName, revisionKey);
            await calls.SaveCheckpointAsync(Stage, StoryTask.Reasoning, Prompt, input, decision, token);
            return decision;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or HttpRequestException or
            TimeoutException or IOException or UnauthorizedAccessException or AiCreditsException or
            ModelPaymentRequiredException or ModelReservationException or System.Data.Common.DbException ||
            ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static bool ValidInput(SpeakerInput input)
    {
        static bool Code<T>(string value) where T : struct, Enum =>
            value is { Length: > 0 and <= 32 } && value.All(char.IsAsciiLetter) &&
            Enum.TryParse<T>(value, out var code) && Enum.IsDefined(code);
        if (!Code<LineForm>(input.Opening) || !Code<LineForm>(input.Reply) || input.Clues is not { Length: >= 2 and <= 24 } ||
            input.FixedOpening != null && input.FixedOpening == input.FixedReply) return false;
        var ids = new HashSet<int>();
        foreach (var clue in input.Clues)
            if (clue == null || clue.Number is < 1 or > 24 || !ids.Add(clue.Number) || clue.Person is < 1 or > 6 ||
                clue.Distance is < 0 or > 6 || clue.Side is not ("opening" or "reply" or "either") || !Code<SpeakerSignal>(clue.Kind))
                return false;
        return input.Clues.Any(a => a.Side != "reply" && (input.FixedOpening == null || input.FixedOpening == a.Person) &&
            input.Clues.Any(b => b.Person != a.Person && b.Side != "opening" &&
                (input.FixedReply == null || input.FixedReply == b.Person)));
    }

    private static SpeakerDecision? Decode(SpeakerInput input, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || value.GetRawText().Length > 512 ||
            value.Deserialize<SpeakerDecision>(Strict) is not { } decision) return null;
        if (decision is (0, 0, 0, 0)) return decision;
        bool Cited(int person, int number, string side, int? fixedId) =>
            (fixedId == null || fixedId == person) && input.Clues.Any(c =>
                c.Person == person && c.Number == number && (c.Side == side || c.Side == "either"));
        return decision.First != decision.Second &&
            Cited(decision.First, decision.FirstClue, "opening", input.FixedOpening) &&
            Cited(decision.Second, decision.SecondClue, "reply", input.FixedReply) ? decision : null;
    }
}
