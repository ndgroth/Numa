using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class SpeechAttribution
{
    // Studio needs the actor and the literal span, never a personality classification.
    public static IEnumerable<(string Actor, string Behavior, string Quote)> HabitualConduct(string passage) =>
        SocialHabits.Cues(passage).Select(m => (m.Groups["actor"].Value, m.Groups["habit"].Value, m.Value));
}

internal static partial class SocialHabits
{
    private const string Person = @"\p{Lu}[\p{L}\p{M}’'-]{1,39}(?:\x20\p{Lu}[\p{L}\p{M}’'-]{1,39}){0,2}";
    private const string Speaking = @"(?:answers?|answered|replies|replied|responds?|responded|speaks?|spoke)";
    private const string Delivery = @"(?:(?:low|quiet|soft|loud|measured|steady|quick|brief|short|long|slight|
        (?<pause>slow|hesitant))\x20){0,2}(?:voice|tone|whisper|nod|(?<pause>pause)|bow|wave|smile|laugh)";

    [GeneratedRegex(@"(?:^|(?<=[.!?…;]\s))(?<actor>" + Person + @")\x20(?<habit>
        (?:always|usually|habitually|often)\x20(?:
            " + Speaking + @"\x20(?:(?:in|with)\x20a\x20" + Delivery + @"|softly|(?<pause>slowly|hesitantly)|loudly|quietly|briefly)
           |(?:(?<pause>waits?|waited|pauses?|paused|hesitates?|hesitated)|listens?|listened)
               \x20before\x20(?:answering|speaking|replying|responding)
           |(?:waits?|waited)\x20for\x20(?:others|people|the\x20speaker)\x20to\x20finish(?:\x20speaking)?
           |(?:greets?|greeted)\x20(?:visitors|guests|strangers)\x20with\x20a\x20" + Delivery + @")
       |" + Speaking + @"\x20(?:in|with)\x20(?:his|her|their)\x20usual\x20" + Delivery + @"
       |(?:répond|répondait|parle|parlait)\x20(?:toujours|souvent|habituellement)\x20(?:à\x20voix\x20basse|doucement|(?<pause>lentement))
        )(?=\.|$)", RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace, 100)]
    private static partial Regex Habit();

    // A semicolon can join an observed habit to a direct encounter, but also
    // to a report or speculation. Accept only the former construction.
    [GeneratedRegex("^" + Person + @" (?:asked|addressed|answered|told|greeted|faced|met|spoke to|turned to|looked at) " +
        @"(?<target>" + Person + @")(?: [\p{Ll}’'-]{1,28}){0,8};$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Encounter();

    internal static IEnumerable<Match> Cues(string passage)
    {
        if (passage.Length > 8192) yield break;
        Range[]? quoted = null;
        foreach (Match match in Habit().Matches(passage))
        {
            if (match.Length > 240 || match.Groups["habit"].Length > 120) continue;
            var start = match.Index;
            while (start > 0 && char.IsWhiteSpace(passage[start - 1])) start--;
            if (start > 0 && passage[start - 1] == ';')
            {
                var previous = passage.AsSpan(0, start);
                var lead = previous[(previous.LastIndexOfAny('.', '?', '!') + 1)..].Trim();
                if (lead.Length > 240 || Encounter().Match(lead.ToString()).Groups["target"].Value != match.Groups["actor"].Value)
                    continue;
            }
            quoted ??= SpeechAttribution.QuotationRanges(passage).ToArray();
            if (!quoted.Any(q => q.Start.Value < match.Index + match.Length && q.End.Value > match.Index))
                yield return match;
        }
    }

    internal static bool Hesitates(IReadOnlyList<string> habits) =>
        habits.Any(text => Cues(text).Any(c => c.Value == text.TrimEnd('.') && c.Groups["pause"].Success));

    internal static IReadOnlyList<string> Observed(BookEdition book, Scene scene, Reading state, string subject)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != scene.Id ||
            !ReaderIntentions.Available(scene, state) || scene.SourceEntryOffset != null || scene.ReplyReturn != null ||
            CharacterReality.Masked(scene,state,subject) || !CharacterReality.ActorPresent(scene,state,subject)) return [];
        scene = scene.At(state);
        if (subject != scene.ViewpointId && !scene.People.Any(p => p.Id == subject)) return [];
        var passage = SceneContinuity.Passage(scene, state);
        var result = new List<string>(2);
        SpeechAttribution.SpeakerIndex? identities = null;
        void Consider(Match cue)
        {
            identities ??= new([
                .. book.Characters.Select(c => new SpeakerCandidate(c.Id, c.Name, c.Aliases)),
                .. scene.People.Select(p => new SpeakerCandidate(p.Id, p.Name, p.Aliases)),
                new(scene.ViewpointId, scene.ViewpointName ?? "", [])]);
            if (identities.Identify(cue.Groups["actor"].Value) == subject && !result.Contains(cue.Value) &&
                PassageSafety.Allows(book, scene, state, cue.Value, visiblePassage: passage))
                result.Add(cue.Value);
        }

        // Earlier editions may have only the published words. Never use an
        // unvisited chapter, a changed-away description or a hidden profile.
        foreach (var cue in Cues(passage).Reverse())
        {
            if (scene.CharacterDetails?.Any(d => d.CharacterId == subject &&
                scene.Passage.AsSpan(d.Start,d.Length).SequenceEqual(cue.Value)) == true) continue;
            if (passage.IndexOf(cue.Value, StringComparison.Ordinal) == passage.LastIndexOf(cue.Value, StringComparison.Ordinal))
                Consider(cue);
            if (result.Count == 2) return result;
        }
        foreach (var memory in state.CharacterMemories.TakeLast(128).Reverse())
        {
            if (memory.CharacterId != scene.ViewpointId || memory.SubjectId != subject || memory.Kind != "character-detail" ||
                memory.Confidential || memory.ReportedBy != null || memory.Revision < 0 ||
                memory.ObservedAt > state.Minute || memory.Item.Length > 240 || !KnowledgeHistory.Current(state, memory))
                continue;
            foreach (var cue in Cues(memory.Item))
                if (cue.Value == memory.Item.TrimEnd('.')) Consider(cue);
            if (result.Count == 2) break;
        }
        return result;
    }
}
