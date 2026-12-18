using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed record VoiceChange(int Chapter, int Register);

// Performance directions are independent of any speech engine's voice catalogue.
public sealed partial record ReadingVoice
{
    public string Range { get; init; } = "unknown";
    public string Age { get; init; } = "unknown";
    public string? Locale { get; init; }
    public string Delivery { get; init; } = "neutral";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Casting { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Register { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<VoiceChange>? Changes { get; init; }

    // Keep an actor's identity fixed. Only the register at the recorded
    // chapter goes to the player. A later change must never affect a replay.
    public int? RegisterAt(int chapter) => Changes?.LastOrDefault(c => c.Chapter <= chapter)?.Register ?? Register;

    private bool ValidChanges()
    {
        if (Changes is null) return true;
        if (Changes.Count is 0 or > 128 || Register is null) return false;
        int previous = 0;
        foreach (var change in Changes)
        {
            if (change is null || change.Chapter <= previous || change.Register is < 0 or > 100) return false;
            previous = change.Chapter;
        }
        return true;
    }

    [JsonIgnore]
    public bool IsValid => Range is "unknown" or "neutral" or "masculine" or "feminine" &&
        Age is "unknown" or "child" or "teen" or "adult" or "older" &&
        ValidDelivery(Delivery) && (Casting is null or >= 1 and <= 65535) &&
        (Register is null or >= 0 and <= 100) && ValidChanges() &&
        (Locale is null || LocaleTag().IsMatch(Locale));

    public static bool ValidDelivery(string? value) => value is "neutral" or "calm" or "gentle" or "brisk" or
        "lively" or "measured" or "firm" or "whisper" or "hesitate" or "shout" or "strain" or "interrupt" or "overlap" or "indirect" or
        "embarrassed" or "angry" or "exhausted" or "authoritative";

    public static bool ValidTake(int? take) => take is null or >= 1 and <= 4;

    [GeneratedRegex(@"\A[a-zA-Z]{2,3}(?:-[a-zA-Z]{4})?(?:-[a-zA-Z]{2}|-[0-9]{3})?\z")]
    private static partial Regex LocaleTag();

    // A conservative fallback for a short, single-person description. Do not
    // classify names or equate birthplace, nationality or occupation with accent.
    public static ReadingVoice Infer(string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return new();
        var text = description[..Math.Min(description.Length, 1200)].ToLowerInvariant();
        var subject = SubjectEnd().Split(text, 2)[0];
        var masculine = Masculine().IsMatch(subject) || He().IsMatch(text) || MasculineTitle().IsMatch(subject);
        var feminine = Feminine().IsMatch(subject) || She().IsMatch(text) || FeminineTitle().IsMatch(subject);
        var years = Years().Match(subject);
        var age = years.Success && int.TryParse(years.Groups[1].Value, out var number)
            ? number switch { < 13 => "child", < 18 => "teen", < 65 => "adult", _ => "older" }
            : Teen().IsMatch(subject) ? "teen" : Child().IsMatch(subject) ? "child"
            : Older().IsMatch(subject) ? "older" : Adult().IsMatch(subject) ? "adult" : "unknown";
        return new()
        {
            Range = Neutral().IsMatch(text) ? "neutral" : masculine == feminine ? "unknown" :
                masculine ? "masculine" : "feminine",
            Age = age,
            Delivery = DeliveryCue().Match(text).Value switch
            {
                "calm" or "calme" or "calmly" => "calm",
                "soft-spoken" or "softly" or "gentle" or "gently" or "doucement" => "gentle",
                "brisk" or "briskly" or "rapidement" => "brisk",
                "lively" or "animated" or "enjoué" or "enjouée" => "lively",
                "measured" or "deliberate" or "posée" or "posé" => "measured",
                "firm" or "firmly" or "ferme" => "firm",
                _ => "neutral"
            }
        };
    }

    [GeneratedRegex(@"[.,;:!?]|\b(?:with|beside|whose|who|for|from|meets|sees|helps|receives|to|avec|qui|pour)\b")]
    private static partial Regex SubjectEnd();
    [GeneratedRegex(@"(?:^(?:(?:the|a|an)\s+)?|\bnamed\s+)(?:mr|sir|prince|king|monsieur)\b")]
    private static partial Regex MasculineTitle();
    [GeneratedRegex(@"(?:^(?:(?:the|a|an)\s+)?|\bnamed\s+)(?:mrs|ms|miss|princess|queen|madame|hostess)\b")]
    private static partial Regex FeminineTitle();
    [GeneratedRegex(@"\b(?:masculine|male|man|boy|schoolboy|gentleman|son|brother|uncle|grandfather|homme|garçon)\b")]
    private static partial Regex Masculine();
    [GeneratedRegex(@"\b(?:feminine|female|woman|girl|schoolgirl|lady|daughter|sister|aunt|grandmother|femme|fille|fillette)\b")]
    private static partial Regex Feminine();
    [GeneratedRegex(@"(?:^|[.!?]\s+)(?:he|il)\b")]
    private static partial Regex He();
    [GeneratedRegex(@"(?:^|[.!?]\s+)(?:she|elle)\b")]
    private static partial Regex She();
    [GeneratedRegex(@"\b(?:androgynous|gender[- ]neutral|androgyn[e]?)\b")]
    private static partial Regex Neutral();
    [GeneratedRegex(@"\b(\d{1,3})(?:[- ]years?[- ]old| ans)\b")]
    private static partial Regex Years();
    [GeneratedRegex(@"\b(?:teen|teenager|teenage|adolescent|adolescente)\b")]
    private static partial Regex Teen();
    [GeneratedRegex(@"\b(?:child|schoolchild|boy|girl|schoolboy|schoolgirl|toddler|enfant|garçon|fillette|petite fille)\b")]
    private static partial Regex Child();
    [GeneratedRegex(@"\b(?:elderly|older adult|old man|old woman|âgé|âgée|vieil homme|vieille femme)\b")]
    private static partial Regex Older();
    [GeneratedRegex(@"\b(?:adult|woman|man|adulte|femme|homme)\b")]
    private static partial Regex Adult();
    [GeneratedRegex(@"\b(?:calm|calme|calmly|soft-spoken|softly|gentle|gently|doucement|brisk|briskly|rapidement|lively|animated|enjouée?|measured|deliberate|posée?|firm|firmly|ferme)\b")]
    private static partial Regex DeliveryCue();
}
