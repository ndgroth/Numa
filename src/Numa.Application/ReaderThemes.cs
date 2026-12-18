namespace Numa.Web.Services;

public static class ReaderThemes
{
    public const string Light = "light";
    public const string Dark = "dark";
    public const string IntimateDark = "intimate-dark";
    public const string LowLight = "low-light";
    public const string Erotic = "erotic";
    public const string DarkFemdom = "dark-femdom";
    public const string Default = Light;

    public static IReadOnlyList<string> All { get; } =
        Array.AsReadOnly(new[] { Light, Dark, IntimateDark, LowLight, Erotic, DarkFemdom });

    public static bool IsSupported(string? theme) => theme is not null && All.Contains(theme, StringComparer.Ordinal);
}
