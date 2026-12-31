using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PrefetchPredictionChecks
{
    internal sealed class Local : IStoryProvider
    {
        public bool Enabled=>true;
        public bool UsesLocalWriting=>true;
        public string LocalWritingModel=>"fixture";
        public int Calls;
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token=default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new("local","Fixture",true)]);
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            return Task.FromResult<JsonElement?>(task==StoryTask.Prose
                ? JsonSerializer.SerializeToElement(new { passage="The hatch shut with a soft click." })
                : WritingQualityChecks.Approval);
        }
    }

    internal static BookCatalog CreateCatalog() => ProviderAccountingChecks.CreateCatalog("""
            {"id":"watch","edition":"1.0","title":"A watch","author":"Fixture","description":"An evening watch.",
             "cover":"cover.png","startScene":"deck","scenes":[
             {"id":"deck","title":"Deck","location":"Cabin","passage":"A wooden chair stood by the hatch.",
              "actions":[{"id":"listen","label":"Listen to the wind","quiet":true,"topic":"wind","passage":"The wind rose."},
                         {"id":"close","label":"Close the hatch","passage":"The hatch clicked shut.","to":"ending"}]},
             {"id":"ending","title":"Evening","location":"Cabin","passage":"The room was quiet.","ending":true}]}
            """u8.ToArray());

    internal static async Task RunAsync()
    {
        VerifyPolicy();
        var catalog=CreateCatalog();
        var book=catalog.Latest.Single().Book;
        var source=catalog.Latest.Single();
        CheckContinuation(source);
        var domain=PredictionDomain.For(source with {Metadata=source.Metadata with {Genres=["Adventure"]}});
        var other=PredictionDomain.For(source with {Metadata=source.Metadata with {Genres=["Historical fiction"]}});
        Check.That(domain.Length==12 && domain.Sum()==2 && other.Sum()==2 && domain[6]==1 && other[7]==1 &&
            !domain.SequenceEqual(other),"Broad genre and language features did not transfer.");
        var samples=new List<PredictionBatch>();
        var engine=new PredictionEngine([new(PredictionTask.Choice,[0,0,0,-1,0,0,0,0,0,1],1,32,.01,.3)],
            batch=>{if (batch.Rows[0].Task is PredictionTask.Choice or PredictionTask.DraftReuse) samples.Add(batch);});
        var store=new MemoryStore();
        var account=await store.BookOwnerAsync("forecast-test",book.Id);
        var meter=new ReadingGenerationChecks.Meter();
        var service=new ReadingPredictions(engine);
        var credit=new AiCreditAccess(meter,predictions:service);
        var local=new Local();
        var library=new ReaderLibrary(catalog,store,account,new(local),new(local,credit),credit);
        var start=await library.StartAsync(book.Id);
        var mapReading=await library.StartAsync(book.Id);
        await library.WithSnapshot(mapReading,menuChoice:false).ChooseAsync(mapReading.Id,mapReading.Revision,
            "listen",mapReading.SubmissionId);
        Check.That(samples.Count==0,"A non-menu interaction was treated as a preference.");
        var hidden=await library.StartAsync(book.Id);
        await library.WithSnapshot(hidden,new ChoicePage(0,100) {VisibleMask=1}).ChooseAsync(
            hidden.Id,hidden.Revision,hidden.Choices[0].Id,hidden.SubmissionId);
        Check.That(samples.Count==0,"A choice outside the displayed mask supplied a label.");
        var view=await library.WithSnapshot(start).SetReadingPreferenceAsync(start.Id,start.Revision,ReaderPreference.Adaptive);
        Task<ReadingView> Choose(ReadingView v,string id)=>library.WithSnapshot(v).ChooseAsync(v.Id,v.Revision,id,v.SubmissionId);
        for(int i=0;i<ReaderPattern.MinimumDecisions;i++)
        {
            var shown=view.Choices.Select(a=>a.Id).ToArray();
            view=await Choose(view,"listen");
            Check.That(samples.Count==i+1 && local.Calls==0 &&
                samples[i].Rows.Length==shown.Length &&
                samples[i].Rows.Zip(shown).All(pair=>pair.First.Task==PredictionTask.Choice &&
                    pair.First.Label==(pair.Second=="listen" ? 1 : 0)),
                $"Authored menu {i+1} ({string.Join(", ",shown)}) gave {samples.Count} observations and {local.Calls} calls.");
        }
        samples.Clear();
        var settings=new GenerationSettings(GenerationMode.FullyDynamic,20,50) {Model="local",PrepareChoices=true};
        view=await library.WithSnapshot(view).SetGenerationAsync(view.Id,view.Revision,settings);
        var state=view.Snapshot!.Save.State;
        string[] visible=["listen","close"];
        PrefetchPlan Rank(Reading reading,PredictionEngine scoring,string[] actions) =>
            PerformanceOptimizer.Prioritize(book,reading,actions,scoring,new(1,7),12000,1);
        var reuse=new PredictionEngine([new(PredictionTask.DraftReuse,[0,0,0,0,0,0,0,0,1],0,32,.01,.3)]);
        Check.That(Rank(state,PredictionEngine.Disabled,visible).Actions.SequenceEqual(visible) &&
            Rank(state,engine,visible).Actions.SequenceEqual(["close","listen"]) &&
            Rank(state,reuse,visible).Actions.SequenceEqual(["close","listen"]) &&
            visible.SequenceEqual(["listen","close"]),"Choice and reuse predictions must only order hidden work.");
        var skipped=state with {Turns=state.Turns.Select((t,i)=>i==0?t with {Offered=["close"]}:t).ToList()};
        var first=start.Snapshot!.Save.State;
        var cold=Rank(first,engine,visible);
        var contextual=PerformanceOptimizer.Prioritize(book,first,visible,engine,default,0,1,context:domain);
        Check.That(contextual.Candidates!.All(c=>c.Context is {Length:22} vector &&
            vector.Take(10).SequenceEqual(c.Choice) && vector.Skip(10).SequenceEqual(domain)),
            "Contextual choices lost their original features or leaked a book-specific identifier.");
        Check.That(cold.Actions.SequenceEqual(["close","listen"]) &&
            Rank(first,reuse,visible).Actions.SequenceEqual(cold.Actions) &&
            cold.Candidates is [{Choice:[_,_,0,.5f,0,0,0,1,0,0]}, {Choice:[_,_,0,.5f,0,0,0,0,0,1]}] &&
            cold.Candidates.All(c=>c.Reuse[2]==.5f && c.Reuse[3]==0),
            "First-page scoring must use current action properties without a personal history.");
        foreach (var unqualified in new[] {skipped,state with {Preference=ReaderPreference.Standard},
            state with {Preference=ReaderPreference.Quiet}})
        {
            var general=Rank(unqualified,engine,visible);
            Check.That(general.Candidates is {Length:2} rows && rows.Zip(cold.Candidates!).All(pair=>
                    pair.First.Choice.SequenceEqual(pair.Second.Choice) && pair.First.Reuse.SequenceEqual(pair.Second.Reuse)),
                "A Standard reading or an insufficient decision history changed the non-personalized features.");
        }
        Check.That(Rank(state,engine,["listen"]).Candidates==null &&
            Rank(state,engine,["listen","missing"]).Candidates==null,
            "Forced or unknown alternatives were used for training.");

        var before=view.Choices.Select(c=>c.Id).ToArray();
        await library.PrepareChoicesAsync(view,null,null,visible:15,limit:1);
        var reopened=await library.GetAsync(view.Id);
        Check.That(samples.Count==0 && before.SequenceEqual(reopened.Choices.Select(c=>c.Id)) &&
            reopened.Revision==view.Revision && reopened.Minute==view.Minute && local.Calls==2,
            "Prefetch labeled a click, changed a saved menu or ignored the one-draft budget.");
        meter.Busy=true;
        await Check.ThrowsAsync<InvalidOperationException>(()=>Choose(view,"close"),"A competing writer should prevent a commit.");
        Check.That(samples.Count==0,"A failed save trained the model.");
        meter.Busy=false;
        var saved=await Choose(view,"close");
        await Choose(view,"close");
        var choices=samples.Single(b=>b.Rows[0].Task==PredictionTask.Choice).Rows;
        var approved=samples.Single(b=>b.Rows[0].Task==PredictionTask.DraftReuse).Rows;
        var performance=credit.Executor.Efficiency("forecast-test",view.Id,source.Digest);
        Check.That(performance.Decisions==1 && performance.Ready==1 && performance.WaitP95Ms>=0 &&
            performance.Unattempted==1 && credit.Executor.Efficiency("stranger",view.Id,source.Digest).Decisions==0,
            "Ready-on-selection or wait measurements doubled on replay or crossed reading ownership.");
        Check.That(saved.Delivery==TurnDelivery.Prepared && local.Calls==2 && choices.Length==2 &&
            choices.Count(c=>c.Label==1)==1 && choices.Single(c=>c.Label==1).Features[3]<.5 &&
            approved is [{Label:1}] && samples.All(PredictionSchema.Valid),
            "A confirmed choice must label only its original alternatives and the exact approved replay, once.");
        samples.Clear();
        var fork=await library.ForkAsync(saved.Id,state.Revision);
        var alternate=await library.WithSnapshot(fork).SetGenerationAsync(fork.Id,fork.Revision,settings);
        await library.PrepareChoicesAsync(alternate,null,null,visible:15,limit:1);
        var next=await Choose(alternate,"listen");
        Check.That(samples.Count==2 && samples.Single(b=>b.Rows[0].Task==PredictionTask.DraftReuse).Rows is [{Label:0}] &&
            samples.Single(b=>b.Rows[0].Task==PredictionTask.Choice).Rows.Single(r=>r.Label==1).Features[3]>.5,
            "An unprepared choice must label its ready sibling as discarded and itself as selected.");

        samples.Clear();
        await library.PrepareChoicesAsync(next,null,null,visible:15,limit:1);
        var updated=await library.BookmarkAsync(next.Id,next.Revision);
        await Check.ThrowsAsync<InvalidOperationException>(()=>Choose(next,"close"),"A stale page committed a choice.");
        await library.PrepareChoicesAsync(updated,null,null,visible:1,limit:1);
        await Choose(updated,updated.Choices[0].Id);
        Check.That(samples.Count==0,"A stale page or a single visible action supplied prediction labels.");
        var paired=Rank(state,engine,visible).Candidates!;
        var position=new ReadingPreparation.Position("forecast-test",state.Id,view.Revision,
            catalog.Latest.Single().Digest,settings,local.LocalWritingModel,null,null);
        new ReadingPreparation.Selection(position,"close",paired,visible).Observe(engine,true);
        Check.That(samples.Count==2 && samples.All(batch=>batch.Rows.Length==2 &&
            batch.Rows.Count(row=>row.Label==1)==1),"Sibling drafts from one choice were split across training windows.");
        samples.Clear();
        var standard=await library.StartAsync(book.Id);
        standard=await library.WithSnapshot(standard).SetGenerationAsync(standard.Id,standard.Revision,settings);
        await library.PrepareChoicesAsync(standard,null,null,visible:15,limit:1);
        Check.That(samples.Count==0 && standard.Preference==ReaderPreference.Standard,
            "The first page supplied a label before confirmation or changed the reader preference.");
        var firstSave=await Choose(standard,"close");
        Check.That(firstSave.Delivery==TurnDelivery.Prepared && samples.Count==2 &&
            samples.Single(b=>b.Rows[0].Task==PredictionTask.Choice).Rows is {Length:2} generic &&
            generic.All(r=>r.Baseline==.5 && r.Features[2]==0 && r.Features[4..7].All(v=>v==0)) &&
            samples.Single(b=>b.Rows[0].Task==PredictionTask.DraftReuse).Rows is [{Label:1}],
            "A confirmed first decision must label the visible alternatives and exact replay without personal history.");
        Console.WriteLine("Passed first-page prefetch, adaptive exclusions, confirmed labels, stale saves, discards and exact replay.");
    }

    private static void VerifyPolicy()
    {
        PrefetchPolicy.Option[] options=[
            new("A",.45,.72,.45,18000),new("B",.30,.96,.30,5000),
            new("C",.20,.98,.20,4000),new("D",.05,.85,.05,12000)];
        var shortWindow=PrefetchPolicy.Order(options,2,9000);
        Check.That(InferenceResources.ParseGpu("3600,8192,72")== (3600,8192,72) &&
            InferenceResources.ParseGpu("3600,8192,N/A") is {Utilization:null} &&
            InferenceResources.ParseGpu("9400,8192,86")==null,
            "Invalid telemetry was reported as device capacity.");
        var fewApprovals=options.ToArray();
        fewApprovals[0]=fewApprovals[0] with { Approval=.05 };
        PrefetchPolicy.Option[] rare=[new("brief",.93,1,.93,1000),new("slow",.07,1,.07,30000)];
        Check.That(PrefetchPolicy.Order(rare,1,30000).SequenceEqual(["slow"]) &&
            PrefetchPolicy.Order([rare[0],rare[1] with { Approval=.1 }],1,30000).SequenceEqual(["brief"]),
            "The 95th-percentile estimate ignored approval or a likely long wait.");
        Check.That(shortWindow.SequenceEqual(["A"]) &&
            PrefetchPolicy.Order(fewApprovals,2,9000).Order().SequenceEqual(["B","C"]) &&
            PrefetchPolicy.Order(options,1,20000).SequenceEqual(["A"]) &&
            PrefetchPolicy.Order(options,0,18000).Length==0 &&
            PrefetchPolicy.Order(options.Select(o=>o with {Approval=0}).ToArray(),4,30000).Length==0,
            $"Expected wait and compute costs did not respect the useful window. Got {string.Join(',',shortWindow)}.");
    }

    private static void CheckContinuation(PublishedBook source)
    {
        var opening=source.StartReading(null);
        var forecast=StoryEngine.Apply(source.Book,opening,"listen");
        var predictions=new PredictionEngine([], _=>{});
        var next=ReaderLibrary.PlanNext(source,opening,forecast,predictions,default)
            ?? throw new InvalidOperationException("The eligible follow-up was not projected.");
        var scheduler=new PredictiveScheduler(TimeProvider.System);
        scheduler.Forecast("one",opening.Id,"fixture",45000,4,false,0,null,null,null,false);
        scheduler.RememberNext("one",opening.Id,next);
        NextDecision? Lookup(string owner,string[] ids)=>scheduler.PlannedNext(owner,opening.Id,source.Digest,
            forecast.Revision,forecast.SceneId,ids);
        Check.That(opening.Turns.Count==0 && forecast.Turns.Count==1 && next.Visible.Contains(next.Preferred) &&
            Lookup("one",next.Visible)==next && Lookup("two",next.Visible)==null &&
            Lookup("one",[next.Preferred])==null &&
            ReaderLibrary.PlanNext(source,opening,StoryEngine.Apply(source.Book,opening,"close"),predictions,default)==null,
            "An unverified follow-up changed the reading, crossed owners or ignored an ending.");
        scheduler.Forget("one",opening.Id);
        Check.That(Lookup("one",next.Visible)==null,"A deleted reading retained its projected menu.");
    }
}
