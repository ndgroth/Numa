using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Identity and communication are independent. Named languages are story terms,
// including invented ones. They are never mapped from origins or actor voices.
internal sealed partial class CastEvidence
{
    internal const int Limit = 32;
    internal const string Contact = """

        A participant can be nonhuman. Direct interaction can use movement or signals, including across a language barrier.
        A spoken exchange requires the participants to understand each line. If the language is unfamiliar,
        preserve only evidenced nonverbal contact. Never invent comprehension, translation or a verbal response.
        Hearing, seeing and understanding are independent. Hearing words does not establish their meaning.
        Preserve the means of expression shown in the source. Never give someone fluent speech solely because they participate.
        """;
    internal const string Instructions = """

        Include nonhuman participants with agency, whether or not they speak. Preserve the manuscript's own categories.
        Each person may have "characterDetails":[{"label":"short property","value":"literal source words",
        "source":1,"cue":"exact phrase including this character and value"}]. Record only explicit descriptions or
        self-identification, such as kind/species, ethnicity, race, age or life stage and other story-specific attributes.
        Preserve conflicting or changed descriptions as separate observations. Never infer identity from appearance,
        place, names or language. Keep sensitive or later observations out of the public description.
        Separately, optional "communication":[{"source":1,"cue":"exact phrase naming this participant",
        "speaks":["named language"],"understands":["named language"],"doesNotUnderstand":["named language"],
        "signal":"short nonverbal verb phrase"}].
        Use only stated abilities. Omit unknown fields. [] means explicitly no spoken languages or explicitly
        no languages understood, respectively. Use doesNotUnderstand for a specific language barrier, even if the
        languages actually understood are unknown. A named language must appear verbatim in the cue, even if fictional.
        A signal is a habitual observable response copied from the cue without the subject, e.g. a movement or sound.
        A passing gesture is insufficient. Omit a signal for someone who also speaks unless the spoken languages are given.
        Use speech for speaking creatures when supported. Species, ancestry and silence alone imply no limitations.
        For each optional array give at most six entries. Copy cues verbatim from this person's evidence (not context).
        Source is the numbered observation, or 1 for a single evidence citation. Omit either array when unsupported.
        """;

    private readonly List<CitedCharacterDetail> details = [];
    private readonly List<CitedCommunication> communication = [];

    private sealed record Proposal(string Cue, int Source = 1, string? Label = null, string? Value = null,
        string[]? Speaks = null, string[]? Understands = null, string[]? DoesNotUnderstand = null, string? Signal = null);

    internal void Add(JsonElement? traits, JsonElement? capabilities, StudioEvidence[] sources, IEnumerable<string> names)
    {
        foreach (var (value, evidence) in Cited(traits))
            if (value is { Label: { } label, Value: { } trait }) Add(new CitedCharacterDetail(label, trait, evidence));
        foreach (var (value, evidence) in Cited(capabilities))
            Add(new CitedCommunication(new CommunicationProfile
            {
                Speaks = value.Speaks, Understands = value.Understands, DoesNotUnderstand = value.DoesNotUnderstand,
                Signal = value.Signal
            }, evidence));

        IEnumerable<(Proposal, StudioEvidence)> Cited(JsonElement? data)
        {
            if (data is not { ValueKind: JsonValueKind.Array } array) yield break;
            foreach (var entry in array.EnumerateArray().Take(6))
            {
                Proposal? proposal;
                try { proposal = entry.Deserialize<Proposal>(JsonSerializerOptions.Web); }
                catch (JsonException) { continue; }
                if (proposal is not { Source: >= 1, Cue.Length: > 0 and <= 240 } || proposal.Source > sources.Length) continue;
                var source = sources[proposal.Source - 1];
                if (!source.Quote.Contains(proposal.Cue, StringComparison.Ordinal) ||
                    !names.Any(n => Mention(proposal.Cue, n))) continue;
                yield return (proposal, source with { Quote = proposal.Cue });
            }
        }
    }

