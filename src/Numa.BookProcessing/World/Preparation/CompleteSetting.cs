using Numa.Web.Services;

namespace Numa.BookStudio;

internal static class CompleteSetting
{
    // One source-wide setting assessment also works when an author uploads an
    // unfamiliar novel without a research folder or a period description.
    public static async Task<SettingProfile> InferAsync(IStoryProvider provider, ImportedBook source, SettingProfile fallback,
        string cache, CancellationToken token, LiteraryReading? literary = null)
    {
        if (!provider.Enabled || source.Chapters.Count == 0) return fallback;
        var sections=StudioSource.Sample(source.Chapters,24);
        var slices=sections.SelectMany(c=>c.Paragraphs.Count==0 ? Array.Empty<SourceParagraph>() :
                new[]{c.Paragraphs[0],c.Paragraphs[c.Paragraphs.Count/2]}).DistinctBy(p=>p.Id)
            .Select(p=>new SourceSlice(p.Id,p.Text[..Math.Min(380,p.Text.Length)])).ToArray();
        var excerpts = new LiteraryExcerpts(source, literary);
        var world = new List<LiteraryExcerpts.Anchor>();
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            world.AddRange(LiteraryExcerpts.World(excerpts.In(chapter), 2).OrderBy(a => a.Order));
        }
        var directions = "";
        if (world.Count > 0)
        {
            // Balance different kinds of evidence with coverage across the book's eras.
            var selected = LiteraryExcerpts.World(world, 5).Concat(StudioSource.Sample(world, 27))
                .Select(anchor => anchor.Excerpt(300)).Concat(slices).DistinctBy(s => s.Id).Take(44).ToDictionary(s => s.Id);
            sections = source.Chapters.Where(c => c.Paragraphs.Any(p => selected.ContainsKey(p.Id))).ToArray();
            slices = sections.SelectMany(c => c.Paragraphs).Where(p => selected.ContainsKey(p.Id))
                .Select(p => selected[p.Id]).ToArray();
            directions = """

                These paragraphs include evidence for how places, institutions, routines, possessions and limits evolve.
                Use constraints to distinguish enduring rules from local customs and temporary conditions.
                Give guidance for exploring beyond the route only as supported by those rules. Keep private identities,
                individual outcomes, plot developments, secrets and future knowledge out of shared setting instructions.
                """;
        }
        var citations=new StudioCitations(slices);
        object Input() => new { sections = sections.Select(c => c.Title), paragraphs = citations.Paragraphs };
        // The serialized byte cost of non-Latin scripts can be six times their UTF-16 length.
        while (slices.Length > 2 && System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Input()).Length > 88 * 1024)
        {
            slices = StudioSource.Sample(slices, Math.Max(2, slices.Length * 3 / 4));
            citations = new StudioCitations(slices);
        }
        var caller=new StudioModelCalls(provider,Directory.CreateDirectory(cache).FullName);
        try
        {
            return await caller.ReadAsync<SettingProfile>("whole-book setting",StoryTask.Reasoning,"""
                Establish the time, geography and material culture for a playable edition from the supplied manuscript samples.
                Use the original language. Respect chronology across parts, flashbacks and frame stories. State uncertainty.
                Give practical constraints for clothing, transport, communications, ordinary props and social conventions.
                Only exclude items that are anachronistic throughout this book. Do not prohibit a canonical object.
                Return one JSON object with period, place, constraints (1-8 short strings), excludedTerms (0-30 nouns),
                evidence (1-6 objects with paragraphId and quote copied from a q-reference in that paragraph).
                """ + directions,Input(),value=>
            {
                StudioSource.Require(StudioSource.Short(value.Period,270) && StudioSource.Short(value.Place,260) &&
                    value.Constraints is {Count:>0 and <=8} && value.Constraints.All(x=>StudioSource.Short(x,270)) &&
                    value.ExcludedTerms is {Count:<=30} && value.ExcludedTerms.All(x=>StudioSource.Short(x,60)), "Invalid whole-book setting.");
                citations.ResolveList(value.Evidence);
            },token);
        }
        catch(InvalidDataException){return fallback;}
        catch(InvalidOperationException){return fallback;}
    }
}
