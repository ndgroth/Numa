using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;
using Opinion = Numa.BookStudio.NarrativeConnections.Opinion;

namespace Numa.Checks;

internal static class NarrativeConnectionChecks
{
    private const string First = "Mira rang the bronze bell to call Enid.";
    private const string Last = "Because the bronze bell summoned her, Enid came to help Mira.";
    private static readonly ImportedBook Source = new("Bell.md", "bell", 2,
        [new(1, "Call", [new("ring", 1, 1, First)]), new(2, "Response", [new("arrival", 2, 2, Last)])], []);
    private static readonly LiteraryReading Reading = new(1, Source.Sha256, 2, 2, First.Length + Last.Length, []);
    private static readonly Opinion Proposal = new(1, "cause", "forward", "depicted", "Enid", "Mira",
        "The summons explains why Enid came.");
    private static readonly Opinion Confirmation = Proposal with { Reason = "The later account explicitly names the bell." };

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-connections-");
        try
        {
            Task<ConnectionStudy?> Read(string folder, IStoryProvider provider, CancellationToken token = default) =>
                NarrativeConnections.ReadAsync(Source, Reading, [
                    new("a", "Mira", [], "", "", "", []), new("b", "Enid", [], "", "", "", [])],
                    provider, Path.Combine(temp.FullName, folder), "standard", null, token);

            var author = new Reader(false, Proposal);
            var critic = new Reader(true, Confirmation);
            var models = new EditorialModels(author, critic);
            await Check.ThrowsAsync<OperationCanceledException>(() => Read("pair", models, new(true)),
                "A cancelled import cannot ask either reader for an opinion.");
            Check.That(author.Calls == 0 && critic.Calls == 0, "Cancellation precedes dispatch.");

            // Interrupt after the first response has been saved. Resume with
            // no writer available, then reopen with neither reader available.
            using var stop = new CancellationTokenSource();
            var interrupt = new Reader(true, Confirmation) { Interrupt = stop };
            await Check.ThrowsAsync<OperationCanceledException>(() =>
                Read("pair", new EditorialModels(author, interrupt), stop.Token), "A critic can be interrupted.");
            Check.That(author.Calls == 1 && interrupt.Calls == 1, "The interruption followed the first checkpoint.");
            ConnectionStudy study;
            using (new ImportMeasurement())
            {
                study = await Read("pair", new EditorialModels(StudioModelCalls.CacheOnly, critic))
                    ?? throw new InvalidDataException("A repeated bell must supply a source pair.");
                Check.That(critic.Calls == 1 && ImportMeasurement.Snapshot() is { ModelAttempts: 1, Reused: 1 },
                    "Only the interrupted review is repeated.");
            }
            Check.That(study is { Selected: 1, Failed: 0, Findings: [{ Decision: "supported", Kind: "cause",
                    From: "Enid", To: "Mira", Earlier.Quote: First, Later.Quote: Last }] } &&
                NarrativeConnections.Valid(study, Source) && LiteraryAnalysis.Problems(Reading with { Connections = study }, Source).Count == 0,
                "Agreement preserves both exact excerpts and the direction of help.");
            Score(study);
            Check.That((await Read("pair", StudioModelCalls.CacheOnly))?.Fingerprint == study.Fingerprint,
                "Both independent judgments reopen without a provider.");
            Check.That(!NarrativeConnections.Valid(study, Source with { Sha256 = "new-source" }) &&
                !NarrativeConnections.Valid(study, Source with { Chapters = [
                    Source.Chapters[0], new(2, "Response", [new("arrival", 2, 2, "Nobody arrived.")])] }),
                "A changed fingerprint or a missing quotation invalidates prior evidence.");

            Task<ConnectionStudy?> Compare(string folder, Opinion left, Opinion right) =>
                Read(folder, new EditorialModels(new Reader(false, left), new Reader(true, right)));
            var negative = Confirmation with { Kind = "unrelated", From = null, To = null };
            var ambiguous = negative with { Kind = "ambiguity", Basis = "hypothesis" };
            Check.That(await Compare("dispute", Proposal, negative) is { Findings: [{ Decision: "disputed" }] } &&
                await Compare("reverse", Proposal, Confirmation with { From = "Mira", To = "Enid" })
                    is { Findings: [{ Decision: "disputed" }] },
                "A dissenting reader or a reversed interaction blocks support.");
            Check.That(await Compare("negative", negative, negative) is { Findings: [{ Decision: "withheld" }] } &&
                await Compare("open", ambiguous, ambiguous) is { Findings: [{ Decision: "ambiguous" }] },
                "Agreed coincidence and unresolved readings remain distinct.");
            Opinion[] rejected = [Proposal with { From = "bell" }, Proposal with { To = null },
                Proposal with { EventOrder = "recalled" }, Proposal with { Basis = "reported" }];
            foreach (var (position, invalid) in rejected.Index())
                Check.That(await Compare($"invalid-{position}", invalid, invalid) is { Failed: 1, Findings.Count: 0 },
                    "Agreement cannot turn an object into a participant, omit the recipient or establish unsupported causality.");
            foreach (bool duplicateInCritic in new[] { false, true })
            {
                var invalid = new EditorialModels(new Reader(false, Proposal) { Duplicate = !duplicateInCritic },
                    new Reader(true, Confirmation) { Duplicate = duplicateInCritic });
                Check.That(await Read("duplicate-" + duplicateInCritic, invalid) is { Failed: 1, Findings.Count: 0 },
                    "A malformed duplicate id must invalidate even an otherwise valid judgment.");
            }
        }
        finally { temp.Delete(true); }
        await OverlappingImportsAsync();
    }

    private static void Score(ConnectionStudy study)
    {
        var key=new LiteratureSurvey.Key(1,Source.Sha256,[new("Enid",true),new("bronze",false)],
            [new("Enid","Mira",true)], [new("causality",First,Last,true),new("chronology",First,Last,false),
                new("consequence",First,Last,true),new("retrieval",First,Last,true)]);
        var counts=LiteratureSurvey.Score(Source,[new(new("ring",First),[new("arrival",Last)])],[],
            ["Enid","Mira"],study,key);
        Check.That(counts["cast"] is {Accuracy:1,FalsePositiveRate:0} && counts["causality"].TruePositive==1 &&
            counts["chronology"].TrueNegative==1 && counts["retrieval"].Recall==1 &&
            counts["consequence"] is {Unmeasured:1,MissedPositive:1,Precision:null} &&
            counts["model interaction"].TruePositive==1,
            "A causal judgment cannot earn gameplay credit. The separate key scores only measured outcomes.");
        var absent=LiteratureSurvey.Score(Source,[],[],[],null,key);
        Check.That(absent["chronology"] is {TrueNegative:0,Accuracy:null,Unmeasured:1} &&
            absent["retrieval"] is {EndToEndRecall:0,Recall:null},
            "Missing responses cannot pass a negative control or hide end-to-end omissions.");
        Check.Throws<InvalidDataException>(()=>LiteratureSurvey.Score(Source,[],[],[],study,
            key with {Connections=[..key.Connections,key.Connections[0]]}),"Repeated labels do not inflate accuracy.");
        Check.Throws<InvalidDataException>(()=>LiteratureSurvey.Score(Source,[],[],[],study,
            key with {SourceHash="different"}),"Scores cannot migrate between manuscripts.");
    }

    private sealed class Reader(bool critic, Opinion opinion) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        internal CancellationTokenSource? Interrupt { get; init; }
        internal bool Duplicate { get; init; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var request = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            var rows = request.GetProperty("rows");
            Check.That(++Calls == 1 && task == StoryTask.Reasoning &&
                instruction.StartsWith(critic ? "NUMA_CONNECTION_CHALLENGE" : "NUMA_CONNECTIONS", StringComparison.Ordinal) &&
                rows.GetArrayLength() == 1 && rows[0].GetProperty("earlier").GetString() == First &&
                rows[0].GetProperty("later").GetString() == Last &&
                !request.GetRawText().Contains(Proposal.Reason, StringComparison.Ordinal),
                "Each independent reader receives the source pair without the writer's interpretation.");
            Interrupt?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            object[] answer = Duplicate ? [opinion, new { id = opinion.Id, kind = false }] : [opinion];
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { rows = answer }, JsonSerializerOptions.Web));
        }
    }

    private static async Task OverlappingImportsAsync()
    {
        // Keep both listeners active while each import reports its own events.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int active = 0, done = 0;
        async Task<ImportEffort> Execute(int count)
        {
            using var measurement = new ImportMeasurement();
            if (Interlocked.Increment(ref active) == 2) started.SetResult();
            await started.Task;
            for (int i = 0; i < count; i++)
            {
                ImportMeasurement.Attempt();
                StoryMetrics.Dispatch(StoryTask.Reasoning, retry: i > 0);
                StoryMetrics.ProviderTokens.Add(13, new KeyValuePair<string, object?>("direction", "input"));
                StoryMetrics.ProviderTokens.Add(5, new KeyValuePair<string, object?>("direction", "output"));
                StoryMetrics.ProviderCost.Add(0.125);
            }
            ImportMeasurement.Checkpoint();
            if (Interlocked.Increment(ref done) == 2) reported.SetResult();
            await reported.Task;
            return ImportMeasurement.Snapshot() ?? throw new InvalidDataException("Missing import measurements.");
        }
        var results = await Task.WhenAll(Execute(1), Execute(3)).WaitAsync(TimeSpan.FromSeconds(10));
        Check.That(results is [
            { Requests: 1, Retries: 0, ModelAttempts: 1, Reused: 1, InputTokens: 13, OutputTokens: 5, PricedResponses: 1, ReportedUsd: 0.125m },
            { Requests: 3, Retries: 2, ModelAttempts: 3, Reused: 1, InputTokens: 39, OutputTokens: 15, PricedResponses: 3, ReportedUsd: 0.375m }]
            && ImportMeasurement.Snapshot() == null, "Overlapping imports report only their own usage and release their listeners.");
    }
}
