using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Keep casting separate from manuscript style. The reader gets a bounded performance
// profile, never a quotation, private interpretation or free-form voice instruction.
internal static partial class StudioCasting
{
    internal const string Instructions = """

        For each person you may add "readingVoice":{"range":"unknown","age":"unknown","delivery":"neutral",
        "cue":"verbatim source phrase","locale":null,"accentCue":null}. Interpret the source in its own language.
        Use only the person's cited evidence at introduction (the evidence text of observation 1 for a timeline).
        Copy a short exact phrase supporting the casting in cue. Omit readingVoice if unsupported.
        Select an audible range (masculine, feminine, neutral, unknown) and age (child, teen, adult, older, unknown)
        only from clear descriptions, terms of address, pronouns or explicit ages. Prefer an actual voice description.
        Match speaking habits, dialogue rhythm and personality to neutral, calm, gentle, brisk, lively, measured or firm
        delivery. Skip transient moods, disguises and later revelations. Never guess from a name, place or nationality.
        Only when the text explicitly describes a regional accent, copy the exact accent phrase in accentCue and give
        a corresponding language-region locale for that pronunciation in the prose language. Otherwise omit both.
        """;

    private sealed record Proposal(string Cue, string? Range = null, string? Age = null, string? Delivery = null,
        string? Locale = null, string? AccentCue = null);

    internal static CitedReadingVoice? FromProposal(JsonElement? proposal, StudioEvidence source)
    {
        if (proposal is not { ValueKind: JsonValueKind.Object } data) return null;
        Proposal? suggestion;
        try { suggestion = data.Deserialize<Proposal>(JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
        if (suggestion is null || !Quoted(suggestion.Cue)) return null;
        var profile = new ReadingVoice
        {
            Range = suggestion.Range ?? "unknown", Age = suggestion.Age ?? "unknown",
            Delivery = suggestion.Delivery ?? "neutral"
        };
        if (!profile.IsValid) return null;
        if (suggestion.Locale is { } locale && locale.Contains('-') && suggestion.AccentCue is { } accent &&
            Quoted(accent) && AccentDescription().IsMatch(accent))
        {
            var accented = profile with { Locale = locale };
            if (accented.IsValid) profile = accented;
        }
        return profile == new ReadingVoice() ? null : new(profile, source);

        bool Quoted(string? phrase) => phrase is { Length: >= 2 and <= 240 } && phrase.Any(char.IsLetterOrDigit)
            && source.Quote.Contains(phrase, StringComparison.Ordinal);
    }

    // A real place name can occur verbatim without saying anything about pronunciation.
    // If the phrase lacks an explicit speech cue, retain the book's pronunciation.
    [GeneratedRegex(@"\b(?:accents?|accent[oi]|acentos?|sotaques?|akzente?|dialect[eos]*|dialett[oi]|dialekte?|brogue|drawl|акцент\p{L}*)\b|口音|訛り|なまり|方言|लहज[ाे]|لهجة", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccentDescription();

    internal static CitedReadingVoice? Local(CastProfile person)
    {
        if (person.Id == FullBookCompiler.BaselineId || person.Evidence.FirstOrDefault() is not { } source) return null;
        var profile = ReadingVoice.Infer(person.PublicDescription);
        // A paragraph may include several people. Look only at the attributed tag,
        // leaving pronouns and descriptions inside the spoken words out of the analysis.
        var text = source.Quote;
        foreach (var range in SpeechAttribution.QuotationRanges(text).Reverse())
            text = text[..range.Start] + " " + text[range.End..];
        foreach (var name in person.Aliases.Append(person.Name).OrderByDescending(n => n.Length))
        {
            var start = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (start < 0 || start > 0 && char.IsLetterOrDigit(text[start - 1])) continue;
            var end = start + name.Length;
            if (end < text.Length && char.IsLetterOrDigit(text[end])) continue;
            var tag = DeliveryTag().Match(text, end);
            if (!tag.Success) tag = InvertedTag().Match(text[..start]);
            if (!tag.Success) continue;
            // Only a descriptor adjacent to the speaker can qualify them. A named
            // listener elsewhere in the sentence must not supply the speaker's age.
            if (Descriptor().Match(text[..start]) is { Success: true } description)
            {
                var cue = ReadingVoice.Infer(description.Value);
                profile = profile with
                {
                    Range = cue.Range == "unknown" ? profile.Range : cue.Range,
                    Age = cue.Age == "unknown" ? profile.Age : cue.Age
                };
            }
            var delivery = tag.Groups["verb"].Value.ToLowerInvariant() switch
            {
                "whispered" or "whispers" or "murmured" or "murmurs" or "murmura" or "souffla" => "gentle",
                "insisted" => "firm",
                _ => tag.Groups["manner"].Value.ToLowerInvariant() switch
                {
                    "quickly" or "vivement" => "brisk",
                    "calmement" => "calm",
                    "fermement" => "firm",
                    "slowly" or "lentement" => "measured",
                    var adverb => ReadingVoice.Infer(adverb).Delivery
                }
            };
            if (delivery != "neutral") profile = profile with { Delivery = delivery };
            break;
        }
        return profile == new ReadingVoice() ? null : new(profile, source);
    }

    [GeneratedRegex(@"\G\s+(?<verb>" + SpeechAttribution.SpeechVerb + @")\b(?:\s+(?<manner>\p{L}+))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeliveryTag();

    [GeneratedRegex(@"\A[\s,:—–-]*(?<verb>" + SpeechAttribution.SpeechVerb + @")\s+\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InvertedTag();

    [GeneratedRegex(@"\b(?:(?:young|little|old|elderly|vieil|vieille|petite?)\s+)?(?:child|toddler|school(?:boy|girl|child)|boy|girl|teenager|man|woman|enfant|fille|garçon|fillette|homme|femme|adolescent[e]?|\d{1,3}[- ]years?[- ]old)\s+\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Descriptor();
}
