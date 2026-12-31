using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace Numa.Web.Services;

public sealed record LocalPublication(string Folder, string Edition);

internal sealed record TitleFolder(string Folder, bool Registered)
{
    internal string Package(string? edition = null)
    {
        if ((!Registered || edition != null) && !Version.TryParse(edition, out _))
            throw new InvalidDataException("A publication must have a numeric edition.");
        var target = Path.Combine(Folder, Registered ? "Publication" : edition!);
        NumaDataPaths.RejectLink(target);
        return target;
    }
}

// Published books live in PostgreSQL. These paths are for authoring workspaces,
// offline tools, and optional local services.
public static class NumaDataPaths
{
    public static string Books(string root)
    {
        var current = Path.Combine(root, "Books");
        var legacy = Path.Combine(root, "books");
        return Directory.Exists(current) || !Directory.Exists(legacy) ? current : legacy;
    }

    internal static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Book deployment paths cannot be links.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    internal static void CheckAncestors(string folder)
    {
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            RejectLink(dir.FullName);
    }

    // The title ID and shelf number are independent. Never infer a source
    // folder from a display title, or open a manuscript as a publication.
    internal static TitleFolder ResolveTitle(string books, string bookId)
    {
        static bool Key(string? value) => value is { Length: >0 and <=256 } &&
            char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
            !value.EndsWith('.');
        if (!Key(bookId)) throw new InvalidDataException("Invalid development book ID.");
        books = Path.GetFullPath(books);
        CheckAncestors(books);
        var path = Path.Combine(books, "collection.json");
        RejectLink(path);
        string? match = null;
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            if (stream.Length is 0 or > 4 * 1024 * 1024)
                throw new InvalidDataException("The book collection register has an invalid size.");
            using var json = JsonDocument.Parse(stream, new() { AllowDuplicateProperties = false, MaxDepth = 16 });
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() > 4096)
                throw new InvalidDataException("Invalid book collection register.");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var numbers = new HashSet<int>();
            foreach (var item in json.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("bookId", out var key) || key.ValueKind != JsonValueKind.String ||
                    key.GetString() is not { } id || !Key(id) || !ids.Add(id) ||
                    !item.TryGetProperty("folder", out var field) || field.ValueKind != JsonValueKind.String ||
                    field.GetString() is not { Length: >0 and <=200 } folder || !char.IsUpper(folder[0]) ||
                    !folder.All(char.IsLetterOrDigit) || !folders.Add(folder) ||
                    !item.TryGetProperty("number", out var number) || number.ValueKind != JsonValueKind.Number ||
                    !number.TryGetInt32(out int ordinal) || ordinal < 0 || !numbers.Add(ordinal))
                    throw new InvalidDataException("Book IDs, numbers and PascalCase folders must be valid and unique.");
                if (id == bookId) match = folder;
            }
            if (match == null && (ids.Contains(bookId) || folders.Contains(bookId)))
                throw new InvalidDataException("A legacy package cannot shadow a registered title.");
        }
        var folderPath = Path.Combine(books, match ?? bookId);
        RejectLink(folderPath);
        return new(folderPath, match != null);
    }

    internal static string VerifyIdentity(string folder, string id, string? expected = null)
    {
        CheckAncestors(folder);
        var file = Path.Combine(folder, "book.json");
        RejectLink(file);
        using var stream = File.OpenRead(file);
        using var source = JsonDocument.Parse(stream, new() { MaxDepth = 128, AllowDuplicateProperties = false });
        var root = source.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var bookId) ||
            bookId.ValueKind != JsonValueKind.String || bookId.GetString() != id ||
            !root.TryGetProperty("edition", out var field) || field.ValueKind != JsonValueKind.String ||
            field.GetString() is not { } edition || !Version.TryParse(edition, out _) ||
            expected != null && edition != expected)
            throw new InvalidDataException("The package does not match the requested book and edition.");
        return edition;
    }

    public static LocalPublication? FindPublication(string books, string bookId)
    {
        var title = ResolveTitle(books, bookId);
        if (!Directory.Exists(title.Folder)) return null;
        string? expected = null;
        if (!title.Registered)
        {
            expected = new DirectoryInfo(title.Folder).EnumerateDirectories()
                .Where(d => Version.TryParse(d.Name, out _) && File.Exists(Path.Combine(d.FullName, "book.json")))
                .MaxBy(d => Version.Parse(d.Name))?.Name;
            if (expected == null) return null;
        }
        var folder = title.Package(expected);
        if (!Directory.Exists(folder)) return null;
        return new(folder, VerifyIdentity(folder, bookId, expected));
    }

    public static string Root(string start, IConfiguration? configuration = null)
    {
        var solution = NumaLocalConnection.FindSolutionRoot(start);
        var configured = configuration?["Numa:Data:Path"] ?? Environment.GetEnvironmentVariable("Numa__Data__Path");
        if (!string.IsNullOrWhiteSpace(configured))
            return External(configured, solution);
        if (solution is not null)
            return Path.Combine(Path.GetDirectoryName(solution)!, "NumaData");
        var applicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(applicationData))
            throw new InvalidOperationException("Configure Numa:Data:Path outside the application directory.");
        return Path.Combine(applicationData, "Numa");
    }

    public static string Local(string start, string area, IConfiguration? configuration = null) =>
        Path.Combine(Root(start, configuration), "local", area);

    public static string Workspace(string start, string area, string? configured, IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configured) ? Local(start, area, configuration) :
            External(configured, NumaLocalConnection.FindSolutionRoot(start));

    private static string External(string path, string? solution)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, solution ?? Environment.CurrentDirectory));
        if (solution is null) return full;
        var relative = Path.GetRelativePath(solution, full);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Book workspaces must be outside the Numa source tree.");
        return full;
    }
}
