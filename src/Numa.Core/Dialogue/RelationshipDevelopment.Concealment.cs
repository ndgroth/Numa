namespace Numa.Core;

// Only observable gestures, their conditions and their consequences are
// published. The actor's actual purpose and intended impression stay in Studio.
public sealed record ConcealedMotive(string ObserverId,string Tell,StoryTrigger Probe,string ProbeCue,
    string Challenge,string Ordinary,bool Misread,StoryTrigger Correction,string CorrectionCue,
    string Acknowledgement,int WatchMinutes,RelationshipPath Tactic);

// The observers of a reader's action and of the reply can differ. The
// receipt records the latter sightline without storing anyone's thoughts.
public sealed record ReplyObservation(string ResponseId,int SourceRevision,string? WitnessId);

internal sealed partial class ResponseIndex
{
    private readonly Dictionary<StoryTrigger,CharacterResponse> observerActions;
    private readonly HashSet<(string Observer,string Subject)> observerPairs;

    private static Dictionary<StoryTrigger,CharacterResponse> BindObserverActions(IReadOnlyList<CharacterResponse> rules)
    {
        var actions=new Dictionary<StoryTrigger,CharacterResponse>();
        foreach (var response in rules)
        {
            if (response.DevelopmentPlan?.Concealment is not {} plan) continue;
            if (!actions.TryAdd(plan.Probe,response) || !actions.TryAdd(plan.Correction,response))
                throw new BookValidationException($"'{response.Id}' needs its own observation and correction.");
        }
        if (actions.Count>0 && rules.Any(r=>actions.ContainsKey(r.Effect) ||
            r.Opportunity!=null && actions.ContainsKey(r.Opportunity)))
            throw new BookValidationException("A choice that draws an observer's reaction cannot also deliver a competing reply or offer.");
        return actions;
    }

    private static void ValidateConcealment(BookEdition book,CharacterResponse response,Scene effect,
        ConcealedMotive plan,Func<StoryTrigger,Scene> siteOf,int format)
    {
        static bool Watches(Scene scene,string actor) =>
            scene.People.Any(p=>p.Id==actor && p.ObservesActions && !p.Masked);
        bool Signal(Scene site,StoryTrigger action,string cue) =>
            site.HistoryScope==effect.HistoryScope && site.Interventions.Count==0 && site.ReplyReturn==null &&
            action!=response.Repair && Watches(site,plan.ObserverId) && Watches(site,response.ActorId) &&
            Text(cue,240) && cue.Length>=6 && site.Actions.Any(a=>a.Id==action.ActionId &&
                a.Participation==null && a.Account==null && a.Speech.Count==0 && !a.Quiet &&
                a.Passage.Contains(cue,StringComparison.Ordinal));

        if (format<BookEdition.SubtextFormat || response.Spoken || plan.Tactic==null ||
            plan.ObserverId==response.ActorId || plan.ObserverId==response.SubjectId ||
            !Watches(effect,plan.ObserverId) || !Text(plan.Tell,240) || plan.Tell.Length<6 ||
            !response.Passage.Contains(plan.Tell,StringComparison.Ordinal) || plan.WatchMinutes is <1 or >525600 ||
            plan.Probe==null || plan.Correction==null || plan.Probe==plan.Correction ||
            response.DevelopmentPlan?.SceneId is not {} id || book.FindScene(id) is not {} encounter)
            throw new BookValidationException($"'{response.Id}' needs a third observer and a visible cue in an approved reply.");
        var probe=siteOf(plan.Probe);
        var correction=siteOf(plan.Correction);
        if (probe.Id==effect.Id || probe.Chapter<effect.Chapter || probe.Chapter>encounter.Chapter ||
            probe.Id==encounter.Id && !probe.Actions.Any(a=>a.Id==plan.Probe.ActionId && a.To==null &&
                a.Minutes<response.DevelopmentPlan.Delay) ||
            correction.Chapter<probe.Chapter || correction.Id==effect.Id ||
            !Signal(probe,plan.Probe,plan.ProbeCue) || !Signal(correction,plan.Correction,plan.CorrectionCue))
            throw new BookValidationException($"'{response.Id}' needs a witnessed challenge and correction on the same route.");
        var visible=new[] {plan.Challenge,plan.Ordinary,plan.Acknowledgement};
        if (visible.Distinct(StringComparer.Ordinal).Count()!=3 || visible.Any(text=>!Text(text,240) ||
            SpeechAttribution.QuotationRanges(text).Any() || text==response.Passage || text==plan.Tactic.Action))
            throw new BookValidationException($"'{response.Id}' needs three distinct observable gestures without dialogue.");
    }

    private static bool SawGesture(Scene scene,Reading state,string performer,string witness) =>
        Present(scene,state,witness) && Present(scene,state,performer) &&
        CharacterReality.Identity(state,witness,performer) is not {State:not "recognized"} &&
        Attention.Sees(scene,performer,witness);

    private readonly record struct Audience(bool Suspicious,bool Probed,bool Corrected,bool Guarded);

