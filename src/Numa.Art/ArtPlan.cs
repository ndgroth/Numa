using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Art;

public sealed record MissingSetting(string Id, string SceneId, string Subject, string Title, string[] WorldIds, string Brief);
public sealed record IllustrationManifest(string BookId, string Edition, string[] Approved, string[] TextOnlyScenes,
    MissingSetting[] MissingSettings, string FutureReview);

public sealed class ArtPlan
{
    public required BookEdition Book { get; init; }
    public required WorldGuide World { get; init; }
    public required IllustrationManifest Manifest { get; init; }

    public static ArtPlan Load(string directory)
    {
        var package = StoryPackage.Load(directory);
        using var file = File.OpenRead(Path.Combine(directory, "illustrations.json"));
        return Load(package.Book,package.Guide,file,name => File.Exists(Path.Combine(directory,"assets",name)));
    }

    public static ArtPlan Load(PublishedBook edition,byte[] manifest)
    {
        using var file = new MemoryStream(manifest,writable:false);
        return Load(edition.Book,edition.Guide,file,edition.Assets.ContainsKey);
    }

    private static ArtPlan Load(BookEdition book,WorldGuide world,Stream file,Func<string,bool> hasAsset)
    {
        var manifest = JsonSerializer.Deserialize<IllustrationManifest>(file, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false
        }) ?? throw new FormatException("Expected an illustration manifest.");
        if (manifest.BookId != book.Id || manifest.Edition != book.Edition)
            throw new FormatException("The illustration manifest belongs to a different book or edition.");

        var usedFiles = book.PublicImages().ToHashSet(StringComparer.Ordinal);
        if (!usedFiles.SetEquals(manifest.Approved) || manifest.Approved.Length != usedFiles.Count)
            throw new FormatException("Approved files must match the edition’s registered scene images and cover.");
        foreach (var name in usedFiles)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\') || name.Contains(':') ||
                !hasAsset(name))
                throw new FormatException($"Missing or invalid registered illustration: {name}");
        }

        var missingScenes = book.Scenes.Where(s => s.Image is null).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in manifest.TextOnlyScenes)
            if (!missingScenes.Remove(id)) throw new FormatException($"Invalid or repeated text-only scene: {id}");
        foreach (var setting in manifest.MissingSettings)
        {
            if (setting is null || setting.Subject != "unoccupied-setting" ||
                !Regex.IsMatch(setting.Id ?? "", "^[a-z0-9][a-z0-9-]{0,63}\\z") ||
                !ids.Add(setting.Id!) || !missingScenes.Remove(setting.SceneId) ||
                string.IsNullOrWhiteSpace(setting.Title) || string.IsNullOrWhiteSpace(setting.Brief) || setting.WorldIds.Length == 0)
                throw new FormatException("Each missing setting needs a unique safe ID, an unillustrated scene, a brief and sources.");
            var scene = book.Scenes.Single(s => s.Id == setting.SceneId);
            var publicSources = world.ForScene(scene.Chapter, scene.Id, new HashSet<string>())
                .Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            if (setting.WorldIds.Any(id => !publicSources.Contains(id)))
                throw new FormatException($"A source for {setting.Id} is unavailable at the start of this scene.");
        }
        if (missingScenes.Count > 0) throw new FormatException($"Unclassified scenes: {string.Join(", ", missingScenes)}");
        return new ArtPlan { Book = book, World = world, Manifest = manifest };
    }

    public MissingSetting Setting(string id) =>
        Manifest.MissingSettings.SingleOrDefault(s => s.Id == id)
        ?? throw new FormatException($"'{id}' is not an author-declared missing unoccupied setting. Use list to see the plan.");

    public string Brief(MissingSetting setting)
    {
        var scene = Book.Scenes.Single(s => s.Id == setting.SceneId);
        var sources = setting.WorldIds.Select(id => World.Entries.Single(entry => entry.Id == id));
        return $"""
            {Book.Title} · edition {Book.Edition}
            {setting.Title}
            Chapter {scene.Chapter} · {scene.Title} · {scene.Location}

            {setting.Brief}

            Continuity from the author’s world guide
            {string.Join(Environment.NewLine, sources.Select(entry => $"[{entry.Id}] {entry.Name}. {entry.Description}"))}

            Make a single unoccupied setting plate. Keep all people, lettering and signage outside the frame.
            """;
    }
}
