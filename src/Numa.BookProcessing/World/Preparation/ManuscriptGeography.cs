using System.Security.Cryptography;
using System.Text;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static class ManuscriptGeography
{
    internal const string Credit = "Approximate city centres from GeoNames (geonames.org, CC BY 4.0).";
    private static readonly string[] Kinds = ["town", "archive", "bar", "beach", "café", "clinic", "community",
        "estate", "hotel", "landmark", "leisure", "lodging", "nightlife", "shop", "station", "university", "vista", "waterfront"];
    private const string Instructions = """
        Identify real-world settings the active viewpoint is actually in during these scenes. Each excerpt has possible cities
        from an offline gazetteer. Choose only an ID supplied for that scene. Names in dialogue, travel plans, memories outside
        the scene, comparisons and fictional places are insufficient. Omit an ambiguous city unless the setting distinguishes it.
        For a named venue within the city, copy its exact name from the excerpt and select the best supplied kind. Otherwise copy
        the quoted city name and use kind "town". Use "town" also for a generic room or unnamed building. Return at most one result
        per scene, in {"places":[{"scene":1,"cityId":123,"name":"exact phrase in excerpt","kind":"town"}]}. Omit uncertain scenes.
        """;

    private sealed record SceneCandidate(int Scene, string Location, StudioEvidence Evidence, CitedCity[] Cities);
    private sealed record MapSelection(int Scene, int CityId, string Name, string Kind);
    private sealed record MapSelections(List<MapSelection> Places);

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string gazetteerPath, string cache, IProgress<StudioProgress> progress, CancellationToken token)
    {
        CityGazetteer? gazetteer;
        try { gazetteer = await CityGazetteer.LoadAsync(gazetteerPath, token); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return draft; }
        if (gazetteer is null) return draft;

        var paragraphs = source.Chapters.SelectMany(chapter => chapter.Paragraphs.Select(paragraph =>
                (paragraph.Id, Chapter: chapter.Number, Text: EditionCompiler.NormalizeSourceText(paragraph.Text))))
            .ToDictionary(paragraph => paragraph.Id, paragraph => (paragraph.Chapter, paragraph.Text));
        var unresolved = draft.Scenes.Select((scene, index) => (Scene: scene, Index: index))
            .Where(item => item.Scene.MapPlace is null).ToArray();
        var candidates = StudioSource.Sample(unresolved, 240)
            .Select(item => FindCandidate(item.Scene, item.Index, gazetteer, paragraphs)).OfType<SceneCandidate>().ToArray();
        var batches = StudioSource.Sample(candidates, 72).Chunk(12).ToArray();
        if (batches.Length == 0) return draft;
        var scenes = draft.Scenes.ToList();
        var caller = new StudioModelCalls(provider, Directory.CreateDirectory(cache).FullName);
        for (var index = 0; index < batches.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var batch = batches[index];
            progress.Report(new("Mapping manuscript places", index, batches.Length, "Matching cited locations against GeoNames."));
            var byScene = batch.ToDictionary(candidate => candidate.Scene);
            IReadOnlyList<MapSelection> selections;
            if (!provider.Enabled)
            {
                selections = batch.Where(c => c.Cities.Length == 1 &&
                        c.Location.Equals(c.Cities[0].QuotedName, StringComparison.OrdinalIgnoreCase))
                    .Select(c => new MapSelection(c.Scene, c.Cities[0].Id, c.Cities[0].QuotedName, "town")).ToArray();
            }
            else
            {
                try
                {
                    var result = await caller.ReadAsync<MapSelections>("manuscript map locations", StoryTask.Reasoning, Instructions,
                        new { setting = draft.Setting.Place, kinds = Kinds, scenes = batch },
                        result => StudioSource.Require(result.Places.Count <= byScene.Count &&
                            result.Places.Select(place => place.Scene).Distinct().Count() == result.Places.Count,
                            "Return one result per mapped scene."),
                        token, maxTokens: 1800, singleAttempt: true);
                    selections = result.Places.Where(place => ValidSelection(place, byScene)).ToArray();
                }
                catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or AiCreditsException or ModelPaymentRequiredException)
                {
                    continue;
                }
            }

            foreach (var selection in selections)
            {
                var candidate = byScene[selection.Scene];
                var city = candidate.Cities.Single(city => city.Id == selection.CityId);
                var quote = candidate.Evidence.Quote;
                var name = selection.Kind == "town" ? city.QuotedName :
                    quote.Substring(quote.IndexOf(selection.Name, StringComparison.OrdinalIgnoreCase), selection.Name.Length);
                var id = $"geonames-{city.Id}";
                if (selection.Kind != "town")
                {
                    var key = SHA256.HashData(Encoding.UTF8.GetBytes(StudioSource.Key(name)));
                    id += "-" + Convert.ToHexStringLower(key.AsSpan(0, 10));
                }
                var mapPlace = new MapPlace(id, name, selection.Kind, gazetteer.Point(city.Id));
                scenes[selection.Scene] = scenes[selection.Scene] with { MapPlace = new(mapPlace, candidate.Evidence, city.Id) };
            }
        }
        return draft with { Scenes = scenes };
    }

    private static SceneCandidate? FindCandidate(AdaptedScene scene, int index, CityGazetteer gazetteer,
        IReadOnlyDictionary<string, (int Chapter, string Text)> paragraphs)
    {
        foreach (var evidence in scene.Evidence.Take(4))
        {
            if (!StudioSource.Short(evidence.Quote, 380) || !paragraphs.TryGetValue(evidence.ParagraphId, out var paragraph) ||
                paragraph.Chapter != scene.Chapter)
                continue;
            var start = paragraph.Text.IndexOf(evidence.Quote, StringComparison.Ordinal);
            if (start < 0) continue;
            // A citation can cover only the first sentence. Use a little more of
            // its paragraph when the reader can already see that exact text.
            var length = Math.Min(380, paragraph.Text.Length - start);
            if (char.IsHighSurrogate(paragraph.Text[start + length - 1])) length--;
            var nearby = paragraph.Text.Substring(start, length).TrimEnd();
            var excerpt = scene.Passage.Contains(nearby, StringComparison.Ordinal) ? nearby : evidence.Quote;
            var cities = gazetteer.Find(excerpt).Take(8).ToArray();
            if (cities.Length > 0) return new(index, scene.Location, evidence with { Quote = excerpt }, cities);
        }
        return null;
    }

    private static bool ValidSelection(MapSelection place, IReadOnlyDictionary<int, SceneCandidate> candidates) =>
        candidates.TryGetValue(place.Scene, out var scene) &&
        scene.Cities.Any(city => city.Id == place.CityId) && Kinds.Contains(place.Kind, StringComparer.Ordinal) &&
        StudioSource.Short(place.Name, 120) && place.Name == place.Name.Trim() && !place.Name.Any(char.IsControl) &&
        scene.Evidence.Quote.Contains(place.Name, StringComparison.OrdinalIgnoreCase);
}
