using System.IO.Compression;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CastIdentityChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-identities-");
        try
        {
            var path = Path.Combine(root.FullName, "cast.zip");
            var register = new BookProjectReference("people.json", new string('A', 64));
            var chapters = Enumerable.Range(1, 6).ToDictionary(n => n, n => $"Chapter {n}");
            var visitor = ProfileOrigin.FromRegister(JsonSerializer.SerializeToElement(new
            {
                id = "visitor", identityDisclosure = new
                {
                    editorialAliases = new[] { "Witness", "Ivo" },
                    maraRecognizesPrivatelyChapter = 2, maraAcknowledgesToIvoChapter = 4, cardChapter = 5
                }
            }), "Ivo Dane", "people/ivo.md", register, chapters);
            var guard = ProfileOrigin.FromRegister(JsonSerializer.SerializeToElement(new
            {
                id = "guard", mentions = new[] { new { kind = "linked", text = "Witness", chapters = new[] { 2 } } }
            }), "Ava Stone", "people/ava.md", register, chapters);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                void Write(string file, string text)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                    writer.Write(text);
                }
                Write("cast.json", JsonSerializer.Serialize(new
                {
                    version = 2, characters = new object[]
                    {
                        new { profile = "a/profile.md", origin = visitor },
                        new { profile = "b/profile.md", aliases = new[] { "Mara" },
                            viewpointNamesByChapter = new { Keeper = new[] { 1, 3 } } },
                        new { profile = "c/profile.md", origin = guard }
                    }
                }, StudioWorkspace.Json));
                Write("a/profile.md", "# Ivo Dane");
                Write("c/profile.md", "# Ava Stone");
                Write("b/profile.md", """
                    # Mara Vale
                    ## Interaction with Ivo
                    | Trait | Level in the cited scenes |
                    | --- | --- |
                    | Suspicion | High |
                    **Motive and limits**  Keep the post safe.
                    **Reader choices**  Check the stamp.
                    ## Motivation and behaviour
                    [Chapter 1](story.md#1) and [Chapter 3](story.md#3).
                    """);
            }
            var digest = await CastPackage.ValidateAndIndexAsync(path, default);
            var cast = await CastPackage.LoadAsync(path, digest, default);
            var book = new BookEdition { Characters = [
                new() { Id = "short", Name = "Ivo" }, new() { Id = "full", Name = "Ivo Dane" },
                new() { Id = "keeper", Name = "Keeper" }, new() { Id = "noise", Name = "Whenever Mara" },
                new() { Id = "indirect", Name = "The traveler", Aliases = ["Witness"] },
                new() { Id = "dupe", Name = "Witness" }, new() { Id = "other", Name = "The porter" }
            ] };
            var review = cast.ReviewIdentities(book);
            Check.That(review.ActorFor("short", 1) == "visitor" && review.ActorFor("full", 1) == "visitor" &&
                review.ActorFor("keeper", 1) == "mara-vale" && review.ActorFor("keeper", 2) == null &&
                review.ActorFor("keeper", 3) == "mara-vale", "preserve route IDs and limit scoped names to approved chapters");
            Check.That(review.Roles.Single(r => r.RoleId == "dupe").Status == "ambiguous" &&
                review.Roles.Single(r => r.RoleId == "indirect").Status == "ambiguous" &&
                review.Roles.Single(r => r.RoleId == "noise").Status == "quarantined" &&
                review.Roles.Single(r => r.RoleId == "other").Status == "unmatched" &&
                review.ActorFor("dupe", 2) == null, "uncertain roles have no automatic binding");
            Check.That(!review.Recognizes("mara-vale", "visitor", 1) && review.Recognizes("mara-vale", "visitor", 2) &&
                !review.Recognizes("guard", "visitor", 5) && !review.Acknowledged("mara-vale", "visitor", 3) &&
                review.Acknowledged("mara-vale", "visitor", 4), "recognition is directional and private before acknowledgement");
            Check.That(cast.RelationshipAt("mara-vale", "visitor", 1) != null &&
                cast.RelationshipAt("mara-vale", "visitor", 2) == null &&
                cast.RelationshipAt("mara-vale", "visitor", 3) != null &&
                cast.RelationshipAt("visitor", "mara-vale", 3) == null, "a cited impression cannot bridge an uncited chapter");

            var output = Path.Combine(root.FullName, "edition");
            Directory.CreateDirectory(output);
            var bookPath = Path.Combine(output, "book.json");
            await File.WriteAllTextAsync(bookPath, JsonSerializer.Serialize(new { characters = book.Characters, scenes = Array.Empty<object>() },
                StudioWorkspace.Json));
            await cast.ApplyAsync(output, default);
            var saved = JsonSerializer.Deserialize<CastIdentityReview>(await File.ReadAllBytesAsync(
                Path.Combine(output, "authoring", CastIdentityReview.FileName)), StudioWorkspace.Json)!;
            Check.That(saved.ActorFor("keeper", 3) == "mara-vale" && saved.Recognizes("mara-vale", "visitor", 2) &&
                !(await File.ReadAllTextAsync(bookPath)).Contains("visitor", StringComparison.Ordinal),
                "reopen private bindings without writing the private actor ID into the playable edition");
        }
        finally { root.Delete(recursive: true); }
    }

    internal static void CheckEdition(CastPackage cast, PublishedBook book)
    {
        var review = cast.ReviewIdentities(book.Book);
        var bound = review.Roles.SelectMany(role => role.ActorId != null
            ? [role.ActorId] : role.ByChapter?.Values ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        Check.That(review.People.All(person => bound.Contains(person.ActorId) ||
            review.Findings.Contains($"{person.Name} has no compiled role.")),
            "every profile has either a role or an explicit private finding");
        var records = cast.Relationships.Records;
        var cited = records.Where(r => r.FromChapter == null).ToArray();
        Check.That(records.Count == 98 && cited.Length == 86 && records.All(r =>
                r.SubjectId == "max-morrow" && r.CitedChapters.Count > 0) &&
            cited.All(r => Enumerable.Range(1, 93).All(chapter =>
                r.Applies(chapter) == r.CitedChapters.Contains(chapter))),
            "each undated relationship in this snapshot covers only the cited chapters");
        var max = review.Roles.Where(r => r.Name is "Max" or "Max Morrow").ToArray();
        var karla = review.Roles.Where(r => r.Name is "Karla" or "Karla Reich").ToArray();
        Check.That(max.Length >= 2 && max.All(r => r.ActorId == "max-morrow") &&
            karla.Length >= 3 && karla.All(r => r.ActorId == "karla-reich") &&
            review.Roles.Single(r => r.Name == "Whenever Karla").Status == "quarantined" &&
            review.Roles.Single(r => r.Name == "Nika").Status == "ambiguous",
            "preserve the existing Max and Karla routes and withhold uncertain bindings");
        Check.That(!review.Recognizes("karla-reich", "max-morrow", 32) &&
            review.Recognizes("karla-reich", "max-morrow", 33) &&
            !review.Acknowledged("karla-reich", "max-morrow", 77) &&
            review.Acknowledged("karla-reich", "max-morrow", 78) &&
            !review.Recognizes("eleanor-reich", "max-morrow", 79) &&
            review.People.Single(p => p.ActorId == "max-morrow").CardChapter == 79,
            "private recognition, acknowledgement and a name on a card are separate evidence");
        foreach (var (first, last) in new[] { (1, 32), (33, 47), (48, 61), (62, 77), (78, 93) })
            foreach (var chapter in new[] { first, last })
                Check.That(cast.RelationshipAt("karla-reich", "max-morrow", chapter) is { } period &&
                    period.FromChapter == first && period.ToChapter == last, $"chapter {chapter} uses the correct period");
        Console.WriteLine($"Checked {review.Roles.Count} roles and {review.People.Count} private profiles. " +
            $"{bound.Count} profiles have a role, {review.People.Count - bound.Count} need review.");
    }
}
