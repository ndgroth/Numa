using System.Text;
using System.Text.Json;

namespace Numa.Author;

internal static class ArcNotes
{
    internal static string ForChapter(string directory, string edition, int chapter)
    {
        var path = Path.Combine(directory, "arc.json");
        if (!File.Exists(path)) return "";
        using var file = File.OpenRead(path);
        try
        {
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("chapters", out var chapters) ||
                chapters.ValueKind != JsonValueKind.Array)
                throw new FormatException("arc.json needs a chapters array.");
            if (root.TryGetProperty("edition", out var version) && version.GetString() != edition)
                throw new FormatException("arc.json refers to a different edition.");
            var notes = new StringBuilder();
            var ids = new HashSet<int>();
            foreach (var item in chapters.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("chapter", out var number) ||
                    number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var id) ||
                    id < 0 || !ids.Add(id))
                    throw new FormatException("arc.json needs unique nonnegative chapter numbers.");
                if (id != chapter) continue;
                var title = item.TryGetProperty("title", out var heading) ? heading.GetString() : null;
                notes.AppendLine($"## {title ?? "Chapter arc"}").AppendLine();
                AppendField(notes, item, "time", "Time");
                AppendField(notes, item, "baseline", "Baseline");
                AppendField(notes, item, "maxCanKnow", "Viewpoint knowledge");
                AppendField(notes, item, "authorableVariation", "Possible variation");
                AppendField(notes, item, "source", "Manuscript source");
            }
            return notes.ToString();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new FormatException($"Invalid arc.json: {ex.Message}", ex);
        }
    }

    private static void AppendField(StringBuilder output, JsonElement chapter, string key, string label)
    {
        if (chapter.TryGetProperty(key, out var value) && !string.IsNullOrWhiteSpace(value.GetString()))
            output.AppendLine($"**{label}** {value.GetString()}").AppendLine();
    }
}
