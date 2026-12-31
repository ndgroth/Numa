using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Use the passage analyser's existing ambiguity decisions and story clock.
public static partial class ProfileAnalysis
{
    internal static Func<string, int, string?> ConductNames(BookEdition book, ProfileCast cast) =>
        new Roles(book, cast).Resolve;

    internal static string ConductTime(string sentence, ref int minute)
    {
        var time = ElapsedTime().Match(sentence);
        if (!time.Success) return sentence;
        minute = Offset(time, minute);
        return sentence[time.Length..];
    }
}

// A single act is evidence in its chapter, never a permanent disposition.
// The target of a quoted line requires an explicit address or a named tag.
public static partial class ProfileConduct
{
    private const int PointLimit = 32_768;
    private const int TextLimit = 12_000_000;
    private const string Name = @"\p{Lu}[\p{L}.’'\-]*(?: \p{Lu}[\p{L}.’'\-]*){0,4}";
    private const RegexOptions Options = RegexOptions.CultureInvariant;
    private readonly record struct Cue(string Trait, int Value);

    public static IReadOnlyList<ProfilePoint> Analyse(BookEdition book, ProfileCast cast, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resolve = ProfileAnalysis.ConductNames(book, cast);
        var people = cast.People.Where(p => p.Kind == "person").Select(p => p.Id).ToHashSet();
        if (cast.People.Count == 0)
        {
            people.UnionWith(book.Characters.Select(c => c.Id));
            people.UnionWith(book.Scenes.SelectMany(s => s.People.Select(p => p.Id).Append(s.ViewpointId)));
        }
        people.Remove(FullBookCompiler.BaselineId);
        var results = new Dictionary<(string, string?, string, int, string?), ProfilePoint?>();
        int remaining = TextLimit;
        foreach (var scene in book.Scenes.OrderByDescending(s => s.ViewpointId == FullBookCompiler.BaselineId))
        {
            token.ThrowIfCancellationRequested();
            if (results.Count >= PointLimit || remaining <= 0) break;
            if (scene.Chapter <= 0 || scene.Passage.Length > remaining) continue;
            remaining -= scene.Passage.Length;
            string? route = scene.ViewpointId == FullBookCompiler.BaselineId ? null : scene.Id;
            string? Person(string name) => resolve(name, scene.Chapter) is { } role &&
                cast.IdFor(role, scene.Chapter) is { } id && people.Contains(id) ? id : null;

            void Record(string actor, string? target, Cue cue, int minute, string excerpt)
            {
                if (actor == target || minute >= ProfileTimeline.MinutesPerChapter || results.Count >= PointLimit) return;
                var key = (actor, target, cue.Trait, scene.Chapter, route);
                if (results.TryGetValue(key, out var previous))
                {
                    // Opposed signals at the same time give no clear score.
                    if (previous == null || previous.Minute > minute) return;
                    if (previous.Minute == minute)
                    {
                        if ((previous.Value < 50) != (cue.Value < 50)) results[key] = null;
                        else if (Math.Abs(previous.Value - 50) < Math.Abs(cue.Value - 50))
                            results[key] = previous with { Value = cue.Value, Evidence = "Conduct estimate · " + excerpt };
                        return;
                    }
                }
                results[key] = new(actor, target, cue.Trait, scene.Chapter, minute, cue.Value, true,
                    "Conduct estimate · " + excerpt, route, scene.Chapter) { IsObservation = true };
            }

            int clock = 0;
            var times = new List<(int At, int Minute)>();
            foreach (var range in scene.Passage.AsSpan().Split('\n'))
            {
                token.ThrowIfCancellationRequested();
                var paragraph = scene.Passage[range];
                if (paragraph.Length is < 4 or > 16_384 || paragraph.TrimStart().StartsWith('>')) continue;
                var narration = SceneEvidenceIndex.Narration(paragraph, 0, paragraph.Length);
                int cursor = 0;
                foreach (var line in FullBookCompiler.Sentences(narration))
                {
                    int start = narration.IndexOf(line, cursor, StringComparison.Ordinal);
                    cursor = start + line.Length;
                    var quote = line.Trim();
                    if (quote.Length is < 4 or > 320 || !paragraph.Contains(quote, StringComparison.Ordinal)) continue;
                    int before = clock;
                    var text = ProfileAnalysis.ConductTime(quote, ref clock);
                    if (before != clock) times.Add((range.Start.Value + start + line.IndexOf(quote, StringComparison.Ordinal), clock));
                    if (quote.EndsWith('?') || Unreliable().IsMatch(text) ||
                        Action().Match(text.TrimEnd('.', '!')) is not { Success: true } action ||
                        Person(action.Groups["actor"].Value) is not { } actor) continue;
                    var act = action.Groups["act"].Value;
                    if (Personal(act) is { } alone) Record(actor, null, alone, clock, quote);
                    if (Directed().Match(act) is { Success: true } pair &&
                        Person(pair.Groups["who"].Value) is { } target && DirectedCue(pair) is { } cue)
                        Record(actor, target, cue, clock, quote);
                }
            }
            int timeIndex = 0;
            clock = 0;
            foreach (var span in scene.Speech.Take(4096).OrderBy(s => s.Start))
            {
                token.ThrowIfCancellationRequested();
                if (span.Length is < 4 or > 320 || span.Start < 0 || span.Start > scene.Passage.Length - span.Length) continue;
                var actor = cast.IdFor(span.CharacterId, scene.Chapter);
                if (!people.Contains(actor)) continue;
                var quote = scene.Passage.Substring(span.Start, span.Length);
                if (!SpeechAttribution.IsQuotedLine(quote)) continue;
                while (timeIndex < times.Count && times[timeIndex].At <= span.Start) clock = times[timeIndex++].Minute;
                var tag = Listener(scene.Passage, span, actor, Person);
                foreach (var sentence in FullBookCompiler.Sentences(quote[1..^1]))
                {
                    string words = sentence.Trim().TrimEnd('.', '!', ',');
                    var prefix = Prefix().Match(words);
                    var suffix = Suffix().Match(words);
                    string? to = tag?.Target;
                    if (prefix.Success && (!suffix.Success || prefix.Length <= suffix.Index))
                    {
                        var named = Person(prefix.Groups["who"].Value);
                        if (named == null || to != null && named != to) continue;
                        to = named;
                        words = words[prefix.Length..];
                    }
                    else if (suffix.Success)
                    {
                        var named = Person(suffix.Groups["who"].Value);
                        if (named == null || to != null && named != to) continue;
                        to = named;
                        words = words[..suffix.Index];
                    }
                    words = words.ToLowerInvariant().Replace('’', '\'');
                    if (Reported().IsMatch(words)) continue;
                    if (Self(words) is { } self) Record(actor, null, self, clock, quote);
                    if (to != null && Address(words) is { } directed)
                        Record(actor, to, directed, clock, tag?.Evidence ?? quote);
                }
            }
        }
        return results.Values.OfType<ProfilePoint>().OrderBy(p => p.Chapter).ThenBy(p => p.Minute).ToArray();
    }

