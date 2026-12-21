using System.IO.Compression;

namespace Numa.BookStudio;

internal sealed class BookProjectFiles : IDisposable
{
    internal const long MaximumZipBytes = 4L * 1024 * 1024 * 1024;
    private const int MaximumEntries = 16000;
    private readonly Dictionary<string, Entry> files = new(StringComparer.OrdinalIgnoreCase);
    private ZipArchive? archive;
    private string? directory;
    private string prefix = "";

    internal sealed record Entry(long Length, Func<Stream> Open)
    {
        internal async Task CopyAsync(Stream target, CancellationToken token)
        {
            await using var input = Open();
            var remaining = Length;
            var buffer = new byte[64 * 1024];
            while (remaining > 0)
            {
                var part = buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length));
                await input.ReadExactlyAsync(part, token);
                await target.WriteAsync(part, token);
                remaining -= part.Length;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException("A project file changed size during import.");
        }
    }

    internal static BookProjectFiles FromZip(IFormFile upload, CancellationToken token)
    {
        if (upload.Length is <= 0 or > MaximumZipBytes ||
            !Path.GetExtension(upload.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a book project ZIP up to 4 GiB.");
        var result = new BookProjectFiles();
        var stream = upload.OpenReadStream();
        try
        {
            if (!stream.CanSeek) throw new InvalidDataException("The ZIP upload could not be opened for indexed access.");
            var zip = result.archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > MaximumEntries) throw new InvalidDataException("The ZIP contains too many entries.");
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                var name = item.FullName.TrimEnd('/');
                var isDirectory = item.FullName.EndsWith('/');
                CheckPath(name);
                if (!paths.Add(name) || (item.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                    ((item.ExternalAttributes >> 16) & 0xF000) == 0xA000 || isDirectory && item.Length != 0)
                    throw new InvalidDataException($"Invalid or duplicate ZIP entry {name}.");
                if (!isDirectory) result.files.Add(name, new(item.Length, item.Open));
            }
            if (!result.files.ContainsKey("index.json"))
            {
                var roots = result.files.Keys.Where(p => p.Count(c => c == '/') == 1 &&
                    p.EndsWith("/index.json", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (roots.Length != 1) throw new InvalidDataException("Put index.json at the project root or in one enclosing folder.");
                result.prefix = roots[0][..(roots[0].IndexOf('/') + 1)];
            }
            return result;
        }
        catch
        {
            if (result.archive is null) stream.Dispose();
            else result.Dispose();
            throw;
        }
    }

    internal static BookProjectFiles FromDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Enter an absolute path to a local book project folder.");
        var location = new DirectoryInfo(Path.GetFullPath(path));
        if (!location.Exists) throw new InvalidDataException("The book project folder could not be found.");
        for (var parent = location; parent is not null; parent = parent.Parent)
            CheckLink(parent);
        return new() { directory = location.FullName };
    }

    internal Entry Get(string path, long maximum) =>
        Find(path, maximum) ?? throw new InvalidDataException($"The project is missing {path}.");

    internal Entry? Find(string path, long maximum)
    {
        CheckPath(path);
        Entry? entry;
        if (directory is null) files.TryGetValue(prefix + path, out entry);
        else
        {
            var names = path.Split('/');
            var parent = directory;
            foreach (var name in names.SkipLast(1))
            {
                parent = Path.Combine(parent, name);
                var folder = new DirectoryInfo(parent);
                if (!folder.Exists) return null;
                CheckLink(folder);
            }
            var file = new FileInfo(Path.Combine(parent, names[^1]));
            if (!file.Exists) return null;
            CheckLink(file);
            entry = new(file.Length, file.OpenRead);
        }
        if (entry is null) return null;
        if (entry.Length <= 0 || entry.Length > maximum)
            throw new InvalidDataException($"The project file {path} is empty or exceeds {maximum / 1024} KiB.");
        return entry;
    }

    internal static string RelativeTo(string document, string path)
    {
        CheckPath(path);
        return document[..(document.LastIndexOf('/') + 1)] + path;
    }

    internal static void CheckPath(string path)
    {
        if (path.Length is 0 or > 400 || path.Split('/').Any(part =>
            part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
            part.Any(c => char.IsControl(c) || c is '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*') ||
            IsDeviceName(part)))
            throw new InvalidDataException($"Invalid relative project path: {path}.");
    }

    private static bool IsDeviceName(string part)
    {
        var stem = part.Split('.', 2)[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
            (char.IsAsciiDigit(stem[3]) || stem[3] is '¹' or '²' or '³');
    }

    private static void CheckLink(FileSystemInfo path)
    {
        if (path.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Book project paths cannot pass through symbolic links or junctions.");
    }

    public void Dispose() => archive?.Dispose();

}
