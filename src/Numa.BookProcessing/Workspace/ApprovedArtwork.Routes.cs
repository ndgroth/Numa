using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed record IllustratedSource(int Version, string SourceSha256, IReadOnlyDictionary<string, IllustratedPassage> Passages)
{
    internal const string FileName = "illustrated-source.json";
}

// Only read the project's exported article structure as text. Never execute
// markup, follow links, or put HTML in a book or a provider request.
internal sealed record IllustratedPassage(string Name, int Chapter, string Digest, string[] Files)
{
    internal static string Hash(string passage) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passage)));

    internal static IReadOnlyDictionary<string, IllustratedPassage> Read(string export)
    {
        var result = new Dictionary<string, IllustratedPassage>(StringComparer.Ordinal);
        const RegexOptions options = RegexOptions.Singleline | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
        foreach (var article in export.Split("<article ", StringSplitOptions.None).Skip(1))
        {
            var end = article.IndexOf("</article>", StringComparison.Ordinal);
            if (end < 0) continue;
            var body = article[..end];
            var header = Regex.Match(body, """\A[^>]*data-scene="([^"]+)"[^>]*class="role"[^>]*>\s*<header><small>Chapter (\d+)[^<]*</small><h1>([^<]+)</h1>""", options);
            if (!header.Success || !int.TryParse(header.Groups[2].Value, out var chapter)) continue;
            var id = header.Groups[1].Value;
            var name = WebUtility.HtmlDecode(header.Groups[3].Value);
            var files = Regex.Matches(body, "<img src=\"([^\"]+)\"", options)
                .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToArray();
            var paragraphs = Regex.Matches(body, "<p>(.*?)</p>", options)
                .Select(m => WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]*>", "", options)));
            var passage = string.Join("\n\n", paragraphs);
            if (files.Length == 0) continue;
            if (!StudioSource.Short(id, 160) || !StudioSource.Short(name, 160) || result.Count >= 4000 ||
                !result.TryAdd(id, new(name, chapter, Hash(passage), files)))
                throw new InvalidDataException("An illustrated viewpoint has a missing or ambiguous identity.");
        }
        return result;
    }
}

public sealed partial class StudioWorkspace
{
    internal async Task RestoreArtworkRoutesAsync(StudioProject project, ImportedBook source, string directory,
        CancellationToken token)
    {
        if (personal || !project.HasApprovedArtwork || !BookKey().IsMatch(project.BookId)) return;
        var index = FileIn(project.Id, IllustratedSource.FileName);
        if (!File.Exists(index)) return;
        var evidence = Read<IllustratedSource>(index);
        if (evidence.Version != 1 || evidence.SourceSha256 != source.Sha256 || evidence.Passages.Count == 0) return;
        // Only the current, locally authored package is a source of story rules.
        // The uploaded project cannot select a path or supply executable actions.
        var data = NumaDataPaths.Root(AppContext.BaseDirectory, services.GetRequiredService<IConfiguration>());
        var editions = Path.Combine(data, "books", project.BookId);
        if (!Directory.Exists(editions)) return;
        var current = new DirectoryInfo(editions).EnumerateDirectories()
            .Where(d => Version.TryParse(d.Name, out _) && File.Exists(Path.Combine(d.FullName, "book.json")))
            .MaxBy(d => Version.Parse(d.Name));
        if (current == null) return;
        var reference = Path.Combine(current.FullName, "references.json");
        if (!File.Exists(reference) || new FileInfo(reference).Length > 1024 * 1024) return;
        var link = JsonNode.Parse(await File.ReadAllBytesAsync(reference, token));
        if (link?["bookId"]?.ToString() != project.BookId || link["edition"]?.ToString() != current.Name ||
            !source.Sha256.Equals(link["manuscript"]?["sha256"]?.ToString(), StringComparison.OrdinalIgnoreCase)) return;
        await ApprovedArtwork.RestoreRoutesAsync(FileIn(project.Id, ApprovedArtwork.InputName), directory,
            current.FullName, source, evidence.Passages, token);
    }
}

