using Numa.Core;

namespace Numa.BookStudio;

// Source interpretation stays in the private study. The only possible
// addition to the reader is one of the engine's existing local tendencies.
internal static class SpecialistPlay
{
    internal static ILookup<(string Viewpoint,int Order),SpecialistFinding>? Index(StudioDraft draft,ImportedBook source)
    {
        if (draft.Specialists is not {Findings.Count:>0} study || !draft.IncludesCompleteSource || draft.Literary==null ||
            !study.Findings.Any(f=>f?.Tendency!=null) ||
            !LiterarySpecialists.Valid(draft,source) || !LiteraryDirection.Valid(draft,source)) return null;
        var challenged=LiteraryDirection.ChallengedScenes(draft,source);
        LiterarySpecialists.ProtectDisputes(study,challenged);
        return study.Findings.Where(f=>Eligible(f) && !challenged.Contains((f.Viewpoint,f.Order)) &&
            !challenged.Contains((f.Viewpoint,f.EarlierOrder))).ToLookup(f=>(f.Viewpoint,f.Order));
    }

    private static bool Eligible(SpecialistFinding finding) =>
        finding is { CanGuidePlay:true,Area:"relationships" or "psychology",Participant:not null } &&
        finding.Viewpoint!=FullBookCompiler.BaselineId && finding.Viewpoint!=finding.Participant &&
        finding.EarlierOrder<finding.Order && finding.EarlierChapter<finding.Chapter &&
        ResponsePolicy.ValidAim(finding.Tendency);

    internal static bool CanAnswer(AdaptedScene scene,string actor) =>
        scene.Present.Contains(actor) && scene.Participants.Any(p=>p is {CanConverse:true,HearsSpeech:true,
            SpeechCue:null,Agency:null} && p.PersonId==actor);

    internal static IReadOnlyList<ResponsePolicy>? Policies(AdaptedScene scene,IReadOnlyDictionary<string,CastProfile> cast,
        ILookup<(string Viewpoint,int Order),SpecialistFinding>? index)
    {
        var existing=CharacterStudies.Policies(scene,cast);
        if (index==null || !index.Contains((scene.Viewpoint,scene.Order)) ||
            existing is { Count:>=16 } || scene.ReviewFindings.Count!=0 ||
            scene.InterventionAfter!=null || scene.InterventionQuote!=null) return existing;
        List<ResponsePolicy>? policies=null;
        foreach (var group in index[(scene.Viewpoint,scene.Order)].GroupBy(f=>f.Participant!))
        {
            var actor=group.Key;
            if (group.Select(f=>f.Tendency).Distinct().ToArray() is not [string aim] ||
                group.Any(f=>f.Chapter!=scene.Chapter || !LiteraryCue.Anchored(scene.Passage,f.Later.Quote)) ||
                !CanAnswer(scene,actor) ||
                !cast.TryGetValue(actor,out var person) ||
                existing?.Any(p=>p.ActorId==actor && p.TowardId==scene.Viewpoint)==true ||
                person.Study?.Findings.Any(f=>f.Chapter==scene.Chapter && f.Toward==scene.Viewpoint &&
                    f.Aim!=null && scene.Evidence.Any(e=>e.ParagraphId==f.Evidence.ParagraphId))==true) continue;
            policies??=[..(existing??[])];
            policies.Add(new(actor,scene.Viewpoint,aim));
            if (policies.Count==16) break;
        }
        return policies??existing;
    }

    private static Scene? At(StoryPackage edition,StudioDraft draft,SpecialistFinding finding)
    {
        int position=draft.Scenes.Count(s=>s.Viewpoint==finding.Viewpoint && s.Order<finding.Order);
        return edition.Book.FindScene(EditionCompiler.RouteSceneId(finding.Viewpoint,position));
    }

    internal static bool Applied(StoryPackage package,StudioDraft draft,SpecialistFinding finding) =>
        Eligible(finding) && At(package,draft,finding) is {} scene &&
        scene.ViewpointId==finding.Viewpoint && scene.Chapter==finding.Chapter &&
        scene.ResponsePolicies?.Any(p=>p.ActorId==finding.Participant &&
            p.TowardId==finding.Viewpoint && p.Aim==finding.Tendency)==true;

