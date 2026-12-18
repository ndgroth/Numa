using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WeatherOutlookChecks
{
    internal static async Task RunAsync()
    {
        var folder = Program.Fixture("station");
        var catalog = new BookCatalog(folder);
        var edition = catalog.Current("station-at-dawn");
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var library = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("weather-check"), writer, menus);

        var start = await library.StartAsync(edition.Book.Id);
        Check.That(start.Context!.Weather == new WeatherOutlook(), "unannotated editions have no assumed forecast");

        // Simulate a database catalogue refresh, retaining the exact original
        // package and an existing save. Only the optional catalogue data varies.
        var modules = Directory.GetFiles(Path.Combine(folder, "world"), "*.json").Order(StringComparer.Ordinal)
            .Select(path => new StoredFile(Path.GetFileName(path), File.ReadAllBytes(path))).ToArray();
        var assets = edition.Assets.Select(entry =>
            new StoredAssetHash(entry.Key, SHA256.HashData(File.ReadAllBytes(entry.Value)))).ToArray();
        var record = new StoredEdition(edition.Book.Id, edition.Book.Edition,
            File.ReadAllBytes(Path.Combine(folder, "book.json")), File.ReadAllBytes(Path.Combine(folder, "world.json")),
            [], edition.Digest, modules, assets);
        void Load(string data) => catalog.Replace([record with { Metadata = Encoding.UTF8.GetBytes(data) }]);
        Check.Throws<BookValidationException>(() => Load("""{"weatherByScene":{"unknown":{"today":"rain"}}}"""),
            "a weather key must identify a real scene");
        Check.Throws<BookValidationException>(() => Load("""{"weatherByScene":{"flight-deck":{"tomorrow":"Unpublished passage"}}}"""),
            "forecasts accept only display codes");
        Check.Throws<JsonException>(() => Load("""{"weatherByScene":{"flight-deck":{"today":"rain","text":"Private"}}}"""),
            "no source quotations or editorial notes in weather data");
        Load("""
            { "weatherByScene": {
                "flight-deck": {"today":"partly-cloudy","tomorrow":"light-rain"},
                "engineer-view": {"today":"wind"},
                "docked": {"tomorrow":"snow"}
            } }
            """);
        var reloaded = await library.GetAsync(start.Id);
        Check.That(reloaded.Context!.Weather == new WeatherOutlook("partly-cloudy", "light-rain") &&
            reloaded.Revision == start.Revision && reloaded.History.SequenceEqual(start.History) &&
            reloaded.KnownFacts.SequenceEqual(start.KnownFacts) && reloaded.Choices.SequenceEqual(start.Choices),
            "weather metadata leaves previous saves, menus and story knowledge intact");
        var fork = await library.ForkAsync(start.Id, 0);
        var changed = await library.ChangeEnvironmentAsync(fork.Id, fork.Revision, "it starts raining");
        Check.That(changed.Context!.Weather == new WeatherOutlook("rain", "light-rain"),
            "active weather overrides the current icon without replacing the authored forecast");
        var restored = await library.ChangeEnvironmentAsync(fork.Id, changed.Revision, "reset environment");
        Check.That(restored.Context!.Weather == reloaded.Context.Weather, "reset restores the saved scene's outlook");
        var quiet = await library.ChangeEnvironmentAsync(fork.Id, restored.Revision, "silence");
        Check.That(quiet.Context!.Weather == reloaded.Context.Weather, "silence is not a forecast");
        var other = await library.CustomAsync(fork.Id, quiet.Revision, "Follow Chen");
        Check.That(other.Context!.Weather == new WeatherOutlook("wind"),
            "another viewpoint in the same chapter uses its own outlook");
        var later = await library.CustomAsync(start.Id, start.Revision, "wait 1440 minutes");
        Check.That(later.Context!.Weather == new WeatherOutlook("light-rain"),
            "crossing midnight promotes only a confirmed next-day forecast");
        var beyond = await library.CustomAsync(start.Id, later.Revision, "wait 1440 minutes");
        Check.That(beyond.Context!.Weather == new WeatherOutlook(),
            "forecasts do not repeat on an unrecorded day");
        var destination = await library.CustomAsync(start.Id, beyond.Revision, "Approach the station");
        Check.That(destination.Context!.Weather == new WeatherOutlook(null, "snow") &&
            (await library.GetAsync(other.Id)).Context!.Weather == new WeatherOutlook("wind") && provider.Calls == 0,
            "a new scene uses only its explicit data, with independent saves and no provider calls");
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(ReadingView view)
            {
                var result = await renderer.RenderComponentAsync<StoryWeather>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(StoryWeather.View)] = view }));
                return System.Net.WebUtility.HtmlDecode(result.ToHtmlString());
            }
            var pair = await Render(reloaded);
            Check.That(pair.Contains("data-weather-now=\"partly-cloudy\"") && pair.Contains("images/weather/partly-cloudy.svg") &&
                pair.Contains("weather-divider\">/") && pair.Contains("data-weather-tomorrow=\"light-rain\"") &&
                pair.Contains("images/weather/light-rain.svg") && pair.Contains("Light rain") && !pair.Contains(destination.SceneTitle),
                "the accessible icon pair displays no future scene title or passage");
            Check.That(!(await Render(other)).Contains("weather-divider") &&
                string.IsNullOrWhiteSpace(await Render(beyond)), "unknown forecasts add no trailing slash or invented icon");
        });
        Console.WriteLine("Passed offline weather, catalogue validation, overrides, reset and day transitions.");
    }
}
