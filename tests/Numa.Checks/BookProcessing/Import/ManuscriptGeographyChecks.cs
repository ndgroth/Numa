using System.IO.Compression;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ManuscriptGeographyChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-manuscript-map-");
        try
        {
            var gazetteer = Path.Combine(root.FullName, "cities15000.zip");
            using (var zip = ZipFile.Open(gazetteer, ZipArchiveMode.Create))
            using (var cityRows = new StreamWriter(zip.CreateEntry("cities15000.txt").Open()))
            {
                cityRows.WriteLine("2988507\tParis\tParis\t\t48.85341\t2.3488\tP\tPPLC\tFR\t\t11\t75\t\t\t2138551\t\t42\tEurope/Paris\t2025-01-01");
                cityRows.WriteLine("2996944\tLyon\tLyon\t\t45.74846\t4.84671\tP\tPPLA\tFR\t\t84\t69\t\t\t515695\t\t173\tEurope/Paris\t2025-01-01");
            }
            var source = new ImportedBook("notebook.pdf", new string('a',64), 3, [
                new(1, "Arrival", [new("p1",1,1,"She read the notice at North Star Station in Paris, France.")]),
                new(2, "Postmark", [new("p2",2,2,"The letter mentioned Lyon, a city she had never seen.")]),
                new(3, "The café", [new("p3",3,3,"She drank coffee at the Blue Door Café in Lyon, France.")])
            ], []);
            var draft = FullBookCompiler.CreateDraft(source, new("The notebook", "A. Writer", "", []));
            const string response = """
                {"places":[{"scene":0,"cityId":2988507,"name":"North Star Station","kind":"station"},
                           {"scene":2,"cityId":2996944,"name":"Blue Door Café","kind":"café"}]}
                """;
            var provider = new Planner(response);
            var cache = Path.Combine(root.FullName, "cache");
            var mapped = await ManuscriptGeography.PrepareAsync(draft, source, provider, gazetteer, cache,
                new Progress<StudioProgress>(), CancellationToken.None);
            Check.That(mapped.Scenes[0].MapPlace is { Place.Kind: "station", Evidence.ParagraphId: "p1" } &&
                mapped.Scenes[1].MapPlace is null && mapped.Scenes[2].MapPlace?.Place.Kind == "café",
                "The map analysis accepts cited locations and leaves a place merely mentioned in a letter unmapped.");
            await ManuscriptGeography.PrepareAsync(draft, source, provider, gazetteer, cache,
                new Progress<StudioProgress>(), CancellationToken.None);
            Check.That(provider.Calls == 1, "Repeating the analysis reuses its result.");
            var rejected = await ManuscriptGeography.PrepareAsync(draft, source, new Planner(
                """{"places":[{"scene":0,"cityId":2996944,"name":"North Star Station","kind":"station"}]}"""),
                gazetteer, Path.Combine(root.FullName, "rejected"), new Progress<StudioProgress>(), CancellationToken.None);
            Check.That(rejected.Scenes.All(scene => scene.MapPlace is null), "The analyser cannot pick a city absent from the source evidence.");

            var folder = Path.Combine(root.FullName, "edition");
            EditionCompiler.Write(folder, "notebook", "1.0.0", "The notebook", "A. Writer", mapped, source, [FullBookCompiler.BaselineId]);
            var catalog = new BookCatalog(folder);
            var published = catalog.Current("notebook");
            var map = published.Guide.Geography!;
            var first = map.Place(map.At("role.source-narrator.1")!.PlaceId)!;
            Check.That(map.Places.Count == 2 && first.Point == new MapPoint(48.85341, 2.3488) &&
                !first.ShowWhenUnknown && map.Journeys.Count == 0,
                "Compilation publishes source-matched geographic coordinates and enables the map without inventing journeys or revealing later places.");
            using var providerHttp = new HttpClient(new ProviderStub());
            var (writer, menus) = ProviderStub.Services(providerHttp, false);
            var store = new MemoryStore();
            const string owner = "manuscript-map-check";
            await store.GrantBookAsync(owner, "notebook", CancellationToken.None);
            var library = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);
            var opening = await library.StartAsync("notebook", "as-source-narrator");
            Check.That(opening.Geography?.Value is { } visible && visible.Places.Single().Kind == "station" &&
                visible.Places.Single().Name == "North Star Station",
                "A regular reading of the imported book exposes only its current place on the Map tab.");
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class Planner(string response) : IStoryProvider
    {
        internal int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            using var document = JsonDocument.Parse(response);
            return Task.FromResult<JsonElement?>(document.RootElement.Clone());
        }
    }
}
