using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private const string Conditional = @"if|unless|perhaps|in case|suppose|supposing|imagine|imagined|wish(?:ed)?|wonder(?:ed|ing) whether";
    private const string NegativeAuxiliary =
        @"(?:has|had|have|was|were|did|does|do|is|are|should|would|could|must|might)(?: not|n['’]t)|can(?: ?not|['’]t)|will not|won['’]t";
    private static readonly Regex UnrealizedPrefix = Clue(
        @"\b(?:" + Conditional + "|" + NegativeAuxiliary + @"|might|would|should|could|never|without|" +
        @"afraid of|the thought of|waiting for|listening for)\b|" +
        @"\b(?:want(?:s|ed)?|ask(?:s|ed)?|told|ordered|needed|meant|planned|about|ready|trying|waiting)(?: [\p{L}’'-]+){0,2} to\s+\z");
    private static readonly Regex ConditionalPrefix = Clue(
        @"\b(?:" + Conditional + @"|(?:might|would|could|should)(?: not|n['’]t)? have)\b");
    private static readonly Regex NextAction = Clue(@"^,\s+then\s+\p{L}+ed\b");
    private static readonly Regex ImpactSource = Clue(@"\b(?<source>riding crop|crop|whip|lash)\b");
    private static readonly Regex ImpactStart = Clue(
        @"\b(?:(?:the )?first (?:stroke|blow|strike) (?:caught|struck|hit|landed|came|fell|made)|(?:struck|hit|lashed) (?:him|her|them) (?:twice|three times|four times))\b");
    private static readonly Regex ImpactContinuation = Clue(
        @"\b(?:another(?: (?:stroke|blow|strike))? (?:came|caught|landed|fell|struck|hit)|(?:a|the) (?:second|third|fourth)(?: (?:stroke|blow|strike|came|caught|landed|fell|struck|hit)|,\s*(?:shorter|harder|lighter|sharper|softer)))\b");
    private static readonly Regex ImpactEnded = Clue(@"\b(?:stopped|set (?:the |her |his )?(?:whip|crop) down|lowered (?:the |her |his )?(?:whip|crop)|put (?:the |her |his )?(?:whip|crop) away)\b");
    private static readonly Regex NamedLaugh = new(
        @"\b(?<speaker>[\p{Lu}][\p{L}'’.-]+(?: [\p{Lu}][\p{L}'’.-]+){0,2}) (?:laughed|giggled|chuckled|snickered)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex HeardEvidence = Clue(@"\b(?:(?:heard|hear|could hear)\s+(?:the |a |an )?|(?:the |a )?sound of )(?<source>[^.!?;:\r\n]{5,145})");

    public static IReadOnlySet<string> FeminineSoundNames(IEnumerable<(string Name, ReadingVoice Voice)> cast) => cast
        .SelectMany(person => new[] { person.Name, person.Name.Split(' ',2)[0] }.Distinct().Select(name=>(Name:name,person.Voice)))
        .GroupBy(person=>person.Name,StringComparer.OrdinalIgnoreCase)
        .Where(group=>group.All(person=>person.Voice.Range=="feminine"))
        .Select(group=>group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlySet<string> FeminineSoundNames(BookEdition book) => FeminineSoundNames(book.Characters.Select(person=>
        (person.Name,person.ReadingVoice ?? ReadingVoice.Infer(person.PublicDescription ?? ""))));

    private static IEnumerable<PassageSound> NamedLaughter(string text, IReadOnlySet<string> names)
    {
        foreach (Match laugh in NamedLaugh.Matches(text))
        {
            var name=laugh.Groups["speaker"].Value;
            if ((names.Contains(name) || names.Contains(name.Split(' ')[^1])) && AudibleOccurrence(text,laugh))
                yield return new(laugh.Index,laugh.Length,"femalelaugh");
        }
    }

    // An acoustic anchor represents something that happened in the current
    // prose. Dialogue and memories are already masked without changing offsets.
    private static bool AudibleOccurrence(string text, Match match) =>
        AudibleOccurrence(text,match.Index) && !UnheardAction(text,match.Index,match.Length);

    private static int ClauseStart(string text, int start, int lookback)
    {
        var prefixStart = Math.Max(0, start - lookback);
        var prefix = text.AsSpan(prefixStart, start-prefixStart);
        var clauseStart = prefixStart + prefix.LastIndexOfAny(".!?;:\n") + 1;
        // A past action after ", then" can follow a refusal. Keep a conditional
        // sequence together, and don't reset for a projected verb ("then open").
        var clause = text.AsSpan(clauseStart, start - clauseStart);
        var comma = clause.LastIndexOf(',');
        if (comma >= 0)
        {
            var at = clauseStart + comma;
            var sequence = text.AsSpan(at, Math.Min(text.Length - at, start - at + 32));
            if (NextAction.IsMatch(sequence) && !ConditionalPrefix.IsMatch(clause[..comma])) return at + 1;
        }
        return clauseStart;
    }

    private static bool AudibleOccurrence(string text, int start)
    {
        var clauseStart = ClauseStart(text, start, 125);
        var clause = text.AsSpan(clauseStart,start-clauseStart);
        foreach (var hit in UnrealizedPrefix.EnumerateMatches(clause))
            if (!clause[hit.Index..(hit.Index+hit.Length)].Equals("could", StringComparison.OrdinalIgnoreCase) ||
                !text.AsSpan(clauseStart+hit.Index+hit.Length).TrimStart().StartsWith("hear ", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static IEnumerable<PassageSound> SuccessiveImpacts(string text)
    {
        foreach (Match first in ImpactStart.Matches(text))
        {
            var before = Math.Max(0, first.Index - 720);
            var prefix = text[before..first.Index];
            var source = ImpactSource.Matches(prefix).LastOrDefault(match => match.Success);
            if (source is null || ImpactEnded.IsMatch(prefix[(source.Index + source.Length)..]) ||
                !AudibleOccurrence(text, first)) continue;
            var cue = source.Groups["source"].Value.EndsWith("crop", StringComparison.OrdinalIgnoreCase) ? "crop" : "whip";
            yield return new(first.Index, first.Length, cue);

            // An ellipsis after a first strike can identify the same source.
            // Stop at the next paragraph, explicit end or unrelated object.
            var end = first.Index + first.Length;
            var rest = text.AsSpan(end, Math.Min(650, text.Length - end));
            var boundary = rest.IndexOf('\n');
            if (boundary >= 0) rest = rest[..boundary];
            var following = rest.ToString();
            var stop = ImpactEnded.Match(following);
            if (stop.Success) following = following[..stop.Index];
            foreach (Match next in ImpactContinuation.Matches(following).Take(3))
                yield return new(end + next.Index, next.Length, cue);
        }
    }

    internal static int ImpactPulses(string cue, string? evidence)
    {
        if (cue=="swallow") return evidence?.Contains("swallowed twice",StringComparison.OrdinalIgnoreCase)==true ? 2 : 1;
        if (cue is not ("whip" or "crop") || evidence is null) return 1;
        if (evidence.Contains("four times", StringComparison.OrdinalIgnoreCase)) return 4;
        if (evidence.Contains("three times", StringComparison.OrdinalIgnoreCase)) return 3;
        return evidence.Contains("twice", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
    }

    // The local director, chapter review and import all retain authored
    // positions first, adding new events only where they describe distinct sounds.
    public static IReadOnlyList<PassageSound> MergeSourceSounds(string passage, IEnumerable<PassageSound>? authored = null,
        IReadOnlySet<string>? feminineNames = null, bool describeUnmatched = false) =>
        MergeSourceSounds(Detection, passage, authored, feminineNames, describeUnmatched);

    internal static IReadOnlyList<PassageSound> MergeSourceSounds(ManuscriptRules rules, string passage,
        IEnumerable<PassageSound>? authored = null,
        IReadOnlySet<string>? feminineNames = null, bool describeUnmatched = false)
    {
        var audible = describeUnmatched || feminineNames is { Count:>0 } ? AudibleText(passage) : "";
        var sounds = new List<PassageSound>();
        var onsets = new HashSet<(string Cue,int End)>();
        foreach (var cue in authored ?? [])
        {
            if (describeUnmatched && !FitsPhysicalEvent(passage,audible,cue,feminineNames,rules)) continue;
            // A short automatic match nested in a reviewed phrase can name
            // the same onset. Custom layers may describe distinct sounds.
            if (cue.Cue=="heeltap" && sounds.Any(s=>s.Cue==cue.Cue && Overlaps(s,cue))) continue;
            if (cue.Cue!=StorySound.Custom && !onsets.Add((cue.Cue,cue.Start+cue.Length))) continue;
            sounds.Add(cue);
        }
        var inferred=SourceSoundCues(passage,rules);
        if (feminineNames is { Count:>0 }) inferred=inferred.Concat(NamedLaughter(audible,feminineNames));
        // Prefer a specific heel contact when the broader footsteps rule
        // starts on the same word.
        foreach (var cue in inferred.OrderBy(cue => cue.Start).ThenBy(cue=>cue.Cue=="footsteps"))
        {
            if (sounds.Count >= StorySound.MaximumPassageSounds) break;
            if (cue.Length > StorySound.MaximumSoundEvidenceLength || sounds.Any(existing =>
                SameSound(existing.Cue, cue.Cue) && Overlaps(existing,cue))) continue;
            sounds.Add(cue);
        }
        if (describeUnmatched)
        {
            foreach (var sound in rules.ObjectSounds(audible))
            {
                if (sounds.Count>=StorySound.MaximumPassageSounds) break;
                if (!sounds.Any(c=>Overlaps(c,sound) && c.Cue is not ("room" or "ventilation") &&
                    !MoreSpecific(c.Cue,sound.Design?.Description))) sounds.Add(sound);
            }
            foreach (Match phrase in HeardEvidence.Matches(audible))
            {
                if (sounds.Count>=StorySound.MaximumPassageSounds) break;
                var source=phrase.Groups["source"];
                var evidence=source.Value.TrimEnd();
                if (!AudibleOccurrence(audible,phrase) || !evidence.Any(char.IsLetter) ||
                    sounds.Any(known=>known.Cue is not ("room" or "ventilation") && known.Start<source.Index+evidence.Length &&
                        known.Start+known.Length>phrase.Index)) continue;
                var ongoing=Repeated.IsMatch(evidence) && !Ended.IsMatch(evidence);
                var mode=ongoing ? "intermittent" : "once";
                if (LibraryCue.FromAudibleClause(evidence,"effect") is not { } query) continue;
                sounds.Add(new(source.Index,evidence.Length,StorySound.Custom)
                {
                    Design=new($"the sound of {query.Query}",mode,query.Query,3)
                });
            }
        }
        return (describeUnmatched ? DistinctActions(sounds) : sounds).OrderBy(cue => cue.Start).ToArray();
    }

    internal static IReadOnlyList<PassageSound> SourceScore(Scene scene,IReadOnlySet<string> feminineNames,
        ManuscriptRules? rules = null)
    {
        var merged=MergeSourceSounds(rules ?? Detection,scene.Passage,scene.PassageSounds,feminineNames,describeUnmatched:true);
        return scene.OmittedSounds is { } omitted
            ? merged.Where(s=>!omitted.Contains((s.Cue,s.Start))).ToArray() : merged;
    }

    private static bool Overlaps(PassageSound a, PassageSound b) =>
        a.Start < b.Start + b.Length && b.Start < a.Start + a.Length;

    internal static bool SameSound(string first, string second) => first == second ||
        Footwork(first) && Footwork(second) || (first is "laughter" or "femalelaugh") && (second is "laughter" or "femalelaugh");

    private static bool Footwork(string cue) => cue is "footsteps" or "heels" or "heeltap";
}
