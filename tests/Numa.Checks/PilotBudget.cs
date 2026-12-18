using System.Text.Json;

namespace Numa.Checks;

// Development thresholds. Never use these measurements to authorize a charge.
internal static class PilotBudget
{
    internal static void Report(string run)
    {
        var json=JsonSerializerOptions.Web;
        var receipts=Directory.GetFiles(run,"usage-*.json").Order(StringComparer.Ordinal)
            .Select(path=>JsonSerializer.Deserialize<PilotTransport.Receipt>(File.ReadAllText(path),json)!).ToArray();
        var turns=JsonSerializer.Deserialize<StoryPilot.Turn[]>(File.ReadAllText(Path.Combine(run,"turns.json")),json)!;
        var summary=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(run,"summary.json")));
        var text=receipts.Where(r=>r.Model!=PilotTransport.Speech).ToArray();
        var audio=receipts.Where(r=>r.Model==PilotTransport.Speech).ToArray();
        if(turns.Length!=24 || audio.Length!=4 || receipts.Any(r=>r.Cost is null or <0 || r.Cost>r.Held) ||
            !summary.GetProperty("live").GetBoolean() || receipts.Length!=summary.GetProperty("calls").GetInt32() ||
            summary.GetProperty("billed").GetDecimal()!=receipts.Sum(r=>r.Cost) || turns.Sum(t=>t.Cost)!=text.Sum(r=>r.Cost) ||
            audio.Select(r=>r.Generation).Distinct().Count()!=4 || audio[1].Voice!=audio[3].Voice ||
            audio.Select(r=>r.Voice).Distinct().Count()!=3)
            throw new InvalidDataException("Expected a complete pilot with reconciled usage and stable voices.");
        var alerts=new List<string>();
        static decimal Percentile(IEnumerable<decimal> values,decimal fraction)
        {
            var sorted=values.Order().ToArray();
            return sorted[(int)Math.Ceiling(sorted.Length*fraction)-1];
        }
        object Check(string name,decimal observed,decimal target)
        {
            if(observed>target)alerts.Add(name);
            return new {observed,target};
        }
        var perTurn=turns.Average(t=>t.Cost);
        var report=new
        {
            routeTurns=turns.Length,
            meanUsd=Check("meanUsd",perTurn,.03m),
            p95Usd=Check("p95Usd",Percentile(turns.Select(t=>t.Cost),.95m),.05m),
            p50ms=Check("p50ms",Percentile(turns.Select(t=>(decimal)t.Milliseconds),.5m),8000),
            p95ms=Check("p95ms",Percentile(turns.Select(t=>(decimal)t.Milliseconds),.95m),20000),
            projected100TurnsUsd=Check("projected100TurnsUsd",perTurn*100,3m),
            maxVoiceSampleMs=Check("maxVoiceSampleMs",audio.Max(r=>r.Milliseconds),5000),
            maxVoiceSampleUsd=Check("maxVoiceSampleUsd",audio.Max(r=>r.Cost!.Value),.002m),
            byRole=receipts.GroupBy(r=>r.Model).Select(group=>new{model=group.Key,requests=group.Count(),
                usd=group.Sum(r=>r.Cost),p95ms=Percentile(group.Select(r=>(decimal)r.Milliseconds),.95m)}),
            alerts
        };
        Console.WriteLine(JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
    }
}
