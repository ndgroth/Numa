namespace Numa.Core;

// Private estimates from verified incidents. Revision and Minute point to the
// most recent contribution, never a future occurrence or a machine timestamp.
public sealed record CharacterEmotion(string Kind,int Intensity,int Revision,int Minute,bool Suppressed);
public sealed record PersonalPlan(string Kind,string Horizon,string Status,int Priority,int? Revision,string? Fallback);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<CharacterEmotion> Emotions(BookEdition book,Reading state,string actorId,
        string? targetId=null) => CanConsider(book,state,actorId,targetId,out var here)
        ? EmotionalState(book,state,here,actorId,targetId) : [];

    public static IReadOnlyList<PersonalPlan> PersonalPlans(BookEdition book,Reading state,string actorId,
        string? targetId=null)
    {
        if (!CanConsider(book,state,actorId,targetId,out var here)) return [];
        var plans=Intentions(book,state,actorId,targetId);
        return Consider(book,state,here,actorId,targetId,plans).Plans;
    }

    private static CharacterEmotion[] EmotionalState(BookEdition book,Reading state,Scene here,string actor,string? other)
    {
        if (state.Revision==0 || book.AuthorPolicy is { } policy && (!policy.PersonalityChanges ||
            AuthorialIntegrity.Protected(book,here) || AuthorialIntegrity.CharacterProtected(book,actor) ||
            other!=null && AuthorialIntegrity.CharacterProtected(book,other))) return [];
        var history=Experiences(book,state,here);
        var evidence=new Dictionary<(string Kind,int Revision),double>();
        // A decision may leave several kinds of evidence for the same
        // feeling. A second account of that decision is not a second event.
        void Add(string kind,int revision,int strength,int hours)
        {
            if (revision<1 || revision>state.Revision || strength<=0) return;
            long age=(long)state.Minute-state.Turns[revision-1].Minute;
            double span=history.Day*(double)hours/24;
            if (age<0 || age>=span) return;
            double current=Math.Clamp(strength,0,100)*(1-age/span);
            var key=(kind,revision);
            evidence[key]=Math.Max(evidence.GetValueOrDefault(key),current);
        }

        foreach (var pair in history.Encounters.Where(e=>e.Key.Observer==actor &&
            (other==null || e.Key.Actor==other) && RecallAllowed(here,state,actor,e.Key.Actor) &&
            !AuthorialIntegrity.CharacterProtected(book,e.Key.Actor)).Take(16).Select(e=>e.Value))
        {
            var recent=pair.RecordedEpisodes.Concat(pair.Feelings.Values)
                .OrderByDescending(e=>e.Revision).Take(32).ToArray();
            var supportive=recent.Where(e=>!e.Resolved && e.Kind is "support" or "gratitude" or "repair" &&
                state.Minute-(long)state.Turns[e.Revision-1].Minute < 14L*history.Day)
                .DistinctBy(e=>e.Revision).Take(6).ToArray();
            // Repeated support can outlast an immediate warm response. An
            // unrelated slight does not cancel it or excuse the slight.
            if (supportive.Length>=2)
                foreach (var e in supportive) Add("attachment",e.Revision,e.Strength,14*24);
            foreach (var e in recent)
            {
                var (kind,hours)=e.Kind switch
                {
                    "pressure" => ("apprehension",48),
                    "breach" => ("resentment",96),
                    "concern" => ("unease",48),
                    "gratitude" or "support" => ("warmth",24),
                    "rebuff" => ("disappointment",12),
                    "surprise" => ("surprise",1),
                    "anger" or "fear" or "anxiety" or "remorse" or "grief" or "hope" => (e.Kind,12),
                    _ => ("",0)
                };
                if (hours==0) continue;
                Add(kind,e.Revision,e.Resolved ? e.Strength/4 : e.Strength,hours);
                // Only an acknowledged repair, actual withdrawal or authored
                // easing settles the particular receipt it refers to.
                if (e.ResolvedAt is int end && end>e.Revision) Add("relief",end,60,12);
            }
        }
        if (evidence.Count==0) return [];
        var profile=Active(book,state,actor,other);
        bool company=other!=null && KnowledgeHistory.InCompany(here.At(state),state,actor,other);
        bool restrained=profile.Personal("selfControl")>=85 || company &&
            (profile.Personal("secrecy")>=65 || profile.Personal("selfControl")>=65);
        // Each separate incident contributes only to the remaining range.
        // Contradictory emotions coexist rather than cancelling arithmetically.
        return evidence.GroupBy(e=>e.Key.Kind).Select(group=>
        {
            int revision=group.Max(e=>e.Key.Revision);
            double remaining=group.OrderByDescending(e=>e.Value).Take(12)
                .Aggregate(1d,(room,e)=>room*(1-e.Value/100));
            int intensity=(int)Math.Round(100*(1-remaining));
            return new CharacterEmotion(group.Key,intensity,revision,state.Turns[revision-1].Minute,restrained);
        }).Where(e=>e.Intensity>0).OrderByDescending(e=>e.Intensity).ThenByDescending(e=>e.Revision)
          .ThenBy(e=>e.Kind,StringComparer.Ordinal).Take(8).ToArray();
    }

    private static PersonalPlan[] Agenda(BookEdition book,Reading state,Scene here,string actor,string? other,
        IReadOnlyList<ProfileIntention> intentions,ConsciousSignal[] duties,CharacterEmotion[] emotions)
    {
        if (ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free ||
            book.AuthorPolicy is { } policy && (!policy.AutonomousBehaviour || AuthorialIntegrity.Protected(book,here) ||
                AuthorialIntegrity.CharacterProtected(book,actor) ||
                other!=null && AuthorialIntegrity.CharacterProtected(book,other))) return [];
        var result=new List<PersonalPlan>();
        foreach (var duty in duties)
            result.Add(new(duty.Kind=="my undertaking" ? "honour commitment" : "await commitment",
                duty.Status=="due soon" ? "immediate" : "ongoing",duty.Status,
                duty.Status=="due soon" ? 95 : 75,duty.Revision,"seek clarification"));
        foreach (var p in intentions.Where(p=>p.Status is "ready" or "pending"))
        {
            var horizon=p.Kind=="recover-tool" ? "routine" :
                p.ExpiresMinute-state.Minute is >=0 and <=60 || p.Kind is "limit" or "respect" ? "immediate" : "ongoing";
            var fallback=p.Kind switch
            {
                "recover-tool" => "wait for access",
                "limit" or "respect" => "leave the subject alone",
                "promise" or "compare-account" or "verify" => "defer judgment",
                "reciprocate" => "wait for an invitation",
                _ => "wait for a private meeting"
            };
            result.Add(new(p.Kind,horizon,p.Status,p.Priority,p.OriginRevision,fallback));
        }
        if (other!=null && emotions.FirstOrDefault(e=>e.Kind=="attachment" && e.Intensity>=55) is { } bond)
        {
            bool conflict=emotions.Any(e=>e.Kind is "apprehension" or "resentment" && e.Intensity>=45);
            result.Add(new("maintain connection","long term",conflict ? "on hold" : "active",bond.Intensity,
                bond.Revision,conflict ? "keep distance" : "wait for a private meeting"));
        }
        foreach (var rule in Principles(book,state,actor,other).Where(p=>p.Active && !p.Boundary && p.Examples>=2).Take(3))
            result.Add(new(rule.Kind,"long term","active",Math.Min(90,50+rule.Examples*5),rule.Revision,"reconsider the method"));

        // A routine is evidence only after this actor actually performed it.
        // Do not infer success from a schedule or advertise a future event.
        int day=Math.Max(1,book.Calendar?.MinutesPerDay ?? 1440);
        var ledger=state.SituationHistory.TakeLast(256).Where(s=>s.Cause==SituationCause.Event &&
            s.KnownTo.Contains(actor)).ToLookup(s=>(s.SourceId,s.Revision,s.Minute));
        foreach (var completed in state.Events.TakeLast(256).Reverse())
        {
            if (completed is not { Outcome:EventOutcome.Applied, ResolvedRevision:int at, ResolvedMinute:int when } ||
                at<1 || at>state.Revision || when!=completed.DueMinute || when>state.Turns[at-1].Minute ||
                at>1 && when<state.Turns[at-2].Minute || state.Minute-(long)when>day ||
                !book.EventsById.TryGetValue(completed.RuleId,out var rule) || rule.ActorId!=actor ||
                rule.SiteSceneId!=here.Id || rule.Routine==null || !ledger.Contains((rule.Id,at,when))) continue;
            if (!result.Any(p=>p.Kind=="recover-tool"))
                result.Add(new("maintain routine","routine","active",55,at,"wait for access"));
            break;
        }
        return result.OrderByDescending(p=>p.Priority).ThenByDescending(p=>p.Revision)
            .DistinctBy(p=>(p.Kind,p.Revision)).Take(10).ToArray();

    }
}