public static partial class ApprovedArtwork
{
    internal static async Task RestoreRoutesAsync(string input, string directory, string authored, ImportedBook source,
        IReadOnlyDictionary<string, IllustratedPassage> passages, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(input);
        var (manifest, _) = await OpenAsync(archive, token);
        var requests = manifest.Pictures.Where(p => p.SceneIds is { Count: 1 } && p.Sha256 != null).ToArray();
        if (requests.Length == 0) return;
        var path = Path.Combine(directory, "book.json");
        var target = JsonNode.Parse(await File.ReadAllBytesAsync(path, token))!.AsObject();
        var package = StoryPackage.Load(authored);
        var story = package.Book;
        if (story.Id != Field(target, "id") || story.Edition != Path.GetFileName(authored)) return;
        var chapters = source.Chapters.Select(c => c.Number).ToHashSet();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var picture in requests)
        {
            var id = picture.SceneIds![0];
            if (!passages.TryGetValue(id, out var signed) || signed.Chapter != picture.Chapter ||
                !signed.Files.Contains(picture.File, StringComparer.Ordinal) ||
                story.FindScene(id) is not { } scene || scene.Chapter != picture.Chapter ||
                scene.ViewpointId == FullBookCompiler.BaselineId || scene.ViewpointName != signed.Name ||
                IllustratedPassage.Hash(scene.Passage) != signed.Digest ||
                scene.Insets?.Any(i => i.File == "approved-" + picture.File && i.AfterText == picture.AfterText &&
                    i.Sha256.Equals(picture.Sha256, StringComparison.OrdinalIgnoreCase)) != true) continue;
            if (!names.TryAdd(scene.ViewpointId, signed.Name) && names[scene.ViewpointId] != signed.Name)
                throw new InvalidDataException("Illustrated passages disagree about the viewpoint.");
        }
        if (names.Count == 0) return;