    // Compare fresh readings of the same approach with and without the
    // policy. Keep the interpretation when the person could not answer,
    // but do not promote it to a new behavioural rule.
    internal static StudioDraft Rehearse(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (draft.Specialists is not {} study || !LiterarySpecialists.Valid(draft,source) ||
            !study.Findings.Any(Eligible)) return draft;
        var baseline=ConsequenceEditing.TryCompile(draft with {Specialists=null},source,roles,token);
        var candidate=baseline==null ? null : ConsequenceEditing.TryCompile(draft,source,roles,token);
        var kept=new HashSet<SpecialistFinding>();
        if (baseline!=null && candidate!=null)
        {
            var ordinary=new AgencyPlaytest(baseline);
            var proposed=new AgencyPlaytest(candidate);
            foreach (var finding in study.Findings.Where(Eligible))
            {
                token.ThrowIfCancellationRequested();
                if (Applied(candidate,draft,finding) &&
                    At(candidate,draft,finding) is {} target &&
                    At(baseline,draft,finding) is {} origin &&
                    origin.ResponsePolicies?.Any(p=>p.ActorId==finding.Participant && p.TowardId==finding.Viewpoint)!=true &&
                    ChangedReply(baseline.Book,ordinary,origin,candidate.Book,proposed,target,finding,token))
                    kept.Add(finding);
            }
        }
        var approved=study.Findings.Select(f=>kept.Contains(f) ? f : f with { Tendency=null }).ToArray();
        return draft with {Specialists=LiterarySpecialists.Bind(source,approved,study.Readings,study.Recoveries,study.Disputes,study.Assignments)};
    }

    private static bool ChangedReply(BookEdition baseline,AgencyPlaytest ordinary,Scene origin,
        BookEdition candidate,AgencyPlaytest proposed,Scene target,SpecialistFinding finding,CancellationToken token)
    {
        static IEnumerable<(string,string)> Actions(Reading state) =>
            state.Turns.Select(t=>(t.FromSceneId,t.ActionId));
        var previous=ordinary.HistoryVisits(origin,token).Take(2).ToArray();
        foreach (var visit in proposed.HistoryVisits(target,token).Take(2))
        {
            token.ThrowIfCancellationRequested();
            var before=previous.FirstOrDefault(b=>b.ScenarioId==visit.ScenarioId && b.Minute==visit.Minute &&
                Actions(b).SequenceEqual(Actions(visit)));
            if (before==null) continue;
            var options=StoryEngine.Available(candidate,visit);
            var prior=StoryEngine.Available(baseline,before);
            if (!prior.Select(a=>(a.Id,a.Label,a.Passage)).SequenceEqual(options.Select(a=>(a.Id,a.Label,a.Passage)))) continue;
            foreach (var action in options.Where(a=>a.FollowUp==FollowUpKind.Dialogue && a.Speech.Count>0)
                .Take(StoryEngine.MaximumSuggestions))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var played=StoryEngine.Apply(candidate,EditionPlaytest.Restore(visit),action.Id);
                    var reply=SocialDynamics.Transcript(played);
                    if (reply is not { DeliberateReply:true,Detail.Length:>0 } ||
                        reply.ActorId!=finding.Participant || reply.SubjectId!=finding.Viewpoint ||
                        played.SceneId!=target.Id) continue;
                    var control=StoryEngine.Apply(baseline,EditionPlaytest.Restore(before),action.Id);
                    if (SocialDynamics.Transcript(control)?.Detail==reply.Detail) continue;
                    var saved=EditionPlaytest.Restore(played);
                    if (SocialDynamics.Transcript(saved)?.Detail!=reply.Detail ||
                        !StoryEngine.Available(candidate,saved).Any(a=>a.To!=null && a.To!=target.Id)) continue;
                    var heard=saved.CharacterMemories.FindLast(m=>m.Revision==saved.Revision &&
                        m.CharacterId==reply.ActorId && m.SubjectId==reply.SubjectId && m.Kind=="heard-from");
                    if (heard==null) continue;
                    var typed=CharacterDialogue.Speak(candidate,EditionPlaytest.Restore(visit),reply.ActorId,heard.Item,null);
                    if (SocialDynamics.Transcript(typed.State) is {DeliberateReply:true} spoken &&
                        spoken.ActorId==reply.ActorId && spoken.Detail==reply.Detail) return true;
                }
                catch (InvalidOperationException) { /* An unavailable exchange cannot authorize a change. */ }
            }
        }
        return false;
    }
}
