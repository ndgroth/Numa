using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// One serial trace, paired across all four dwell times. Only the model waits
// are projected. Eligibility, queueing, validation, commits and replays are real.
internal static class PreparationBenchmark
{
    private const string Owner = "preparation-benchmark";
    private static readonly GenerationSettings Settings = new(GenerationMode.FullyDynamic, 1, 1)
        { Model = ReadingModelOption.LocalId, PrepareChoices = true };

    internal static async Task RunAsync(string[] args)
    {
        var live = args.Contains("--live");
        var options = args.Where(arg => arg != "--live").ToArray();
        int turns = 50;
        if (args.Length != options.Length + (live ? 1 : 0) || options.Length != 0 &&
            (options is not ["--turns", var count] || !int.TryParse(count, out turns) || turns is < 1 or > 50))
            throw new ArgumentException("Usage: --prepare-benchmark [--turns 1..50] [--live]");

        var credit = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        await ControlAsync(credit);
        await using var services = live ? LocalServices() : null;
        var local = services?.GetRequiredService<LlamaTextClient>();
        if (local != null && !await local.ReaderAvailableAsync(default))
            throw new InvalidOperationException("The configured Development reader model is unavailable on loopback.");
        var model = new Recorder(credit, local);
        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var book = catalog.Current(Program.NikaId);
        Console.WriteLine(live
            ? "LIVE llama.cpp router request timings, SIMULATED reading intervals."
            : "SIMULATED local latency, 8.5 s per request. Empty drafts exercise rejection and authored fallback.");
        Console.WriteLine($"Current edition {book.Book.Edition}, {turns} turns, alternating first and later visible choices.");
        var store = new MemoryStore();
        var identity = await store.BookOwnerAsync(Owner, book.Book.Id);
        var reader = new ReaderLibrary(catalog, store, identity, new(model), new(model, credit), credit);
        var samples = new List<Sample>(turns);
        var openings = 0;
        ReadingView? view = null;
        try
        {
            for (int i = 0; i < turns; i++)
            {
                if (view == null || view.Ended || i == 25)
                {
                    if (view != null) await reader.DeleteAsync(view.Id);
                    view = null;
                    view = await OpenAsync(reader, book.Book.Id, openings++);
                }
                var (next, sample) = await MeasureAsync(reader, model, view, i);
                samples.Add(sample);
                view = next;
                if (live || samples.Count % 10 == 0) Console.WriteLine($"Completed {samples.Count}/{turns} turns.");
            }
        }
        finally
        {
            reader.CancelPreparation(view);
            if (view != null) await reader.DeleteAsync(view.Id);
        }
        Report(samples, openings);
        ComparePolicies();
    }

