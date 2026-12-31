using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

// A private authoring file, outside wwwroot and the published edition.
// The browser associates a decision with the audio bytes, not just the role.
internal sealed class AuditionSheet(string folder)
{
    private sealed record Recording(string Role, string Name, string Take, string File, string? Sha256);
    private readonly List<Recording> rows = [];

    internal async Task AddAsync(string role, string name, string path, bool ready, CancellationToken token)
    {
        string? sha256 = null;
        if (ready)
        {
            await using var stream = File.OpenRead(path);
            sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token));
        }
        rows.Add(new(role, name, Path.GetFileNameWithoutExtension(path),
            Path.GetRelativePath(folder, path).Replace('\\', '/'), sha256));
    }

    internal static string Safe(string id) =>
        new([.. id.Take(80).Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-')]);

    internal async Task WriteAsync(BookEdition book, int chapter, string? role, bool partial,
        string? customText, CancellationToken token, bool names=false)
    {
        string filename = $"{Safe(book.Id)}-{Safe(book.Edition)}-" + (names ? "pronunciations" : $"chapter-{chapter}");
        if (role != null) filename += $"-role-{Safe(role)}";
        if (customText != null)
            filename += "-phrase-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(customText)).AsSpan(0, 6));
        if (partial) filename += "-partial";
        // Keep the default HTML-safe encoder. The client creates text nodes for
        // all labels, including names with markup or closing script tags.
        var payload = JsonSerializer.Serialize(new
        {
            Book = book.Id, book.Title, book.Edition, chapter, filename, rows, names
        }, JsonSerializerOptions.Web);
        using var template = new StreamReader(typeof(AuditionSheet).Assembly.GetManifestResourceStream("Numa.AuditionTemplate")!);
        var html = (await template.ReadToEndAsync(token)).Replace("/*numa*/", ReviewStyles.Css, StringComparison.Ordinal)
            .Replace("<!--payload-->", payload, StringComparison.Ordinal);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, filename + ".html");
        var temporary = Path.Combine(folder, Path.GetRandomFileName());
        try
        {
            await File.WriteAllTextAsync(temporary, html, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
        Console.WriteLine($"Voice auditions written to {path}");
    }
}
