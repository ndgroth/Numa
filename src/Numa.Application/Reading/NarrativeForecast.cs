namespace Numa.Web.Services;

// Compare structures rather than wording. The current beat is never used to
// train its own expectation. These are editorial cues, not story events.
public sealed record NarrativeForecast(int? NextTension,double? Surprise,int RepeatedBeats,string Direction)
{
    internal static NarrativeForecast Measure(IReadOnlyList<NarrativeBeat> history)
    {
        static int Kind(NarrativeBeat b)=>(b.Consequence?1:0) | (b.Encounter?2:0) |
            (b.Callback?4:0) | (b.Intensity>=5?8:0) | (b.Voluntary?16:0);
        var beats=history.TakeLast(32).ToArray();
        // Missing or ineligible turns separate viewpoints or source windows.
        int start=0;
        for (int i=1;i<beats.Length;i++)
            if (beats[i].Turn!=beats[i-1].Turn+1) start=i;
        beats=beats[start..];
        if (beats.Length<4) return new(null,null,0,"Gathering evidence");
        var kinds=beats.Select(Kind).ToArray();
        int repeat=0;
        for(int period=1;period<=Math.Min(4,beats.Length/3);period++)
        {
            int run=period;
            while (run<beats.Length && kinds[^(run+1)]==kinds[^(run+1-period)]) run++;
            if (run>=3*period) repeat=Math.Max(repeat,run);
        }
        // Empirical chance of an unfamiliar continuation after the preceding
        // structure. Abstain until we have seen that context three times.
        var previous=Enumerable.Range(1,kinds.Length-2).Where(i=>kinds[i-1]==kinds[^2]).ToArray();
        double? surprise=previous.Length<3 ? null :
            1-(previous.Count(i=>kinds[i]==kinds[^1])+1d)/(previous.Length+2);
        var transitions=Enumerable.Range(1,beats.Length-1).Where(i=>kinds[i-1]==kinds[^1]).TakeLast(6).ToArray();
        double trend=transitions.Length>=2
            ? transitions.Average(i=>beats[i].Tension-beats[i-1].Tension)
            : (beats[^1].Tension-beats[^4].Tension)/3d;
        int next=Math.Clamp(beats[^1].Tension+(int)Math.Round(trend),0,10);
        string direction=next>=7 ? "Give the last consequence room to register if the scene permits." :
            repeat>=6 && surprise<=.3 ? "Vary the rhythm of the next exchange without adding an event." :
            next<=2 && beats.TakeLast(4).All(b=>!b.Consequence) ? "Keep the next passage concise and foreground an existing action." :
            "Follow the current scene.";
        return new(next,surprise,repeat,direction);
    }

    internal string Advice(string original,NarrativePredictions.Forecast? pace)
    {
        if (NextTension==null) return original;
        if (NextTension>=7 || RepeatedBeats>=6 && Surprise<=.3) return Direction;
        if (pace?.Answer is {Learned:true,Score:>=.7}) return "Let an established detail linger without adding an event.";
        if (pace?.Answer is {Learned:true,Score:<=.2} && NextTension<4) return "Keep the next passage concise.";
        return original;
    }
}

internal static partial class NarrativePredictions
{
    internal static float[] ThreadInputs(NarrativeThread thread,int turn,int related,int shown) =>
        [Scale(turn-thread.IntroducedAt,64),Scale(turn-thread.LastChangedAt,24),
         Scale(thread.Developments,8),thread.State==NarrativeThreadState.Resurfacing ? 1 : 0,
         thread.State==NarrativeThreadState.Dormant ? 1 : 0,Scale(related,Math.Max(1,shown))];

    // Reorder only already disclosed cues. Never fill a gap with the name
    // of an internal thread, a missed opportunity or an unconfirmed intention.
    internal static string[] PrioritizeThreads(string[] visible,IReadOnlyList<NarrativeThread> threads,
        int revision,PredictionEngine engine)
    {
        if (visible.Length<2) return visible;
        var open=threads.Where(t=>t.Open && !t.Missed && t.Kind!="intention" && t.LastChangedAt<=revision).Take(16)
            .Select(t=>(Thread:t,Terms:ContinuityHistory.Words(t.Label).Take(40).ToHashSet(StringComparer.Ordinal))).ToArray();
        double Score(string cue)
        {
            var words=ContinuityHistory.Words(cue).Distinct().Take(40).ToArray();
            var matches=open.Where(t=>cue==t.Thread.Label || words.Count(t.Terms.Contains)>=2).ToArray();
            if (matches.Length!=1) return 0;
            var thread=matches[0].Thread;
            var baseline=thread.State==NarrativeThreadState.Dormant ? 0 : .25;
            var estimate=engine.Ask(PredictionTask.ThreadImportance,ThreadInputs(thread,revision,0,0),baseline);
            return estimate.Learned ? estimate.Score : Math.Min(.5,thread.Developments/12d);
        }
        return visible.OrderByDescending(Score).ToArray();
    }
}
