using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LiteraryWorldChecks
{
    private const string Toll = "Only 7 vecks remained.";
    private const string Dawn = "At dawn the Guild opened the hatches.";
    private const string Later = "A secret exemption came that evening.";
    private const string Private = "PRIVATE INTERPRETATION";

    internal static async Task RunAsync()
    {
        var folder = Directory.CreateTempSubdirectory("numa-literary-world-");
        try
        {
            var filler = string.Concat(Enumerable.Repeat("Another slate rested on the sill. ", 42));
            var paragraphs = Enumerable.Range(0, 19).Select(i => new SourceParagraph($"s{i}", 1, 1, i switch
            {
                2 => $"{filler}{Toll} {filler}{Later}",
                4 => $"{Dawn} {Later}",
                _ => filler
            })).ToArray();
            var chapter = new ImportedChapter(1, "The toll", paragraphs);
            var source = new ImportedBook("Crossing.pdf", "crossing", 1, [chapter], []);
            var windows = StudioSource.Windows(source).Count();
            var literary = new LiteraryReading(1, source.Sha256, windows, windows, paragraphs.Sum(p => p.Text.Length),
            [
                new(1, new("s2", Toll), "constraint", "source", Private, [], null, 3),
                new(1, new("s4", Dawn), "institution", "source", Private, [], null, 2),
                new(1, new("s4", Later), "routine", "source", Private, [], null, 1),
                new(1, new("s4", Later), "object", "hypothesis", Private, [], null, 3)
            ])
            {
                Reviews = [new("toll", "arc", Private, new("s2", Toll), new("s4", Dawn), "change", Private)]
            };
            var excerpts = new LiteraryExcerpts(source, literary);
            var anchors = excerpts.In(chapter).ToArray();
            var focus = WorldPreparation.ProjectEvidence(source, 1, new StudioCitations([new("s4", Dawn)]),
                anchors.ToLookup(a => a.Paragraph.Id));
            Check.That(anchors.Length == 3 && focus.Single().Focus.Contains("institutions") &&
                !new LiteraryExcerpts(source, literary with { SourceHash = "another" }).In(chapter).Any(),
                "local world hints need exact source evidence through this moment and the current manuscript");
            var measures = Enumerable.Range(0, 20).Select(i => new CitedSituation($"count{i}", "Count", "supply",
                i == 0 ? new("s2", Toll) : new($"other-{i}", "Other sum"), Value: 7)).ToArray();
            var linked = excerpts.PriorSituations(measures, anchors, new StudioCitations([new("s4", Dawn)]), []).ToList();
            var before = excerpts.PriorSituations(measures, anchors, new StudioCitations([new("s4", "At dawn")]), []);
            Check.That(linked.Count == 16 && linked.Contains(measures[0]) && !before.Contains(measures[0]),
                "a reviewed link recalls a long-dormant measure only after the new passage establishes it");

            var provider = new Planner();
            var cache = folder.FullName;
            var first = new StudioEvidence("s0", "Another slate rested on the sill.");
            var setting = new SettingProfile("A morning", "The quay", ["Use the source."], [], [first]);
            var inferred = await CompleteSetting.InferAsync(provider, source, setting, cache, default, literary);
            Check.That(inferred.Evidence.Single() == new StudioEvidence("s2", Toll),
                "a limit buried in a long paragraph guides the whole-book setting");
            var draft = new StudioDraft(setting,
                [new(FullBookCompiler.BaselineId, "Narrator", [], "Reader", "", "", [first]),
                    new("pax", "Pax", [], "Clerk", "", "", [new("s4", Dawn)])],
                [new(1, 1, FullBookCompiler.BaselineId, "The toll", "Quay", first.Quote, [], [], [first], [], []),
                    new(2, 1, "pax", "Dawn", "Quay", Dawn, [], [], [new("s4", Dawn)], [],
                        [new("Wait", "The queue moved.", "", null, null, "", "")])])
                { Literary = literary, IncludesCompleteSource = true };
            var world = await WorldPreparation.EnrichAsync(draft, source, provider, cache, fallbackToSource: true);
            Check.That(world.Scenes[0].SituationEvidence?.Single().Value == 7 &&
                world.Scenes[1].Details.Single() is { Kind: "lore", Basis: "source", Description: Dawn },
                "the source limit and local institution reach the independently reviewed scenes");

            var choices = new SourceOpportunities(provider);
            var prepared = await choices.PrepareAsync(source, "The toll", "", cache, new Progress<StudioProgress>(),
                default, literary: literary);
            var reviewed = await choices.ReviewAsync(source, prepared, cache);
            Check.That(reviewed.Single() is { Anchor: "s2", ObservationAvailable: true, ReviewThrough: > 0 },
                "a source choice and its independent review use the high-value interior passage");
            provider.Enabled = false;
            var offline = await choices.PrepareAsync(source, "The toll", "", cache, new Progress<StudioProgress>(),
                default, literary: literary);
            var checkedAgain = await choices.ReviewAsync(source, offline, cache);
            Check.That(checkedAgain.SequenceEqual(reviewed) && provider.Calls == 7,
                "world, setting, choice and independent checks reuse the same analysis within normal request limits");
        }
        finally { folder.Delete(true); }
    }

    private sealed class Planner : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        public int Calls { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            Check.That(Enabled && !data.GetRawText().Contains(Private), "no private editorial notes reach the writers");
            object answer;
            if (instruction.Contains("Establish the time"))
            {
                Check.That(data.GetProperty("paragraphs").EnumerateArray().Any(p => p.GetProperty("id").GetString() == "s2"),
                    "the setting analysis includes evidence outside the first and middle paragraphs");
                answer = new SettingProfile("Morning", "Quay", ["The toll is paid in vecks."], [], [new("s2", Toll)]);
            }
            else if (instruction.Contains("NUMA_WORLD_REVIEW"))
                answer = new { accepted = true, reason = "" };
            else if (instruction.Contains("NUMA_WORLD_PREPARATION") &&
                data.GetProperty("scenes")[0].GetProperty("viewpoint").GetString() == "pax")
            {
                var scene = data.GetProperty("scenes")[0];
                Check.That(scene.GetProperty("reviewFocus").GetArrayLength() == 1 && !data.GetRawText().Contains(Later),
                    "the Guild's opening routine is visible to the clerk while the later exemption is still private");
                var lore = new { kind = "lore", name = "Guild opening", description = Dawn, basis = "source",
                    paragraph = "s4", quote = "q1" };
                answer = new { scenes = new[] { new { scene = 1, elements = new[] { lore } } } };
            }
            else if (instruction.Contains("NUMA_WORLD_PREPARATION"))
            {
                var sections = data.GetProperty("situationContext")[0].GetProperty("section");
                Check.That(sections.GetArrayLength() <= 16 && sections.EnumerateArray().Any(p =>
                    p.GetProperty("id").GetString() == "s2" && p.GetProperty("text").GetString()!.Contains(Toll)),
                    "the bounded situation request contains the exact hidden limit");
                var situation = new CitedSituation("toll", "Toll", "supply", new("s2", Toll), Value: 7, Unit: "vecks");
                answer = new { scenes = new[] { new { scene = 0, elements = Array.Empty<object>(), situations = new[] { situation } } } };
            }
            else if (instruction.Contains("NUMA_SECTION_OBSERVATION_REVIEW"))
            {
                var evidence = data.GetProperty("sections")[0].GetProperty("source").GetString()!;
                Check.That(evidence.Contains(Toll) && !evidence.Contains(Later), "review stops before the later revelation");
                answer = new { sections = new[] { new { chapter = 1, observation = true, recall = true, exploration = false } } };
            }
            else
            {
                var section = data.GetProperty("sections")[0];
                Check.That(section.GetProperty("priority")[0].GetString() == "s2" &&
                    section.GetProperty("samples").EnumerateArray().Any(p => p.GetProperty("text").GetString()!.Contains(Toll)),
                    "the discovery writer sees the exact clue inside the omitted paragraph");
                answer = new { sections = new[] { new { chapter = 1, anchor = "s2", label = "Count the vecks",
                    outcome = "Seven.", memory = Toll, recall = "Remember the toll.", ambience = "unspecified" } } };
            }
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer, JsonSerializerOptions.Web));
        }
    }
}