    [GeneratedRegex(@"^(?<actor>" + Name + @") (?<act>\p{Ll}.+)$", Options, 100)]
    private static partial Regex Action();

    [GeneratedRegex(@"\b(?:if|unless|allegedly|reportedly|supposedly|pretend(?:ed|ing)?|might|would|imagined|dreamed|rumou?red)\b",
        Options | RegexOptions.IgnoreCase, 100)]
    private static partial Regex Unreliable();

    [GeneratedRegex(@"^(?<who>" + Name + @"),\s+", Options, 100)]
    private static partial Regex Prefix();
    [GeneratedRegex(@",\s+(?<who>" + Name + @")$", Options, 100)]
    private static partial Regex Suffix();
    [GeneratedRegex(@"\b(?:said|told|asked|quoted|suppose|pretend|imagine|apparently|if|unless)\b", Options, 100)]
    private static partial Regex Reported();

    [GeneratedRegex(@"(?<actor>" + Name + @") (?:said to|whispered to|called to|told|asked|ordered) (?<who>" +
        Name + @")[,:.]?$", Options, 100)]
    private static partial Regex Tag();

    private static (string Target, string Evidence)? Listener(string text, SpokenSpan span, string actor,
        Func<string, string?> person)
    {
        int end = span.Start + span.Length;
        int left = Math.Max(0, span.Start - 110);
        var before = text[left..span.Start].TrimEnd(' ', '\t');
        var after = text[end..Math.Min(text.Length, end + 110)].TrimEnd(' ', '\t');
        string? Named(Match tag) => tag.Success && person(tag.Groups["actor"].Value) == actor
            ? person(tag.Groups["who"].Value.TrimEnd('.')) : null;
        if (before.EndsWith(',') || before.EndsWith(':'))
        {
            var tag = Tag().Match(before);
            if (Named(tag) is { } listener)
                return (listener, text[(left + tag.Index)..end]);
        }
        int size = after.IndexOfAny(['\r', '\n']);
        if (size >= 0) after = after[..size];
        var follow = Tag().Match(after);
        if (after.EndsWith('.') && string.IsNullOrWhiteSpace(after[..follow.Index]) && Named(follow) is { } addressed)
            return (addressed, text[span.Start..(end + after.Length)]);
        return null;
    }

