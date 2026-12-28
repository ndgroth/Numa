using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record InteractionSection(string Subject, string Section, string? EvidenceSection, int[] Chapters,
    IReadOnlyList<InteractionPeriod> Periods);

// Read the editorial sections before building the short private profile. Names
// and chapter links are evidence for the importer, never public cast aliases.
internal static class ProfileInteractions
{
    private const string Heading = "Interaction with";
    private static readonly Regex ChapterLink = new(@"\[([^\]\r\n]+)\]\(([^)\r\n]+)\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex ChapterLabel = new(@"^Chapter\s+([0-9]{1,5})(?:$|\s+[·:–—-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex ChapterAnchor = new(@"#chapter-([0-9]{1,5})(?:-|>?$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static IReadOnlyList<InteractionSection> Read(string profile, string actor, List<string> findings)
    {
        if (profile.Length > 128 * 1024)
        {
            findings.Add($"{actor} has a profile exceeding the interaction import limit.");
            return [];
        }
        var lines = profile.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries);
        var sections = new List<(string Title, int Start, int End)>();
        string? evidence = null;
        var chapters = new SortedSet<int>();
        for (var i = 0; i < lines.Length;)
        {
            var line = lines[i++];
            if (!line.StartsWith("## ", StringComparison.Ordinal)) continue;
            var title = line[3..].Trim();
            var start = i;
            while (i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal) &&
                !lines[i].StartsWith("# ", StringComparison.Ordinal)) i++;
            if (title.StartsWith(Heading + " ", StringComparison.OrdinalIgnoreCase) ||
                title.Equals(Heading, StringComparison.OrdinalIgnoreCase))
                sections.Add((title, start, i));
            else if (title.Equals("Motivation and behaviour", StringComparison.OrdinalIgnoreCase) ||
                title.Equals("Motivation and behavior", StringComparison.OrdinalIgnoreCase))
            {
                evidence = Slug(title);
                for (var row = start; row < i; row++)
                    foreach (Match link in ChapterLink.Matches(lines[row]))
                    {
                        // Titles and translated captions can point to the same numbered anchor.
                        // Never let a mismatched caption silently move evidence between periods.
                        var titleNumber = ChapterLabel.Match(link.Groups[1].Value);
                        var anchor = ChapterAnchor.Match(link.Groups[2].Value);
                        if (!titleNumber.Success && !anchor.Success) continue;
                        var chapter = int.Parse((anchor.Success ? anchor : titleNumber).Groups[1].Value);
                        if (chapter is < 1 or > 5000 ||
                            titleNumber.Success && int.Parse(titleNumber.Groups[1].Value) != chapter)
                            findings.Add($"{actor} has an invalid or conflicting chapter link at line {row+1}.");
                        else chapters.Add(chapter);
                    }
            }
        }
        if (sections.Count > 32)
        {
            findings.Add($"{actor} has more than 32 interaction sections.");
            return [];
        }

        var result = new List<InteractionSection>();
        var links = chapters.ToArray();
        foreach (var (title, start, end) in sections)
        {
            var subject = title[Heading.Length..].Trim();
            if (!StudioSource.Short(subject, 120) || StudioSource.Key(subject).Length == 0 ||
                Periods(lines[start..end]) is not { } periods)
            {
                findings.Add($"Review the interaction heading, trait table and period descriptions for {actor} at line {start}.");
                continue;
            }
            result.Add(new(subject, Slug(title), evidence, links, periods));
        }
        return result;
    }

    private static InteractionPeriod[]? Periods(string[] lines)
    {
        var row = Array.FindIndex(lines, line => line.StartsWith('|'));
        if (row < 0 || row + 1 >= lines.Length) return null;
        var header = Cells(lines[row++]);
        var divider = Cells(lines[row++]);
        if (header.Length is < 2 or > 33 || !header[0].Equals("Trait", StringComparison.OrdinalIgnoreCase) ||
            divider.Length != header.Length || divider.Any(cell => !Regex.IsMatch(cell, @"^:?-{3,}:?$"))) return null;
        var titles = header[1..];
        if (titles.Any(t => !StudioSource.Short(t, 120)) ||
            titles.Distinct(StringComparer.OrdinalIgnoreCase).Count() != titles.Length) return null;
        var levels = titles.Select(_ => new Dictionary<string, string>(StringComparer.Ordinal)).ToArray();
        while (row < lines.Length && lines[row].StartsWith('|'))
        {
            var cells = Cells(lines[row++]);
            if (levels[0].Count >= 64 || cells.Length != header.Length || !StudioSource.Short(cells[0], 120))
                return null;
            var key = TraitKey(cells[0]);
            if (key.Length == 0) return null;
            for (var i = 0; i < titles.Length; i++)
                if (!StudioSource.Short(cells[i + 1], 80) || !levels[i].TryAdd(key, cells[i + 1])) return null;
        }
        if (levels[0].Count == 0) return null;

        // A single column has no subheading. Multiple columns bind by title
        // so moving an editorial paragraph cannot silently change its period.
        var motives = new string?[titles.Length];
        var responses = new string?[titles.Length];
        var current = titles.Length == 1 ? 0 : -1;
        for (; row < lines.Length; row++)
        {
            var line = lines[row];
            if (line.Length == 0 || line.StartsWith("<!--", StringComparison.Ordinal)) continue;
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                current = Array.FindIndex(titles, t => t.Equals(line[4..].Trim(), StringComparison.OrdinalIgnoreCase));
                if (current < 0 || motives[current] != null || responses[current] != null) return null;
                continue;
            }
            if (current < 0) return null;
            const string motive = "**Motive and limits**", response = "**Reader choices**";
            var isMotive = line.StartsWith(motive, StringComparison.OrdinalIgnoreCase);
            if (!isMotive && !line.StartsWith(response, StringComparison.OrdinalIgnoreCase)) return null;
            var fields = isMotive ? motives : responses;
            var text = line[(isMotive ? motive : response).Length..].Trim();
            if (fields[current] != null || !StudioSource.Short(text, 4096)) return null;
            fields[current] = text;
        }
        if (motives.Contains(null) || responses.Contains(null)) return null;
        return titles.Select((title, i) => new InteractionPeriod(title, levels[i], motives[i]!, responses[i]!)).ToArray();
    }

    private static string[] Cells(string row)
    {
        if (!row.StartsWith('|') || row.Length == 1) return [];
        return (row.EndsWith('|') ? row[1..^1] : row[1..]).Split('|', StringSplitOptions.TrimEntries);
    }
    private static string Slug(string title) => StudioSource.Key(title).Replace(' ', '-');

    private static string TraitKey(string label)
    {
        var name = StudioSource.Key(label);
        if (name.StartsWith("disregard for ", StringComparison.Ordinal) && name.EndsWith(" wishes", StringComparison.Ordinal))
            return "disregard";
        return name switch
        {
            "femdom" or "femdom interest" => ProfileCharacteristic.LegacyDomination,
            "domination" or "domination interest" or "dominance" => "domination",
            "personal desire to inflict physical pain" => "desireToInflictPain",
            "deliberate humiliation" => "humiliation",
            _ => Regex.Replace(name, @" (\p{L}|\d)", match => char.ToUpperInvariant(match.Value[1]).ToString())
        };
    }
}
