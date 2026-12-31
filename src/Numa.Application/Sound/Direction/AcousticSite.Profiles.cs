using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed partial record AcousticSite
{
    // Restrict the classifier to approved map labels and actual locations.
    // A word in dialogue, a title or a proposed route cannot place a listener.
    internal static (string Setting,string? Profile)? Classify(MapPlace place)
    {
        var type = place.Kind.ToLowerInvariant();
        var profile = ProfileFor(place.Name);
        return type switch
        {
            "ship" or "boat" or "vessel" => ("ship","ship"),
            "waterfront" or "beach" or "harbour" or "harbor" or "shore" or "coast" or "pier" =>
                ("waterfront",profile is "pier" or "harbour" or "beach" ? profile : ProfileFor(type)),
            "clinic" or "hospital" or "ward" => ("clinic","clinic"),
            "institution" when profile=="clinic" => ("clinic","clinic"),
            "library" or "archive" => ("library","library"),
            "hotel" or "inn" or "lodging" => ("inn","inn"),
            "building" or "house" or "room" or "estate" or "community" or "leisure" =>
                profile switch
                {
                    "garden" => ("garden",profile),
                    "courtyard" or "road" or "street" => ("outdoor",profile),
                    "library" => ("library",profile),
                    "bedroom" or "hall" or "kitchen" or "study" or "stair" or "corridor" or "cabin" or "blockhouse" or
                    "castle" or "manor" or "parlour" or "dining" or "pantry" or "vault" or "chapel" => ("interior",profile),
                    _ when type is "building" or "room" or "house" => ("interior",null),
                    _ => null
                },
            "shop" => ("interior","shop"),
            "bar" or "tavern" => ("interior","tavern"),
            "café" or "cafe" => ("interior","cafe"),
            "bedroom" or "hall" or "kitchen" or "study" or "stair" or "corridor" or "cabin" or "blockhouse" or
                "castle" or "manor" or "parlour" or "dining" or "pantry" or "vault" or "chapel" or "train" or
                "carriage" or "cave" => ("interior",type),
            "garden" or "orchard" => ("garden","garden"),
            "wood" or "forest" => ("outdoor","forest"),
            "marsh" or "station" or "road" or "street" or "courtyard" => ("outdoor",type),
            "landmark" when profile=="cave" => ("interior","cave"),
            "landmark" or "vista" or "camp" => ("outdoor",profile is "cliff" or "road" ? profile : null),
            _ => null
        };
    }

    internal static (string Setting,string? Profile)? Classify(string location)
    {
        if (string.IsNullOrWhiteSpace(location) || location.Length>180 || Uncertain().IsMatch(location)) return null;
        var profile = ProfileFor(location);
        return profile switch
        {
            "clinic" or "library" or "inn" or "ship" or "garden" => (profile,profile),
            "beach" or "harbour" or "pier" => ("waterfront",profile),
            "forest" or "marsh" or "road" or "street" or "courtyard" or "cliff" or "station" => ("outdoor",profile),
            "interior" or "outdoor" => (profile,null),
            null => null,
            _ => ("interior",profile)
        };
    }

    [GeneratedRegex(@"\b(?:remembered|imagined|proposed|towards?|near|opposite|outside|beyond|behind|view of|to the|on the way)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Uncertain();

    // Prefer a specific space to the building or district in its label.
    private static string? ProfileFor(string label)
    {
        string? enclosing = null;
        foreach (Match match in Spaces().Matches(label))
        {
            switch (match.Value.ToLowerInvariant())
            {
                case "hallway": case "corridor": return "corridor";
                case "stairs": case "stair": case "stairwell": case "staircase": return "stair";
                case "study": return "study";
                case "library": case "archive": case "reading room": return "library";
                case "guest room": case "bedroom": return "bedroom";
                case "dining room": return "dining";
                case "sitting room": case "living room": case "parlor": case "parlour": return "parlour";
                case "galley": case "kitchen": return "kitchen";
                case "hospital": case "clinic": case "ward": return "clinic";
                case "wharf": case "quay": case "pier": return "pier";
                case "shore": case "shoreline": case "coast": case "seaside": case "beach": return "beach";
                case "block house": case "blockhouse": return "blockhouse";
                case "woods": case "forest": return "forest";
                case "cliff": case "clifftop": return "cliff";
                case "mansion": case "manor": enclosing="manor"; break;
                case "castle": enclosing="castle"; break;
                case "room": case "interior": case "house": enclosing ??= "interior"; break;
                case "ship": case "boat": case "schooner": enclosing="ship"; break;
                case "hotel": case "inn": case "lodging": enclosing="inn"; break;
                case "harbour": case "harbor": enclosing="harbour"; break;
                case "outdoors": case "gate": case "gates": return "outdoor";
                case "café": return "cafe";
                case "bar": return "tavern";
                default: return match.Value.ToLowerInvariant();
            }
        }
        return enclosing;
    }

    [GeneratedRegex(@"\b(?:bedroom|guest room|hallway|hall|corridor|stairs?|stairwell|staircase|kitchen|galley|study|library|reading room|archive|hospital|clinic|ward|pier|wharf|quay|shoreline|shore|coast|seaside|beach|harbou?r|cabin|block ?house|woods|forest|train|carriage|street|garden|parlou?r|sitting room|living room|dining room|pantry|shop|cafe|café|bar|tavern|station|vault|chapel|courtyard|cave|marsh|cliff|clifftop|road|castle|mansion|manor|house|ship|boat|schooner|inn|hotel|lodging|room|interior|outdoors|gates?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Spaces();
}
