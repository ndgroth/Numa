namespace Numa.Core;

public static partial class CharacterReality
{
    private static CharacterExperience? Latest(Reading state,string actor,string key) =>
        state.ExperienceHistory.FindLast(e=>e.ActorId==actor && e.Key==key && e.Revision<=state.Revision && e.Minute<=state.Minute &&
            e.Kind is "impression" or "deduction" or "calculation" or "assertion" or "claim" or "disposition" or "group" or "report"
                or "investigation" or "explanation");

    private static bool Current(Reading state,CharacterExperience? entry) =>
        entry!=null && entry.ReplacedBy==null && (entry.Expires==null || state.Minute<entry.Expires);

    internal static bool Meets(Reading state,string actor,ExperienceRequirement requirement)
    {
        var known = Latest(state,actor,requirement.Key);
        return Current(state,known) && known!.State==requirement.State;
    }

    private static int Deadline(int minute,int delay) => (int)Math.Min(int.MaxValue,(long)minute+delay);

    public static IReadOnlyList<string> Visible(BookEdition book,Scene scene,Reading state) =>
        Visible(book,scene,state,includeEvidence:false);

    internal static IReadOnlyList<string> Visible(BookEdition book,Scene scene,Reading state,bool includeEvidence)
    {
        if (state.SceneId!=scene.Id || scene.ViewpointId=="source-narrator") return [];
        var viewer = scene.ViewpointId;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lines = new List<string>();
        foreach (var e in state.ExperienceHistory.TakeLast(192).Reverse())
        {
            if (lines.Count>=12) break;
            if (e.ActorId!=viewer || e.Revision>state.Revision || e.Minute>state.Minute ||
                e.Narrative!=null || e.Kind is "identity" or "encounter" or "arrival" || !seen.Add(e.Key) ||
                !Current(state,e) || e.Detail==null) continue;
            if (!PassageSafety.Allows(book,scene,state,e.Detail)) continue;
            if (includeEvidence && e is { Kind:"impression",State:"interpreted" } &&
                book.FindScene(e.SceneId) is {} source &&
                source.World?.Reality?.Subtext.FirstOrDefault(c=>c.Observation==e.Key) is {} cue)
            {
                if (source.HistoryScope==scene.HistoryScope && source.ViewpointId==viewer &&
                    PassageSafety.Allows(book,scene,state,cue.Cue))
                    lines.Add($"Observed · {cue.Cue} Viewpoint interpretation · {e.Detail}");
                continue;
            }
            lines.Add(e.Detail);
        }
        if (scene.World?.Reality?.Reasoning.FirstOrDefault(r=>r.ActorId==viewer) is { } style &&
            PassageSafety.Allows(book,scene,state,style.Approach)) lines.Add(style.Approach);
        return lines.Distinct(StringComparer.Ordinal).ToArray();
    }