    private static ServiceProvider LocalServices()
    {
        var root = NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory);
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(root, "src", "Numa.Web", "appsettings.Development.json")).Build();
        // Only read the reader's model switches. No endpoint, credentials, or
        // connection strings are accepted from arguments or the environment.
        foreach (var key in new[] { "Enabled", "LocalModels:Enabled", "LocalModels:Reader" })
        {
            var setting = "Numa:Ai:" + key;
            if (Environment.GetEnvironmentVariable(setting.Replace(":", "__")) is { } value) config[setting] = value;
        }
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddPersonalBookProcessing();
        services.AddRoutedStoryWriter(config, development: true);
        return services.BuildServiceProvider();
    }

    private sealed class NoHosting : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default) => throw new NotSupportedException("Hosted work is forbidden.");
    }

    private sealed record Work(int Calls = 0, double Seconds = 0, double Cacheable = 0, int Replies = 0);

    private sealed class Recorder(AiCreditAccess credit, LlamaTextClient? local, bool fixture = false) : IStoryProvider
    {
        private readonly IStoryProvider? writer = local == null ? null : new LlamaWritingProvider(local, new NoHosting(), false, credit);
        internal Work Current { get; set; } = new();
        public bool UsesLocalWriting => true;
        public string? LocalWritingModel => writer?.LocalWritingModel ?? "simulation";
        public bool Enabled => credit.Current is { ReadingId: not null, Model: ReadingModelOption.LocalId } &&
            (writer == null || writer.Enabled && writer.UsesLocalWriting);
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken = default) =>
            writer?.ReadingModelsAsync(cancellationToken) ??
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(ReadingModelOption.LocalId, "Simulation", true)]);

        public async Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Enabled || task is not (StoryTask.Prose or StoryTask.Reasoning))
                throw new NotSupportedException("The benchmark only permits local writing and review for this reading.");
            var start = Stopwatch.GetTimestamp();
            JsonElement? answer = writer != null
                ? await writer.AskStoryAsync(task, instruction, input, maxTokens, cancellationToken)
                : fixture && task == StoryTask.Reasoning ? WritingQualityChecks.Approval
                : JsonSerializer.SerializeToElement(new { passage = fixture ? "The hatch shut with a soft click." : "" });
            var seconds = writer == null ? 8.5 : Stopwatch.GetElapsedTime(start).TotalSeconds;
            bool cacheable = answer is { } data && data.GetRawText().Length <= 16384 && Current.Replies < 4;
            Current = new(Current.Calls + 1, Current.Seconds + seconds,
                Current.Cacheable + (cacheable ? seconds : 0), Current.Replies + (cacheable ? 1 : 0));
            return answer;
        }
    }

    private static async Task<ReadingView> OpenAsync(ReaderLibrary reader, string bookId, int index)
    {
        var view = await reader.StartAsync(bookId);
        if (view.Personas.Count > 0)
        {
            var roles = view.Personas.OrderBy(role => role.IsManuscript)
                .ThenByDescending(role => role.Scenes).ThenBy(role => role.BookOrder).ToArray();
            var role = roles[index % roles.Length];
            view = await reader.ChoosePersonaAsync(view.Id, view.Revision, role.ActionId, view.SubmissionId);
        }
        return await reader.WithSnapshot(view).SetGenerationAsync(view.Id, view.Revision, Settings);
    }

    private sealed record Sample(Work[] Drafts, int Pick, Work Foreground, bool Accepted, double CommitMs,
        bool LikelyTransition, Guid ReadingId)
    {
        internal Work Selected => Pick < 0 ? new() : Drafts[Pick];
        internal double Baseline => Selected.Cacheable + Foreground.Seconds;
    }

    private static async Task<(ReadingView Next, Sample Sample)> MeasureAsync(ReaderLibrary reader, Recorder model,
        ReadingView view, int turn)
    {
        var saved = view.Snapshot!.Save;
        int? part = view.SourceSegments.Count == 0 ? null : view.SourceSegments.Count - 1;
        var words = ChoiceWindow.WordCount(saved.Moments[^1].Text);
        // A reproducible final screen, with the same window and source part
        // supplied at preparation and commit. Earlier windows stay closed.
        ChoicePage? page = view.ChoiceWindows == null ? null : new(Math.Max(0, words - 200), words);
        var menu = view.Choices.Take(StoryEngine.MaximumSuggestions).Index()
            .Where(item => page == null || view.ChoiceWindows?.GetValueOrDefault(item.Item.Id) is not { } window ||
                window.Overlaps(page.Start, page.End)).ToArray();
        int pick = menu.Length == 0 ? -1 : turn % 2 == 0 || menu.Length == 1 ? 0 : 1 + turn / 2 % (menu.Length - 1);
        var choice = pick >= 0 ? menu[pick].Item : view.ContinueReading ?? view.RejoinBook ??
            throw new InvalidOperationException("No ordinary choice or continuation available on the simulated screen.");
        var drafts = new Work[menu.Length];
        int mask = 0;
        // Reveal one additional option per completed queue pass. The production
        // queue retains earlier results, so attribution needs no prompt logging.
        for (int i = 0; i < menu.Length; i++)
        {
            mask |= 1 << menu[i].Index;
            model.Current = new();
            await reader.PrepareChoicesAsync(view, part, page, mask, StoryEngine.MaximumSuggestions);
            drafts[i] = model.Current;
        }
        var untouched = await reader.GetAsync(view.Id);
        Check.That(untouched.Revision == view.Revision && untouched.Minute == view.Minute &&
            untouched.History.Count == view.History.Count && untouched.Choices.SequenceEqual(view.Choices),
            "The preparation queue altered the saved reading.");
        model.Current = new();
        Task<ReadingView> Commit() => reader.WithSnapshot(view, page)
            .ChooseAsync(view.Id, view.Revision, choice.Id, view.SubmissionId, part);
        var start = Stopwatch.GetTimestamp();
        reader.SelectPreparedChoice(view, choice.Id);
        var next = await Commit();
        var duration = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var foreground = model.Current;
        var replay = await Commit();
        Check.That(next.History.Count == view.History.Count + 1 && replay.Revision == next.Revision &&
            replay.Paragraphs.SequenceEqual(next.Paragraphs) && replay.Choices.SequenceEqual(next.Choices) &&
            model.Current == foreground, "A replay changed the turn or reissued a request.");
        return (next, new(drafts, pick, foreground, next.Snapshot!.Save.Moments[^1].Source == "ai", duration,
            view.Choices.Any(c => c.Destination?.Chapter > view.Chapter), view.Id));
    }

    private static async Task ControlAsync(AiCreditAccess credit)
    {
        var catalog = ProviderAccountingChecks.CreateCatalog();
        var id = catalog.Latest.Single().Book.Id;
        var store = new MemoryStore();
        var model = new Recorder(credit, null, fixture: true);
        var reader = new ReaderLibrary(catalog, store, await store.BookOwnerAsync(Owner, id),
            new(model), new(model, credit), credit);
        var (_, sample) = await MeasureAsync(reader, model, await OpenAsync(reader, id, 0), 0);
        Check.That(sample.Accepted && sample.Selected.Calls == 2 && sample.Foreground.Calls == 0,
            "The independent fixture did not reuse the prepared draft and review.");
        VerifyProjection(sample);
        var original = await OpenAsync(reader, id, 0);
        await reader.PrepareChoicesAsync(original, null, null, 1, 1);
        var changed = await reader.BookmarkAsync(original.Id, original.Revision);
        model.Current = new();
        await reader.WithSnapshot(changed).ChooseAsync(changed.Id, changed.Revision, changed.Choices.Single().Id, changed.SubmissionId);
        Check.That(model.Current.Calls == 2, "A stale draft survived the independent revision change.");
        Console.WriteLine("Independent simulation passed approved reuse, interval checks, stale rejection and receipt replay.");
    }

    internal static void VerifyProjection() =>
        VerifyProjection(new Sample([new(2,17,17,2)],0,new(),true,0,true,Guid.NewGuid()));

    private static void VerifyProjection(Sample sample)
    {
        var later = sample with { Drafts = [sample.Selected,sample.Selected], Pick = 1 };
        var first = new Scenario().Project(sample,15);
        Check.That(Math.Abs(first.Wait - 2.55) < .001 && Math.Abs(first.Saved - 14.45) < .001 &&
            new Scenario().Project(later,30) is { Started:false, Wait:17, Discarded:1, Reused:0 } &&
            new Scenario().Project(later,60) is { Ready:true, Wait:0, Unused:17, Saved:17, Reused:2 } &&
            new Scenario().Project(later,90,battery:true).Wait == 17 &&
            new Scenario().Project(later,90,pending:8) is { Started:false, Wait:17, Discarded:0 },
            "Projection dropped the production admission rules, ordering, queue pressure or debounce.");
        var trained = new Scenario();
        trained.Project(sample with { Drafts=[new(2,4,4,2)] },15);
        Check.That(trained.Project(later,30) is { Started:true, Ready:false } result &&
            Math.Abs(result.Wait-4.55)<.001,
            "A fast completed draft did not update the model forecast before the next page.");
    }

    // Both policies see exactly the same synthetic work, click time and
    // budget. The planner is given only forecasts, never the pick or actual
    // run times. Include mistakes and failed approval as well as clean reuse.
    private static void ComparePolicies()
    {
        PrefetchPolicy.Option[] options=[
            new("A",.45,.72,.45,18000),new("B",.30,.96,.30,5000),
            new("C",.20,.98,.20,4000),new("D",.05,.85,.05,12000)];
        var random=new Random(412);
        Console.WriteLine("Paired synthetic policy replay · 200 identical menus per budget · milliseconds");
        foreach (int limit in Enumerable.Range(1,4))
        {
            var baseline=new List<(int Wait,int Waste,bool Ready)>();
            var planned=new List<(int Wait,int Waste,bool Ready)>();
            for (int i=0;i<200;i++)
            {
                int window=new[]{ 4000,9000,15000,28000,45000 }[i%5];
                var ids=PrefetchPolicy.Order(options,limit,window);
                Check.That(ids.Length<=limit && ids.Distinct().Count()==ids.Length,"A policy exceeded the draft budget.");
                var pick=random.Next(100) switch { <40=>0,<69=>1,<90=>2,_=>3 };
                var lengths=options.Select(o=>(int)(o.DurationMs*(.75+random.NextDouble()*.6))).ToArray();
                var approved=options.Select(o=>random.NextDouble()<o.Approval).ToArray();
                (int Wait,int Waste,bool Ready) Replay(IEnumerable<string> order)
                {
                    int spent=0,lead=0;
                    foreach (var id in order)
                    {
                        var index=Array.FindIndex(options,o=>o.Id==id);
                        int run=Math.Min(lengths[index],window-spent);
                        if (index==pick && approved[index]) lead=run;
                        spent+=run;
                        if (spent>=window) break;
                    }
                    return (lengths[pick]-lead,spent-lead,lengths[pick]==lead);
                }
                baseline.Add(Replay(options.Take(limit).Select(o=>o.Id)));
                planned.Add(Replay(ids));
            }
            static string Stats(List<(int Wait,int Waste,bool Ready)> rows)=>
                $"ready {rows.Count(x=>x.Ready)}, mean wait {rows.Average(x=>x.Wait):F0}, p95 {rows.Select(x=>x.Wait).Order().ElementAt(189)}, mean unused {rows.Average(x=>x.Waste):F0}";
            Console.WriteLine($"Budget {limit} · probability order {Stats(baseline)} · planned {Stats(planned)}");
            Check.That(planned.Select(x=>x.Wait).Order().ElementAt(189)<=baseline.Select(x=>x.Wait).Order().ElementAt(189) &&
                planned.Count(x=>x.Ready)>=baseline.Count(x=>x.Ready),
                "The fixed paired replay regressed readiness or the long-wait tail.");
        }
    }

    private sealed record Projection(double Wait, double Saved, double Unused, int Discarded, int Reused,
        bool Started, bool Ready);

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(double seconds) => now = now.AddSeconds(seconds);
    }

    // Independent scheduler and virtual clock for each paired dwell scenario.
    // Learn from completed preparations only. A partial unselected branch is
    // cancelled at the click; an already-running selected branch may finish.
    private sealed class Scenario
    {
        private const string Route = "measured-local-route";
        private readonly Clock clock = new();
        private readonly PredictiveScheduler scheduler;

        internal Scenario() => scheduler = new(clock);

        internal Projection Project(Sample sample,int dwell,bool battery=false,int pending=0)
        {
            const double browser = .35, queue = .2;
            int budget = Math.Max(0,dwell*1000 - 350);
            clock.Advance(browser);
            int remaining = scheduler.Forecast(Owner,sample.ReadingId,Route,budget,
                StoryEngine.MaximumSuggestions,battery,pending,null,null,null,sample.LikelyTransition).Choices;
            clock.Advance(queue);
            double cursor = browser + queue, wait = sample.Baseline, spent = 0;
            int discarded = 0, reused = 0;
            bool started = false, ready = false;
            for (int i = 0; i < sample.Drafts.Length && cursor < dwell && remaining > 0; i++)
            {
                var draft = sample.Drafts[i];
                if (draft.Calls == 0) continue;
                remaining--;
                double lead = Math.Min(draft.Seconds,dwell-cursor);
                spent += lead;
                bool selected = i == sample.Pick;
                if (selected)
                {
                    started = true;
                    ready = lead >= draft.Seconds && sample.Foreground.Calls == 0;
                    reused = draft.Replies;
                    wait = draft.Seconds - lead + sample.Foreground.Seconds;
                }
                else discarded++;
                var elapsed = selected ? draft.Seconds : lead;
                cursor += elapsed;
                clock.Advance(elapsed);
                if (selected || lead >= draft.Seconds) scheduler.Measured(Route,draft.Seconds*1000);
            }
            clock.Advance(Math.Max(0,dwell+wait-cursor));
            var saved = Math.Clamp(sample.Baseline-wait,0,spent);
            return new(wait,saved,Math.Max(0,spent-saved),discarded,reused,started,ready);
        }
    }

    private static void Report(List<Sample> samples, int openings)
    {
        var eligible = samples.Where(s => s.Selected.Calls + s.Foreground.Calls > 0).ToArray();
        var navigation = samples.Count(s => s.Pick < 0);
        Console.WriteLine($"Openings {openings}, replays {samples.Count}, navigation {navigation}, " +
            $"ineligible choices {samples.Count(s => s.Pick >= 0 && s.Selected.Calls + s.Foreground.Calls == 0)}, " +
            $"selected model work {eligible.Length}, " +
            $"accepted {eligible.Count(s => s.Accepted)}, declined/fallback {eligible.Count(s => !s.Accepted)}.");
        if (eligible.Length == 0) Console.WriteLine("No selected action required the model. This trace gives no timing evidence for AI selections.");
        Console.WriteLine($"Trace requests prepared {samples.Sum(s => s.Drafts.Sum(d => d.Calls))}, " +
            $"foreground {samples.Sum(s => s.Foreground.Calls)}. Measured full-preparation commit mean " +
            $"{samples.Average(s => s.CommitMs):F1} ms including any foreground model retries, in-memory store.");
        Console.WriteLine("SIMULATED AI wait only, seconds. Production forecast, AC, idle queue, exact dwell estimate, " +
            "immediate cancellation, 350 ms browser + 200 ms queue delay. Reuse includes cached declines.");
        foreach (var dwell in new[] { 15, 30, 60, 90 })
        {
            var scenario = new Scenario();
            var projected = samples.Select(s => (Turn: s, Result: scenario.Project(s, dwell))).ToArray();
            var waits = projected.Select(p => p.Result.Wait).Order().ToArray();
            double Percentile(double p) => waits[(int)Math.Ceiling(p*waits.Length)-1];
            string Group(bool first)
            {
                var picks = projected.Where(p => first ? p.Turn.Pick == 0 : p.Turn.Pick > 0).ToArray();
                return picks.Length == 0 ? "n/a" : $"{picks.Average(p => p.Result.Wait):F2} (n={picks.Length})";
            }
            var useful = projected.Count(p => p.Result.Wait < p.Turn.Baseline);
            Console.WriteLine($"{dwell}s reading | total {waits.Sum():F2} vs no prep {samples.Sum(s => s.Baseline):F2}, " +
                $"mean {waits.Average():F2}, p50 {Percentile(.5):F2}, p95 {Percentile(.95):F2}, " +
                $"first mean {Group(true)}, later mean {Group(false)}, " +
                $"ready {projected.Count(p => p.Result.Ready)}, " +
                $"started but incomplete {projected.Count(p => p.Result.Started && !p.Result.Ready)}, " +
                $"useful {useful}, missed/no gain {eligible.Length - useful}, " +
                $"reused responses {projected.Sum(p => p.Result.Reused)}, " +
                $"discarded alternatives {projected.Sum(p => p.Result.Discarded)}, " +
                $"useful lead {projected.Sum(p => p.Result.Saved):F2}s, unused work {projected.Sum(p => p.Result.Unused):F2}s.");
        }
    }
}
