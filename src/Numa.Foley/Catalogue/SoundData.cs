using System.Text.Json;

namespace Numa.Foley;

// Each consumer freezes its validated definitions on first use. Reload at the
// next application start so an ongoing import always uses one vocabulary.
public static class SoundData
{
    private static readonly string Installed = Path.Combine(AppContext.BaseDirectory, "SoundData");
    private static readonly string Root = Environment.GetEnvironmentVariable("Numa__SoundData__Path")
        is { Length: > 0 } path ? Path.GetFullPath(path) : Installed;
    private const int MaximumSize = 2 * 1024 * 1024;
    private const int MaximumExtensions = 64;

    public static IReadOnlyList<T> Read<T>(string name) where T : class =>
        Read<T>(name, Path.Combine(Root, "extensions"));

    public static IReadOnlyList<T> Read<T>(string name, string extensionDirectory) where T : class
    {
        var defaults = ReadDefault<T>(name, Root);
        if (!Directory.Exists(extensionDirectory)) return [defaults];
        var files = Directory.EnumerateFiles(extensionDirectory, $"*.{name}.json")
            .Take(MaximumExtensions + 1).Order(StringComparer.Ordinal).ToArray();
        if (files.Length > MaximumExtensions)
            throw new InvalidDataException($"Too many {name} extensions.");
        var data = new List<T> { defaults };
        long bytes = 0;
        foreach (var file in files)
        {
            using var stream = File.OpenRead(file);
            if ((bytes += stream.Length) > 4 * MaximumSize)
                throw new InvalidDataException($"The {name} extensions exceed 8 MiB.");
            data.Add(Parse<T>(stream, file));
        }
        return data.AsReadOnly();
    }

    // Pack grants are controlled by the installation. Book and vocabulary
    // extensions cannot change the distribution rights of a recording.
    internal static T InstalledPolicy<T>(string name, bool embeddedOnly = false) where T : class =>
        ReadDefault<T>(name, embeddedOnly ? null : Installed);

    private static T ReadDefault<T>(string name, string? folder) where T : class
    {
        if (name.Length is < 1 or > 48 || name.Any(c => !char.IsAsciiLetterLower(c) && c != '-'))
            throw new ArgumentException("Invalid sound data set.", nameof(name));
        var file = name + ".json";
        if (folder != null && File.Exists(Path.Combine(folder, file)))
        {
            using var input = File.OpenRead(Path.Combine(folder, file));
            return Parse<T>(input, file);
        }
        using var fallback = typeof(SoundData).Assembly.GetManifestResourceStream("Numa.Foley.Data." + file)
            ?? throw new InvalidDataException($"Missing sound data {file}.");
        return Parse<T>(fallback, file);
    }

    private static T Parse<T>(Stream stream, string file) where T : class
    {
        if (stream.Length is 0 or > MaximumSize) throw new InvalidDataException($"Invalid size for {file}.");
        try
        {
            using var doc = JsonDocument.Parse(stream, new() { MaxDepth = 32, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("version", out var version) &&
                version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var v) && v == 1 &&
                root.Deserialize<T>(JsonSerializerOptions.Web) is { } data) return data;
        }
        catch (JsonException ex) { throw new InvalidDataException($"Invalid sound data in {file}.", ex); }
        throw new InvalidDataException($"Expected version 1 sound data in {file}.");
    }
}
