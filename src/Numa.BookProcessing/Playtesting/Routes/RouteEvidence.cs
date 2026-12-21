using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed record RouteEvidenceBranch(RouteInstruction Decision, RouteInstruction[] Return,
    RouteInstruction[] Shared, int? ElapsedMinutes);
internal sealed record RouteCheckpoint(int Step, RouteDestination First, RouteDestination Second, string[] Differences);
internal sealed record RouteProbe(int Step, string ActionId, string Label, int Reading, bool Offered);
internal sealed record RouteEvidenceDocument(int Version, string BookId, string Book, string Edition, string EditionDigest,
    string Viewpoint, string Role, string Opening, string? ScenarioId, RouteDestination Decision, RouteInstruction[] Approach,
    RouteEvidenceBranch First, RouteEvidenceBranch Second, RouteCheckpoint[] Checkpoints, RouteProbe[] VerifiedChoices,
    bool Reloaded, string StopReason);

public sealed record RouteReplayFailure(string Phase, int? Reading, int? Step, string Message);
public sealed record RouteReplayResult(string BookId, string Edition, int Checkpoints, int VerifiedChoices, RouteReplayFailure? Failure)
{
    public bool Passed => Failure == null;
}

public static class RouteEvidence
{
    internal const int MaximumBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    };

    internal static byte[] Write(string bookId, string bookTitle, string edition, RouteComparison route)
    {
        RouteEvidenceBranch Branch(bool first)
        {
            var choice = first ? route.First : route.Second;
            return new(new(choice.Id, choice.Label), (first ? route.FirstReturn : route.SecondReturn).ToArray(),
                route.Result.Steps.Skip(1).Select(step => first ? step.SharedAction!.Value.First : step.SharedAction!.Value.Second).ToArray(),
                first ? route.Result.Elapsed?.First : route.Result.Elapsed?.Second);
        }

        var document = new RouteEvidenceDocument(1, bookId, bookTitle, edition, route.EditionDigest, route.Name,
            route.Role, route.Opening, route.ScenarioId, new(route.SceneId, route.Scene, route.Chapter),
            route.Approach.ToArray(), Branch(true), Branch(false),
            route.Result.Steps.Select(step => new RouteCheckpoint(step.Step, step.Destination!.Value.First,
                step.Destination!.Value.Second, step.Differences)).ToArray(),
            route.Result.VerifiedChoices.Select(choice => new RouteProbe(choice.Step, choice.ActionId, choice.Label!,
                choice.Branch == "control" ? 1 : 2, choice.Offered)).ToArray(), route.Result.Reloaded, route.Result.StopReason);
        return JsonSerializer.SerializeToUtf8Bytes(document, Json);
    }

    public static async Task<RouteReplayResult> ReplayAsync(PublishedBook edition, string filename, CancellationToken token = default)
    {
        await using var input = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, useAsync: true);
        return await ReplayAsync(edition, input, token);
    }

    internal static async Task<RouteReplayResult> ReplayAsync(PublishedBook edition, Stream input, CancellationToken token)
    {
        if (!input.CanSeek || input.Length - input.Position > MaximumBytes)
            throw new InvalidDataException("A comparison evidence file must fit in one MiB.");
        using var json = await JsonDocument.ParseAsync(input, new() { MaxDepth = Json.MaxDepth }, token);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1)
            throw new InvalidDataException("Expected version 1 Studio comparison evidence.");
        var document = json.RootElement.Deserialize<RouteEvidenceDocument>(Json)
            ?? throw new InvalidDataException("The comparison evidence is empty.");
        Validate(document);
        if (document.BookId != edition.Book.Id || document.Edition != edition.Book.Edition || document.EditionDigest != edition.Digest)
            return new(edition.Book.Id, edition.Book.Edition, 0, 0,
                new("edition", null, null, "The evidence belongs to a different edition digest."));

        return await MatchedHistory.ReplayEvidenceAsync(edition, document, token);
    }

    private static void Validate(RouteEvidenceDocument document)
    {
        static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 600 && !value.Any(char.IsControl);
        static bool ValidAction(RouteInstruction? action) => action != null && ValidId(action.ActionId) &&
            !string.IsNullOrWhiteSpace(action.Label);
        static bool ValidDestination(RouteDestination? destination) =>
            destination != null && ValidId(destination.SceneId) && destination.Chapter >= 0;
        static bool ValidBranch(RouteEvidenceBranch branch) => branch.Return.Length <= MatchedHistory.ReturnDepth &&
            branch.Shared.Length <= MatchedHistory.CallbackDepth && branch.ElapsedMinutes is null or >= 0 &&
            ValidAction(branch.Decision) && branch.Return.All(ValidAction) && branch.Shared.All(ValidAction);

        if (!ValidId(document.Role) || document.ScenarioId is { } scenario && !ValidId(scenario) ||
            !ValidDestination(document.Decision) || document.Approach.Length > MatchedHistory.ChapterApproachDepth ||
            !document.Approach.All(ValidAction) || !ValidBranch(document.First) || !ValidBranch(document.Second) ||
            document.First.Decision.ActionId == document.Second.Decision.ActionId ||
            !document.First.Shared.Select(step => step.ActionId).SequenceEqual(document.Second.Shared.Select(step => step.ActionId)) ||
            document.Checkpoints.Length != document.First.Shared.Length + 1 ||
            document.Checkpoints.Where((step, index) => step == null || step.Step != index ||
                !ValidDestination(step.First) || !ValidDestination(step.Second) ||
                step.Differences.Length > 10 || step.Differences.Any(string.IsNullOrWhiteSpace)).Any() ||
            document.VerifiedChoices.Length > MatchedHistory.ProbeLimit ||
            document.VerifiedChoices.Any(probe => probe == null || probe.Step < 0 || probe.Step >= document.Checkpoints.Length ||
                probe.Reading is not (1 or 2) || !ValidId(probe.ActionId) || string.IsNullOrWhiteSpace(probe.Label)) ||
            document.VerifiedChoices.DistinctBy(probe => (probe.Step, probe.Reading, probe.ActionId)).Count() != document.VerifiedChoices.Length)
            throw new InvalidDataException("The comparison evidence has invalid or inconsistent steps.");
    }
}