    [GeneratedRegex(@"^(?<verb>thanked|thanks|helped|helps|offered to help|rescued|saved|shielded|protected|stood up for|" +
        @"told|forbade|forced|compelled|threatened|blackmailed|refused to obey|obeyed|ignored|dismissed|brushed aside) " +
        @"(?<who>" + Name + @")(?<!['’]s)(?=['’]s |[ ,.]|$)(?<rest>.*)$", Options, 100)]
    private static partial Regex Directed();

    private static Cue? DirectedCue(Match pair)
    {
        var tail = pair.Groups["rest"].Value.Replace('’', '\'');
        return pair.Groups["verb"].Value switch
        {
            "thanked" or "thanks" when tail == "" || tail.StartsWith(" for ") => new("gratitude", 75),
            "offered to help" when tail == "" || tail.StartsWith(" with ") => new("kindness", 60),
            "helped" or "helps" when Assistance().IsMatch(tail) => new("kindness", 70),
            "rescued" or "saved" or "shielded" or "protected" when tail.StartsWith(" from ") => new("protectiveness", 80),
            "stood up for" when tail == "" || tail.StartsWith(" against ") => new("loyalty", 70),
            "told" when tail.StartsWith(" to ") || tail.StartsWith(" not to ") => new("authority", 60),
            "forbade" when tail.StartsWith(" to ") || tail.StartsWith(" from ") => new("authority", 75),
            "forced" or "compelled" or "blackmailed" when tail.StartsWith(" to ") || tail.StartsWith(" into ") =>
                new("coerciveness", 85),
            "threatened" when tail.StartsWith(" with ") => new("coerciveness", 75),
            "refused to obey" when tail == "" => new("submissiveness", 15),
            "obeyed" when tail is " without question" or " without protest" => new("submissiveness", 75),
            "ignored" or "dismissed" or "brushed aside" when Objection().IsMatch(tail) => new("dismissiveness", 80),
            _ => null
        };
    }

    [GeneratedRegex(@"^ (?:up|to (?:stand|walk|sit)|stand|walk|carry|to safety|back to (?:bed|safety)|to (?:his|her|their) feet)\b", Options)]
    private static partial Regex Assistance();
    [GeneratedRegex(@"^'s (?:request|plea|objection|concern|warning|protest)s?\b", Options)]
    private static partial Regex Objection();

    private static Cue? Personal(string act)
    {
        if (Greed().IsMatch(act)) return new("greed", 85);
        if (FairShare().IsMatch(act)) return new("greed", 20);
        if (Hazard().IsMatch(act)) return new("recklessness", 85);
        if (Avoided().IsMatch(act)) return new("recklessness", 15);
        if (Check().IsMatch(act)) return new("carelessness", 20);
        if (Neglect().IsMatch(act)) return new("carelessness", 80);
        if (Attention().IsMatch(act)) return new("attention", 70);
        if (Persevered().IsMatch(act)) return new("determination", 75);
        if (Restraint().IsMatch(act)) return new("selfControl", 75);
        if (Doubt().IsMatch(act)) return new("skepticism", 70);
        if (Inquiry().IsMatch(act)) return new("curiosity", 60);
        if (Regret().IsMatch(act)) return new("remorse", 60);
        return null;
    }

