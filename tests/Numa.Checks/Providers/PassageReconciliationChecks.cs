using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageReconciliationChecks
{
    private const string Owner = "chart-reader";
    private const string Model = "fixture/test";
    private const int Decisions = 54;
    private const string OldClaim = "The brass compass was still in its oak case.";
    private const string Corrected = "The brass compass was locked in the iron safe.";
    private const string Ledger = "The harbour ledger lay open beside the watch log.";
    private const string Callback = "Amid the stamped survey entries in the harbour ledger, a red ribbon marked the compass transfer.";
    private const string Unaffected = "A steady rain fell across the quay.";
    private const string Original = OldClaim + "\n\n" + Ledger + "\n\n" + Unaffected;
    private const string Reconciled = Corrected + "\n\n" + Ledger + " " + Callback + "\n\n" + Unaffected;
    private const string Future = "A courier arrived with a violet envelope.";

    private sealed record Decision(int Step, string Choice, string Outcome, string Other, string Alternative);
    private static readonly Decision[] Evidence =
    [
        new(0, "Lock away the brass compass", "Mira removed the brass compass from its oak case and locked it in the iron safe.",
            "Leave the brass compass in its oak case", "Mira left the brass compass in its oak case beside the window."),
        new(10, "Record the compass transfer", "Mira recorded the compass transfer in the harbour ledger.",
            "Check the mooring fees", "Mira checked the mooring fees in the harbour ledger."),
        new(42, "Mark the compass entry", "Mira marked the compass entry in the harbour ledger with a red ribbon.",
            "Leave the harbour ledger open", "Mira left the harbour ledger open and folded the receipt.")
    ];

    // Two decisions in each of the first fifteen chapters, then one per chapter.
    // Both routes converge on the very same immutable chapter forty and menu.
    private static BookCatalog Catalog()
    {
        var book = new BookEdition
        {
            Id="survey", Title="The Survey Office", Author="Fixture", Edition="1.0", Cover="cover.png",
            FormatVersion=BookEdition.AdaptationFormat, Description="A survey of a fishing port.", StartScene="desk-0",
            NarrativeStyle=new() { Perspective="Close third person", Tense="Past", Tone="Plain" }, IncidentalPolicy=new(),
            Characters=[new() { Id="clerk", Name="Mira" }]
        };
        string[] places = ["western","eastern","northern","southern","outer","inner","upper","lower","main","central"];
        string[] features = ["shoal","inlet","jetty","sandbar","causeway","channel"];
        for (int step=0; step<Decisions; step++)
        {
            var feature = $"{places[step % places.Length]} {features[step / places.Length]}";
            var decision = Evidence.FirstOrDefault(e=>e.Step==step) ??
                (step is >= 15 and < 35
                    ? new Decision(step,$"Stamp the {feature} survey",
                        $"Mira stamped the {feature} survey in the harbour ledger.",
                        $"Defer the {feature} survey",$"Mira put the {feature} survey aside for later.")
                    : new Decision(step, $"Check the {feature}", $"Mira checked the chart of the {feature}.",
                        $"Defer the {feature}", $"Mira put aside the chart of the {feature}."));
            var next = step+1==Decisions ? "office" : $"desk-{step+1}";
            book.Scenes.Add(new()
            {
                Id=$"desk-{step}", Chapter=step<30 ? step/2+1 : step-14, Title="The survey", Location="Port",
                ViewpointId="clerk", ViewpointName="Mira", Passage=$"The chart showed the {feature}.",
                Actions=[
                    new() { Id="record", Label=decision.Choice, Passage=decision.Outcome, To=next, Minutes=1 },
                    new() { Id="pass", Label=decision.Other, Passage=decision.Alternative, To=next, Minutes=1 }
                ]
            });
        }
        book.Scenes.Add(new()
        {
            Id="office", Chapter=40, Title="The return", Location="Port",
            ViewpointId="clerk", ViewpointName="Mira", Passage=Original,
            Actions=[
                new() { Id="file", Label="File the chart", Passage="Mira filed the chart.", To="closing" },
                new() { Id="post", Label="Post the chart", Passage="Mira posted the chart.", To="closing" }
            ]
        });
        book.Scenes.Add(new()
        {
            Id="closing", Chapter=41, Title="The delivery", Location="Port",
            ViewpointId="clerk", ViewpointName="Mira", Passage=Future, Ending=true
        });
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }

    private sealed class Reviewer(AiCreditAccess access, bool transferred, bool accept) : IStoryProvider
    {
        public bool Enabled => access.Current != null;
        internal bool Prepared { get; private set; }
        internal List<(StoryTask Task, AiCreditAccess.Authorization Charge)> Calls { get; } = [];
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken=default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(Model,"Survey reviewer",false)]);

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            // Decline ordinary turn composition. Its authored outcome must also survive the repair.
            if (!data.TryGetProperty("reachedPassage",out var reached)) return Task.FromResult<JsonElement?>(null);
            Prepared |= ReadingWork.Current?.Chapters?.Focus.Any(s=>s.SceneId=="office" &&
                s.ReadingId==access.Current?.ReadingId && s.Sentences.Count>=2)==true;
            Calls.Add((task,access.Current ?? throw new InvalidOperationException("Unscoped passage check.")));
            Check.That(reached.GetProperty("chapter").GetInt32()==40 && WritingContract.Schema(task,data)!=null &&
                !data.GetRawText().Contains(Future,StringComparison.Ordinal),"The request must be scoped to the arrival.");
            var history = reached.GetProperty("history").EnumerateArray().ToArray();
            Check.That(history.Length is >=3 and <=32 &&
                history.Count(e=>e.GetProperty("outcome").GetString()!.Contains("stamped",StringComparison.Ordinal))==(transferred?20:0),
                "Only the reading with the twenty surveys should recall them along with the three earlier decisions.");
            var numbers = new List<int>();
            foreach (var e in Evidence)
            {
                var delivered = transferred ? e.Outcome : e.Alternative;
                var entry = history.Single(x=>x.GetProperty("outcome").GetString()==delivered);
                Check.That(entry.GetProperty("chosen").GetString()==(transferred ? e.Choice : e.Other) &&
                    entry.GetProperty("notChosen").EnumerateArray().Any(n=>n.GetString()==(transferred ? e.Other : e.Choice)) &&
                    !data.GetRawText().Contains(transferred ? e.Alternative : e.Outcome,StringComparison.Ordinal),
                    "Only offered labels may describe skipped options. Never send an unchosen outcome.");
                numbers.Add(entry.GetProperty("number").GetInt32());
            }
            Check.That(numbers.SequenceEqual(numbers.Order()),"Evidence must be chronological.");
            static Task<JsonElement?> Answer(object answer) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
            if (task==StoryTask.Reasoning)
            {
                Check.That(data.GetProperty("proposal").GetProperty("edits").GetArrayLength()==2,
                    "Review the complete correction together.");
                return Answer(new { necessary=true, supported=accept, chronology=true, viewpoint=true,
                    preservesFacts=true, voice=true, noDisclosure=true, noNewAction=true });
            }
            if (!transferred) return Answer(new { edits=Array.Empty<object>() });
            int Line(string text) => reached.GetProperty("lines").EnumerateArray()
                .Single(x=>x.GetProperty("text").GetString()==text).GetProperty("number").GetInt32();
            return Answer(new { edits=new[]
            {
                new { line=Line(OldClaim), kind="conflict", events=new[]{ numbers[0] }, text=Corrected },
                new { line=Line(Ledger), kind="omission", events=history.Select(h=>h.GetProperty("number").GetInt32())
                    .Where(n=>n!=numbers[0]).ToArray(), text=Callback }
            }});
        }
    }

    internal static async Task RunAsync()
    {
        var catalog = Catalog();
        var book = catalog.Latest.Single();
        var store = new MemoryStore();
        var identity = await store.BookOwnerAsync(Owner,book.Book.Id);
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var settings = new GenerationSettings(GenerationMode.FullyDynamic,27,84) { Model=Model, ReconcilePassages=true };
        async Task<ReadingView> Journey(bool transferred, bool accept=true, bool prepare=true)
        {
            var provider = new Reviewer(access,transferred,accept);
            ReaderLibrary Reader(ChapterPlanning? planning=null) =>
                new(catalog,store,identity,new(provider),new(provider,access),access,chapterPlanning:planning);
            var reader = Reader();
            var view = await reader.StartAsync(book.Book.Id);
            Task<ReadingView> Pick(ReadingView from,string id) =>
                reader.WithSnapshot(from).ChooseAsync(from.Id,from.Revision,from.Choices.Single(c=>c.Id==id).Id,from.SubmissionId);
            for (int step=0; step<Decisions-1; step++)
            {
                view = await Pick(view,!transferred && (Evidence.Any(e=>e.Step==step) || step is >=15 and <35)
                    ? "pass" : "record");
                if (step==8 && transferred)
                {
                    var early=view.Snapshot!.Save;
                    var origin=book.Scene(early.State.SceneId);
                    var links=DistantPassages.Include(book.Book,early,origin,[],null,default);
                    Check.That(links.Any(d=>d.Chapter==40 && d.CauseRevision==1) &&
                        ChapterPlan.Targets(book.Book,origin,null,links).Any(s=>s.Chapter==40) &&
                        links.All(d=>d.Chapter!=41),"The whole-book pass lost the earlier compass decision.");
                }
            }
            Check.That(view.Chapter==39 && view.History.Count==Decisions,"Reach the final decision through ordinary play.");
            var plans = new ChapterPlanningChecks.Plans(view.Id,Owner,book.Digest) { Head=view.Revision+1 };
            await using var worker = new ChapterPlanning(plans);
            if (prepare) reader=Reader(worker);
            var before = await reader.SetGenerationAsync(view.Id,view.Revision,settings);
            await worker.WhenIdleAsync(Owner,view.Id,book.Digest).WaitAsync(TimeSpan.FromSeconds(8));
            Check.That(provider.Calls.Count==0 && plans.Writes==(prepare ? 1 : 0),
                "Only local chapter preparation can run before a turn.");
            plans.Head++;
            var reached = await Pick(before,"record");
            Check.That(provider.Prepared==prepare,"The reading did not pass its own prepared chapters through to the arrival.");
            var calls = provider.Calls.Count;
            var row = await store.GetAsync(Owner,reached.Id);
            var moment = row.Save.Moments[^1];
            var changed = transferred && accept;
            var expected = changed ? Reconciled : Original;
            Check.That(calls==(transferred ? 2 : 1) && provider.Calls[0].Task==StoryTask.Prose &&
                (!transferred || provider.Calls[1].Task==StoryTask.Reasoning) &&
                provider.Calls.All(c=>c.Charge is { Owner:Owner, Model:Model, MaximumCents:27, ReadingLimitCents:84 } &&
                    c.Charge.ReadingId==before.Id && c.Charge.Operation==before.SubmissionId) && access.Current==null,
                "The draft and review must share the selected turn, account, model and both limits.");
            Check.That(reached.Chapter==40 && row.Save.State.Turns.Count==Decisions &&
                reached.Revision==before.Revision+1 && row.Save.LastSubmission?.Id==before.SubmissionId &&
                moment.Text.EndsWith(expected,StringComparison.Ordinal) && moment.Repair?.Edits.Count==(changed ? 2 : (int?)null) &&
                moment.Text.StartsWith(row.Save.State.Turns[^1].Passage,StringComparison.Ordinal) &&
                book.Scene("office").Passage==Original,"Apply only approved changes to the saved arrival in the same commit.");
            var replay = await Pick(before,"record");
            var reopened = await Reader().OpenAsync(reached.Id);
            foreach (var reading in new[]{reached,replay,reopened})
                Check.That(reading.Revision==reached.Revision &&
                    string.Join("\n\n",reading.Paragraphs).EndsWith(expected,StringComparison.Ordinal) &&
                    string.Join("\n\n",reading.Passage.Select(b=>b.Text)).EndsWith(expected,StringComparison.Ordinal) &&
                    reading.Choices.SequenceEqual(reached.Choices),"Render the saved passage without duplicating a callback.");
            Check.That(provider.Calls.Count==calls,"A replay or reload must not bill for a second reconciliation.");
            return reached;
        }
        var repaired = await Journey(true);
        var skipped = await Journey(false);
        var rejected = await Journey(true,accept:false);
        var cold = await Journey(true,prepare:false);
        Check.That(cold.Paragraphs.SequenceEqual(repaired.Paragraphs),
            "Unfinished chapter work changed the approved reading experience.");
        Check.That(repaired.Choices.Count==2 && repaired.Choices.SequenceEqual(skipped.Choices) &&
            repaired.Choices.SequenceEqual(rejected.Choices) && repaired.Minute==skipped.Minute &&
            book.Scene("office").Passage==Original,"Route-specific wording must preserve the eligible menu and edition.");
        Console.WriteLine("Passed chapter 40 after 54 decisions, including 23 related choices, a conflicting claim, a missing consequence, rejection and replay.");
    }
}
