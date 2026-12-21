using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// No character names, private notes, model identifiers or arbitrary voice instructions.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReadingSpeechRequest(string Text, string? Locale = null, string? Key = null,
    string Range = "unknown", string Age = "unknown", string Delivery = "neutral", int? Register = null)
{
    // Omit an undirected take so earlier recordings keep their cache keys.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Take { get; init; }

    [JsonIgnore]
    public bool IsNarrator => Key is null;

    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Text) && Text.Length <= 280 &&
        !Text.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n')) &&
        (Key is null || Key.Length is > 0 and <= 64 && Key.All(char.IsAsciiHexDigit)) &&
        (Key != null || Register == null && Take == null) && ReadingVoice.ValidTake(Take) &&
        new ReadingVoice { Locale = Locale, Range = Range, Age = Age, Delivery = Delivery, Register = Register }.IsValid;
}
