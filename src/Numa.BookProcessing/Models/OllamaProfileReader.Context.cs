using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

public sealed partial class OllamaProfileReader
{
    private sealed record Source(string? SceneId, List<Focus> Events);
    private sealed record Focus(int Offset, int Minute, string Actor, string? Toward, string Text, bool Spoken,
        string? Before, string? After);
    private sealed record Fragment(string Text, int At, int Minute, int Paragraph, int Section);

    private static Source? SelectPassage(BookEdition book, ProfileCast cast, string actorId, string? targetId,
        int chapter, CancellationToken token)
    {
        if (targetId != null && cast.IdFor(actorId, chapter) == cast.IdFor(targetId, chapter)) return null;
        var resolve = ProfileAnalysis.ConductNames(book, cast);
        string[] Names(string role)
        {
            var id = cast.IdFor(role, chapter);
            var character = book.Characters.Find(c => c.Id == role);
            var names = cast.NamesFor(role, chapter).AsEnumerable();
            if (character != null) names = names.Concat(character.Aliases.Prepend(character.Name));
            return names.Where(s => s.Length is >= 2 and <= 100 && resolve(s, chapter) is { } owner &&
                cast.IdFor(owner, chapter) == id).Distinct(StringComparer.Ordinal).OrderByDescending(s => s.Length)
                .Take(16).ToArray();
        }
        var actors = Names(actorId);
        var targets = targetId == null ? [] : Names(targetId);
        if (actors.Length == 0 || targetId != null && targets.Length == 0) return null;
        var scenes = book.Scenes.Where(s => s.Chapter == chapter && s.HistoryScope == null &&
            s.ReplyReturn == null && !PovChoices.IsPicker(book, s));
        var original = scenes.FirstOrDefault(s => !s.Ending && s.ViewpointId == FullBookCompiler.BaselineId);
        if (original != null && Events(original, actors, targets, cast, actorId, token) is { Count: > 0 } source)
            return new(null, source);

        // Stay in a single authorized viewpoint. Do not combine alternatives
        // or use another character's private passage as a name dictionary.
        foreach (var scene in scenes.Where(s => s.ViewpointId == actorId &&
            (targetId == null || s.People.Exists(p => p.Id == targetId))).Take(8))
        {
            var labels = actors;
            if (scene.ViewpointName is { } name && actors.Contains(name) &&
                name.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var first, _] &&
                first.Length >= 3 && first.All(char.IsLetter) && char.IsUpper(first[0]) &&
                first is not ("The" or "Miss" or "Mrs" or "Sir" or "Lady" or "Doctor" or "Captain") &&
                !book.Characters.Exists(c => c.Id != actorId && (c.Name == first ||
                    c.Name.StartsWith(first + " ", StringComparison.Ordinal) || c.Aliases.Contains(first))))
                labels = [.. labels, first];
            if (Events(scene, labels, targets, cast, actorId, token) is { Count: > 0 } selected)
                return new(scene.Id, selected);
        }
        return null;
    }

    private static List<Focus> Events(Scene scene, string[] actors, string[] targets, ProfileCast cast,
        string actorId, CancellationToken token)
    {
        const int maxEvents = 12;
        var fragments = new List<Fragment>();
        int clock = 0, paragraph = 0, section = 0;
        var text = scene.Passage;
        foreach (var range in text.AsSpan().Split('\n'))
        {
            token.ThrowIfCancellationRequested();
            if (range.End.Value > 90_000 || fragments.Count >= 2048) break;
            string line = text[range];
            paragraph++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Length > 16_384 || line.TrimStart().StartsWith('>') || line.Trim() is "***" or "---")
            {
                section++;
                continue;
            }
            int cursor = 0;
            foreach (var sentence in FullBookCompiler.Sentences(line))
            {
                var value = sentence.Trim();
                if (value.Length == 0) continue;
                int at = line.IndexOf(value, cursor, StringComparison.Ordinal);
                if (at < 0) continue;
                cursor = at + value.Length;
                if (value.Length > 360 || value.Any(char.IsControl)) { section++; continue; }
                if (SceneEvidenceIndex.BreaksScene(value)) section++;
                ProfileAnalysis.ConductTime(value, ref clock);
                if (clock >= ProfileTimeline.MinutesPerChapter || fragments.Count >= 2048) break;
                fragments.Add(new(value, range.Start.Value + at, clock, paragraph, section));
            }
        }

        var eligible = new List<Focus>();
        var spans = scene.Speech.Take(4096).ToLookup(s => s.Start);
        for (int i = 0; i < fragments.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var f = fragments[i];
            if (f.Text.Length < 8 || Uncertain().IsMatch(f.Text)) continue;
            var narration = SceneEvidenceIndex.Narration(f.Text, 0, f.Text.Length);
            var quotes = SpeechAttribution.QuotationRanges(f.Text).Take(2).ToArray();
            if (quotes.Length > 1) continue;
            bool spoken = quotes.Length == 1;
            var actor = Mention(narration, actors);
            var target = Mention(narration, targets);
            if (spoken)
            {
                var words = quotes[0];
                if (!spans[f.At + words.Start.Value].Any(s => s.Length == words.End.Value - words.Start.Value &&
                    cast.IdFor(s.CharacterId, scene.Chapter) == cast.IdFor(actorId, scene.Chapter))) continue;
                if (actor == null && string.IsNullOrWhiteSpace(narration) && Neighbor(i - 1) is { } preceding &&
                    Mention(preceding, actors) is { } namedActor)
                    actor = (namedActor.Name, 0);
                if (target is { } receiver && !DirectAddress().IsMatch(narration[..receiver.At])) continue;
                if (target == null && targets.Length > 0)
                {
                    var quote = f.Text[words][1..^1].Trim();
                    var named = Mention(quote, targets);
                    if (named is not { } address || !(address.At == 0 && quote.StartsWith(address.Name + ",", StringComparison.Ordinal) ||
                        quote.TrimEnd('!', '?', '.').EndsWith(", " + address.Name, StringComparison.Ordinal))) continue;
                    target = (address.Name, f.Text.Length);
                }
            }
            if (actor is not { } who || targets.Length > 0 && target == null) continue;
            // Do not turn the object of another person's act into its subject.
            // A short introductory phrase is permitted before a named subject.
            var prefix = narration[..who.At].Trim();
            var predicate = string.IsNullOrWhiteSpace(narration) ? "" : narration[(who.At + who.Name.Length)..];
            if (prefix.Length != 0 && (!prefix.EndsWith(',') || prefix.Length > 96) ||
                target is { } other && other.At < who.At + who.Name.Length ||
                predicate.StartsWith(',') || Passive().IsMatch(predicate)) continue;
            eligible.Add(new(f.At, f.Minute, who.Name, target?.Name, f.Text, spoken, Neighbor(i - 1), Neighbor(i + 1)));

            string? Neighbor(int index)
            {
                if (index < 0 || index >= fragments.Count) return null;
                var neighbor = fragments[index];
                if (neighbor.Section != f.Section || neighbor.Text.Length > 180) return null;
                if (neighbor.Paragraph != f.Paragraph && Mention(neighbor.Text, actors) == null &&
                    Mention(neighbor.Text, targets) == null && !Continuation().IsMatch(neighbor.Text)) return null;
                return neighbor.Text;
            }
        }

        // Even coverage from the start to the end. Never truncate a quotation
        // or use a later scene to fill the context window.
        var events = new List<Focus>();
        int budget = 6300, kept = Math.Min(eligible.Count, maxEvents);
        for (int i = 0; i < kept; i++)
        {
            var e = eligible[kept == 1 ? 0 : i * (eligible.Count - 1) / (kept - 1)];
            int room = budget / (kept - i) - e.Text.Length;
            if ((e.Before?.Length ?? 0) > room) e = e with { Before = null };
            if ((e.After?.Length ?? 0) + (e.Before?.Length ?? 0) > room) e = e with { After = null };
            budget -= e.Text.Length + (e.Before?.Length ?? 0) + (e.After?.Length ?? 0);
            events.Add(e);
        }
        return events;
    }

    private static (string Name, int At)? Mention(string text, string[] names)
    {
        (string Name, int At)? found = null;
        foreach (var name in names)
            for (int start = 0; start < text.Length;)
            {
                int at = text.IndexOf(name, start, StringComparison.Ordinal);
                if (at < 0 || found is { } prior && at >= prior.At) break;
                int end = at + name.Length;
                if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) &&
                    (end == text.Length || !char.IsLetterOrDigit(text[end])))
                {
                    found = (name, at);
                    break;
                }
                start = end;
            }
        return found;
    }

    private const RegexOptions ContextOptions = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking;
    [GeneratedRegex(@"\b(?:if|unless|allegedly|might|would|rumou?red|reportedly|supposedly|imagined|pretended|dreamt|dreamed|according to|heard that|said that|not|never|didn['’]t)\b", ContextOptions)]
    private static partial Regex Uncertain();
    [GeneratedRegex(@"^\s+(?:(?:was|were|is|are|had been|has been|got)\s+[^,;.!?]*\bby|(?:a été|fut|était)\s+[\p{L} ]+ par)\b", ContextOptions)]
    private static partial Regex Passive();
    [GeneratedRegex(@"^(?:[“«""]|(?:he|she|they|his|her|their|il|elle|ils|elles)\b)", ContextOptions)]
    private static partial Regex Continuation();
    [GeneratedRegex(@"\b(?:said to|whispered to|replied to|called to|asked|told|ordered|dit à|demanda à)\s+$", ContextOptions)]
    private static partial Regex DirectAddress();
    [GeneratedRegex(@"\b(?:(?:only|just) (?:a dream|a joke|pretending|joking|rehearsing)|had never happened|was made up|sarcastically|ironically|with irony)\b", ContextOptions)]
    private static partial Regex DoubtfulContext();
}
