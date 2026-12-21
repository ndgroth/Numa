using System.Text.Json.Serialization;

namespace Numa.Core;

// The book supplies the actual abilities and constraints for this particular
// scene. Only operations the engine can perform directly need structured flags.
public sealed record ViewpointCapabilities
{
    public IReadOnlyList<string> Abilities { get; init; } = [];
    public IReadOnlyList<string> Limits { get; init; } = [];
    public bool? CanCarry { get; init; }
    public bool? CanUseStorage { get; init; }
    public bool? CanExchange { get; init; }

    [JsonIgnore]
    public bool IsValid => Valid(Abilities) && Valid(Limits) &&
        (Abilities.Count + Limits.Count > 0 || CanCarry.HasValue || CanUseStorage.HasValue || CanExchange.HasValue) &&
        !Abilities.Intersect(Limits,StringComparer.OrdinalIgnoreCase).Any();

    private static bool Valid(IReadOnlyList<string>? statements) => statements is { Count: <= 12 } &&
        statements.All(t => !string.IsNullOrWhiteSpace(t) && t.Length <= 180 && !t.Any(char.IsControl)) &&
        statements.Distinct(StringComparer.OrdinalIgnoreCase).Count() == statements.Count;
}
