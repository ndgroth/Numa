using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Author;

internal sealed class Review
{
    public string SourceSha256 { get; init; } = "";
    public List<Proposal> Changes { get; init; } = [];
}

internal sealed class Proposal
{
    public string Id { get; init; } = "";
    public string Status { get; init; } = "";
    public int Chapter { get; init; }
    public string Anchor { get; init; } = "";
    public string InsertAfter { get; init; } = "";
    public List<string> References { get; init; } = [];
}

internal static class DraftBuilder
{
    internal static string Create(string sourcePath, string reviewPath, WorldGuide guide, string drafts)
    {
        var source = Path.GetFullPath(sourcePath);
        if (!Path.GetExtension(source).Equals(".md", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("The draft source must be a Markdown file.");
        var review = ReadReview(reviewPath);
        var bytes = File.ReadAllBytes(source);
        if (review.SourceSha256.Length != 64 || !Convert.ToHexString(SHA256.HashData(bytes))
            .Equals(review.SourceSha256, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Source SHA-256 does not match the reviewed baseline.");

        var accepted = AcceptedChanges(review, guide);
        var encoding = DetectEncoding(bytes);
        var preamble = encoding.GetPreamble();
        var original = encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length);
        var candidate = MarkdownDraft.Apply(original, accepted);

        // All selections are checked before creating the first output file.
        RejectRedirectedDirectory(Path.GetDirectoryName(drafts)!);
        RejectRedirectedDirectory(drafts);
        var folder = Path.Combine(drafts, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        RejectRedirectedDirectory(folder);
        var output = Path.Combine(folder, Path.GetFileName(source));
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".writing");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(preamble);
                stream.Write(encoding.GetBytes(candidate));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, output, overwrite: false);
        }
        finally
        {
            File.Delete(temporary);
        }
        return output;
    }

    private static Review ReadReview(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<Review>(stream, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                RespectNullableAnnotations = true,
                AllowDuplicateProperties = false
            }) ?? throw new FormatException("A reviewed-changes JSON object is required.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid reviewed changes in {path}: {ex.Message}", ex);
        }
    }

    private static List<Proposal> AcceptedChanges(Review review, WorldGuide guide)
    {
        var entries = guide.Entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var accepted = new List<Proposal>();
        foreach (var change in review.Changes)
        {
            if (change is null || string.IsNullOrWhiteSpace(change.Id) || !ids.Add(change.Id))
                throw new FormatException("Every proposal needs its own nonempty ID.");
            if (change.Status == "idea") continue;
            if (change.Status != "accepted")
                throw new FormatException($"Proposal '{change.Id}' has unknown status '{change.Status}'.");
            if (change.Chapter < 0 || string.IsNullOrWhiteSpace(change.Anchor))
                throw new FormatException($"Proposal '{change.Id}' requires a chapter and an exact paragraph anchor.");
            var missing = change.References.Where(reference => reference is null || !entries.Contains(reference)).ToList();
            if (missing.Count > 0)
                throw new FormatException($"Proposal '{change.Id}' references unknown world entries: {string.Join(", ", missing)}.");
            accepted.Add(change);
        }
        if (accepted.Count == 0)
            throw new FormatException("There are no accepted proposals to draft.");
        return accepted;
    }

    private static Encoding DetectEncoding(byte[] bytes)
    {
        Encoding[] known =
        [
            new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
            new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
            new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true)
        ];
        return known.FirstOrDefault(e => bytes.AsSpan().StartsWith(e.GetPreamble()))
            ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    }

    private static void RejectRedirectedDirectory(string path)
    {
        if (new DirectoryInfo(path).LinkTarget is not null)
            throw new IOException($"The draft destination must be a physical directory: {path}.");
    }
}
