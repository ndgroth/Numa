using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ThreadPlaytestChecks
{
    internal static async Task RunAsync()
    {
        const string early = "The tollkeeper stamped a tiny heron on the copper tally.";
        const string marker = "A carving marked the road.";
        const string late = marker + " Only tallies with a heron could pass the eastern gate.";
        var source = new ImportedBook("Crossing.pdf", "crossing", 54, Enumerable.Range(1, 54).Select(n =>
            new ImportedChapter(n, $"Journey {n}", [new($"p{n}", n, n, n switch
            {
                1 => early, 54 => late, _ => $"The oars swept back and forth at mile {n}."
            })])).ToArray(), []);
        StudioEvidence first = new("p1", early), last = new("p54", late);
        var connection = new ThreadConnection(first.ParagraphId, last.ParagraphId,
            new("Study the tally", ["Check the heron stamp"], "The heron stood on one leg."),
            new("Compare the emblem", ["Inspect the gate seal"], "The gate bore the same bird."))
        {
            Alternative = new(new("Feel the grooves", ["Trace the grooves"], "Two ridges ran along the edge."),
                new("Find the matching ridges", ["Check the raised edge"], "Two raised lines ran around the heron."))
        };
        var thread = new ManuscriptThread("tally", "admission", "The price of entry",
            [new(1, "The tally gets its stamp.", first), new(54, "The gate requires the stamp.", last)])
        { Connection = connection };
        var windows = StudioSource.Windows(source).Count();
        var notes = new LiteraryReading(1, source.Sha256, windows, windows,
            source.Chapters.SelectMany(c => c.Paragraphs).Sum(p => (long)p.Text.Length),
            [new(1, first, "object", "source", "A token was stamped.", [], null, 2),
             new(54, last, "constraint", "source", "The token controls admission.", [], null, 3)])
        {
            Reviews = [new(thread.Id, "accept", "The reader can compare both marks.", first, last,
                "consequence", "The earlier stamp qualifies for entry.")]
        };
        var draft = FullBookCompiler.CreateDraft(source, new("Crossing", "Author", "", []) { Threads = [thread] })
            with { Literary = notes };
        var start = draft.Scenes.FindIndex(s => s.Viewpoint == FullBookCompiler.BaselineId && s.Chapter == 1);
        draft.Scenes[start] = draft.Scenes[start] with
        {
            Exploration = new(new("Study the tally", ["Look over the tally"], "Its edges had turned green."),
                new("Check the patina", ["Look at the green marks"], "A fleck came away."))
        };
        var directory = Directory.CreateTempSubdirectory("numa-thread-trial-");
        try
        {
            EditionCompiler.Write(directory.FullName, "crossing", "1.0", "Crossing", "Author", draft, source,
                [FullBookCompiler.BaselineId]);
            var package = StoryPackage.Load(directory.FullName);
            var chapter = package.Book.Scenes.Single(s => s.ViewpointId == FullBookCompiler.BaselineId && s.Chapter == 1);
            var available = chapter.Actions;
            Check.That(StoryEngine.MatchAction(available, "Study the tally") ==
                available.Single(a => a.Passage == "Its edges had turned green.").Id &&
                StoryEngine.MatchAction(available, "Check the heron stamp") ==
                available.Single(a => a.Passage == connection.Opening.Passage).Id &&
                connection.Opening.Label == "Study the tally", "Collision repair protects existing commands and source drafts.");
            // Studio binds chapter discoveries after compilation. A marker lives
            // in a separate segment whereas a section-end command shares a menu.
            ChapterOpportunity discovery = new(54, "p54", "Compare the emblem", "The mark was worn.",
                "The carving had faded.", "The faded mark came back to mind.", "unspecified", true)
            {
                RecallAvailable = false, InterventionQuote = marker, OfferIntervention = true,
                Exploration = new(new("Find the matching ridges", ["Examine the carving"], "The carving faced east."),
                    new("Check the post", ["Inspect the post"], "The base was soft."))
            };
            string BoundLabel(StoryPackage edition, PreparedTurn turn) => edition.Book.Scenes
                .Single(s => s.ViewpointId == FullBookCompiler.BaselineId && s.Chapter == 54 && !s.Ending)
                .Actions.Single(a => a.Passage == turn.Passage).Label;
            SourceOpportunities.Bind(directory.FullName, source, [discovery], draft);
            Check.That(BoundLabel(StoryPackage.Load(directory.FullName), connection.Followup) == connection.Followup.Label,
                "A command at an earlier marker does not shadow a later thread.");
            discovery = discovery with { OfferIntervention = false };
            SourceOpportunities.Bind(directory.FullName, source, [discovery], draft);
            var rebound = StoryPackage.Load(directory.FullName);
            SourceOpportunities.Bind(directory.FullName, source, [discovery], draft);
            package = StoryPackage.Load(directory.FullName);
            Check.That(package.BookDigest.Span.SequenceEqual(rebound.BookDigest.Span) &&
                BoundLabel(package, connection.Followup) == connection.Followup.Aliases.Single() &&
                BoundLabel(package, connection.Alternative!.Followup) == connection.Alternative!.Followup.Aliases.Single(),
                "Rebinding deterministically separates story choices from both local and rule discoveries.");
            var report = await EditionPlaytest.RunAsync(package, draft, source: source);
            Check.That(report.Literary is { Version: 1, CitedObservations: 2, ReviewedWindows: 54, ReviewedChoices: 1 },
                "The personal import summary separates reviewed evidence from exercised paths.");
            var result = report.ThreadDecisions ?? throw new InvalidDataException("Missing thread trials.");
            Check.That(result is { Version: 1, ProposedConnections: 1, UnboundConnections: 0, CompiledPaths: 2, Trials.Count: 2 }
                && result.Trials.All(t => t is { StartChapter: 1, EndChapter: 54, SharedSteps: 53, Result: "verified" })
                && result.Trials.Count(t => t.Alternative) == 1 && result.Trials.All(t => t.WordingRepaired),
                $"Pursued, alternative and skipped histories must remain distinct after reload. {JsonSerializer.Serialize(result)}");
            var data = JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
            Check.That(!data.Contains(connection.Opening.Passage) && !data.Contains(notes.Reviews[0].Reason) &&
                JsonSerializer.Deserialize<ThreadPlaytestReport>(data, JsonSerializerOptions.Web)!.Trials.SequenceEqual(result.Trials),
                "Saved trial results contain no source prose, hidden findings or outcome text.");
            var unavailable = new ThreadPlaytest(package, draft with { Threads = [thread with { Id = "missing" }] });
            Check.That(await unavailable.RunAsync(default) is { CompiledPaths: 0, UnboundConnections: 1, Trials.Count: 0 },
                "An unbound suggestion is not played coverage.");
            var unvisited = new ThreadPlaytest(package, draft);
            Check.That((await unvisited.RunAsync(default))!.Trials.All(t => t.Result == "not-reached"),
                "The simulator cannot grant access to a scene it never entered.");
            await Check.ThrowsAsync<OperationCanceledException>(() => unvisited.RunAsync(new CancellationToken(true)),
                "Autonomous comparison honours cancellation.");
            Check.That(await new ThreadPlaytest(package, draft with { Threads = [] }).RunAsync(default) == null,
                "Older editions need no extra report.");
        }
        finally { directory.Delete(true); }
    }
}
