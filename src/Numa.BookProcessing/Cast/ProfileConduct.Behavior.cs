using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

public static partial class ProfileConduct
{
    // Keep individual occurrences for estimating a person's usual conduct.
    // Analyse() separately produces one chart anchor per trait and chapter.
    public static IReadOnlyList<BehaviorPattern> Patterns(BookEdition book, ProfileCast cast, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resolve = ProfileAnalysis.ConductNames(book, cast);
        var excluded = cast.People.Where(p => p.Kind != "person").Select(p => p.Id).ToHashSet();
        excluded.Add(FullBookCompiler.BaselineId);
        var patterns = new List<BehaviorPattern>();
        int remaining = TextLimit;
        foreach (var scene in book.Scenes.OrderByDescending(s => s.ViewpointId == FullBookCompiler.BaselineId))
        {
            token.ThrowIfCancellationRequested();
            if (remaining <= 0 || patterns.Count >= PointLimit) break;
            if (scene.Ending || scene.Chapter < 1 || scene.ReplyReturn != null || PovChoices.IsPicker(book, scene)) continue;
            string? Person(string name) => resolve(name, scene.Chapter) is { } id && !excluded.Contains(id) ? id : null;
            Scan(scene.Passage, scene.Speech, null);
            foreach (var action in scene.Actions)
            {
                if (remaining <= 0 || patterns.Count >= PointLimit) break;
                if (!ReadingControls.Utility(action) && !action.IsIncidental && action.Participation == null)
                    Scan(action.Passage, action.Speech, action.Id);
            }

            void Scan(string text, IReadOnlyList<SpokenSpan> speech, string? actionId)
            {
                if (text.Length < 3 || text.Length > remaining) return;
                remaining -= text.Length;
                int clock = 0;
                var times = new List<(int At, int Minute)>();
                foreach (var range in text.AsSpan().Split('\n'))
                {
                    token.ThrowIfCancellationRequested();
                    var paragraph = text[range];
                    if (paragraph.Length is < 4 or > 16_384 || paragraph.TrimStart().StartsWith('>')) continue;
                    int cursor = 0;
                    var narration = SceneEvidenceIndex.Narration(paragraph, 0, paragraph.Length);
                    foreach (var line in FullBookCompiler.Sentences(narration))
                    {
                        var quote = line.Trim();
                        if (quote.Length is < 4 or > 320) continue;
                        int at = narration.IndexOf(quote, cursor, StringComparison.Ordinal);
                        if (at < 0) continue;
                        cursor = at + quote.Length;
                        if (!paragraph.AsSpan(at, quote.Length).SequenceEqual(quote)) continue;
                        at += range.Start.Value;
                        int prior = clock;
                        var narrative = ProfileAnalysis.ConductTime(quote, ref clock);
                        if (clock != prior) times.Add((at, clock));
                        if (quote.EndsWith('?') || Unreliable().IsMatch(narrative) ||
                            Action().Match(narrative.TrimEnd('.', '!')) is not { Success: true } match ||
                            Person(match.Groups["actor"].Value) is not { } actor) continue;
                        var act = match.Groups["act"].Value;
                        if (Personal(act) is { } self)
                            Add(actor, null, at, quote.Length, "action", self, false);
                        if (Directed().Match(act) is { Success: true } pair &&
                            Person(pair.Groups["who"].Value) is { } target && DirectedCue(pair) is { } cue)
                            Add(actor, target, at, quote.Length, "action", cue, true);
                        var interruption = Interruption().Match(act);
                        var gesture = interruption.Success ? interruption : Gesture().Match(act);
                        if (gesture.Success)
                        {
                            var to = gesture.Groups["target"];
                            var other = to.Success ? Person(to.Value) : null;
                            if (!to.Success || other != null)
                                Add(actor, other, at, quote.Length, interruption.Success ? "interruption" : "gesture", null, true);
                        }
                    }
                }

                int time = 0;
                clock = 0;
                foreach (var span in speech.Take(4096).OrderBy(s => s.Start))
                {
                    token.ThrowIfCancellationRequested();
                    if (span.Length is < 3 or > 420 || span.Start < 0 || span.Start > text.Length - span.Length ||
                        excluded.Contains(cast.IdFor(span.CharacterId, scene.Chapter))) continue;
                    var quote = text.Substring(span.Start, span.Length);
                    if (!SpeechAttribution.IsQuotedLine(quote)) continue;
                    while (time < times.Count && times[time].At <= span.Start) clock = times[time++].Minute;
                    string actor = cast.IdFor(span.CharacterId, scene.Chapter);
                    var to = Listener(text, span, actor, Person)?.Target;
                    var words = quote[1..^1].Trim().TrimEnd('.', '!', ',');
                    var prefix = Prefix().Match(words);
                    var suffix = Suffix().Match(words);
                    var named = prefix.Success ? prefix : suffix;
                    if (named.Success && Person(named.Groups["who"].Value) is { } address)
                    {
                        if (to != null && to != address) continue;
                        to = address;
                        words = prefix.Success ? words[prefix.Length..] : words[..suffix.Index];
                    }
                    var normalized = words.ToLowerInvariant().Replace('’', '\'');
                    var kind = words.IndexOfAny(['?', '？', '؟']) >= 0 ? "question" :
                        ReplyTag().IsMatch(text.AsSpan(span.Start + span.Length,
                            Math.Min(96, text.Length - span.Start - span.Length))) ? "reply" : "speech";
                    var cue = Reported().IsMatch(normalized) ? null : Self(normalized) ??
                        (to == null ? null : Address(normalized));
                    var delivery = AttributedTone(text, span, actor, Person, ref to);
                    Add(actor, to, span.Start, span.Length, kind, cue, true, delivery);
                }

                void Add(string actor, string? to, int start, int length, string kind, Cue? cue, bool visible,
                    AttributedDelivery delivery = AttributedDelivery.Unspecified)
                {
                    if (patterns.Count >= PointLimit || actor == to || clock >= ProfileTimeline.MinutesPerChapter) return;
                    patterns.Add(new(actor, to, scene.Id, start, length, kind, visible,
                        cue?.Trait, cue?.Value, clock, actionId) { Delivery = delivery });
                }
            }
        }
        return patterns.AsReadOnly();
    }

