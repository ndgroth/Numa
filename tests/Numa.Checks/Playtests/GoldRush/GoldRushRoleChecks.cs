using System.Security.Cryptography;
using System.Text.Json;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushRoleChecks
{
    private sealed record Archive(int Version, Dictionary<string, string> Files, CastEntry[] Characters);
    private sealed record CastEntry(string Name, string SourceProfile, string Profile, string[] Roles);
    private sealed record Report(int Version, string BookId, string Edition, string ManuscriptSha256, Decision[] Records);
    private sealed record Decision(string ActorId, string Name, string SourceProfile, string ProfileSha256, int Chapter,
        int ManuscriptLine, string Mention, string Review, string Status, string? RoleId, string? SceneId,
        string[] ExcludedRoleIds, string Reason);

    internal static void VerifyEdition(PublishedBook edition, string folder)
    {
        var authoring = Path.Combine(folder, "authoring");
        T Read<T>(string name) where T : class =>
            JsonSerializer.Deserialize<T>(File.ReadAllBytes(Path.Combine(authoring, name)), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException($"Missing private role evidence in {name}.");

        var archive = Read<Archive>("cast.json");
        var report = Read<Report>("cast-role-review.json");
        using var references = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "references.json")));
        var master = references.RootElement.GetProperty("manuscript").GetProperty("sha256").GetString();
        Check.That(report.Version == 1 && archive.Version == 1 && report.BookId == edition.Book.Id &&
            report.Edition == edition.Book.Edition && report.ManuscriptSha256.Equals(master, StringComparison.OrdinalIgnoreCase),
            "The private role decisions refer to this edition and its manuscript");

        var decisions = report.Records.ToDictionary(d => d.ActorId);
        var findings = report.Records.Where(d => d.Review == "unresolved-on-import").ToArray();
        Check.That(findings.Length == 10 && findings.Count(d => d.Status == "linked") == 4 &&
            findings.Select(d => d.ActorId).ToHashSet().SetEquals([
                "malcolm-sayer", "evan-pritchard", "maura-quinn", "cyril-beckett", "owen-vick",
                "hugh-telford", "bernard-ashe", "morgan-fisher", "peter-haldane", "luke-serra"
            ]), "All ten unconfirmed source profiles have been reviewed");

        var profiles = archive.Characters.ToDictionary(c => c.SourceProfile);
        var privateOnly = profiles.Values.Where(p => p.Roles.Length == 0).Select(p => p.SourceProfile).ToHashSet();
        Check.That(profiles.Count == 90 && privateOnly.Count == 7 &&
            privateOnly.SetEquals(report.Records.Where(d => d.Status == "private-only").Select(d => d.SourceProfile)),
            "Every profile without a playable role has a private-only decision");
        foreach (var d in report.Records)
        {
            var profile = profiles[d.SourceProfile];
            var path = archive.Files[profile.Profile];
            Check.That(path == $"cast-{d.ProfileSha256}.md" && d.Name == profile.Name &&
                d.SourceProfile.EndsWith($"/{d.ActorId}/profile.md", StringComparison.Ordinal) &&
                d.ManuscriptLine > 0 && d.Chapter is >= 1 and <= 93 && !string.IsNullOrWhiteSpace(d.Mention) &&
                !string.IsNullOrWhiteSpace(d.Reason) && !d.ExcludedRoleIds.Intersect(profile.Roles).Any(),
                $"{d.ActorId} has cited evidence and no rejected role");
            using var stream = File.OpenRead(Path.Combine(authoring, "cast", path));
            Check.That(Convert.ToHexStringLower(SHA256.HashData(stream)) == d.ProfileSha256,
                $"{d.ActorId} is backed by the reviewed profile bytes");
            if (d.RoleId is not { } role)
            {
                Check.That(d.Status == "private-only" && d.SceneId == null && profile.Roles.Length == 0,
                    $"{d.ActorId} stays private");
                continue;
            }
            var opening = edition.Book.Scenarios.Single(s => s.Id == "as-" + role);
            var scene = edition.Scene(opening.Scene);
            Check.That(d.Status == "linked" && profile.Roles.Contains(role) && opening.Scene == d.SceneId &&
                scene.ViewpointId == role && scene.Chapter == d.Chapter &&
                profiles.Values.Count(p => p.Roles.Contains(role)) == 1,
                $"{d.ActorId} has a unique role in its cited chapter");
        }

        Check.That(decisions["gwen-aubin"].RoleId == "cast-a82e7e871eab" &&
            decisions["sylvia-penrose"].RoleId == "cast-cb8404fc7418" && decisions["beatrice-ashcombe"].RoleId == null &&
            decisions["bernard-ashe"].RoleId == "cast-ec8e3f1569af" &&
            decisions["peter-haldane"].ManuscriptLine != decisions["luke-serra"].ManuscriptLine,
            "Shared descriptions keep the checkout, family, guest and photograph identities separate");
        Console.WriteLine($"Passed {findings.Length} source role decisions and {decisions.Count - findings.Length} chapter checks.");
    }
}
