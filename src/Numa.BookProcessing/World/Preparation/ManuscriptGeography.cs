using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class ManuscriptGeography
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

    private sealed record SceneCandidate(int Scene, StudioEvidence Evidence, CitedCity[] Cities, string? Venue);
    private sealed record MapSelection(int Scene, int CityId, string Name, string Kind);
    private sealed record MapSelections(List<MapSelection> Places);

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string gazetteerPath, string cache, IProgress<StudioProgress> progress, CancellationToken token,
        bool allowProvider=true)
    {
        CityGazetteer? gazetteer;
        try { gazetteer = await CityGazetteer.LoadAsync(gazetteerPath, token); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return draft; }
        if (gazetteer is null) return draft;

        var chapters = source.Chapters.ToDictionary(c => c.Number);
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs.Select(p => (c.Number, Paragraph: p)))
            .ToDictionary(p => p.Paragraph.Id, StringComparer.Ordinal);
        var actors = draft.Cast.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var castNames = draft.Cast.SelectMany(c => c.Aliases.Prepend(c.Name)).ToHashSet(StringComparer.Ordinal);
        // Check every viewpoint locally. Only uncertain matches compete for
        // the existing six optional provider calls per preparation.
        var candidates = new List<SceneCandidate>();
        var scenes = draft.Scenes.ToList();
        foreach (var (index, scene) in draft.Scenes.Index())
        {
            token.ThrowIfCancellationRequested();
            if (scene.MapPlace != null || !chapters.TryGetValue(scene.Chapter, out var chapter)) continue;
            var complete = draft.IncludesCompleteSource && scene.Viewpoint == FullBookCompiler.BaselineId &&
                scene.Passage == string.Join("\n\n", chapter.Paragraphs.Select(p => p.Text));
            var cited = scene.Evidence.Where(e => paragraphs.TryGetValue(e.ParagraphId, out var p) &&
                p.Number == scene.Chapter && StudioSource.Short(e.Quote, 380)).ToLookup(e => e.ParagraphId);
            // The complete-book route carries the whole published chapter, but
            // its normal scene citation covers only the opening sentence.
            var eligible = complete ? chapter.Paragraphs : cited.Select(g => paragraphs[g.Key].Paragraph);
            foreach (var paragraph in eligible)
            {
                token.ThrowIfCancellationRequested();
                var match = Locate(scene, paragraph, cited[paragraph.Id], complete, castNames,
                    actors.GetValueOrDefault(scene.Viewpoint), gazetteer, token);
                if (match == null) continue;
                var (evidence, city, venue) = match.Value;
                var found = new SceneCandidate(index, evidence, [city], venue);
                if (venue != null && allowProvider && provider.Enabled) candidates.Add(found);
                else Assign(found, new(index, city.Id, city.QuotedName, "town"));
                break;
            }
        }
        var requests = StudioSource.Sample(candidates, 72);
        if (requests.Length == 0) return draft with { Scenes=scenes };
        var submitted = requests.Select(c => c.Scene).ToHashSet();
        foreach (var candidate in candidates.Where(c => !submitted.Contains(c.Scene)))
        {
            var city = candidate.Cities.Single();
            Assign(candidate, new(candidate.Scene, city.Id, city.QuotedName, "town"));
        }
        var batches = requests.Chunk(12).ToArray();
        var caller = new StudioModelCalls(provider, Directory.CreateDirectory(cache).FullName);
        for (var index = 0; index < batches.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var batch = batches[index];
            progress.Report(new("Mapping manuscript places", index, batches.Length, "Matching cited locations against GeoNames."));
            var byScene = batch.ToDictionary(candidate => candidate.Scene);
            IReadOnlyList<MapSelection> selections;
            try
            {
                var result = await caller.ReadAsync<MapSelections>("manuscript map locations", StoryTask.Reasoning, Instructions,
                    new { kinds = Kinds, scenes = batch },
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

            foreach (var selection in selections) Assign(byScene[selection.Scene],selection);
        }
        return draft with { Scenes = scenes };

        void Assign(SceneCandidate candidate,MapSelection selection)
        {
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
            var mapPlace = new MapPlace(id, name, selection.Kind, gazetteer.Point(city.Id))
            {
                Precision="approximate",
                Hierarchy=selection.Kind=="town" ? [city.Country] : [city.Country,city.Name]
            };
            scenes[selection.Scene] = scenes[selection.Scene] with { MapPlace = new(mapPlace, candidate.Evidence, city.Id) };
        }
    }

    // Require a physical arrival or presence in this sentence. A destination,
    // quoted address, memory or conditional cannot establish the viewpoint.
    private const string Name = @"\p{Lu}[\p{L}\p{M}’'-]*(?: \p{Lu}[\p{L}\p{M}’'-]*){0,3}";
    private const string Actor = @"(?<actor>" + Name + "|we|she|he|they|je|nous|il|elle|ils|elles)";
    private const string City = @"(?<city>" + Name + ")";

    [GeneratedRegex(@"^(?:" + Actor + @" (?:" +
        @"(?:arrived|arrives?|stood|stands?|stayed|stays?|waited|waits?|stopped|stops?|sat|sits?|worked|remained|am|is|are|was|were) (?:in|at)|" +
        @"entered|enters?|reached|reaches|reach|(?:walked|drove|stepped|came) into|" +
        @"(?:suis|sommes|sont|est) (?:arrivé[es]* )?à|arriv(?:a|èrent|e|ent) à|" +
        @"(?:read|ate|drank|stood|sat|waited|stayed|slept|worked|arrived) (?:[\p{L}’'-]+ ){0,6}(?:at|inside) (?:the )?(?<venue>" +
        Name + @") in) " + City + @"(?=$|[.,;!—]| from | by | at | on | and )|(?:In|At|À) " + City + @", " + Actor +
        @" (?:sat|stood|waited|stopped|walked|attendait|entra)\b)", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Presence();

    [GeneratedRegex(@"\b(?:never|not|once|ago|formerly|previously|yesterday|if|unless|dream|memory|imagined|pretended|recalled|supposed|planned|remembered|fictional|pas|jamais|autrefois)\b|[?]|n['’]t\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Indirect();

    [GeneratedRegex(@"^(?:[0-3]?\d (?:January|February|March|April|May|June|July|August|September|October|November|December)\. )" +
        City + @"\.—", RegexOptions.CultureInvariant, 100)]
    private static partial Regex JournalHeading();

    private static (StudioEvidence Evidence, CitedCity City, string? Venue)? Locate(AdaptedScene scene,
        SourceParagraph paragraph, IEnumerable<StudioEvidence> citations, bool complete, IReadOnlySet<string> castNames,
        CastProfile? actor, CityGazetteer gazetteer, CancellationToken token)
    {
        var visible = SceneEvidenceIndex.Narration(paragraph.Text, 0, paragraph.Text.Length);
        // A dated journal entry can declare a location without an arrival
        // verb. Reject mere postal addresses and undated headings.
        if (complete && JournalHeading().Match(visible) is { Success:true } heading &&
            heading.Length is >=8 and <=380 && Unique(scene.Passage,heading.Value) &&
            Find(heading.Groups["city"].Value) is { } dateline)
            return (new(paragraph.Id, heading.Value), dateline, null);
        foreach (var raw in FullBookCompiler.Sentences(paragraph.Text))
        {
            token.ThrowIfCancellationRequested();
            var line = raw.Trim();
            if (line.Length > 380 || line.Length < 8 && line != scene.Passage || line.Any(char.IsControl) ||
                Indirect().IsMatch(line)) continue;
            var location = Presence().Match(line);
            var name = location.Success ? location.Groups["city"].Value : scene.Location;
            if (!location.Success && line.TrimEnd('.') != name) continue;
            if (location.Success)
            {
                var subject = location.Groups["actor"].Value;
                var present = subject.ToLowerInvariant() switch
                {
                    "i" or "we" or "je" or "nous" => true,
                    "she" or "he" or "they" or "il" or "elle" or "ils" or "elles" => complete,
                    _ => complete ? castNames.Contains(subject) :
                        actor?.Name == subject || actor?.Aliases.Contains(subject, StringComparer.Ordinal) == true
                };
                if (!present) continue;
            }
            if (!visible.Contains(line, StringComparison.Ordinal)) continue;
            var cited = citations.Any(e => line.Contains(e.Quote, StringComparison.Ordinal) ||
                e.Quote.Contains(line, StringComparison.Ordinal) && paragraph.Text.Contains(e.Quote, StringComparison.Ordinal));
            if (!complete && !cited) continue;
            if (Find(name) is not { } city || !Unique(scene.Passage,line)) continue;
            // A provider may classify a venue only on the originally cited
            // material. Searching additional paragraphs remains entirely local.
            var venue = location.Groups["venue"];
            return (new(paragraph.Id, line), city, cited && venue is { Success: true, Length: <= 120 } ? venue.Value : null);
        }
        return null;

        CitedCity? Find(string name) =>
            gazetteer.Find(name).Where(c => c.QuotedName == name).Take(2).ToArray() is [var city] ? city : null;

        static bool Unique(string passage, string quote)
        {
            var at = passage.IndexOf(quote, StringComparison.Ordinal);
            return at >= 0 && at == passage.LastIndexOf(quote, StringComparison.Ordinal);
        }
    }

    private static bool ValidSelection(MapSelection place, IReadOnlyDictionary<int, SceneCandidate> candidates) =>
        candidates.TryGetValue(place.Scene, out var scene) &&
        scene.Cities is [var city] && city.Id == place.CityId && Kinds.Contains(place.Kind, StringComparer.Ordinal) &&
        StudioSource.Short(place.Name, 120) && place.Name == place.Name.Trim() && !place.Name.Any(char.IsControl) &&
        place.Name.Equals(place.Kind == "town" ? city.QuotedName : scene.Venue, StringComparison.OrdinalIgnoreCase);
}
