using Numa.Intelligence;
using Numa.Learning;

namespace Numa.Checks;

internal static class SchedulerChecks
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    internal static void Run()
    {
        VerifySeries();
        var clock=new Clock();
        var scheduler=new PredictiveScheduler(clock);
        var id=Guid.NewGuid();
        PreparationEstimate Plan(int ms,bool battery=false,int ahead=0,double cpu=12,long ram=8_000_000_000L,
            int vram=1024,string model="a")=>
            scheduler.Forecast("one",id,model,ms,4,battery,ahead,cpu,ram,vram,false);
        var initial=Plan(45000);
        scheduler.Measured("a",9000);
        var fast=Plan(45000);
        var loaded=new Numa.Web.Services.ModelResidency("llama.cpp","a",true,4096,8192,128,8,clock.Now,50,7200);
        PreparationEstimate Probe(int ms,Numa.Web.Services.ModelResidency state,int queued=0)=>
            scheduler.Forecast("one",id,"a",ms,4,false,queued,null,null,null,false,residency:state);
        Check.That(Probe(700,loaded).Choices==0 && Probe(5000,loaded).Choices==1 &&
            Probe(5000,loaded with {Loaded=false}) is {Choices:0,StartupMs:7150} &&
            Probe(45000,loaded with {Loaded=false},1).Choices==0 &&
            Probe(45000,loaded with {Model="b"}).Residency==null &&
            Probe(45000,loaded with {ObservedAt=clock.Now.AddMinutes(-1)}).Residency==null,
            "Cold startup, queue pressure, tiny windows or stale model observations were ignored.");
        PreparationEstimate WithUse(int reused,int wasted)=>
            scheduler.Forecast("one",id,"a",45000,4,false,0,null,null,null,false,new(reused,wasted));
        Check.That(WithUse(0,7).Choices==4 && WithUse(2,6).Choices==2 &&
            WithUse(1,8) is {Choices:1,Discarded:8,Reused:1} &&
            WithUse(4,6).Choices==4,"Optional work should adapt only to sufficient evidence, then recover.");
        Check.That(!initial.RecentlyUsed && fast.RecentlyUsed && fast.Choices>initial.Choices && fast.Choices==4 &&
            Plan(45000,true).Choices==1 && Plan(45000,cpu:95).Choices==1 &&
            Plan(45000,ram:100000000).Choices==0 && Plan(45000,ahead:3).Choices==1 &&
            Plan(45000,ahead:8).Choices==0 && Plan(0).Choices==0 && Plan(45000,vram:300).Choices==4 &&
            Plan(45000,vram:300,model:"b").Choices==1, "Preparation scheduling did not respect measured capacity.");
        scheduler.Measured("a",51000);
        Check.That(Plan(45000).Choices<fast.Choices && scheduler.Last("another",id)==null,
            "The scheduler ignored a slower response or shared a reading forecast.");
        clock.Now=clock.Now.AddMinutes(6);
        Check.That(!Plan(45000).RecentlyUsed,"A stale load hint survived.");
        scheduler.Forget("one",id);
        Check.That(scheduler.Last("one",id)==null,"A deleted reading kept its preparation estimate.");
        Console.WriteLine("Passed adaptive drafting, queue pressure, memory, battery and model expiry.");
    }

    private static void VerifySeries()
    {
        var clock=new Clock();
        var scheduler=new PredictiveScheduler(clock);
        var id=Guid.NewGuid();
        PreparationWindow screen=new(174,10000,500,null,null,false,true,12000,1);
        PreparationEstimate Plan(PreparationWindow window,string owner="one")=>
            scheduler.Forecast(owner,id,"host",60000,4,false,0,null,null,null,false,screen:window);
        Check.That(Plan(screen with {StopProbability=.9}).Choices==0 &&
            Plan(screen with {StopProbability=double.NaN}).Outlook?.WordsPerMinute==null,
            "An imminent pause loaded a cold model, or invalid client measurements were trusted.");
        var values=Enumerable.Range(0,32).Select(i=>8000f+200*(i%4)).ToArray();
        foreach (var sample in values)
        {
            scheduler.Measured("host",sample);
            scheduler.Decided("one",id,2400);
        }
        Check.That(Plan(screen with {SessionRemainingMs=300}).Choices==0 &&
            Plan(screen with {Lingering=true,ElapsedMs=9000}).AvailableMs==3400 &&
            Plan(screen,"other").Outlook?.DecisionMs==null,
            "Visible-session bounds, deliberation or owner isolation regressed.");
        int fitted=0;
        scheduler.RefineSeries(data=>{fitted++; return new(9000,false);},default);
        scheduler.RefineSeries(data=>{fitted++; return default;},default);
        Check.That(fitted==2 && Plan(screen).Outlook is
            {TimeSeries:true,WordsPerMinute:174,DecisionMs:4050,Pictures:1,AudioMs:12000},
            "A timing series refitted without fresh data or lost its bounded forecast.");
        foreach (int i in Enumerable.Range(0,4)) scheduler.Measured("host",10000+i);
        scheduler.RefineSeries(_=>new(null,true),default);
        Check.That(Plan(screen) is {Choices:1,Outlook.Anomaly:true},"A timing spike did not constrain drafts.");
        scheduler.Forget("one",id);
        Check.That(Plan(screen).Outlook?.DecisionMs==null,"Deleted timing history was reused.");
        var forecast=ReadingSeries.Forecast(values);
        values[^1]=120000;
        Check.That(ReadingSeries.Forecast(values).Spike && !ReadingSeries.Forecast([float.NaN]).Spike,
            "ML.NET missed an exceptional interval or accepted malformed data.");
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture==System.Runtime.InteropServices.Architecture.X64 &&
            OperatingSystem.IsWindows())
            Check.That(forecast.NextMs is >0 and <=180000,"The bundled SSA forecaster returned no estimate.");
        Console.WriteLine($"Passed ML.NET timing spike detection, scheduling and session limits. SSA forecast {forecast.NextMs} ms.");
    }
}