    public static IEnumerable<string> Observations(BookEdition book,Scene scene,Reading state)
    {
        if (book.FormatVersion>=22 && scene.Schedules!=null)
            foreach (var line in CharacterSchedules.Observations(book,scene,state)) yield return line;
        foreach(var text in NarrativeDepth.Observations(book,scene,state)) yield return text;
        var turn=state.Turns.LastOrDefault();
        bool linked=book.FormatVersion>=22 && turn!=null && scene.EvidenceUsers!=null;
        bool reasoning=state.SceneId==scene.Id && (linked || book.FormatVersion>=20 && turn?.FromSceneId==scene.Id &&
            (Requires20(scene.World?.Reality) || Requires21(scene.World?.Reality) || Requires23(scene.World?.Reality)));
        var shown=new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in state.ExperienceHistory.AsEnumerable().Reverse().TakeWhile(e=>e.Revision==state.Revision).Reverse())
        {
            if (e.ActorId!=scene.ViewpointId || e.SceneId!=scene.Id &&
                (!linked || e.Kind is not ("deduction" or "calculation" or "assertion" or "investigation"))) continue;
            if (e.Kind is "encounter" or "report")
            {
                if (e.Detail!=null && PassageSafety.Allows(book,scene,state,e.Detail)) yield return e.Detail;
                continue;
            }
            if (!reasoning || e.Kind is not ("impression" or "deduction" or "calculation" or "assertion" or "investigation") ||
                NewFinding(book,scene,state,e) is not { } finding || !shown.Add(finding) ||
                turn!.Passage.Contains(finding,StringComparison.Ordinal) ||
                !PassageSafety.Allows(book,scene,state,finding)) continue;
            yield return finding;
        }
    }

    // Only the audible part of a character's idiom is supplied to the provider.
    public static IReadOnlyList<string> Speech(BookEdition book,Scene scene,Reading state,string speaker)
    {
        if (scene.World?.Reality?.Reasoning.FirstOrDefault(r=>r.ActorId==speaker) is not { } style ||
            !ActorPresent(scene,state,speaker)) return [];
        return style.EmotionalVocabulary.Prepend(style.Speech)
            .Where(s=>PassageSafety.Allows(book,scene,state,s)).Take(9).ToArray();
    }

    internal static Reading Advance(Scene scene,Reading state,string? action=null)
    {
        if (scene.World?.Reality is not { } rules || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            action=="reader-detour") return state;
        var next = state with { ExperienceHistory=[..state.ExperienceHistory] };
        var local = new Encounter(scene.Canonical,next,rules,action);
        local.Observe();
        local.Revise(state.ExperienceHistory.Count);
        local.Stage();
        next = local.Report();
        local.Infer();
        if (rules.Calculations != null || rules.Claims != null || rules.Investigations!=null) local.Calculate();
        local.Feel();
        local.Meet();
        local.Recognize();
        return next.ExperienceHistory.Count==state.ExperienceHistory.Count ? state : next;
    }

    // The local action has already run. Only the exchange that actually
    // survived delivery can contribute this clue. Never repeat the original
    // action's movement, report, or disposition changes.
    internal static Reading ObserveSubtext(Scene scene,Reading state,string key,out string? interpretation)
    {
        interpretation=null;
        var rules=scene.World!.Reality!;
        int start=state.ExperienceHistory.Count;
        var next=state with { ExperienceHistory=[..state.ExperienceHistory] };
        var local=new Encounter(scene.Canonical,next,rules,null);
        local.Observe(key);
        if (next.ExperienceHistory.Count==start) return state;
        local.Revise(start);
        local.Infer();
        if (rules.Calculations!=null || rules.Claims!=null || rules.Investigations!=null) local.Calculate();
        local.Feel(start);
        local.Meet();
        local.Recognize();
        if (Latest(next,scene.ViewpointId,key) is { State:"interpreted" } belief)
            interpretation=belief.Detail;
        return next;
    }

    private sealed partial class Encounter(Scene scene,Reading state,CharacterRealityRules rules,string? action)
    {
        private bool Present(string actor) => ActorPresent(scene,state,actor);

        private bool Experienced(string actor) => actor==scene.ViewpointId ||
            state.CharacterMemories.FindLast(m=>m.CharacterId==actor && m.SceneId==scene.Id &&
                m.Revision==state.Revision && !Attention.Partial(m))!=null;

        private CharacterExperience Entry(string actor,string key,string kind,string status,string? detail) =>
            new(state.Revision,state.Minute,scene.Id,actor,key,kind,status,detail);

        private CharacterExperience? Knowledge(string actor,string key) =>
            Latest(state,actor,key) is { } e && Current(state,e) ? e : null;

        private void Update(CharacterExperience entry)
        {
            var last = Latest(state,entry.ActorId,entry.Key);
            if (last!=null && last.Kind==entry.Kind && last.State==entry.State && last.Detail==entry.Detail &&
                last.Level==entry.Level && last.Expires==entry.Expires && last.SourceRevision==entry.SourceRevision &&
                last.Number==entry.Number && last.Unit==entry.Unit && last.ReplacedBy==entry.ReplacedBy &&
                last.Minimum==entry.Minimum && last.Maximum==entry.Maximum && last.Estimate==entry.Estimate &&
                last.OriginId==entry.OriginId && last.ReportedBy==entry.ReportedBy) return;
            state.ExperienceHistory.Add(entry);
        }

        public void Observe(string? delivered=null)
        {
            foreach (var cue in rules.Impressions)
            {
                if (delivered!=null ? cue.ObserverId!=scene.ViewpointId || cue.Key!=delivered :
                    cue.ObserverId==scene.ViewpointId && rules.Subtext.Any(s=>s.Observation==cue.Key)) continue;
                if (cue.CarryFrom!=null || cue.ActionId!=action || !Present(cue.ObserverId) ||
                    scene.EvidenceUsers!=null && Latest(state,cue.ObserverId,cue.Key)?.ReplacedBy!=null ||
                    action!=null && !Experienced(cue.ObserverId) ||
                    cue.Sense!=null && !WorldRules.CanSense(scene,cue.ObserverId,cue.Sense)) continue;
                if (action!=null && cue.ObserverId!=scene.ViewpointId &&
                    scene.Actions.Any(a=>a.Id==action && a.Hearing!=null) &&
                    !ActionHearing.Received(state,scene,action,cue.ObserverId,cue.Text,cue.Sense?.ToLowerInvariant())) continue;
                var status = cue.Interpretation!=null ? "interpreted" : cue.Kind=="clue" ? "observed" : cue.Kind;
                Update(Entry(cue.ObserverId,cue.Key,"impression",status,cue.Interpretation ?? cue.Text) with
                {
                    Expires=cue.RetentionMinutes is int delay ? Deadline(state.Minute,delay) : null,
                    Shareable=cue.Shareable && status=="observed",
                    OriginId=cue.OriginId,OriginLabel=cue.OriginLabel,OriginKey=cue.OriginKey,
                    SourceRevision=state.Revision
                });
            }
            foreach (var cue in rules.Impressions)
                if (cue.CorrectionKey is { } check && Knowledge(cue.ObserverId,check)?.State=="observed" &&
                    Knowledge(cue.ObserverId,cue.Key) is { State:"interpreted" } mistaken)
                    Update(mistaken with { State="observed", Detail=cue.Text, Revision=state.Revision,Minute=state.Minute,
                        Shareable=cue.Shareable,SourceRevision=state.Revision });
        }

        public void Infer(string? revising=null)
        {
            if (revising!=null || Requires20(rules) || Requires22(rules) || Requires23(rules))
            {
                foreach (var actor in rules.Deductions.Select(d=>d.ActorId).Distinct()
                    .Where(a=>revising==null ? Present(a) : a==revising))
                    foreach (var (key,decision) in ResolveDeductions(rules,state,actor))
                        if ((revising==null || Latest(state,actor,key)?.SceneId==scene.Id) &&
                            (decision.State != "unknown" || Latest(state,actor,key)!=null))
                            Update(Entry(actor,key,"deduction",decision.State,decision.Words) with { Expires=decision.Expires });
                return;
            }
            foreach (var deduction in rules.Deductions)
            {
                var actor = deduction.ActorId;
                if (!Present(actor)) continue;
                var style = rules.Reasoning.FirstOrDefault(r=>r.ActorId==actor);
                var clues = deduction.Clues.Select(key=>Knowledge(actor,key)).OfType<CharacterExperience>().ToArray();
                var contrary = deduction.ContraryClue is { } key ? Knowledge(actor,key) : null;
                var proofs = clues.Where(c=>c.State=="observed").ToArray();
                var bias = style?.BiasClue is { } trigger && clues.Any(c=>c.Key==trigger);
                var answer = contrary?.State=="observed" ? "refuted" :
                    proofs.Length >= (style?.EvidenceNeeded ?? 2) ? "confirmed" :
                    clues.Length>0 ? "tentative" : "unknown";
                if (answer=="unknown" && Latest(state,actor,deduction.Key)==null) continue;
                var words = answer switch
                {
                    "refuted" => deduction.Refutation, "confirmed" => deduction.Conclusion,
                    "tentative" => bias ? style!.FavouredHypothesis : deduction.Hypothesis, _ => null
                };
                var until = answer=="refuted" ? contrary?.Expires :
                    (answer=="confirmed" ? proofs : clues).Select(c=>c.Expires).Min();
                Update(Entry(actor,deduction.Key,"deduction",answer,words) with { Expires=until });
            }
        }

        public void Feel(int? stimulusStart=null)
        {
            foreach (var tendency in rules.Dispositions)
            {
                var actor = tendency.ActorId;
                if (stimulusStart is int start && (tendency.Stimulus==null ||
                    !state.ExperienceHistory.Skip(start).Any(e=>e.ActorId==actor && e.Key==tendency.Stimulus))) continue;
                var prior = Latest(state,actor,tendency.Key);
                var level = prior?.Level ?? tendency.Initial;
                var since = prior?.Minute ?? state.Minute;
                if (tendency.DecayMinutes is int interval && state.Minute>since && level!=tendency.Initial)
                {
                    var steps = (state.Minute-since)/interval;
                    level += Math.Sign(tendency.Initial-level)*Math.Min(Math.Abs(tendency.Initial-level),steps);
                    since += steps*interval;
                }
                var delta = 0;
                if (Present(actor) && action!=null && Experienced(actor))
                    delta = tendency.Experiences.FirstOrDefault(e=>e.ActionId==action)?.Delta ?? 0;
                if (tendency.Stimulus is { } cue && Knowledge(actor,cue)?.Revision==state.Revision) delta++;
                if (delta!=0) { level=Math.Clamp(level+delta,0,10); since=state.Minute; }
                bool strong = level>=tendency.Threshold;
                var e = Entry(actor,tendency.Key,"disposition",strong ? "strong" : "quiet",
                    strong ? tendency.Strong : tendency.Quiet) with { Level=level,Minute=since };
                if (delta!=0 && prior?.Level==level && prior.Minute!=since) state.ExperienceHistory.Add(e);
                else Update(e);
            }
        }

        public void Recognize()
        {
            foreach (var group in rules.Identities.GroupBy(i=>(i.ObserverId,i.SubjectId)))
            {
                var (observer,subject) = group.Key;
                if (!Present(observer) || !Present(subject)) continue;
                var rule = group.FirstOrDefault(i=>i.When!=null && Meets(state,observer,i.When)) ??
                    group.FirstOrDefault(i=>i.When==null);
                if (rule==null) continue;
                var prior = Identity(state,observer,subject);
                if (prior!=null && prior.Detail==rule.Name && prior.State==rule.Mode &&
                    (prior.Aliases ?? []).SequenceEqual(rule.Aliases)) continue;
                state.ExperienceHistory.Add(Entry(observer,subject,"identity",rule.Mode,rule.Name) with
                    { SubjectId=subject,Aliases=rule.Aliases });
            }
        }
    }
}
