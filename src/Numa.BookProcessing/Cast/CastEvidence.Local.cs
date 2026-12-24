using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class CastEvidence
{
    // Bounded, single-pass fallback for explicit declarations. A shared alias,
    // a line inside a quotation or a bare mention is insufficient.
    internal static void ReadLocal(ImportedBook source, List<CastProfile> cast, CancellationToken token)
    {
        var names = cast.Where(c => c.Id != FullBookCompiler.BaselineId)
            .SelectMany(c => c.Aliases.Append(c.Name).Distinct().Select(name => (name, c.Id)))
            .GroupBy(n => n.name).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Id);
        if (names.Count == 0) return;
        var found = new Dictionary<string, CastEvidence>();
        foreach (var paragraph in source.Chapters.SelectMany(c => c.Paragraphs))
        {
            token.ThrowIfCancellationRequested();
            Range[]? quotes = null;
            foreach (Match match in Declaration().Matches(paragraph.Text))
            {
                if (!names.TryGetValue(match.Groups["actor"].Value, out var id)) continue;
                quotes ??= SpeechAttribution.QuotationRanges(paragraph.Text).ToArray();
                if (quotes.Any(q => match.Index < q.End.Value && match.Index + match.Length > q.Start.Value)) continue;
                if (!found.TryGetValue(id, out var evidence)) found.Add(id, evidence = new());
                evidence.Observe(match, new(paragraph.Id, match.Value.Trim()), names);
            }
            foreach (var (actor, behavior, quote) in SpeechAttribution.HabitualConduct(paragraph.Text))
            {
                if (!names.TryGetValue(actor, out var id)) continue;
                if (!found.TryGetValue(id, out var evidence)) found.Add(id, evidence = new());
                evidence.Add(new CitedCharacterDetail("Social habit", behavior, new(paragraph.Id, quote)));
            }
        }
        for (var i = 0; i < cast.Count; i++)
            if (found.TryGetValue(cast[i].Id, out var evidence)) cast[i] = evidence.Apply(cast[i]);
    }

    private void Observe(Match match, StudioEvidence source, IReadOnlyDictionary<string,string> cast)
    {
        var fields = match.Groups;
        if (fields["detail"].Success)
            Add(new CitedCharacterDetail(fields["label"].Value, fields["detail"].Value, source));
        else if (fields["age"].Success)
            Add(new CitedCharacterDetail("Age", fields["age"].Value, source));
        else if (fields["description"].Success)
            Add(new CitedCharacterDetail("Description", fields["description"].Value, source));
        else if (fields["signal"].Success)
            Add(new CitedCommunication(new() { Signal = fields["signal"].Value }, source, !fields["habit"].Success));
        else
        {
            var names = fields["languages"].Value.Split([", ", " and ", " et "], StringSplitOptions.RemoveEmptyEntries);
            // "Ari understood Lou." can describe an exchange between two
            // characters. Leave that ambiguity to editorial analysis.
            if (names.Any(cast.ContainsKey)) return;
            var profile = fields["speaks"].Success ? new CommunicationProfile { Speaks = names }
                : fields["excludes"].Success ? new CommunicationProfile { DoesNotUnderstand = names }
                : new CommunicationProfile { Understands = names };
            Add(new CitedCommunication(profile, source));
        }
    }

    internal const string ResponseVerb = @"barks?|barked|chirps?|chirped|whistles?|whistled|growls?|growled|gestured|signed|waved|signalled|signaled|whimpered|bleeped|blinked|wagged|aboya|miaula";
    private const string Name = @"\p{Lu}[\p{L}’'-]{1,39}(?:\x20\p{Lu}[\p{L}’'-]{1,39}){0,2}";
    private const string Language = @"(?<languages>" + Name + @"(?:(?:,\x20|\x20and\x20|\x20et\x20)" + Name + @"){0,3})";

    [GeneratedRegex(@"(?:^|(?<=[.!?…;]\s))\s*(?<actor>" + Name + @")(?:
        [’']s\s+(?<label>[\p{L}-]{2,32})\s+(?:was|is)\s+(?<detail>[\p{L}\d'-]+(?:\x20[\p{L}\d'-]+){0,5})(?=[.!?]|$)
       |\s+(?:was|is|avait|a)\s+(?<age>[\p{L}\d-]+\s+(?:years?\s+old|ans))\b
       |(?:,?\s+(?:is\s+|was\s+)?)(?<description>(?:a|an|un|une)\s+[\p{L}’'-]+(?:\x20[\p{L}’'-]+){0,2})(?=[,.!?]|$)
       |\s+(?:(?<habit>always|usually|habitually)\s+)?(?<signal>" + ResponseVerb + @"|wag(?:ged|s)\s+(?:his|her|its|their)\s+tail|nod(?:ded|s))\s+in\s+(?:reply|response)(?=[.!?;]|$)
       |\s+(?:(?<speaks>spoke|speaks|parlait|parle)|understands|understood|comprenait|comprend)\s+(?:(?:only|seulement)\s+)?(?:" + Language + @"|no\s+languages?|aucune\s+langue)(?=[.!?;]|$)
       |\s+(?<excludes>(?:(?:does|did|could)\s+not|cannot|(?:doesn|didn|couldn|can)['’]t)\s+understand|no\s+longer\s+(?:understood|understands)|ne\s+(?:comprend|comprenait)\s+pas)\s+" + Language + @"(?=[.!?;]|$)
       |\s+(?<speaks>cannot\s+speak|could\s+not\s+speak|communicates\s+only\s+by\s+(?:signs|gestures))(?=[.!?;]|$)
       )", RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Declaration();
}
