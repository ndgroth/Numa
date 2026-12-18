using System.Text.RegularExpressions;

namespace Numa.BookStudio;

public sealed record SourceRecall(int Chapter, string ParagraphId, string Subject, string Quote);

internal static partial class SourceRecurrences
{
    // Older builds retain the discovery and source paragraph, but no nominated subject.
    // Recover a short noun phrase only when the discovery and its source actually share it.
    [GeneratedRegex(@"(?=\b(?:the|his|her|their|its|my|a|an|this|that|[\p{L}]+[’']s)\s+(?<phrase>[\p{L}]+(?:[-’'][\p{L}]+)*(?:\s+[\p{L}]+(?:[-’'][\p{L}]+)*){0,3}))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NounPhrase();
    [GeneratedRegex(@"[\p{L}]+(?:[-’'][\p{L}]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    private static readonly HashSet<string> StopWords = new(("the a an as at on in by of to for up out over with under through from " +
        "and or but as than that this those these into has have had was is are were would could should might will " +
        "he she him her his hers their they its who whom which when where while before after again said says " +
        "one other own same first next very more most last no not all some any come comes came hang hangs lay lies fell opened off " +
        "had seems seemed becomes became begins began").Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> WeakAlone = new(("man woman boy girl person people thing time day moment way words hand head eyes face " +
        "voice place bottom old new good little great small large long young open five minutes aunt laugh").Split(' '), StringComparer.Ordinal);

    private sealed record Occurrence(int Chapter, SourceParagraph Paragraph, int Start, int Length);
    private sealed record Subject(string Text, string[] Words, bool Nominated);

    internal static IReadOnlyDictionary<int,SourceRecall> Find(ImportedBook source, IReadOnlyList<ChapterOpportunity> opportunities)
    {
        var paragraphs = source.Chapters.SelectMany(ch => ch.Paragraphs.Select(p => (ch.Number, Paragraph:p)))
            .ToDictionary(p => p.Paragraph.Id, StringComparer.Ordinal);
        var subjects = new Dictionary<int,Subject[]>();
        foreach (var opportunity in opportunities)
        {
            if (!paragraphs.TryGetValue(opportunity.Anchor, out var origin) || origin.Number != opportunity.Chapter)
                throw new InvalidDataException($"The discovery in section {opportunity.Chapter} needs a source paragraph from that section.");
            subjects.Add(opportunity.Chapter, Candidates(opportunity, origin.Paragraph.Text).ToArray());
        }

        var cues = subjects.Values.SelectMany(items => items).DistinctBy(cue => cue.Text)
            .ToLookup(cue => cue.Words[0], StringComparer.Ordinal);
        var occurrences = new Dictionary<string,List<Occurrence>>(StringComparer.Ordinal);
        var frequencyLimit = Math.Max(2, (source.Chapters.Count + 5) / 6);
        foreach (var chapter in source.Chapters)
        foreach (var paragraph in chapter.Paragraphs)
        {
            var words = Word().Matches(paragraph.Text);
            for (var i = 0; i < words.Count; i++)
            foreach (var cue in cues[Key(words[i].Value)])
            {
                if (!occurrences.TryGetValue(cue.Text, out var found)) occurrences.Add(cue.Text, found = []);
                if (found.Count > frequencyLimit || (found.Count > 0 && found[^1].Chapter == chapter.Number)) continue;
                if (!At(paragraph.Text, words, i, cue.Words)) continue;
                found.Add(new(chapter.Number, paragraph, words[i].Index, words[i+cue.Words.Length-1].Index + words[i+cue.Words.Length-1].Length - words[i].Index));
            }
        }

        var links = new Dictionary<int,SourceRecall>();
        foreach (var (origin, candidates) in subjects)
        {
            var match = candidates.Where(c => occurrences.TryGetValue(c.Text, out var found) && found.Count <= frequencyLimit)
                .Select(c => (Cue:c, Occurrences:occurrences[c.Text]))
                .Select(c => (c.Cue, Frequency:c.Occurrences.Count, Target:c.Occurrences.FirstOrDefault(o => o.Chapter > origin)))
                .Where(c => c.Target is not null).OrderByDescending(c => c.Cue.Nominated)
                .ThenByDescending(c => c.Cue.Words.Length).ThenBy(c => c.Frequency).ThenBy(c => c.Target!.Chapter)
                .FirstOrDefault();
            if (match.Target is not { } target) continue;
            var text = target.Paragraph.Text;
            var start = Math.Max(0, target.Start - 60);
            var end = Math.Min(text.Length, target.Start + target.Length + 60);
            links.Add(origin, new(target.Chapter, target.Paragraph.Id, text.Substring(target.Start, target.Length), text[start..end]));
        }
        return links;
    }

    private static IEnumerable<Subject> Candidates(ChapterOpportunity opportunity, string paragraph)
    {
        var sourceWords = Word().Matches(paragraph);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var offered = new[] { opportunity.Label, opportunity.Memory };
        var choices = new List<(string Phrase,bool Nominated)>();
        if (!string.IsNullOrWhiteSpace(opportunity.Subject))
        {
            var cue = Word().Matches(opportunity.Subject).Select(m => Key(m.Value)).ToArray();
            if (cue.Length is > 0 and <= 5 && offered.Any(text =>
                {
                    var words = Word().Matches(text);
                    return Enumerable.Range(0, words.Count).Any(i => At(text, words, i, cue));
                }))
                choices.Add((opportunity.Subject, true));
        }
        var labelWords = Word().Matches(opportunity.Label).Select(m => Key(m.Value)).ToHashSet(StringComparer.Ordinal);
        foreach (var text in offered)
        foreach (Match phrase in NounPhrase().Matches(text))
        {
            var nouns = phrase.Groups["phrase"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .TakeWhile(word => !StopWords.Contains(Key(word))).ToArray();
            // A single adjective from a longer phrase is too weak to move a callback.
            for (var length = nouns.Length; length >= (nouns.Length > 1 ? 2 : 1); length--)
                if (labelWords.Contains(Key(nouns[length - 1]))) choices.Add((string.Join(' ', nouns.Take(length)), false));
        }
        foreach (var (phrase, nominated) in choices)
        {
            var words = Word().Matches(phrase).Select(m => Key(m.Value)).ToArray();
            if (words.Length is < 1 or > 5 || words.All(w => StopWords.Contains(w) || WeakAlone.Contains(w)) ||
                words.Length == 1 && words[0].Length < 4) continue;
            var key = string.Join(' ', words);
            if (!seen.Add(key) || !Enumerable.Range(0, sourceWords.Count).Any(i => At(paragraph, sourceWords, i, words))) continue;
            yield return new(key, words, nominated);
        }
    }

    internal static StudioDraft AnchorPersonas(StudioDraft draft, ImportedBook source)
    {
        var chapters = source.Chapters.SelectMany(ch => ch.Paragraphs.Select(p => (p.Id,ch.Number)))
            .ToDictionary(p => p.Id, p => p.Number, StringComparer.Ordinal);
        var updated = draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId).GroupBy(s => s.Viewpoint)
            .SelectMany(group => AnchorPersonaChoices(group.OrderBy(s => s.Order).ToArray(),chapters))
            .ToDictionary(s => (s.Viewpoint,s.Order));
        return draft with { Scenes = draft.Scenes.Select(s => updated.GetValueOrDefault((s.Viewpoint,s.Order),s)).ToList() };
    }

    private static AdaptedScene[] AnchorPersonaChoices(AdaptedScene[] route, IReadOnlyDictionary<string,int> chapters)
    {
        var result = route.ToArray();
        for (var index = 0; index < route.Length; index++)
        {
            var origin = route[index];
            var choices = new List<SceneChoice>();
            foreach (var choice in origin.Choices)
            {
                if (choice.CallbackTarget is not null || string.IsNullOrWhiteSpace(choice.Knowledge) ||
                    !string.IsNullOrWhiteSpace(choice.CallbackLabel) && string.IsNullOrWhiteSpace(choice.CallbackSubject))
                {
                    // Existing reviewed callbacks were written for the following episode.
                    choices.Add(choice);
                    continue;
                }
                var detail = origin.Details.Where(d => d.Basis == "source" && d.Kind is "object" or "prop")
                    .Select(d => d.Name.StartsWith("the ",StringComparison.OrdinalIgnoreCase) ? d.Name[4..] : d.Name)
                    .FirstOrDefault(name => Mentions(choice.CallbackSubject ?? choice.Label, name) &&
                        origin.Evidence.Concat(origin.Details.SelectMany(d => d.Evidence))
                        .Any(e => chapters.GetValueOrDefault(e.ParagraphId) == origin.Chapter && Mentions(e.Quote,name)));
                var anchored = choice;
                if (!string.IsNullOrWhiteSpace(choice.CallbackSubject))
                    anchored = choice with { CallbackLabel = "", CallbackOutcome = "" };
                if (detail is not null)
                {
                    foreach (var target in route.Skip(index+1))
                    {
                        if (!Mentions(target.Passage,detail)) continue;
                        var evidence = target.Evidence.Concat(target.Details.Where(d => d.Basis=="source").SelectMany(d => d.Evidence))
                            .FirstOrDefault(e => chapters.GetValueOrDefault(e.ParagraphId) == target.Chapter && Mentions(e.Quote,detail));
                        if (evidence is null) continue;
                        anchored = choice with
                        {
                            CallbackLabel = string.IsNullOrWhiteSpace(choice.CallbackLabel) ? $"Recall the earlier mention of “{detail}”" : choice.CallbackLabel,
                            CallbackOutcome = string.IsNullOrWhiteSpace(choice.CallbackOutcome) ? choice.Knowledge : choice.CallbackOutcome,
                            CallbackTarget = new(target.Order,evidence)
                        };
                        break;
                    }
                }
                choices.Add(anchored);
            }
            result[index] = origin with { Choices = choices };
        }
        return result;
    }

    private static bool Mentions(string text, string phrase)
    {
        if (!text.Contains(phrase,StringComparison.OrdinalIgnoreCase)) return false;
        var cue = Word().Matches(phrase).Select(m => Key(m.Value)).ToArray();
        if (cue.Length is < 1 or > 12) return false;
        var words = Word().Matches(text);
        return Enumerable.Range(0, words.Count).Any(i => At(text, words, i, cue));
    }

    private static bool At(string text, MatchCollection matches, int start, string[] cue)
    {
        if (start + cue.Length > matches.Count) return false;
        for (var n = 0; n < cue.Length; n++)
        {
            var token = matches[start+n];
            if (Key(token.Value) != cue[n]) return false;
            if (n > 0 && !text.AsSpan(matches[start+n-1].Index + matches[start+n-1].Length,
                    token.Index - matches[start+n-1].Index - matches[start+n-1].Length).IsWhiteSpace()) return false;
        }
        return true;
    }

    private static string Key(string word) => word.ToLowerInvariant().Replace('’', '\'');
}
