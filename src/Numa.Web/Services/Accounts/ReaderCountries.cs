namespace Numa.Web.Services;

internal static class ReaderCountries
{
    public static IReadOnlyList<(string Code, string Name)> All { get; } =
        "AD AL AM AT AZ BA BE BG BY CH CY CZ DE DK EE ES FI FR GB GE GR HR HU IE IS IT LI LT LU LV MC MD ME MK MT NL NO PL PT RO RS RU SE SI SK SM TR UA US VA XK"
            .Split(' ')
            .Select(code => (Code: code, Name: code == "XK" ? "Kosovo" : new System.Globalization.RegionInfo(code).EnglishName))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
}