    // Keep two independent histories. The observer saw (or missed) the
    // original reply. The actor can only see the observer's public signal.
    // An ambiguous gesture can therefore cause a genuine false alarm.
    private static Audience AudienceAt(Reading state,CharacterResponse response,int source)
    {
        if (response.DevelopmentPlan?.Concealment is not {} plan || source<1 || source>state.Revision ||
            source<=state.Revision-Horizon || state.Revision!=state.Turns.Count || state.Branch!=null ||
            ReadingWorld.Position(state)>=0) return default;
        var first=state.Turns[source-1];
        var observer=new ExpectationHistory();
        var actor=new ExpectationHistory();
        if (first.Response?.ReplyObservation==new ReplyObservation(response.Id,source,plan.ObserverId) &&
            first.Passage.Contains(plan.Tell,StringComparison.Ordinal)) observer.Apply(source,"challenges");
        int? probe=null, correction=null;
        long expires=0;
        for(int i=source;i<state.Revision;i++)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.Minute>state.Minute || turn.Minute<first.Minute ||
                turn.Response?.ReplyObservation is not {} seen || seen.ResponseId!=response.Id ||
                seen.SourceRevision!=source || !turn.Response.Witnesses.Contains(plan.ObserverId) ||
                state.Turns[i-1].SceneId!=turn.FromSceneId) continue;
            bool Ends(string gesture)=>turn.Passage.EndsWith("\n\n"+gesture,StringComparison.Ordinal);
            if (probe==null && plan.Probe.Matches(turn) && turn.Passage.Contains(plan.ProbeCue,StringComparison.Ordinal) &&
                (Ends(plan.Challenge) || Ends(plan.Ordinary)))
            {
                probe=turn.Revision;
                if (seen.WitnessId==response.ActorId && (Ends(plan.Challenge) || plan.Misread))
                {
                    actor.Apply(turn.Revision,"challenges");
                    expires=(long)turn.Minute+plan.WatchMinutes;
                }
            }
            else if (probe!=null && plan.Correction.Matches(turn) &&
                turn.Passage.Contains(plan.CorrectionCue,StringComparison.Ordinal) && Ends(plan.Acknowledgement))
            {
                correction=turn.Revision;
                observer.Apply(turn.Revision,"resolves",source);
                if (seen.WitnessId==response.ActorId) actor.Apply(turn.Revision,"resolves",probe);
                break;
            }
        }
        bool LostRecognition(string viewer,string other,int from) =>
            state.ExperienceHistory.TakeLast(Horizon).Any(e=>e.Kind=="identity" && e.State!="recognized" &&
                e.ActorId==viewer && e.SubjectId==other && e.Revision>=from && e.Revision<=state.Revision &&
                e.Minute<=state.Minute);
        return new(observer.Active(source) && !LostRecognition(plan.ObserverId,response.ActorId,source),
            probe!=null,correction!=null,probe is int n && actor.Active(n) && state.Minute<expires &&
            !LostRecognition(response.ActorId,plan.ObserverId,n));
    }

    // When the reader asks the observer directly, only that person's own
    // evidence can affect the answer. A false alarm belongs to the actor.
    private SocialDecision? ObserverReply(BookEdition book,Scene scene,Reading state,string actor,string words)
    {
        if (!observerPairs.Contains((actor,scene.ViewpointId)) || !Present(scene,state,actor)) return null;
        foreach (var turn in state.Turns.TakeLast(Horizon).Reverse())
        {
            if (turn.Response?.ResponseId is not {} id || !developing.TryGetValue(id,out var owner) ||
                owner.SubjectId!=scene.ViewpointId || owner.DevelopmentPlan is not {Concealment:{} plan} development ||
                plan.ObserverId!=actor || SocialDynamics.Mention(words,development.Topic)<0 ||
                book.FindScene(turn.FromSceneId) is not {} site || site.Chapter>scene.Chapter ||
                site.HistoryScope!=scene.HistoryScope || Source(scene,state,owner)!=turn.Revision) continue;
            if (Stopped(book,scene,state,actor,development.Topic)) return SocialDecision.Decline;
            var reading=AudienceAt(state,owner,turn.Revision);
            return reading.Suspicious ? SocialDecision.AskForEvidence :
                reading.Corrected ? SocialDecision.Clarify : null;
        }
        return null;
    }

    private static (string Passage,ResponseTrace Trace)? ObserveResponse(BookEdition book,Scene scene,Reading state,
        CharacterResponse owner,StoryTrigger key,string passage,string[] witnesses)
    {
        var plan=owner.DevelopmentPlan!.Concealment!;
        if (!witnesses.Contains(plan.ObserverId) || scene.ViewpointId!=owner.SubjectId ||
            scene.Id!=state.SceneId || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            CharacterReality.Interrupted(state) || !Attention.Sees(scene,plan.ObserverId,scene.ViewpointId) ||
            Source(scene,state,owner) is not int earlier) return null;
        var audience=AudienceAt(state,owner,earlier);
        var correction=plan.Correction==key;
        if (audience.Corrected || correction!=audience.Probed ||
            Stopped(book,scene,state,plan.ObserverId,owner.DevelopmentPlan.Topic) ||
            !passage.Contains(correction ? plan.CorrectionCue : plan.ProbeCue,StringComparison.Ordinal)) return null;
        var gesture=correction ? plan.Acknowledgement : audience.Suspicious ? plan.Challenge : plan.Ordinary;
        if (!PassageSafety.Allows(book,scene,state,gesture)) return null;
        var viewer=SawGesture(scene,state,plan.ObserverId,owner.ActorId) ? owner.ActorId : null;
        return (passage+"\n\n"+gesture,new ResponseTrace(null,null,witnesses)
            {ReplyObservation=new(owner.Id,earlier,viewer)});
    }
}
