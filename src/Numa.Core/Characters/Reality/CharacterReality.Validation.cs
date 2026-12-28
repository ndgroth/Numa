namespace Numa.Core;

public static partial class CharacterReality
{
    // Called after shape validation at both authoring and loading boundaries.
    // Labels and unconditional paragraphs cannot be rescued by later evidence.
    public static string? SubtextProblem(CharacterRealityRules rules,IEnumerable<string> publicLines)
    {
        if (!rules.Subtext.Any(s=>s.Observation!=null)) return null;
        var privateLines=rules.Subtext.SelectMany(s=>new[]{s.Intention,s.Cue,
                rules.Impressions.FirstOrDefault(i=>i.Key==s.Observation && i.Text==s.Cue)?.Interpretation})
            .OfType<string>().Select(StoryEngine.MatchText).Where(s=>s.Length>0).Distinct().ToArray();
        return publicLines.Any(line=>
        {
            var words=" "+StoryEngine.MatchText(line)+" ";
            return privateLines.Any(phrase=>words.Contains(" "+phrase+" ",StringComparison.Ordinal));
        }) ? "Keep the purpose, conditional cue and personal interpretation out of unconditional wording." : null;
    }

    public static bool Requires20(CharacterRealityRules? rules)
    {
        if (rules?.Deductions is not { Count:>0 } deductions) return false;
        return deductions.Any(d=>d?.AlternativeClues!=null || d?.Clues?.Any(key=>
            deductions.Any(other=>other?.ActorId==d.ActorId && other?.Key==key))==true);
    }

    internal static bool ValidState(string? kind,string state) => kind switch
    {
        "impression" => state is "observed" or "interpreted" or "illusion" or "dream" or "recollection" or "impression",
        "deduction" => state is "confirmed" or "tentative" or "refuted",
        "calculation" => state is "confirmed" or "estimated",
        "investigation" => state is "open" or "leading",
        "explanation" => state is "leading" or "possible" or "tied" or "weakened",
        "assertion" => state is "supported" or "contradicted" or "unverified" or "disputed",
        "claim" => state is "supported" or "contradicted" or "unverified" or "disputed" or "partial" or "mixed" or "selective",
        "disposition" => state is "strong" or "quiet",
        "group" => state is "agreed" or "divided",
        "report" => state is "reported" or "doubted",
        _ => false
    };

    // Studio supplies choice labels. Core supplies the published action IDs.
    // Validate the same evidence graph at both boundaries.
    public static string? Problem(CharacterRealityRules r,string viewpoint,IReadOnlySet<string> cast,
        IReadOnlySet<string> localActions,IReadOnlyList<ConversationRule> conversations) =>
        Problem(r,viewpoint,cast,localActions,conversations,null);