    // Attach dated estimates only to the exact published text supporting
    // them. Private cast notes, labels and unattributed defaults stay out.
    public static IReadOnlyList<BehaviorPattern> Citations(BookEdition book, IEnumerable<ProfilePoint> points,
        CancellationToken token)
    {
        var chapters = book.Scenes.Where(s => !s.Ending && s.ReplyReturn == null).ToLookup(s => s.Chapter);
        var result = new List<BehaviorPattern>();
        int remaining = 128 * 1024 * 1024;
        foreach (var point in points.Take(PointLimit))
        {
            token.ThrowIfCancellationRequested();
            if (point.Evidence is not { Length: > 0 and <= 600 } evidence) continue;
            int split = evidence.IndexOf(" · ", StringComparison.Ordinal);
            if (split < 0 ||
                (evidence[..split] is not ("Passage estimate" or "Stated value" or "Editorial interpretation") &&
                    !LlamaProfileReader.IsEstimate(evidence)) ||
                ProfileCharacteristic.Find(point.Trait) is not { } trait || trait.Directed != (point.TargetId != null)) continue;
            string quote = evidence[(evidence.LastIndexOf(" · ", StringComparison.Ordinal) + 3)..];
            if (quote.Length is < 4 or > 420) continue;
            foreach (var scene in chapters[point.Chapter])
            {
                if (point.SceneId != null && point.SceneId != scene.Id ||
                    scene.ViewpointId != point.ActorId && scene.ViewpointId != FullBookCompiler.BaselineId) continue;
                remaining -= scene.Passage.Length;
                if (remaining < 0 || result.Count >= PointLimit) return result.AsReadOnly();
                int at = scene.Passage.IndexOf(quote, StringComparison.Ordinal);
                if (at < 0 || scene.Passage.LastIndexOf(quote, StringComparison.Ordinal) != at) continue;
                result.Add(new(point.ActorId, point.TargetId, scene.Id, at, quote.Length, "assessment", false,
                    point.Trait, point.Value, point.Minute));
            }
        }
        return result.AsReadOnly();
    }

