namespace Numa.Core;

public static partial class CharacterReality
{
    // The full journal remains available to the observer. Only surface new
    // evidence and changes to a conclusion on the turn that caused them.
    private static string? NewFinding(BookEdition book,Scene scene,Reading state,CharacterExperience entry)
    {
        var previous=state.ExperienceHistory.FindLast(e=>e.Revision<entry.Revision && e.ActorId==entry.ActorId &&
            e.Kind==entry.Kind && e.Key==entry.Key);
        if (previous?.State==entry.State && previous.Detail==entry.Detail && Current(state,previous)) return null;
        if (entry.Kind=="impression")
            return entry.State=="observed" && scene.World!.Reality!.Impressions.Any(c=>
                c.Key==entry.Key && c.ObserverId==entry.ActorId && (c.ActionId!=null || c.CorrectionKey!=null)) ?
                entry.Detail : null;
        if (entry.Kind is "assertion" or "investigation" && entry.State!="unknown") return entry.Detail;
        if (entry.State is "confirmed" or "refuted" or "estimated") return entry.Detail;
        if (previous?.State is not ("confirmed" or "estimated")) return null;
        // A downstream inference can lose all its support at once. Do not
        // repeat its former conclusion as if the observer still believed it.
        return entry.Detail ?? (StoryEnvironment.French(book) ?
            "Les indices ne suffisent plus à établir cette conclusion." :
            "The evidence no longer supports that conclusion.");
    }

    // At most twelve rules. A partial ordering is a validation failure, even
    // when an alternative route could otherwise bypass a cycle.
    private static List<Deduction> Ordered(IReadOnlyList<Deduction> rules)
    {
        var pending=rules.ToDictionary(d=>(d.ActorId,d.Key));
        var ordered=new List<Deduction>(rules.Count);
        while (pending.Count>0)
        {
            var next=pending.Values.FirstOrDefault(d=>d.Routes.All(route=>
                route.All(key=>!pending.ContainsKey((d.ActorId,key)))));
            if (next==null) break;
            ordered.Add(next);
            pending.Remove((next.ActorId,next.Key));
        }
        return ordered;
    }

    // Recompute from the actor's underlying receipts only. A saved
    // conclusion is never accepted as independent evidence of itself.
    public static bool Supported(Scene scene,Reading state,string actorId,string key) =>
        scene.World?.Reality is { Deductions.Count:>0 } rules &&
        ResolveDeductions(rules,state,actorId).GetValueOrDefault(key)?.State=="confirmed";

    private sealed record Inference(string State,string? Words,int? Expires,ulong Evidence=0);
    private readonly record struct Proof(ulong Roots,ulong Evidence,int? Expires);

    private static Dictionary<string,Inference> ResolveDeductions(CharacterRealityRules rules,Reading state,string actor)
    {
        var style=rules.Reasoning.FirstOrDefault(r=>r.ActorId==actor);
        var needed=style?.EvidenceNeeded ?? 2;
        var proofs=new Dictionary<string,Proof[]>(StringComparer.Ordinal);
        var potential=new Dictionary<string,int?>(StringComparer.Ordinal);
        var results=new Dictionary<string,Inference>(StringComparer.Ordinal);
        // Keep the actual citations separate from the independent origins.
        // A selected copy may have different wording from the first report.
        var roots=new Dictionary<string,ulong>(StringComparer.Ordinal);
        void Admit(CharacterExperience item,int index)
        {
            int? expires=item.Expires;
            if (item.OriginKey is { } key)
            {
                if (Attribution(state,item)==null) return;
                if (Latest(state,item.ActorId,key)?.Expires is int until) expires=Math.Min(until,expires ?? until);
            }
            string origin=item.OriginId is { } id ? "id/"+id : "text/"+StoryEngine.NormalizeWords(item.Detail ?? "");
            ulong bit=1UL<<index;
            roots.TryAdd(origin,bit);
            proofs[item.Key]=[new(roots[origin],bit,expires)];
        }
        for (int i=0;i<rules.Impressions.Count;i++)
        {
            var cue=rules.Impressions[i];
            if (cue.ObserverId!=actor || Latest(state,actor,cue.Key) is not { } m || !Current(state,m) ||
                cue.CarryFrom!=null && (cue.CarryFrom!=m.SceneId || m.Kind!="impression")) continue;
            potential[cue.Key]=m.Expires;
            if (m.State!="observed") continue;
            Admit(m,i);
        }
        for (int i=0;i<rules.Reports.Count;i++)
        {
            var link=rules.Reports[i];
            if (link.ToId!=actor || Latest(state,actor,link.Key) is not { Kind:"report" } report ||
                !Current(state,report)) continue;
            potential[link.Key]=report.Expires;
            // An uncredited or doubted account may suggest a hypothesis.
            if (report is { State:"reported",OriginId:not null,OriginLabel:not null } && report.SubjectId==link.FromId)
                Admit(report,rules.Impressions.Count+i);
        }

        foreach (var inference in Ordered(rules.Deductions).Where(d=>d.ActorId==actor))
        {
            if (inference.ContraryClues.FirstOrDefault(proofs.ContainsKey) is { } contrary)
            {
                var correction=proofs[contrary];
                results[inference.Key]=new("refuted",inference.Refutation,correction[0].Expires,correction[0].Evidence);
                continue;
            }
            var supported=inference.Routes.SelectMany(route=>Independent(route,needed,proofs))
                .Distinct().OrderByDescending(p=>p.Expires ?? int.MaxValue).Take(MaxProofs).ToArray();
            if (supported.Length>0)
            {
                proofs[inference.Key]=supported;
                potential[inference.Key]=supported[0].Expires;
                results[inference.Key]=new("confirmed",inference.Conclusion,supported[0].Expires,supported[0].Evidence);
                continue;
            }
            var clues=inference.Routes.SelectMany(route=>route).Where(potential.ContainsKey).ToArray();
            if (clues.Length==0)
            {
                results[inference.Key]=new("unknown",null,null);
                continue;
            }
            var bias=style?.BiasClue is { } trigger && clues.Contains(trigger);
            var expires=clues.Select(c=>potential[c]).OrderByDescending(t=>t ?? int.MaxValue).First();
            potential[inference.Key]=expires;
            results[inference.Key]=new("tentative",bias ? style!.FavouredHypothesis : inference.Hypothesis,expires);
        }
        return results;
    }

    // Keep a bounded set of independent explanations. Discarding an excess
    // path is conservative: it can never turn weak evidence into proof.
    private const int MaxProofs=64;
    private static IEnumerable<Proof> Independent(IReadOnlyList<string> route,int needed,
        Dictionary<string,Proof[]> known)
    {
        var options=route.Where(known.ContainsKey).Select(k=>known[k]).ToArray();
        if (options.Length<needed) return [];
        var candidates=new HashSet<Proof>[needed+1];
        for (int i=0;i<=needed;i++) candidates[i]=[];
        candidates[0].Add(new(0,0,null));
        foreach (var paths in options)
            for (int n=needed;n>0;n--)
            {
                foreach (var prior in candidates[n-1])
                {
                    if (candidates[n].Count>=MaxProofs) break;
                    foreach (var path in paths)
                    {
                        if ((path.Roots & prior.Roots)!=0) continue;
                        int? expiry=prior.Expires is int left && path.Expires is int right ?
                            Math.Min(left,right) : prior.Expires ?? path.Expires;
                        candidates[n].Add(new(prior.Roots|path.Roots,prior.Evidence|path.Evidence,expiry));
                        if (candidates[n].Count>=MaxProofs) break;
                    }
                }
            }
        return candidates[needed];
    }
}
