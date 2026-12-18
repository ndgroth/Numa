using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// These public icon codes are authored for the day a scene opens. Only the
// author can establish that the next dated passage really is the next day.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WeatherOutlook(string? Today = null, string? Tomorrow = null)
{
    internal static readonly WeatherOutlook Unknown = new();

    public static string? DisplayName(string? code) => code switch
    {
        "clear" => "Clear",
        "clear-night" => "Clear night",
        "starry-night" => "Starry night",
        "partly-cloudy" => "Partly cloudy",
        "partly-cloudy-night" => "Partly cloudy night",
        "mostly-cloudy" => "Mostly cloudy",
        "cloudy" => "Cloudy",
        "light-rain" => "Light rain",
        "rain" => "Rain",
        "sunshowers" => "Sunshowers",
        "storm" => "Thunderstorms",
        "lightning" => "Lightning",
        "wind" => "Windy",
        "windy-clouds" => "Clouds and wind",
        "windy-rain" => "Wind and rain",
        "fog" => "Fog",
        "mist" => "Mist",
        "snow" => "Snow",
        "sleet" => "Sleet",
        "hail" => "Hail",
        _ => null
    };

    private static bool Known(string? code) => DisplayName(code) != null;

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, WeatherOutlook>? entries)
    {
        if (entries is null) return;
        if (entries.Count > book.Scenes.Count)
            throw new BookValidationException("Supply at most one weather outlook per scene.");
        foreach (var (id, outlook) in entries)
        {
            if (book.FindScene(id) is not { } scene || PovChoices.IsPicker(book, scene) ||
                outlook is null or { Today: null, Tomorrow: null } ||
                outlook.Today is not null && !Known(outlook.Today) ||
                outlook.Tomorrow is not null && !Known(outlook.Tomorrow))
                throw new BookValidationException($"Weather for {id} needs a playable scene and known weather codes.");
        }
    }

    internal static WeatherOutlook At(PublishedBook edition, Scene scene, SavedRun reading, int elapsedDays)
    {
        if (PovChoices.IsPicker(edition.Book, scene)) return Unknown;
        // A side scene can be in an entirely different place. Do not copy
        // weather from the interrupted scene or inspect an unchosen route.
        var source = reading.Moments[^1].Detour is null
            ? edition.Metadata.WeatherByScene?.GetValueOrDefault(scene.Id) : null;
        var outlook = elapsedDays switch
        {
            0 when source != null => source,
            1 when source?.Tomorrow is { } next => new WeatherOutlook(next),
            _ => Unknown
        };
        // Darkness or a change to the soundscape does not establish weather.
        // A reader's active condition affects now, never tomorrow's forecast.
        return reading.State.Environment is { IsValid: true } condition && Known(condition.Kind)
            ? outlook with { Today = condition.Kind }
            : outlook;
    }
}
