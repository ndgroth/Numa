using Numa.Core;

namespace Numa.BookStudio;

internal sealed record StudioRecording(string Name, long Bytes, StoryRecording Slot)
{
    internal string Kind => StorySound.Ambiences.Contains(Slot.Cue) ? "Ambience" : "Effect";
    internal string Scope => Slot.Chapter is int chapter ? $"Chapter {chapter}" : "Edition default";
    internal string Size => RecordingInventory.Size(Bytes);
}

internal sealed record RecordingPlan(IReadOnlyList<StudioRecording> Retained, IReadOnlyList<StudioRecording> Incoming,
    IReadOnlyList<string> Changes, string Usage);

// The preview and the save use the same cue keys, including replacements
// that change the extension. Only the save receives and validates audio bytes.
internal sealed class RecordingInventory
{
    private readonly Dictionary<StoryRecording, StudioRecording> bySlot;
    internal IReadOnlyList<StudioRecording> Files { get; }
    internal string Usage => Summary(Files.Count, Files.Sum(file => file.Bytes));

    internal RecordingInventory(string? directory)
    {
        bySlot = [];
        foreach (var name in EditionSoundFiles.Names(directory))
        {
            if (StoryRecording.Parse(name) is not { } slot ||
                !bySlot.TryAdd(slot, new(name, new FileInfo(Path.Combine(directory!, name)).Length, slot)))
                throw new InvalidDataException("The saved recordings include an invalid or duplicate cue.");
        }
        Files = bySlot.Values.OrderBy(file => file.Slot.Cue, StringComparer.Ordinal)
            .ThenBy(file => file.Slot.Chapter).ToArray();
    }

    internal string? DefaultFor(StudioRecording file) => file.Slot.Chapter == null ? null :
        bySlot.GetValueOrDefault(new(file.Slot.Cue, null))?.Name;

    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes:N0} bytes",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KiB",
        _ => $"{bytes / (1024d * 1024):0.##} MiB"
    };

    private static string Summary(int count, long bytes) =>
        $"{count} of {StoryRecording.MaximumFiles} files · {Size(bytes)} of {Size(StoryRecording.MaximumTotalBytes)}";

    internal RecordingPlan Plan(IReadOnlyList<(string Name, long Bytes)> uploads, IReadOnlyList<string> remove)
    {
        if (uploads.Count > StoryRecording.MaximumFiles || remove.Count > StoryRecording.MaximumFiles)
            throw new InvalidDataException("A manuscript can use up to 64 sound files.");
        var removals = remove.ToHashSet(StringComparer.Ordinal);
        if (removals.Except(Files.Select(file => file.Name), StringComparer.Ordinal).Any())
            throw new InvalidDataException("Choose recordings from the current manuscript to remove.");

        var slots = new HashSet<StoryRecording>();
        var incoming = new List<StudioRecording>(uploads.Count);
        var changes = new List<string>();
        foreach (var (filename, bytes) in uploads)
        {
            var name = Path.GetFileName(filename).ToLowerInvariant();
            if (StoryRecording.Parse(name) is not { } slot)
                throw new InvalidDataException("Name recordings for the cue they replace, such as footsteps.mp3 or chapter-39-footsteps.wav.");
            if (!slots.Add(slot)) throw new InvalidDataException("Upload one recording for each cue or chapter cue.");
            if (bytes is < 12 or > StoryRecording.MaximumBytes)
                throw new InvalidDataException($"Use MP3 or WAV recordings up to {StoryRecording.MaximumBytes / 1024 / 1024} MiB each.");
            incoming.Add(new(name, bytes, slot));
            changes.Add(bySlot.TryGetValue(slot, out var previous)
                ? $"Replace {previous.Name} with {name} ({Size(bytes)})"
                : $"Add {name} ({Size(bytes)})");
        }
        var retained = new List<StudioRecording>();
        foreach (var file in Files)
        {
            if (slots.Contains(file.Slot)) continue;
            if (removals.Contains(file.Name)) changes.Add($"Remove {file.Name}");
            else retained.Add(file);
        }
        var count = incoming.Count + retained.Count;
        var total = incoming.Sum(file => file.Bytes) + retained.Sum(file => file.Bytes);
        if (count > StoryRecording.MaximumFiles || total > StoryRecording.MaximumTotalBytes)
            throw new InvalidDataException("Use up to 64 recordings and 64 MiB total per manuscript.");
        return new(retained, incoming, changes, Summary(count, total));
    }
}