    [GeneratedRegex(@"^(?:took|claimed|demanded|pocketed|kept) (?:more than (?:his|her|their) (?:fair )?share of (?:the )?(?:gold|profits?|money|winnings|proceeds|loot)|" +
        @"(?:all )?the (?:gold|money|profits?|winnings|loot) for (?:himself|herself|themselves),? (?:and left|leaving) [\p{L} -]{1,48} (?:nothing|penniless|to starve))\b", Options, 100)]
    private static partial Regex Greed();
    [GeneratedRegex(@"^(?:refused|declined) to take more than (?:his|her|their) (?:fair )?share of (?:the )?(?:gold|money|profits?|winnings|loot)\b", Options)]
    private static partial Regex FairShare();
    [GeneratedRegex(@"^(?:risked (?:his|her|their) (?:own )?(?:life|savings|fortune|livelihood) (?:just |merely )?(?:for a dare|for fun|to win a bet|for the thrill)|" +
        @"knew (?:the )?(?:bridge|ice|roof) (?:was unsafe|could collapse|was too thin),? (?:but|yet|and) (?:still )?(?:crossed|ran across|walked across|drove across) it anyway|" +
        @"took (?:an unnecessary|a needless|a reckless) risk)\b", Options)]
    private static partial Regex Hazard();
    [GeneratedRegex(@"^(?:refused|declined) to (?:take|run) (?:an unnecessary|a needless|a reckless) risk\b", Options)]
    private static partial Regex Avoided();
    [GeneratedRegex(@"^(?:double-checked|checked [^,;.!?]{1,72} (?:twice|again|a second time)|took (?:every|all the) precautions)\b", Options, 100)]
    private static partial Regex Check();
    [GeneratedRegex(@"^(?:forgot|neglected) to (?:lock|secure|fasten|check|switch off|turn off) (?:the|his|her|their) \p{L}+", Options)]
    private static partial Regex Neglect();
    [GeneratedRegex(@"^(?:examined|studied|reread|inspected|scrutinised|scrutinized|checked|counted) (?:the |each |every |his |her |their )\p{L}+|" +
        @"^(?:listened (?:carefully|closely)|read [^,;.!?]{1,72} (?:twice|again|a second time)|watched [^,;.!?]{1,48} closely)\b", Options, 100)]
    private static partial Regex Attention();
    [GeneratedRegex(@"^(?:tried again|made (?:another|a second|a third) attempt|refused to give up|kept trying|tried [^,;.!?]{1,60} again)\b", Options, 100)]
    private static partial Regex Persevered();
    [GeneratedRegex(@"^(?:bit back (?:a|the|his|her|their) (?:retort|angry reply|curse)|held back (?:his|her|their) temper|forced (?:himself|herself|themselves) to (?:stay|remain) calm)\b", Options)]
    private static partial Regex Restraint();
    [GeneratedRegex(@"^(?:insisted on (?:seeing )?(?:proof|evidence)|asked for proof|refused to believe [^.;]{1,64} without proof)\b", Options, 100)]
    private static partial Regex Doubt();
    [GeneratedRegex(@"^(?:wanted to know (?:why|how|whether)|wondered (?:why|how)|asked (?:why|how) [^.;]{1,64} out of curiosity)\b", Options)]
    private static partial Regex Inquiry();
    [GeneratedRegex(@"^apologi[sz]ed to [\p{L} .'-]{1,60} for (?:having )?(?:lying|hurting|deceiving|betraying|breaking|insulting|shouting)\b", Options, 100)]
    private static partial Regex Regret();

    private static Cue? Self(string words)
    {
        if (words is "i won't give up" or "i refuse to give up" or "i'll keep trying") return new("determination", 75);
        if (words is "what proof do you have?" or "where's the evidence?" or "how do you know that?" or
            "i need proof" or "i want to see the evidence") return new("skepticism", 70);
        if (words is "don't tell anyone" or "keep this between us" or "nobody must know" or
            "no one must know" or "you mustn't tell anyone") return new("secrecy", 75);
        if (words is "i won't take that risk" or "i won't take any chances") return new("recklessness", 25);
        if (words.StartsWith("i'm sorry i ") || words.StartsWith("i'm sorry for what i ") ||
            words.StartsWith("i apologise for ") || words.StartsWith("i apologize for ")) return new("remorse", 55);
        return null;
    }

    private static Cue? Address(string words) => words switch
    {
        "thank you" or "thanks" or "i'm grateful to you" or "i owe you one" => new("gratitude", 75),
        "i'll protect you" or "i won't let them hurt you" or "i'll keep you safe" => new("protectiveness", 75),
        "let me help you" or "i'll help you" or "can i help you?" => new("kindness", 60),
        "i'll stand by you" or "i won't abandon you" => new("loyalty", 75),
        "i forgive you" => new("forgiveness", 75),
        "i trust you" or "i believe you" => new("trust", 75),
        "i don't trust you" or "i don't believe you" => new("trust", 20),
        "i won't obey you" or "you don't give me orders" or "you can't order me around" => new("submissiveness", 15),
        "i'll do as you say" or "as you wish" or "i'll obey you" => new("submissiveness", 70),
        "i don't care what you think" or "i don't want to hear it" or "that's enough from you" => new("dismissiveness", 80),
        _ when words.StartsWith("thank you for ") || words.StartsWith("thanks for ") => new("gratitude", 75),
        _ when words.StartsWith("i order you to ") || words.StartsWith("i forbid you to ") => new("authority", 80),
        "come here at once" or "stay where you are" or "sit down now" or "stand up now" => new("authority", 60),
        _ when words.StartsWith("do as i say or i'll ") || words.StartsWith("obey me or i'll ") => new("coerciveness", 85),
        _ => null
    };
}
