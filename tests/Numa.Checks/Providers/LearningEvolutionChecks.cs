using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LearningEvolutionChecks
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    internal static void Run()
    {
        var clock=new Clock();
        var monitor=new LearningMonitor();
        monitor.Start(clock);
        monitor.Refresh(new(null,"Collecting",0,0,[],[],0),true);
        Check.That(monitor.Snapshot().State=="Awaiting observations","Idle hosts were marked unhealthy.");
        monitor.Collected();
        clock.Now+=TimeSpan.FromSeconds(31);
        monitor.RecordTick(true);
        Check.That(monitor.Snapshot().State=="Collection stalled","A stalled write appeared healthy.");
        monitor.Written(1);
        monitor.Refresh(null,false);
        Check.That(monitor.Snapshot() is {State:"Refresh failed",TrainingFailures:1},
            "A failed refresh was hidden.");
        monitor.Refresh(new(null,"Collecting",21,0,[],[],0),true);
        clock.Now+=TimeSpan.FromMinutes(11);
        monitor.RecordTick(true);
        monitor.Refresh(new(null,"Collecting",41,0,[],[],0),true);
        Check.That(monitor.Snapshot().State=="Training stalled","A non-advancing training window was missed.");
        monitor.Refresh(new(null,"Collecting",41,41,[],[],0),true);
        Check.That(monitor.Snapshot().State=="Healthy","Training failed to recover.");
        var host=new ReadingPredictions();
        var first=new ResourceSample(clock.Now.AddSeconds(-12),40,3_000_000_000,null,1024,null);
        var later=first with {MeasuredAt=clock.Now,CpuPercent=95};
        PredictionRefinement.ObserveCapacity(first,first,0,clock.Now,host.Current);
        PredictionRefinement.ObserveCapacity(first,later with {CpuPercent=null},0,clock.Now,host.Current);
        PredictionRefinement.ObserveCapacity(first,later,0,clock.Now,host.Current);
        Check.That(host.Drain().Select(PredictionFiles.DecodeBatch).ToArray() is
            [{Rows:[{Task:PredictionTask.ResourcePressure,Label:1,Baseline:0}]}],
            "Capacity monitoring must pair distinct valid samples and keep predictions separate from labels.");

        var beats=Enumerable.Range(1,12).Select(i=>new NarrativeBeat(i,1,1,0,i%2==0,true,false,false)).ToArray();
        var repeated=NarrativeForecast.Measure(beats);
        beats[^1]=beats[^1] with {Encounter=true,Callback=true,Tension=8};
        var different=NarrativeForecast.Measure(beats);
        Check.That(repeated is {RepeatedBeats:12,Surprise:<.3} && different is {Surprise:>.7,RepeatedBeats:0} &&
            NarrativeForecast.Measure([..beats[..^1],beats[^1] with {Turn=20}]).Surprise==null,
            "The structural forecast missed a repeated sequence, a break or a gap.");

        var threads=new NarrativeThread[] {
            new("incident","Skipped",NarrativeThreadState.Resurfacing,1,6,7,true),
            new("intention","Private",NarrativeThreadState.Dormant,1,3,7,false),
            new("incident","Old route",NarrativeThreadState.Developing,1,7,3,false) };
        var order=NarrativePredictions.PrioritizeThreads(["A first cue","Old route","One last cue"],
            threads,9,PredictionEngine.Disabled);
        Check.That(order.SequenceEqual(["Old route","A first cue","One last cue"]),
            "Only eligible visible cues can be reordered.");

        ReaderTaste Taste(double interest)
        {
            var vector=Enumerable.Repeat(.5,ReaderSignal.Width).ToArray();
            vector[1]=interest;
            return new(12,vector,vector);
        }
        var a=Taste(.9);
        var b=Taste(.1);
        Check.That(ReaderTaste.Match([a,a,a,b,b,b]) is {Groups:2,Center:not null} group &&
            group.Center[1]>.6 && ReaderTaste.Match([b,b,b,a,a,a]).Center![1]<.4 &&
            ReaderTaste.Match([a with {Decisions=7}]).Center==null,
            "The nearest preference group ignored context or used an unqualified history.");
        var moved=ReaderTaste.Add(a,new(b.Recent));
        Check.That(moved.Recent[1]<moved.History[1] && a.Recent[1]==.9,
            "A new preference must move recent history faster without changing the prior snapshot.");
        Console.WriteLine("Passed learning health recovery, private clustering, measured pressure and narrative structure.");
    }
}
