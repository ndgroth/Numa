namespace Numa.Core;

public sealed partial class Scene
{
    // Built once at validation. A change only revisits the connected chapters.
    internal ILookup<(string Actor,string Key),Scene>? EvidenceUsers { get; set; }
}

public static partial class CharacterReality
{
    private static bool HasOrigin(Impression cue) => cue.CarryFrom!=null || cue.SupersedesKey!=null ||
        cue.OriginId!=null || cue.OriginLabel!=null || cue.OriginKey!=null;

    public static bool Requires22(CharacterRealityRules? rules) =>
        rules?.Impressions?.Any(i=>i!=null && HasOrigin(i))==true ||
        rules?.Deductions?.Any(d=>d?.Discussion?.Persuasion!=null)==true;

    private const int MaxCorrections=8;

    internal static void ValidateEvidence(BookEdition book)
    {
        if (book.FormatVersion<22) return;
        var sites=book.Scenes.Where(s=>s.World?.Reality!=null).ToArray();
        if (!sites.Any(s=>Requires22(s.World!.Reality))) return;
        var cues=sites.SelectMany(site=>site.World!.Reality!.Impressions.Select(cue=>(site,cue))).ToArray();
        var originals=cues.Where(x=>x.cue.CarryFrom==null).ToLookup(x=>(x.cue.ObserverId,x.cue.Key));
        var consumers=cues.ToLookup(x=>(x.cue.ObserverId,x.cue.Key),x=>x.site);
        var references=new List<((string Actor,string Key) Id,Scene Site)>();
        Impression Original(string actor,string key,out Scene site)
        {
            if (originals[(actor,key)].Take(2).ToArray() is not [var source] || source.cue.Kind!="clue")
                throw new BookValidationException($"'{key}' needs one original clue for '{actor}'.");
            site=source.site;
            return source.cue;
        }
        foreach (var (site,cue) in cues)
        {
            var actor=cue.ObserverId;
            if (cue.CarryFrom is { } location)
            {
                var source=Original(actor,cue.Key,out var from);
                if (from.Id!=location || from==site || cue.Text!=source.Text ||
                    cue.Shareable && !source.Shareable || cue.OriginId!=null &&
                    (cue.OriginId!=source.OriginId || cue.OriginLabel!=source.OriginLabel || cue.OriginKey!=source.OriginKey))
                    throw new BookValidationException($"'{site.Id}' must cite the original scene, observer and wording of '{cue.Key}'.");
                references.Add(((actor,cue.Key),site));
            }
            if (cue.OriginKey is { } attribution)
            {
                Original(actor,attribution,out _);
                foreach (var user in consumers[(actor,cue.Key)]) references.Add(((actor,attribution),user));
            }
            if (cue.SupersedesKey==null) continue;
            Original(actor,cue.Key,out _);
            var prior=cue.SupersedesKey;
            for (int n=0;prior!=null;n++)
            {
                if (n>=MaxCorrections || prior==cue.Key)
                    throw new BookValidationException($"'{cue.Key}' has a circular or overly long correction history.");
                var previous=Original(actor,prior,out _);
                foreach (var user in consumers[(actor,prior)]) references.Add(((actor,cue.Key),user));
                prior=previous.SupersedesKey;
            }
        }
        var lookup=references.Distinct().ToLookup(x=>x.Id,x=>x.Site);
        if (lookup.Any(group=>group.Count()>32))
            throw new BookValidationException("Limit a clue to 32 linked scenes.");
        var linked=references.Select(r=>r.Site).ToHashSet();
        foreach (var site in sites)
            if (linked.Contains(site) || Requires22(site.World!.Reality) ||
                site.World!.Reality!.Impressions.Any(c=>lookup.Contains((c.ObserverId,c.Key))))
                site.EvidenceUsers=lookup;
    }

    public static CharacterExperience? SourceReceipt(Scene scene,Reading state,string actor,string key)
    {
        var cue=scene.World?.Reality?.Impressions.FirstOrDefault(c=>c.ObserverId==actor && c.Key==key);
        if (Latest(state,actor,key) is { Kind:"report",State:"reported",OriginLabel:not null } report &&
            report.SceneId==scene.Id && Current(state,report) &&
            scene.World?.Reality?.Reports.Any(r=>r.ToId==actor && r.Key==key)==true) return report;
        if (cue==null || Latest(state,actor,key) is not
            { Kind:"impression",State:"observed",Detail:not null } source ||
            source.SceneId!=(cue.CarryFrom ?? scene.Id) || !Current(state,source)) return null;
        return source;
    }

    // A replacement may supply a new measurement. It never makes the old
    // wording true or grants a detail from a clue the actor failed to see.
    private static CharacterExperience? MeasurementReceipt(Scene scene,Reading state,string actor,string key)
    {
        if (SourceReceipt(scene,state,actor,key) is { Kind:"impression" } direct) return direct;
        var entry=Latest(state,actor,key);
        for (int depth=0;depth<MaxCorrections && entry?.ReplacedBy!=null;depth++)
        {
            entry=Latest(state,actor,entry.ReplacedBy);
            if (entry is { Kind:"impression",State:"observed",Detail:not null } && Current(state,entry)) return entry;
        }
        return null;
    }

    private sealed partial class Encounter
    {
        public void Revise(int start)
        {
            if (scene.EvidenceUsers==null) return;
            var changes=state.ExperienceHistory.Skip(start)
                .Where(e=>e.Kind=="impression" && e.State=="observed").ToArray();
            var affected=new HashSet<(string Actor,Scene Site)>();
            foreach (var e in changes)
            {
                var prior=rules.Impressions.First(c=>c.ObserverId==e.ActorId && c.Key==e.Key).SupersedesKey;
                // A correction can arrive first. Retire the obsolete key even
                // then so a later copy cannot replace a known precise reading.
                if (prior!=null)
                    Update(Entry(e.ActorId,prior,"impression","superseded",null) with
                        { ReplacedBy=e.Key,SourceRevision=e.SourceRevision });
                foreach (var target in scene.EvidenceUsers[(e.ActorId,e.Key)])
                    if (target!=scene) affected.Add((e.ActorId,target));
            }
            foreach (var (actor,target) in affected)
            {
                // Only revise earlier decisions. Never run another scene's
                // observations, cast movements, reports or first encounter.
                var other=new Encounter(target,state,target.World!.Reality!,null);
                other.Infer(actor);
                other.Calculate(actor);
            }
        }
    }
}
