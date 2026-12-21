using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal enum SpeakerCue { Unknown, Named, Label, Pronoun, Action, Continuation, Address, Alternation, Reviewed }

internal sealed record DialogueTurn(string? Actor, string Words, SpeakerCue Cue, StudioEvidence Evidence, int Start, int End)
{
    internal bool Explicit => Cue is SpeakerCue.Named or SpeakerCue.Label;
    internal string Explanation => Cue switch
    {
        SpeakerCue.Named => "The text names the speaker in a speech tag.",
        SpeakerCue.Label => "A script label identifies the speaker.",
        SpeakerCue.Pronoun => "A pronoun follows one named subject in the same paragraph.",
        SpeakerCue.Action => "A named action comes immediately before the line.",
        SpeakerCue.Continuation => "A speech tag interrupts this speaker’s sentence.",
        SpeakerCue.Address => "The previous speaker addressed a question to this person.",
        SpeakerCue.Alternation => "Two named speakers were taking turns.",
        SpeakerCue.Reviewed => "An editor identified this speaker in the manuscript.",
        _ => "The speaker is unclear."
    };
}

// Keep inferred turns separate from explicit attributions. A possible speaker is an
// editorial suggestion and must never establish presence, hearing or a speaking role.
internal sealed partial class DialogueAttribution(SpeechAttribution.SpeakerIndex names)
{
    internal IEnumerable<DialogueTurn> Read(string paragraphId, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        var label = Label().Match(text);
        if (label.Success && names.Identify(label.Groups["name"].Value) is { } actor)
        {
            var words = text[label.Length..].Trim();
            if (SpeechAttribution.IsQuotedLine(words)) words = words[1..^1].Trim();
            if (words.Length != 0)
                yield return new(actor, words, SpeakerCue.Label, new(paragraphId, text.Trim()), label.Length, text.Length);
            yield break;
        }

        var ranges = SpeechAttribution.QuotationRanges(text).ToArray();
        if (ranges.Length == 0) yield break;
        var tags = names.Attributed(text).ToDictionary(span => span.Start);
        DialogueTurn? last = null;
        foreach (var (index, range) in ranges.Index())
        {
            var start = range.Start.Value;
            var end = range.End.Value;
            var before = text[(last?.End ?? 0)..start];
            var after = text[end..(index + 1 == ranges.Length ? text.Length : ranges[index + 1].Start.Value)];
            var id = tags.GetValueOrDefault(start)?.CharacterId;
            var cue = id == null ? SpeakerCue.Unknown : SpeakerCue.Named;
            if (last is { Explicit: true } && (id == null || id == last.Actor) &&
                Interrupted().Match(before) is { Success: true } interrupt &&
                names.Identify(interrupt.Groups["name"].Value) == last.Actor &&
                (last.Words.EndsWith(',') || last.Words.EndsWith('—')))
            {
                id = last.Actor;
                cue = SpeakerCue.Continuation;
            }
            else if (id == null && last == null && before.Length <= 200)
            {
                var leading = Subject().Match(before);
                if (leading.Success && names.Identify(leading.Groups["name"].Value) is { } subject &&
                    !OtherSubject().IsMatch(leading.Groups["act"].Value) &&
                    (!OtherTag().IsMatch(after) || Pronoun().IsMatch(after)))
                {
                    id = subject;
                    cue = leading.Groups["tag"].Success || Pronoun().IsMatch(after) ? SpeakerCue.Pronoun : SpeakerCue.Action;
                }
            }
            last = new(id, text[(start + 1)..(end - 1)].Trim(), cue, new(paragraphId, text.Trim()), start, end);
            yield return last;
        }
    }

    private const string Person = @"(?<name>(?:(?:Dr|Mr|Mrs|Ms|Prof|St)\.\s+)?\p{Lu}[\p{L}\p{M}’'-]*(?:[ \t]+\p{Lu}[\p{L}\p{M}’'-]*){0,3})";
    private const string Verb = @"(?:said|says|asked|asks|replied|replies|answered|answers|whispered|whispers|murmured|shouted|told|insisted|added|continued|called|responded)";

    [GeneratedRegex(@"^\s*" + Person + @"[ \t]*:[ \t]+", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Label();
    [GeneratedRegex(@"^\s*" + Person + @"\s+(?<act>(?:looked|nodded|smiled|shrugged|paused|turned|frowned|grinned|raised|glanced|sighed|leaned|sat|stood|stepped|held|shook|lifted|opened|closed|took|put|waited|folded)\b[^.!?\r\n]{0,135})\.\s+(?<tag>(?:He|She|They)\s+" + Verb + @"[,:]\s*)?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Subject();
    [GeneratedRegex(@"\p{Lu}|\b(?:and|but|as|while|when|he|she|they|him|her|them|someone|another|before|after)\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex OtherSubject();
    [GeneratedRegex(@"^\s*[,—-]?\s*(?:he|she|they)\s+" + Verb + @"\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Pronoun();
    [GeneratedRegex(@"^\s*[,—-]?\s*(?:" + Person + @"\s+|\p{Ll}+\s+)" + SpeechAttribution.SpeechVerb + @"\b|^\s*" + SpeechAttribution.SpeechVerb + @"\s+", RegexOptions.CultureInvariant, 100)]
    private static partial Regex OtherTag();
    [GeneratedRegex(@"^\s*[,—-]?\s*(?:" + Person + @"\s+" + Verb + "|" + Verb + @"\s+" + Person + @")[,—-]\s*$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Interrupted();
}
