namespace Numa.Intelligence;

// Measurement only. No prompts, text or automatic change of provider.
internal sealed record ModelEvidence(string Route,string Task,string Language,bool Long,bool? Resident,
    int LatencyMs,int? InputTokens,int? OutputTokens,bool Answered,bool Grounded,int? CostCents);
internal sealed record ModelSuitability(string Task,string Route,int Accepted,int Total,int P95Ms,
    int? ColdPenaltyMs,bool Eligible);

internal static class ModelComparison
{
    internal static IReadOnlyList<ModelSuitability> For(IEnumerable<ModelEvidence> results,string? resident=null)
    {
        var ranking=new List<ModelSuitability>();
        foreach (var group in results.GroupBy(r=>(r.Task,r.Route)))
        {
            var runs=group.ToArray();
            int[] times=runs.Select(r=>r.LatencyMs).Order().ToArray();
            var warm=runs.Where(r=>r.Resident==true).Select(r=>r.LatencyMs).ToArray();
            var cold=runs.Where(r=>r.Resident==false).Select(r=>r.LatencyMs).ToArray();
            int? penalty=warm.Length>0 && cold.Length>0 ? Math.Max(0,(int)(cold.Average()-warm.Average())) : null;
            bool complete=new[]{"English","French"}.All(l=>runs.Any(r=>r.Language==l && r.Long) &&
                runs.Any(r=>r.Language==l && !r.Long));
            int accepted=runs.Count(r=>r.Answered && r.Grounded);
            ranking.Add(new(group.Key.Task,group.Key.Route,accepted,runs.Length,
                times[(int)Math.Ceiling(.95*times.Length)-1],penalty,complete && accepted==runs.Length));
        }
        // Do not charge a cold start twice. Prefer an already resident model
        // inside the uncertainty interval of a costly model switch.
        return ranking.OrderBy(r=>r.Task,StringComparer.Ordinal).ThenByDescending(r=>r.Eligible)
            .ThenByDescending(r=>(double)r.Accepted/r.Total)
            .ThenBy(r=>r.P95Ms-(r.Route==resident ? r.ColdPenaltyMs ?? 0 : 0))
            .ThenBy(r=>r.Route,StringComparer.Ordinal).ToArray();
    }
}
