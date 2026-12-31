using Numa.Core;

namespace Numa.Intelligence;

internal static class DramaticIrony
{
    // A prior assertion is evidence of what was said, never what its speaker now
    // believes. Changing that speaker's private memories must not alter this list.
    internal static IReadOnlyList<string> Contrasts(BookEdition book,Scene scene,Reading state)
    {
        if (state.Branch!=null || scene.Interventions.Count!=0 || !AuthorialIntegrity.CanRewrite(book,scene))
            return [];
        var entries=AccountReview.Entries(book,scene,state)
            .Where(e=>e.Supporting && e.Row is {Conflict:true,Stale:false}).ToArray();
        var result=new List<string>();
        foreach (var reported in entries.Where(e=>!e.Row.Direct && e.Memory.ReportedBy!=null &&
                     e.Memory.ReportedBy!=scene.ViewpointId).GroupBy(e=>e.Row.Topic))
        {
            var direct=entries.FirstOrDefault(e=>e.Row.Direct && e.Row.Topic==reported.Key);
            if (direct==null) continue;
            var spoken=reported.FirstOrDefault(e=>StatementMeaning.Disagree(direct.Memory,e.Memory));
            if (spoken==null) continue;
            var evidence=$"Heard earlier — {spoken.Memory.Item} Direct observation — {direct.Memory.Item}";
            if (evidence.Length<=480 && !evidence.Any(char.IsControl) &&
                PassageSafety.Allows(book,scene,state,evidence)) result.Add(evidence);
            if (result.Count==2) break;
        }
        return result;
    }
}