    internal static bool Mention(string quote, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        for (int offset = 0; offset < quote.Length;)
        {
            var start = quote.IndexOf(value, offset, StringComparison.Ordinal);
            if (start < 0) return false;
            offset = start + value.Length;
            if ((start == 0 || !char.IsLetterOrDigit(quote[start-1])) &&
                (offset == quote.Length || !char.IsLetterOrDigit(quote[offset]))) return true;
        }
        return false;
    }

    internal static bool Valid(CitedCharacterDetail? item) =>
        item is { Evidence.Quote.Length: > 0 and <= 240, Value.Length: > 0 and <= 120, Label.Length: > 0 and <= 60 } &&
        !string.IsNullOrWhiteSpace(item.Label) && !item.Label.Any(char.IsControl) && !item.Value.Any(char.IsControl) &&
        Mention(item.Evidence.Quote, item.Value);

    internal static bool Valid(CitedCommunication? item) =>
        item is { Profile.IsValid: true, Evidence.Quote.Length: > 0 and <= 240 } &&
        (!item.EncounterOnly || item.Profile is { Signal:not null, Speaks:null, Understands:null, DoesNotUnderstand:null }) &&
        (item.Profile.Speaks is not [] || NoSpeech().IsMatch(item.Evidence.Quote)) &&
        (item.Profile.Understands is not [] || NoComprehension().IsMatch(item.Evidence.Quote)) &&
        (item.Profile.Speaks ?? []).Concat(item.Profile.Understands ?? []).Concat(item.Profile.DoesNotUnderstand ?? [])
            .All(lang => Mention(item.Evidence.Quote, lang)) &&
        (item.Profile.Signal is null || Mention(item.Evidence.Quote, item.Profile.Signal.TrimEnd('.', '!', '?')));

    // Taking away all speech or understanding requires an explicit limitation.
    // A species label, a silence, or inability in one named language is insufficient.
    private const RegexOptions EvidenceOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"\b(?:(?:cannot|could not|can['’]t|unable to)\s+speak(?: at all)?(?=\s*[,.;!?]|$)|(?:speak[s]?|spoke)\s+no\s+(?:spoken\s+)?languages?\b|(?:communicates?|communicated)\s+only\s+(?:by|in|through)\b|incapable of speech|nonverbal|(?:parle|parlait)\s+aucune langue|(?:peut|pouvait) pas parler(?=\s*[,.;!?]|$)|(?:habla|hablaba) ningún idioma|spricht keine Sprache)\b|不会说话|不能说话|話せない", EvidenceOptions)]
    private static partial Regex NoSpeech();
    [GeneratedRegex(@"\b(?:(?:understands?|understood)\s+no\s+(?:spoken\s+)?languages?|(?:cannot|could not|can['’]t|unable to)\s+understand\s+(?:any\s+)?(?:human |spoken )?(?:languages?|speech|words)(?=\s*[,.;!?]|$)|(?:comprend|comprenait)\s+aucune langue|(?:entiende|entendía) ningún idioma|versteht keine Sprache)\b|听不懂任何语言|言葉がわからない", EvidenceOptions)]
    private static partial Regex NoComprehension();

    private void Add(CitedCharacterDetail item)
    {
        if (details.Count < Limit && Valid(item) && !details.Contains(item)) details.Add(item);
    }

    private void Add(CitedCommunication item)
    {
        if (communication.Count < Limit && Valid(item)) communication.Add(item);
    }

    internal CastProfile Apply(CastProfile person)
    {
        if (details.Count + communication.Count == 0) return person;
        return person with
        {
            CharacterDetails = person.CharacterDetails.Concat(details)
                .DistinctBy(d => (d.Evidence.ParagraphId, d.Value)).Take(Limit).ToList(),
            Communication = person.Communication.Concat(communication)
                .DistinctBy(c => (c.Evidence, c.EncounterOnly, c.Profile.Signal,
                    c.Profile.Speaks is null ? null : string.Join('\n', c.Profile.Speaks),
                    c.Profile.Understands is null ? null : string.Join('\n', c.Profile.Understands),
                    c.Profile.DoesNotUnderstand is null ? null : string.Join('\n', c.Profile.DoesNotUnderstand))).Take(Limit).ToList()
        };
    }
}