    internal static string? Problem(CharacterRealityRules r,string viewpoint,IReadOnlySet<string> cast,
        IReadOnlySet<string> localActions,IReadOnlyList<ConversationRule> conversations,
        List<(string Actor,string Key,string Text)>? calculationLabels)
    {
        static bool Text(string? s,int size=240) => !string.IsNullOrWhiteSpace(s) && s.Length<=size &&
            !s.Any(char.IsControl) && s.Trim()==s && s.Any(char.IsLetterOrDigit);
        static bool Keys(IReadOnlyList<string>? keys,int length=12) => keys is not null && keys.Count<=length &&
            keys.All(k=>Text(k,80)) && keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==keys.Count;
        bool Present(string? id) => id!=null && (id==viewpoint || cast.Contains(id));
        if (r.Identities is not { Count:<=20 } || r.Impressions is not { Count:<=24 } ||
            r.Deductions is not { Count:<=12 } || r.Reasoning is not { Count:<=16 } ||
            r.Dispositions is not { Count:<=32 } || r.Groups is not { Count:<=8 } ||
            r.Reports is not { Count:<=24 } || r.Subtext is not { Count:<=12 } ||
            r.Encounters is not { Count:<=24 } || r.Gates is not { Count:<=32 } ||
            r.Identities.Count+r.Impressions.Count+r.Deductions.Count+r.Reasoning.Count+r.Dispositions.Count+
            r.Groups.Count+r.Reports.Count+r.Subtext.Count+r.Encounters.Count+r.Gates.Count==0)
            return "Use bounded, nonempty character rules for this encounter.";
        var keys = new Dictionary<(string,string),string>();
        bool Add(string actor,string key,string kind) =>
            Present(actor) && Text(key,80) && keys.TryAdd((actor,key),kind);
        bool Known(string actor,string key,string kind) => keys.GetValueOrDefault((actor,key))==kind;
        foreach (var cue in r.Impressions)
            if (cue==null || !Add(cue.ObserverId,cue.Key,"impression") || !Text(cue.Text) ||
                HasOrigin(cue) && cue.Kind!="clue" ||
                cue.CarryFrom!=null && (!Text(cue.CarryFrom,120) || cue.ActionId!=null || cue.Sense!=null ||
                    cue.RetentionMinutes!=null || cue.Interpretation!=null || cue.SupersedesKey!=null) ||
                cue.SupersedesKey!=null && (!Text(cue.SupersedesKey,80) || cue.SupersedesKey==cue.Key || cue.Interpretation!=null) ||
                cue.OriginId!=null && !Text(cue.OriginId,100) ||
                cue.OriginLabel!=null && (cue.OriginId==null || !Text(cue.OriginLabel,100)) ||
                cue.OriginKey!=null && (cue.OriginLabel==null || cue.OriginKey==cue.Key || !Text(cue.OriginKey,80)) ||
                cue.Kind is not ("clue" or "impression" or "illusion" or "dream" or "recollection") ||
                cue.ActionId!=null && !localActions.Contains(cue.ActionId) || cue.Sense!=null && !Text(cue.Sense,40) ||
                cue.RetentionMinutes is <1 or >525600 || cue.Shareable && cue.Kind!="clue" ||
                cue.Interpretation!=null && (!Text(cue.Interpretation) || cue.Interpretation==cue.Text) ||
                cue.CorrectionKey!=null && (cue.Interpretation==null || cue.Kind!="clue" || cue.CorrectionKey==cue.Key))
                return "An impression needs a local observer, distinct subject, supported trigger and source wording.";
        if (r.Impressions.Any(c=>c.CorrectionKey!=null && !r.Impressions.Any(e=>
            e.ObserverId==c.ObserverId && e.Key==c.CorrectionKey && e.Kind=="clue" && e.Interpretation==null)))
            return "Only another directly observed clue can correct an interpretation.";
        foreach (var link in r.Reports)
        {
            if (link==null || !Present(link.FromId) || !Present(link.ToId) || link.FromId==link.ToId ||
                link.FromId==viewpoint || !Text(link.Report) || !Text(link.Key,80) || link.Delay is <0 or >525600 ||
                link.Reputation is <-1 or >1 || link.Reputation!=0 && link.AboutId==null ||
                link.AboutId!=null && (!Present(link.AboutId) || link.AboutId==link.ToId) ||
                !r.Impressions.Any(i=>i.Key==link.Key && i.Shareable))
                return "Reports require a shareable clue, two different participants and a distinct reputation subject.";
            keys.TryAdd((link.ToId,link.Key),"report");
        }
        if (r.Reports.DistinctBy(l=>(l.Key,l.FromId,l.ToId)).Count()!=r.Reports.Count ||
            r.Reports.Any(link=>!Known(link.FromId,link.Key,"impression") && !Known(link.FromId,link.Key,"report")))
            return "Each report link needs an attributed source and a unique recipient for that route.";
        foreach (var mind in r.Reasoning)
            if (mind==null || !Present(mind.ActorId) || !Text(mind.Approach) || !Text(mind.Speech) ||
                mind.EvidenceNeeded is <2 or >8 || mind.Caution is <0 or >10 || !Keys(mind.EmotionalVocabulary,8) ||
                (mind.BiasClue==null)!=(mind.FavouredHypothesis==null) ||
                mind.BiasClue!=null && (!keys.ContainsKey((mind.ActorId,mind.BiasClue)) || !Text(mind.FavouredHypothesis)))
                return "Each reasoning style needs a local actor, a valid evidence threshold and an established bias trigger.";
        if (r.Reasoning.DistinctBy(s=>s.ActorId).Count()!=r.Reasoning.Count) return "Use one reasoning style per actor here.";
        foreach (var thought in r.Deductions)
            if (thought==null || !Add(thought.ActorId,thought.Key,"deduction") ||
                thought.AlternativeClues is { Count:0 or >4 } ||
                thought.Routes.Any(route=>!Keys(route) || route.Count<2) ||
                !Text(thought.Hypothesis) || !Text(thought.Conclusion) ||
                thought.Hypothesis==thought.Conclusion ||
                (thought.ContraryClue==null)!=(thought.Refutation==null) ||
                thought.AlternativeContraryClues is { } alternatives && (thought.ContraryClue==null ||
                    alternatives.Count==0 || !Keys(alternatives,4) || alternatives.Contains(thought.ContraryClue)) ||
                thought.ContraryClue!=null && (!Text(thought.Refutation) || thought.ContraryClues.Any(against=>
                    thought.Routes.Any(route=>route.Contains(against)) ||
                    !r.Impressions.Any(c=>c.Kind=="clue" && c.ObserverId==thought.ActorId && c.Key==against))))
                return "A deduction needs distinct observations for its actor, tentative and conclusive wording and any contrary clue.";
        foreach (var thought in r.Deductions)
        {
            var routes = thought.Routes.ToArray();
            if (routes.SelectMany(route=>route).Any(key=>!keys.ContainsKey((thought.ActorId,key))) ||
                routes.Where((route,i)=>routes.Take(i).Any(earlier=>earlier.ToHashSet().SetEquals(route))).Any())
                return "Each route to a conclusion needs a distinct set of the observer's own clues.";
        }
        if (Ordered(r.Deductions).Count != r.Deductions.Count)
            return "A deduction cannot depend on itself, directly or through another conclusion.";
        if (ReasoningProblem(r,Add,calculationLabels) is { } problem) return problem;
        if (InvestigationProblem(r,Add) is { } issue) return issue;
        foreach (var feeling in r.Dispositions)
            if (feeling==null || !Add(feeling.ActorId,feeling.Key,"disposition") ||
                feeling.Kind is not ("emotion" or "fear" or "attachment" or "preference" or "aversion" or "boundary" or "interest") ||
                !Text(feeling.Quiet) || !Text(feeling.Strong) || feeling.Quiet==feeling.Strong ||
                feeling.Initial is <0 or >10 || feeling.Threshold is <1 or >10 || feeling.DecayMinutes is <1 or >525600 ||
                feeling.Experiences is not { Count:<=16 } || feeling.Experiences.Any(e=>e==null ||
                    !localActions.Contains(e.ActionId) || e.Delta is < -10 or >10 or 0) ||
                feeling.Experiences.DistinctBy(e=>e.ActionId).Count()!=feeling.Experiences.Count ||
                feeling.Stimulus!=null && (!keys.TryGetValue((feeling.ActorId,feeling.Stimulus),out var source) || source=="disposition"))
                return "A disposition needs a distinct subject, bounded changes, personal evidence and a supported local trigger.";
        foreach (var group in r.Groups)
        {
            if (group==null || !Keys(group.Members) || group.Members.Count<2 || group.Quorum<1 || group.Quorum>group.Members.Count ||
                !Text(group.Interest) || !Text(group.Agreed) || !Text(group.Divided) || group.Agreed==group.Divided ||
                group.Members.Any(id=>!Known(id,group.SupportKey,"disposition") || !Add(id,group.Key,"group")))
                return "A group needs distinct local members with a defined personal stance and a reachable quorum.";
        }
        bool Requires(string actor,ExperienceRequirement requirement) =>
            requirement!=null && ValidState(keys.GetValueOrDefault((actor,requirement.Key)),requirement.State);
        if (r.Identities.Any(i=>i==null || !Present(i.ObserverId) || !Present(i.SubjectId) || i.ObserverId==i.SubjectId ||
            !Text(i.Name,120) || !Keys(i.Aliases,8) || i.Mode is not ("uncertain" or "mistaken" or "disguised" or "transformed" or "recognized") ||
            i.When!=null && !Requires(i.ObserverId,i.When) ||
            i.Mode=="recognized" && i.When?.State is "tentative" or "dream" or "interpreted" or "illusion" or "reported" or "doubted") ||
            r.Identities.GroupBy(i=>(i.ObserverId,i.SubjectId)).Any(g=>g.Count(i=>i.When==null)!=1 ||
                g.DistinctBy(i=>i.When).Count()!=g.Count()))
            return "Give each observer one initial identity and distinct changes justified by that observer's evidence.";
        if (r.Encounters.Any(e=>e==null || !Text(e.Key,80) || !cast.Contains(e.ActorId) || e.ActorId==viewpoint ||
            e.Kind is not ("enter" or "exit" or "interrupt" or "background") || !Text(e.Description) || !Text(e.Sense,40) ||
            (e.ActionId==null)==(e.AfterMinutes==null) || e.ActionId!=null && !localActions.Contains(e.ActionId) ||
            e.AfterMinutes is <1 or >525600) || r.Encounters.DistinctBy(e=>e.Key).Count()!=r.Encounters.Count)
            return "A cast change needs another participant and one local action or positive elapsed time.";
        if (r.Subtext.Any(s=>s==null || !conversations.Any(c=>c.Key==s.Conversation &&
            (s.When==null || Requires(c.ActorId,s.When))) || !Text(s.Intention) || !Text(s.Cue) ||
            !Text(s.Sense,40) || s.Cue.Contains(s.Intention,StringComparison.OrdinalIgnoreCase)) ||
            r.Subtext.DistinctBy(s=>s.Conversation).Count()!=r.Subtext.Count ||
            r.Gates.Any(g=>g==null || !localActions.Contains(g.ActionId) || !Requires(viewpoint,g.Requires)) ||
            r.Gates.DistinctBy(g=>(g.ActionId,g.Requires.Key)).Count()!=r.Gates.Count)
            return "Subtext must point to a local conversation. Reader choices require the viewpoint's own evidence.";
        var bound=r.Subtext.Where(s=>s.Observation!=null).ToArray();
        if (bound.DistinctBy(s=>s.Observation).Count()!=bound.Length || bound.Any(s=>
            !r.Impressions.Any(i=>i.ObserverId==viewpoint && i.Key==s.Observation && i.Kind=="clue" &&
                i.ActionId==null && i.CarryFrom==null && i.Text==s.Cue &&
                (i.Sense==null || i.Sense.Equals(s.Sense,StringComparison.OrdinalIgnoreCase)) &&
                i.Interpretation?.Contains(s.Intention,StringComparison.OrdinalIgnoreCase)!=true) ||
            r.Impressions.Any(i=>i.ObserverId==viewpoint && i.Key!=s.Observation && i.Text==s.Cue)))
            return "Link each conversation cue to a separate local clue for this viewpoint with identical wording, the same sense and no action trigger.";
        return null;
    }
}
