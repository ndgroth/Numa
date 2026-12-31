using System.Security.Cryptography;

namespace Numa.Core;

public sealed class StoryPackage
{
    private readonly EditionOpening opening;

    private StoryPackage(BookEdition book, WorldGuide guide, byte[] bookBytes, byte[] worldDigest)
    {
        Book = book;
        Guide = guide;
        opening = new EditionOpening(book);
        BookDigest = SHA256.HashData(bookBytes);
        WorldDigest = worldDigest;
    }

    public BookEdition Book { get; }
    public WorldGuide Guide { get; }
    public ReadOnlyMemory<byte> BookDigest { get; }
    public ReadOnlyMemory<byte> WorldDigest { get; }
    public Reading StartReading(string? scenarioId = null) => opening.Start(scenarioId);

    // The foundation library uses PascalCase folders. Keep portable editions
    // produced by earlier Studio versions readable on case-sensitive volumes.
    public static string ContentDirectory(string root, string name)
    {
        var canonical = name switch
        {
            "assets" => "Assets",
            "world" => "World",
            "authoring" => "Authoring",
            "cast" => "Cast",
            "teasers" => "Teasers",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var modern = Path.Combine(root, canonical);
        return Directory.Exists(modern) ? modern : Path.Combine(root, name);
    }

    public static StoryPackage Load(string directory)
    {
        var bookPath = Path.Combine(directory, "book.json");
        var worldPath = Path.Combine(directory, "world.json");
        var bookBytes = File.ReadAllBytes(bookPath);
        var worldBytes = File.ReadAllBytes(worldPath);
        var worldDirectory = ContentDirectory(directory, "world");
        var paths = Directory.Exists(worldDirectory) ? Directory.GetFiles(worldDirectory, "*.json").Order(StringComparer.Ordinal).ToArray() : [];
        if (paths.Length > 64) throw new BookValidationException("An edition can contain at most 64 world files.");
        if (paths.Any(path => new FileInfo(path).Length > 4 * 1024 * 1024))
            throw new BookValidationException("A world file exceeds the 4 MiB limit.");
        var fragments = paths.Select(path => (Name: Path.GetFileName(path), Path: path, Bytes: File.ReadAllBytes(path))).ToArray();
        var result = Load(bookBytes, worldBytes, bookPath, worldPath, fragments);
        AudioEvidence.Verify(directory, result.Book);
        return result;
    }

    public static StoryPackage Load(byte[] bookBytes, byte[] worldBytes) =>
        Load(bookBytes, worldBytes, "book.json", "world.json", []);

    public static StoryPackage Load(byte[] bookBytes, byte[] worldBytes, IReadOnlyList<(string Name, byte[] Bytes)> fragments)
    {
        if (fragments.Count > 64 || fragments.Any(f => f.Bytes.Length > 4 * 1024 * 1024 || Path.GetFileName(f.Name) != f.Name || !f.Name.EndsWith(".json", StringComparison.Ordinal)))
            throw new BookValidationException("Invalid world files.");
        var ordered = fragments.OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (ordered.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != ordered.Length)
            throw new BookValidationException("Duplicate world files.");
        return Load(bookBytes, worldBytes, "book.json", "world.json", ordered.Select(f => (f.Name, f.Name, f.Bytes)).ToArray());
    }

    private static StoryPackage Load(byte[] bookBytes, byte[] worldBytes, string bookPath, string worldPath,
        IReadOnlyList<(string Name, string Path, byte[] Bytes)> fragments)
    {
        using var bookFile = new MemoryStream(bookBytes, writable: false);
        using var worldFile = new MemoryStream(worldBytes, writable: false);
        var book = BookEdition.Read(bookFile, bookPath);
        var guide = WorldGuide.Read(worldFile, worldPath);
        foreach (var fragment in fragments)
        {
            using var stream = new MemoryStream(fragment.Bytes, writable: false);
            var part = WorldGuide.Read(stream, fragment.Path);
            part.Validate();
            guide.Entries.AddRange(part.Entries);
            guide.Facts.AddRange(part.Facts);
            guide.Scenes.AddRange(part.Scenes);
            guide.Rules.AddRange(part.Rules);
            guide.Scenarios.AddRange(part.Scenarios);
            guide.Arcs.AddRange(part.Arcs);
            guide.Characters.AddRange(part.Characters);
            guide.EventRules.AddRange(part.EventRules);
            guide.Situations.AddRange(part.Situations);
            if (part.Geography is { } geography)
            {
                if (guide.Geography != null) throw new BookValidationException("An edition has more than one story map.");
                guide.Geography = geography;
            }
        }
        guide.Validate();
        book.Facts.AddRange(guide.Facts);
        book.Scenes.AddRange(guide.Scenes);
        book.Rules.AddRange(guide.Rules);
        book.Scenarios.AddRange(guide.Scenarios);
        book.Arcs.AddRange(guide.Arcs);
        book.Characters.AddRange(guide.Characters);
        book.EventRules.AddRange(guide.EventRules);
        book.Situations.AddRange(guide.Situations);
        WorldInteractions.Bind(book, guide);
        book.Validate();
        guide.ValidateReferences(book);
        guide.Geography?.Validate(book);
        var worldDigest = SHA256.HashData(worldBytes);
        if (fragments.Count > 0)
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            digest.AppendData(worldDigest);
            foreach (var fragment in fragments)
            {
                digest.AppendData(System.Text.Encoding.UTF8.GetBytes(fragment.Name));
                digest.AppendData(SHA256.HashData(fragment.Bytes));
            }
            worldDigest = digest.GetHashAndReset();
        }
        return new(book, guide, bookBytes, worldDigest);
    }
}
