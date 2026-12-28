using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileCastChecks
{
    internal static async Task RunAsync()
    {
        var book = new BookEdition
        {
            Id = "regatta", Edition = "2",
            Characters = [new() { Id = "a", Name = "Ari" }, new() { Id = "b", Name = "Ari Quinn" },
                new() { Id = "helm", Name = "The pilot" }],
            Scenes = [
                new() { Id = "one", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "The pilot was weary. The messenger was wise." },
                new() { Id = "two", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "The pilot was angry. The messenger was afraid." },
                new() { Id = "three", Chapter = 3, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "The pilot was strong. Jules was sadistic." }
            ]
        };
        var identity = new CastIdentityReview(1, [
            new("ariana", "Ari Quinn", ["Ari"], null), new("west", "Wen", ["Jules"], null),
            new("east", "Eve", ["Jules"], null), new("visitor", "Zuri", [], null)],
            [new("a", "Ari", "ariana", "bound"), new("b", "Ari Quinn", "ariana", "bound"),
             new("helm", "The pilot", null, "scoped", new Dictionary<int, string> { [1] = "west", [2] = "east" })], [], []);
        var digest = new string('b', 64);
        var report = new CastRelationship("visitor", "Zuri", "ariana", "Ari Quinn", "Ch. 1-2", 1, 2, [1],
            new Dictionary<string, string> { ["trust"] = "High" }, "", "", "cast/zuri.md", digest, "", null, null, null);
        static byte[] Json(object value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web);
        var files = new Dictionary<string, byte[]>
        {
            ["references.json"] = Json(new { edition = book.Edition, bookId = book.Id }),
            ["authoring/cast-identity-review.json"] = Json(identity),
            ["authoring/cast-relationships.json"] = Json(new { version = 1, records = new[] { report } }),
            ["authoring/cast.json"] = Json(new { version = 1, files = new Dictionary<string, string>
                { ["zuri.md"] = "cast-" + digest + ".md" },
                characters = new[] { new { name = "Zuri", profile = "zuri.md", roles = Array.Empty<string>() } } }),
            ["authoring/project-cast-index.json"] = """
                {"version":1,"groups":[{"characters":[{"id":"visitor","name":"Zuri","profile":"cast/zuri.md",
                  "kind":"person","mentions":[{"text":"The messenger","kind":"linked","chapters":[1]}]}]}]}
                """u8.ToArray()
        };
        var result = await ProfileAnalysis.LoadAsync(book, (name, _) => Task.FromResult(files.GetValueOrDefault(name)));
        var cast = result.Cast;
        string Id(string key) => cast.People.Single(p => p.ActorId == key).Id;
        string west = Id("west"), east = Id("east"), visitor = Id("visitor");
        Check.That(cast.People.Count == 4 && cast.IdFor("helm", 1) == west && cast.IdFor("helm", 2) == east &&
            cast.IdFor("helm", 3) == "helm" && cast.RolesFor(visitor, 1).Count == 0 &&
            cast.NamesFor(visitor, 1).Contains("The messenger") && !cast.NamesFor(visitor, 2).Contains("The messenger") &&
            !cast.NamesFor(west, 1).Contains("Jules") && !cast.NamesFor(east, 1).Contains("The pilot") &&
            book.Characters.Count == 3 && book.Characters.All(c => !c.Aliases.Contains("Zuri")),
            "registered names remain private and reused local descriptions keep their dates");
        Check.That(result.Points.Any(p => p.ActorId == visitor && p.Trait == "wisdom" && p.Chapter == 1) &&
            result.Points.Count(p => p.ActorId == visitor && p.Trait == "trust") == 2 &&
            result.Points.Any(p => p.ActorId == west && p.Trait == "energy") &&
            result.Points.Any(p => p.ActorId == east && p.Trait == "anger") &&
            result.Points.All(p => p.Trait is not ("strength" or "sadism" or "fear")),
            "both dated observations and directed private assessments resolve even without a permanent reader role");
        var roles = cast.Project([new("helm", "b", "loyalty", 1, 15, 50), new("a", west, "trust", 1, 0, 60, ThroughChapter: 3)]);
        Check.That(roles.Any(p => p.ActorId == west && p.TargetId == "a" && p.ThroughChapter == 1) &&
            roles.Any(p => p.ActorId == "b" && p.TargetId == "helm" && p.ThroughChapter == 1) &&
            roles.All(p => p.ActorId != east && p.TargetId != east) &&
            roles.All(p => p.ActorId != "helm" && p.TargetId != "helm" || p.ThroughChapter == 1) &&
            cast.Project(roles).Count == roles.Count,
            "projection covers personal and directed aliases without carrying scoped ratings into another chapter");
        Corrections();
    }

    private static void Corrections()
    {
        const string passage = "Sal Ward took the wheel. The pilot asked for a chart.";
        const string unrelated = "Sally ran down the stairs.";
        var book = new BookEdition
        {
            Id = "regatta", Edition = "2",
            Characters = [new() { Id = "short", Name = "Sal" }, new() { Id = "helm", Name = "The pilot" },
                new() { Id = "other", Name = "Sally" }, new() { Id = "absent", Name = "the wheel" }],
            Scenes = [
                new() { Id = "a", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId, Passage = "Sal left port." },
                new() { Id = "b", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId, Passage = passage + " " + unrelated,
                    People = [new() { Id = "short" }, new() { Id = "helm" }, new() { Id = "other" }] },
                new() { Id = "c", Chapter = 3, ViewpointId = FullBookCompiler.BaselineId, Passage = passage + " " + passage,
                    People = [new() { Id = "short" }] },
                new() { Id = "d", Chapter = 2, ViewpointId = "short", Passage = passage }
            ]
        };
        var identities = new CastIdentityReview(1, [new("north", "Sal Ward", ["Sal"], null),
            new("south", "Sal Pike", ["Sal"], null)],
            [new("short", "Sal", null, "scoped", new Dictionary<int, string> { [1] = "south" }),
                new("helm", "The pilot", null, "unmatched"), new("other", "Sally", null, "ambiguous"),
                new("absent", "the wheel", null, "unmatched")], [], []);
        var register = """
            {"version":1,"groups":[{"characters":[
                {"id":"north","name":"Sal Ward","profile":"cast/ward.md"},
                {"id":"south","name":"Sal Pike","profile":"cast/pike.md"}]}]}
            """u8.ToArray();
        static object Link(string roleId = "short", string name = "Sal", string actorId = "north",
            string profile = "cast/ward.md", int chapter = 2, string scene = "b", string excerpt = passage) =>
            new { roleId, name, actorId, profile, citations = new[] { new { chapter, scene, excerpt } } };
        ProfileCast Review(object[] links, string edition = "2", int version = 1) =>
            ProfileCast.Create(book, identities, profiles: [new("Sal Ward", "ward.md", [], []), new("Sal Pike", "pike.md", [], [])],
                register: register, identityEvidence: JsonSerializer.SerializeToUtf8Bytes(
                    new { version, bookId = book.Id, edition, links }));
        var reviewed = Review([Link(), Link("helm", "The pilot"), Link(chapter: 1, scene: "a"),
            Link(chapter: 3, scene: "c"), Link("other", "Sally", excerpt: unrelated), Link("absent", "the wheel")]);
        var north = reviewed.People.Single(p => p.ActorId == "north").Id;
        var south = reviewed.People.Single(p => p.ActorId == "south").Id;
        Check.That(reviewed.IdFor("short", 1) == south && reviewed.IdFor("short", 2) == north &&
            reviewed.IdFor("helm", 2) == north && reviewed.RolesFor(north, 2).Count == 2 &&
            reviewed.ResolveName("Sal", 2) == north && reviewed.ResolveName("Sal", 3) == null &&
            reviewed.IdFor("short", 3) == "short" && reviewed.IdFor("other", 2) == "other" &&
            reviewed.IdFor("absent", 2) == "absent" && identities.ActorFor("short", 2) == null &&
            book.Characters.All(c => c.Aliases.Count == 0),
            "An exact dated correction unifies local roles privately while ambiguous or absent roles remain unresolved.");
        var points = reviewed.Project([new(north, south, "trust", 1, 0, 77, ThroughChapter: 3)]);
        Check.That(points.Any(p => p.ActorId == "short" && p.TargetId == south && p.Chapter == 2 && p.ThroughChapter == 2) &&
            points.All(p => p.ActorId != "short" || p.Chapter == 2) &&
            points.All(p => p.TargetId != "short" || p.Chapter == 1),
            "A single rating follows each endpoint only on the date the shared label identifies that person.");
        foreach (var invalid in new[]
        {
            Review([Link()], edition: "1"), Review([Link()], version: 2), Review([Link(name: "Sal Ward")]),
            Review([Link(profile: "cast/pike.md")]), Review([Link(excerpt: unrelated)]),
            Review([Link(excerpt: "Sal Ward never took the wheel.")]), Review([Link(scene: "d")]),
            Review([Link(), Link(actorId: "south", profile: "cast/pike.md")])
        })
            Check.That(invalid.IdFor("short", 2) == "short" && invalid.IdFor("short", 1) == south,
                "Stale, conflicting, invented, partial-name or alternate-route citations leave the published mapping intact.");
    }
}