        var bytes = await File.ReadAllBytesAsync(Path.Combine(authored, "book.json"), token);
        if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(package.BookDigest.Span))
            throw new InvalidDataException("The authored routes changed during import.");
        var original = JsonNode.Parse(bytes)!.AsObject();
        var opening = target["scenes"]!.AsArray().Single(s => Field(s!, "id") == Field(target, "startScene"))!;
        var previous = original["scenes"]!.AsArray().Single(s => Field(s!, "id") == story.StartScene)!;
        if (Field(opening, "id") != "choose-viewpoint" || Field(previous, "id") != "choose-viewpoint") return;
        var actors = target["characters"]!.AsArray().Select(p => Field(p!, "id")).ToHashSet(StringComparer.Ordinal);
        var ids = target["scenes"]!.AsArray().Select(s => Field(s!, "id")).ToHashSet(StringComparer.Ordinal);
        var facts = target["facts"]!.AsArray().Select(f => Field(f!, "id")).ToHashSet(StringComparer.Ordinal);
        var scenes = original["scenes"]!.AsArray().OfType<JsonObject>().ToLookup(s => Field(s, "viewpointId"));
        var definitions = original["facts"]!.AsArray().OfType<JsonObject>().ToDictionary(f => Field(f, "id"));
        var characters = original["characters"]!.AsArray().OfType<JsonObject>().ToDictionary(p => Field(p, "id"));
        var scenarios = story.Scenarios.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var links = previous["actions"]!.AsArray().OfType<JsonObject>().ToDictionary(a => Field(a, "id"));
        var pickerTargets = links.Values.Select(a => Field(a, "to")).ToHashSet(StringComparer.Ordinal);
        var pickerMinute = target["scenarios"]!.AsArray().OfType<JsonObject>()
            .FirstOrDefault(s => Field(s, "scene") == story.StartScene)?["startMinute"]?.GetValue<int>() ?? 0;
        var narration = target["scenes"]!.AsArray().OfType<JsonObject>()
            .Where(s => Field(s, "viewpointId") == FullBookCompiler.BaselineId && s["ending"]?.GetValue<bool>() != true)
            .ToDictionary(s => Field(s, "id"), StringComparer.Ordinal);
        var chapterEntries = scenes[FullBookCompiler.BaselineId]
            .Where(s => narration.TryGetValue(Field(s, "id"), out var chapter) &&
                Field(chapter, "passage") == Field(s, "passage"))
            .SelectMany(s => s["actions"]!.AsArray().OfType<JsonObject>()
                .Where(a => Field(a, "id") == "enter-" + Field(a, "to"))
                .Select(a => (Chapter: narration[Field(s, "id")], Action: a)))
            .ToLookup(pair => Field(pair.Action, "to"), StringComparer.Ordinal);
        var routes = new List<string>();
        foreach (var (role, name) in names.OrderBy(n => n.Key, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            if (actors.Contains(role) || !characters.TryGetValue(role, out var person) ||
                !scenarios.TryGetValue("as-" + role, out var start)) continue;
            var route = scenes[role].Where(s => s["replyReturn"] == null).ToArray();
            var routeIds = route.Select(s => Field(s, "id")).ToHashSet(StringComparer.Ordinal);
            if (ids.Overlaps(routeIds) || !routeIds.Contains(start.Scene) ||
                route.Any(s => !chapters.Contains(s["chapter"]!.GetValue<int>()))) continue;
            if (!links.TryGetValue("follow-" + role, out var link))
            {
                // A direct scenario can exist without a picker button. Only use
                // its own approved start, never bypass another entry's conditions.
                if (start.SituationChanges.Count != 0 || start.StartMinute < pickerMinute ||
                    pickerTargets.Contains(start.Scene)) continue;
                var choice = EditionCompiler.OpeningChoice(role, name, start, start.StartMinute - pickerMinute);
                link = JsonSerializer.SerializeToNode(choice, StudioWorkspace.Json)!.AsObject();
            }
            if (Field(link, "to") != start.Scene || !ValidDestinations(route, routeIds, narration, story)) continue;
            var entries = routeIds.SelectMany(id => chapterEntries[id]).ToArray();
            if (entries.Any(e => e.Chapter["chapter"]!.GetValue<int>() != story.FindScene(Field(e.Action, "to"))!.Chapter ||
                e.Chapter["actions"]!.AsArray().Any(a => Field(a!, "id") == Field(e.Action, "id")))) continue;
            var actions = route.SelectMany(s => s["actions"]!.AsArray().OfType<JsonObject>()).Append(link)
                .Concat(entries.Select(e => e.Action));
            var required = actions.SelectMany(a => new[] { "requires", "forbids", "add", "remove" }
                    .SelectMany(key => a[key]?.AsArray().Select(v => v!.ToString()) ?? []))
                .Concat(start.InitialFacts).Distinct(StringComparer.Ordinal).ToArray();
            if (required.Any(id => !definitions.ContainsKey(id) || facts.Contains(id))) continue;

            var character = person.DeepClone().AsObject();
            character.Remove("portrait");
            character["name"] = name;
            target["characters"]!.AsArray().Add(character);
            var entry = link.DeepClone().AsObject();
            entry["label"] = $"Follow {name} (authored route)";
            opening["actions"]!.AsArray().Add(entry);
            var scenario = JsonSerializer.SerializeToNode(start, StudioWorkspace.Json)!.AsObject();
            scenario["title"] = $"Follow {name}";
            target["scenarios"]!.AsArray().Add(scenario);
            foreach (var (chapter, action) in entries)
                chapter["actions"]!.AsArray().Add(action.DeepClone());
            foreach (var id in required)
            {
                target["facts"]!.AsArray().Add(definitions[id].DeepClone());
                facts.Add(id);
            }
            foreach (var scene in route)
            {
                // This revision's cast and artwork passes bind all media again.
                var copy = scene.DeepClone().AsObject();
                copy.Remove("viewpointPortrait");
                copy.Remove("image");
                copy.Remove("insets");
                copy["viewpointName"] = name;
                target["scenes"]!.AsArray().Add(copy);
            }
            ids.UnionWith(routeIds);
            routes.Add(role);
        }
        if (routes.Count == 0) return;
        target["formatVersion"] = Math.Max(target["formatVersion"]!.GetValue<int>(), story.FormatVersion);
        await File.WriteAllTextAsync(path, target.ToJsonString(StudioWorkspace.Json), token);
        var receipt = new { version = 1, story.Id, story.Edition, source.Sha256,
            bookDigest = Convert.ToHexString(package.BookDigest.Span), routes };
        await File.WriteAllBytesAsync(Path.Combine(directory, "authoring", "illustrated-routes.json"),
            JsonSerializer.SerializeToUtf8Bytes(receipt, StudioWorkspace.Json), token);
    }

    private static bool ValidDestinations(IEnumerable<JsonObject> route, HashSet<string> ids,
        IReadOnlyDictionary<string, JsonObject> narration, BookEdition story)
    {
        // Only the compiler's explicit return to the next complete chapter
        // may leave an illustrated route. Both editions must agree on it.
        foreach (var node in route)
        {
            var scene = story.FindScene(Field(node, "id"))!;
            foreach (var action in scene.Actions)
            {
                if (action.To is not { } to || ids.Contains(to)) continue;
                if (!ReadingControls.Rejoin(action) || action.Id != "rejoin-" + scene.Id ||
                    story.FindScene(to) is not { ViewpointId: FullBookCompiler.BaselineId, Ending: false } source ||
                    source.Chapter != scene.Chapter + 1 || !narration.TryGetValue(to, out var target) ||
                    target["chapter"]!.GetValue<int>() != source.Chapter || Field(target, "passage") != source.Passage)
                    return false;
            }
        }
        return true;
    }
}
