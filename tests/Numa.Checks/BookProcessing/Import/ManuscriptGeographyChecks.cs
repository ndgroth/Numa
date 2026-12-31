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
                cityRows.WriteLine("1100001\tOakbridge\tOakbridge\t\t44.9\t3.9\tP\tPPL\tFR\t\t84\t69\t\t\t35000\t\t173\tEurope/Paris\t2025-01-01");
                cityRows.WriteLine("1100002\tOakbridge\tOakbridge\t\t51.7\t1.1\tP\tPPL\tGB\t\tENG\t\t\t\t80000\t\t173\tEurope/London\t2025-01-01");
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
            await CheckOfflineAsync(source,draft,gazetteer,cache);
            var mapped = await ManuscriptGeography.PrepareAsync(draft, source, provider, gazetteer, cache,
                new Progress<StudioProgress>(), CancellationToken.None);
            Check.That(mapped.Scenes[0].MapPlace is { Place.Kind: "station", Evidence.ParagraphId: "p1" } &&
                mapped.Scenes[1].MapPlace is null && mapped.Scenes[2].MapPlace?.Place.Kind == "café",
                "The map analysis accepts cited locations and leaves a place merely mentioned in a letter unmapped.");
            Check.That(provider.LastInput != null && !provider.LastInput.Contains("The letter mentioned") &&
                !provider.LastInput.Contains(draft.Setting.Place), "Unrelated passages and editorial setting notes stay local.");
            await ManuscriptGeography.PrepareAsync(draft, source, provider, gazetteer, cache,
                new Progress<StudioProgress>(), CancellationToken.None);
            Check.That(provider.Calls == 1, "Repeating the analysis reuses its result.");
            var rejected = await ManuscriptGeography.PrepareAsync(draft, source, new Planner(
                """{"places":[{"scene":0,"cityId":2996944,"name":"North Star Station","kind":"station"},{"scene":2,"cityId":2996944,"name":"coffee","kind":"café"}]}"""),
                gazetteer, Path.Combine(root.FullName, "rejected"), new Progress<StudioProgress>(), CancellationToken.None);
            Check.That(rejected.Scenes.All(scene => scene.MapPlace is null), "A different city or a word outside the cited venue cannot become a marker.");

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

    private static async Task CheckOfflineAsync(ImportedBook source,StudioDraft draft,string gazetteer,string cache)
    {
        var noCalls = new Planner("""{"places":[]}""");
        var progress = new Progress<StudioProgress>();
        var towns = await ManuscriptGeography.PrepareAsync(draft,source,noCalls,gazetteer,cache,progress,
            CancellationToken.None,allowProvider:false);
        Check.That(towns.Scenes[0].MapPlace?.Place is { Name:"Paris", Kind:"town", Precision:"approximate", Hierarchy:["FR"] } &&
            towns.Scenes[1].MapPlace == null && towns.Scenes[2].MapPlace?.Place.Name=="Lyon" && noCalls.Calls==0,
            "An offline venue receives only a supported city centre, without asking a model.");

        string[] unsuitable = [
            "She sent a letter to Paris.", "We came from Paris.", "She planned to travel to Lyon.",
            "“We arrived in Paris,” said the porter.", "He remembered arriving in Paris.",
            "She reached Oakbridge.", "If she arrived in Paris, she would call.",
            "The letter mentioned Lyon.", "“I remember the train. We arrived in Lyon. We left again.”",
            "We arrived in Paris Road.", "I was in Paris years ago.", "I will arrive in Paris."
        ];
        var chapters = Enumerable.Range(1,270).Select(n => new ImportedChapter(n,$"Chapter {n}",[
            new($"opening-{n}",n,n,"The bell rang."),
            new($"detail-{n}",n,n,n <= unsuitable.Length ? unsuitable[n-1] : n switch
            {
                13 => "24 July. Lyon.—It rained.",
                14 => "Elle arriva à Lyon.",
                15 => "In Paris, she waited by the door.",
                16 => "We arrived in Lyon from Paris.",
                17 => "She drank coffee at the Blue Door Café in Lyon, France.",
                _ => "The door closed. We arrived in Paris."
            })
        ])).ToArray();
        var full = source with { Chapters=chapters, PageCount=chapters.Length };
        var scenes = chapters.Select(c=>draft.Scenes[0] with
        {
            Chapter=c.Number,Order=c.Number,Location=FullBookCompiler.UnspecifiedLocation,
            Passage=string.Join("\n\n",c.Paragraphs.Select(p=>p.Text)),
            Evidence=[new(c.Paragraphs[0].Id,c.Paragraphs[0].Text)]
        }).ToList();
        var focus = scenes[^1] with {Viewpoint="observer",Passage="The bell rang.",SourceContext="We arrived in Lyon."};
        scenes.Add(focus);
        scenes.Add(focus with {Passage="We arrived in Paris.",Evidence=[new("detail-270","We arrived in Paris.")]});
        var result=await ManuscriptGeography.PrepareAsync(draft with { Scenes=scenes },full,noCalls,
            gazetteer,cache,progress,CancellationToken.None,allowProvider:true);
        Check.That(result.Scenes.Take(unsuitable.Length).All(s=>s.MapPlace==null) &&
            result.Scenes.Skip(unsuitable.Length).Take(270-unsuitable.Length).All(s=>s.MapPlace?.Evidence.ParagraphId==$"detail-{s.Chapter}") &&
            result.Scenes[15].MapPlace?.Place.Name=="Lyon" && result.Scenes[269].MapPlace?.Place.Name=="Paris" &&
            result.Scenes[^2].MapPlace==null && result.Scenes[^1].MapPlace?.Place.Name=="Paris" && noCalls.Calls==0,
            "All 270 chapters are checked locally. Dialogue, plans, origin, memories, ambiguity and off-viewpoint context cannot place a marker.");
    }

    private sealed class Planner(string response) : IStoryProvider
    {
        internal int Calls { get; private set; }
        internal string? LastInput { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastInput=JsonSerializer.Serialize(input);
            using var document = JsonDocument.Parse(response);
            return Task.FromResult<JsonElement?>(document.RootElement.Clone());
        }
    }
}
