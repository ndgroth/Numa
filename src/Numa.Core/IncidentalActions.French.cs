using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class IncidentalActions
{
    // Match the relation before stripping articles. In particular "de" can
    // be part of an object's name, while "dans" is an explicit location.
    private const RegexOptions PhysicalCommand = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string FrenchActor = @"^(?:(?:s['’]il (?:te|vous) pla[iî]t|je(?: veux| vais| voudrais| souhaite)?|j['’]aimerais)\s+)?";
    private const string FrenchDestination = @"(?:(?:(?<personal>ma|mon|mes)|le|la|les|un|une)\s+|l['’])?";
    private const string FrenchSource = @"(?:(?:(?<worn>ma|mon|mes)|le|la|les|un|une)\s+|l['’])?";
    private const string FrenchPlaceVerbs = @"(?:poser|pose|posez|d[ée]poser|d[ée]pose|d[ée]posez|mettre|mets|mettez|ranger|range|rangez|glisser|glisse|glissez|laisser|laisse|laissez)";
    private const string Subject = @"[\p{L}\p{N}'’ -]{1,60}";

    [GeneratedRegex(FrenchActor+@"(?:prendre|prends|prenez|ramasser|ramasse|ramassez|saisir|saisis|saisissez|(?<retrieve>r[ée]cup[ée]rer|r[ée]cup[èe]re|r[ée]cup[ée]rez))\s+(?<item>.+?)(?:\s+(?<position>sur|dans|depuis)\s+"+
        FrenchSource+"(?<source>"+Subject+@"))?[.!]?$",PhysicalCommand)]
    private static partial Regex FrenchTake();

    [GeneratedRegex(FrenchActor+@"(?<retrieve>sortir|sors|sortez|retirer|retire|retirez|extraire|extrais|extrayez|r[ée]cup[ée]rer|r[ée]cup[èe]re|r[ée]cup[ée]rez)\s+(?<item>.+?)\s+(?:de\s+(?:(?:(?<worn>ma|mon|mes)|la|un|une)\s+|l['’])|du\s+|des\s+|d['’])(?<source>"+Subject+@")[.!]?$",PhysicalCommand)]
    private static partial Regex FrenchRetrieval();

    [GeneratedRegex(FrenchActor+FrenchPlaceVerbs+@"\s+(?<item>.+?)\s+dans\s+"+
        FrenchDestination+"(?<container>"+Subject+@")[.!]?$",PhysicalCommand)]
    private static partial Regex FrenchStore();

    [GeneratedRegex(FrenchActor+FrenchPlaceVerbs+@"\s+(?<item>.+?)\s+(?<preposition>sur|dans)\s+"+
        FrenchDestination+"(?<surface>"+Subject+@")[.!]?$",PhysicalCommand)]
    private static partial Regex FrenchPlace();

    [GeneratedRegex(@"^(?:(?:le|la|les|un|une|des|mon|ma|mes|ce|cette|cet|ces)\s+|l['’])",PhysicalCommand)]
    private static partial Regex FrenchArticle();

    private static string WithoutArticle(string phrase,bool french) =>
        (french ? FrenchArticle() : Article()).Replace(phrase,"").Trim();
}