    // A nod is evidence of a gesture. Its meaning is not necessarily agreement.
    [GeneratedRegex(@"^(?:nodded|nods|smiled|smiles|frowned|frowns|waved|waves|shrugged|shrugs|" +
        @"looked away|looked down|folded (?:his|her|their) arms|shook (?:his|her|their) head|" +
        @"raised (?:his|her|their) hand|paused|hesitated|flinched|recoiled|stepped back)" +
        @"(?: (?:slowly|once|twice|briefly|again))?(?: (?:at|to|towards?) (?<target>" + Name + @"))?$", Options, 100)]
    private static partial Regex Gesture();

    // A trailing dash alone cannot identify who, if anyone, cut in.
    [GeneratedRegex(@"^(?:interrupted|interrupts|interrompit|a interrompu)(?: (?<target>" + Name + @"))?[,:]?$", Options, 100)]
    private static partial Regex Interruption();

    [GeneratedRegex(@"^[ \t]+(?:(?:" + Name + @"|he|she|they) )?(?:answered|replied|responded|répondit)\b", Options, 100)]
    private static partial Regex ReplyTag();

    // The entire adjacent tag must identify the already attributed speaker.
    // Exclude reported, hypothetical, negated and multiply narrated clauses.
    private static AttributedDelivery AttributedTone(string text, SpokenSpan span, string actor,
        Func<string, string?> person, ref string? target)
    {
        int left = Math.Max(0, span.Start - 200), end = span.Start + span.Length;
        var before = text.AsSpan(left, span.Start - left);
        var after = text.AsSpan(end, Math.Min(200, text.Length - end));
        int start = before.LastIndexOf('\n') + 1, stop = after.IndexOf('\n');
        if (start == 0 && left != 0 || stop < 0 && end + after.Length < text.Length)
            return AttributedDelivery.Unspecified;
        before = before[start..].Trim();
        after = (stop < 0 ? after : after[..stop]).Trim();
        if (before.IsEmpty == after.IsEmpty) return AttributedDelivery.Unspecified;
        var tag = (before.IsEmpty ? after : before).ToString();
        if (before.IsEmpty ? !tag.EndsWith('.') : !tag.EndsWith(',') && !tag.EndsWith(':'))
            return AttributedDelivery.Unspecified;
        var match = ToneTag().Match(tag[..^1]);
        if (!match.Success || person(match.Groups["actor"].Value) != actor) return AttributedDelivery.Unspecified;
        if (match.Groups["to"] is { Success: true } named)
        {
            if (person(named.Value) is not { } other || other == actor || target != null && target != other)
                return AttributedDelivery.Unspecified;
            target = other;
        }
        return match.Groups["dry"].Success ? AttributedDelivery.Dry :
            match.Groups["play"].Success ? AttributedDelivery.Playful : AttributedDelivery.Ironic;
    }

    [GeneratedRegex(@"^(?<actor>" + Name + @") (?:(?<dry>(?:said|asked|answered|remarked|replied) dryly)|" +
        @"(?<play>joked|quipped|teased|plaisanta|(?:said|asked|answered|replied) teasingly)|" +
        @"(?:said|asked|answered|remarked|replied) (?:sarcastically|ironically|with irony)|(?:dit|répondit) avec ironie)" +
        @"(?: (?:to |with )?(?<to>" + Name + @"))?$", Options, 100)]
    private static partial Regex ToneTag();
}
