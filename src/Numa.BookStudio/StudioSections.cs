namespace Numa.BookStudio;

public static class StudioSections
{
    public static ImportedBook Select(ImportedBook source, string selection)
    {
        if (string.IsNullOrWhiteSpace(selection)) return source;
        if (selection.Length > 700) throw new InvalidDataException("Shorten the source section list.");
        var include = new HashSet<int>();
        var numbers = source.Chapters.Select(c => c.Number).ToHashSet();
        foreach (var part in selection.Replace('–', '-').Split(',', StringSplitOptions.TrimEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !int.TryParse(ends[0], out var first) || !int.TryParse(ends[^1], out var last)
                || first < 1 || last < first || last > numbers.Max()) throw new InvalidDataException("Choose existing source section numbers, such as 4, 9, 11-14.");
            for (int number = first; number <= last; number++)
            {
                if (!numbers.Contains(number)) throw new InvalidDataException($"Source section {number} does not exist.");
                include.Add(number);
            }
        }
        return source with { Chapters = source.Chapters.Where(c => include.Contains(c.Number)).ToArray() };
    }
}
