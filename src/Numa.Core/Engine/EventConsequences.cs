namespace Numa.Core;

// Preference changes the order in which the actor considers feasible alternatives.
// Practice and reactions are applied only once the selected event has occurred.
public sealed record PlanPreference(string Track,int Weight=1);
public sealed record EventPractice(string Track,int Delta);
public sealed record EventReaction(string ObserverId,string Association,int Trust=0,int Suspicion=0,
    int Loyalty=0,int Reputation=0);

internal static class EventConsequences
{
    internal static void Validate(BookEdition book,StoryEventRule rule,Scene site)
    {
        if(rule.Crossing==null && rule.Preference==null && rule.Practice==null && rule.Reactions==null &&
            rule.Contest==null && rule.Exchange==null && rule.Recurrence==null && rule.Fulfils==null &&
            rule.Forecast == null && rule.Expectation == null && rule.Strategy == null && rule.Initiative == null) return;
        if(book.FormatVersion<12 || site.Interventions.Count!=0 || site.ViewpointId=="source-narrator" ||
            rule.Evidence is not {Length:>=3 and <=500} quote || string.IsNullOrWhiteSpace(quote) ||
            !site.Passage.Contains(quote,StringComparison.Ordinal))
            throw new BookValidationException($"'{rule.Id}' needs an exact local citation in a format 12 character scene.");
        static bool Name(string? name)=>name is {Length:>0 and <=80} && name.Trim()==name && !name.Any(char.IsControl);
        if(rule.Fulfils is { } duty && (rule.LocationIndependent || rule.ActorId==duty.Creditor ||
            !rule.Witnesses.Contains(duty.Creditor) || duty.Action is not {Length:>=2 and <=200} ||
            duty.Action.Any(char.IsControl) || !quote.Contains(duty.Action,StringComparison.OrdinalIgnoreCase)))
            throw new BookValidationException($"'{rule.Id}' needs a witnessed, cited act matching a negotiated obligation.");
        if(rule.Contest is { } contest && (!Name(contest.Resource) || contest.Priority is <0 or >100 ||
            rule.LocationIndependent || rule.AfterEvent!=null || rule.Crossing!=null))
            throw new BookValidationException($"'{rule.Id}' needs a local resource, bounded priority and a direct trigger.");
        if(rule.Recurrence is { } cycle && (!Name(cycle.Subject) || cycle.EveryMinutes is <1 or >525600 ||
            cycle.Occurrences is <2 or >16 || rule.Permanent || rule.PlanId!=null || rule.AfterEvent!=null ||
            rule.Crossing!=null || rule.Repetitions!=1 || rule.AtMinute!=null ||
            cycle.WhileEnvironment!=null && !EnvironmentCondition.KnownKind(cycle.WhileEnvironment) ||
            rule.SituationChanges.Count==0 && rule.Add.Count==0 && rule.Remove.Count==0 && rule.Practice==null &&
                rule.Exchange==null))
            throw new BookValidationException($"'{rule.Id}' needs a finite recurring change with an effect and relative timing.");
        if(rule.Exchange is { } lines)
        {
            var cast=site.People.Where(p=>p.CanConverse).Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
            if(rule.LocationIndependent || !Name(rule.Topic) || lines.Count is 0 or >8 ||
                lines.Any(beat=>beat==null || beat.Inference != null && book.FormatVersion < 15 ||
                    !beat.Verbal || !cast.Contains(beat.SpeakerId) || !cast.Contains(beat.ToId) ||
                    beat.AboutId==site.ViewpointId) || lines[0].SpeakerId!=rule.ActorId ||
                SocialDynamics.Problem(new(){Conversations=[new(rule.Id,rule.Topic!,lines){Goal=rule.Intention}]},
                    site.ViewpointId,cast,new HashSet<string>(),[])!=null)
                throw new BookValidationException($"'{rule.Id}' needs a cited exchange between present speakers.");
        }
        if(rule.Crossing is { } crossing && (rule.Trigger!=null || rule.OnEntry.Count!=0 || rule.AlsoTriggeredBy.Count!=0 ||
            rule.AfterEvent!=null || rule.PlanId!=null || rule.AtMinute!=null || rule.Repetitions!=1 ||
            crossing.Active==null && crossing.AtLeast==null && crossing.AtMost==null))
            throw new BookValidationException($"'{rule.Id}' needs one threshold and relative timing.");
        bool Track(string key)=>site.World?.Development?.Any(t=>t.Key==key && t.Actor(site)==rule.ActorId && !t.Dependent)==true;
        if(rule.Preference is { } preference && (rule.PlanId==null || !Track(preference.Track) ||
            preference.Weight is not (-1 or 1)) ||
            rule.Practice is { } practice && (rule.LocationIndependent || !Track(practice.Track) ||
                site.World!.Development!.Any(t=>t.Key==practice.Track && t.Actor(site)==rule.ActorId &&
                    t.Adaptation?.Encounter!=null) ||
                practice.Delta is not (-1 or 1)))
            throw new BookValidationException($"'{rule.Id}' needs the planning actor's own experience and a unit change.");
        if(rule.Reactions is { } reactions && (rule.LocationIndependent || reactions.Count is 0 or >16 ||
            reactions.Any(r=>r==null || r.ObserverId==rule.ActorId || !rule.Witnesses.Contains(r.ObserverId) ||
                r.Association is not {Length:>0 and <=240} || string.IsNullOrWhiteSpace(r.Association) ||
                r.Association.Any(char.IsControl) ||
                new[]{r.Trust,r.Suspicion,r.Loyalty,r.Reputation}.Any(delta=>delta is <-1 or >1)) ||
            reactions.DistinctBy(r=>r.ObserverId).Count()!=reactions.Count))
            throw new BookValidationException($"'{rule.Id}' needs one bounded reaction per local witness.");
    }

    internal static void Index(BookEdition book)
    {
        book.SituationTriggers=book.EventRules.Where(r=>r.Crossing!=null)
            .ToLookup(r=>r.Crossing!.SituationId,StringComparer.Ordinal);
        if(book.SituationTriggers.Count==0 && !book.EventRules.Any(r=>r.Recurrence!=null))return;
        // A threshold callback and an ordinary event follow-up can form a
        // cycle together even when each set of links is acyclic on its own.
        var paths=new Dictionary<string,(int Length,int Size)>(StringComparer.Ordinal);
        var path=new HashSet<string>(StringComparer.Ordinal);
        (int Length,int Size) Depth(StoryEventRule rule)
        {
            if(paths.TryGetValue(rule.Id,out var prior))return prior;
            if(path.Count>=17 || !path.Add(rule.Id))
                throw new BookValidationException($"'{rule.Id}' has a cyclic or excessively long situation consequence.");
            int longest=0,size=1;
            foreach(var next in book.EventChildren[rule.Id].Concat(rule.SituationChanges
                .Where(c=>!c.Observe).SelectMany(c=>book.SituationTriggers[c.SituationId])))
            {
                var child=Depth(next);
                longest=Math.Max(longest,1+child.Length);
                size+=child.Size;
                if(size>512)throw new BookValidationException("A single trigger can generate at most 512 consequences.");
            }
            path.Remove(rule.Id);
            int cycles=rule.Recurrence?.Occurrences ?? 1;
            size*=cycles;
            longest+=cycles-1;
            if(size>512)throw new BookValidationException("A single trigger can generate at most 512 consequences.");
            if(longest>16)throw new BookValidationException("A chain of consequences may have up to sixteen links.");
            return paths[rule.Id]=(longest,size);
        }
        foreach(var rule in book.EventRules)Depth(rule);
    }

    // Only material changes crossing from outside to inside the range count.
    // Initialisation, hearsay, correction and a value still inside do not count.
    internal static IEnumerable<StoryEventRule> Crossings(BookEdition book,Reading state,int? first=null)
    {
        if(book.SituationTriggers.Count==0)return [];
        var records=state.SituationHistory;
        int start=first ?? records.Count;
        if(first==null)
            while(start>0 && records[start-1].Revision==state.Revision)start--;
        if(start>=records.Count)return [];
        var result=new List<StoryEventRule>();
        for(int i=start;i<records.Count;i++)
        {
            var change=records[i];
            if(change.Observation || change.Cause is not (SituationCause.Action or SituationCause.Event or SituationCause.Entry or SituationCause.Source) ||
                !book.SituationTriggers.Contains(change.SituationId))continue;
            var prior=i>0 ? records.FindLastIndex(i-1,x=>x.SituationId==change.SituationId) : -1;
            if(prior<0)continue;
            foreach(var rule in book.SituationTriggers[change.SituationId])
                if(!Situations.Matches(records[prior],rule.Crossing!) && Situations.Matches(change,rule.Crossing!))
                    result.Add(rule);
        }
        return result;
    }

    internal readonly record struct Alternative(StoryEventRule Rule, decimal? Score, string? Reason);

    internal static IEnumerable<Alternative> InOrder(BookEdition book, string plan, Reading state, StoryOccurrence occurrence,
        bool travelling=false, Reading? completedHistory=null)
    {
        var pool = book.Plans[plan];
        Alternative Assess(StoryEventRule option)
        {
            if (option.Initiative != null)
                return new(option, option.Initiative.Score(book, option, state, travelling),
                    option.Initiative.Inquiry?.Decision == null ? "Independent choice" : "Value of resolving uncertainty");
            if (option.Forecast is not { } forecast) return new(option, null, null);
            var (score, reason) = forecast.Evaluate(state, option.ActorId);
            return new(option, score, reason);
        }

        int Preference(StoryEventRule option)
        {
            if (option.Preference is not { } preference) return 0;
            var site=book.ScenesById[option.SiteSceneId];
            var track=site.World!.Development!.First(t=>t.Key==preference.Track && t.Actor(site)==option.ActorId);
            // Cross from disfavoured to preferred on the same step as the
            // learned ability or change in habit. Ties keep authored order.
            var when=state.Minute>occurrence.DueMinute ? state with { Minute=occurrence.DueMinute } : state;
            int distance=CharacterGrowth.Level(site,when,track)-track.Threshold;
            return preference.Weight*(2*distance+1);
        }

        // Break equally valued initiatives using the actor's own receipts.
        // Authored scores and learned preferences take precedence.
        long Due(StoryEventRule option)
        {
            if (option.Initiative == null || option.Fulfils is not { } act) return long.MaxValue;
            return Negotiations.Known(state,option.ActorId).Where(p => p.Debtor == option.ActorId &&
                p.Creditor == act.Creditor && p.Status == "accepted" && !(p.Deadline < occurrence.DueMinute) &&
                StoryEngine.MatchText(p.Terms) == StoryEngine.MatchText(act.Action))
                .Select(p => (long)(p.Deadline ?? int.MaxValue)).DefaultIfEmpty(long.MaxValue).Min();
        }
        bool Tried(StoryEventRule option) => option.Initiative?.Inquiry is { SourceId: { } source } inquiry &&
            state.SocialHistory.FindLast(c => c.Kind == "consultation" && c.ActorId == option.ActorId &&
                c.SubjectId == source && c.Key == inquiry.Topic && c.Revision <= state.Revision &&
                c.Minute <= state.Minute)?.Response == "unanswered";

        if (pool.First().Forecast == null && !pool.Any(r => r.Preference != null || r.Initiative != null)) return pool.Select(Assess);
        var ranked = pool.Where(option => option.Forecast?.WaitMinutes is not int delay ||
                occurrence.Cycle == 0 && occurrence.DueMinute <= int.MaxValue - delay)
            // A response supported only by an interpretation needs evidence.
            // Otherwise a tie at zero could select a revealing response.
            .Where(option => option.Forecast?.Outcomes.Any(effect =>
                effect.Motive == null || effect.Motive.Matches(state, option.ActorId)) != false)
            .Where(option => option.Forecast?.Schedule?.Execution != null ||
                option.Forecast?.Schedule?.Fits(book,state,option,occurrence) != false)
            .Select(Assess).OrderByDescending(option => option.Score).ThenByDescending(option => Preference(option.Rule))
            .ThenBy(option => Due(option.Rule)).ThenBy(option => Tried(option.Rule));

        // A final tie only, between contacts for the same question
        // or the same permitted report. Never alter scores or eligibility.
        if (completedHistory == null || travelling || pool.Count() is <2 or >16 ||
            pool.First().Initiative is not ({ Inquiry: not null } or { Relay: not null }) ||
            book.FormatVersion < BookEdition.PsychologyFormat || state.Minute != occurrence.DueMinute ||
            completedHistory.SceneId != state.SceneId || completedHistory.Minute > state.Minute ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || !ProfileTimeline.Enabled(book, completedHistory))
            return ranked;
        var choices = ranked.ToArray();
        if (choices.Length<2 || choices[0].Score is not >0 || Tried(choices[0].Rule)) return choices;
        int best=0;
        for (int i=1;i<choices.Length && choices[i].Score==choices[0].Score;i++)
        {
            var candidate=choices[i].Rule;
            if (Tried(candidate) || !AuthorialIntegrity.CanInitiate(book,book.ScenesById[candidate.SiteSceneId],
                candidate.ActorId) || !PreferContact(book,state,completedHistory,choices[best].Rule,candidate)) continue;
            best=i;
        }
        if (best==0) return choices;
        var preferred=choices[best];
        Array.Copy(choices,0,choices,1,best);
        choices[0]=preferred;
        return choices;
    }

    private static bool PreferContact(BookEdition book, Reading now, Reading history, StoryEventRule first, StoryEventRule second)
    {
        static bool Simple(StoryEventRule rule) => rule is
        {
            Forecast: null, Preference: null, Fulfils: null, Strategy: null, Contest: null, Routine: null,
            Practice: null, Reactions: null, Add.Count: 0, Remove.Count: 0, SituationChanges.Count: 0,
            Discoveries.Count: 0,
            Initiative: { Resumption: null, Reaction: null, Relationship: null, Request: null,
                MessageId: null, Ambition: null, Alignment: null }
        };
        if (!Simple(first) || !Simple(second) || first.ActorId != second.ActorId ||
            first.SiteSceneId != now.SceneId || second.SiteSceneId != now.SceneId ||
            book.FindScene(now.SceneId) is not { Ending: false, Interventions.Count: 0, ReplyReturn: null } site ||
            site.ViewpointId == first.ActorId || CharacterReality.Interrupted(now)) return false;
        var left = first.Initiative!;
        var right = second.Initiative!;
        if (left.Value != right.Value || left.Cost != right.Cost || left.DisclosureCost != right.DisclosureCost ||
            left.GraceMinutes != right.GraceMinutes || left.AfterResult != right.AfterResult ||
            first.AfterEvent != second.AfterEvent || !first.Maintain.SequenceEqual(second.Maintain) ||
            !first.Requires.SequenceEqual(second.Requires)) return false;

        var here = site.At(now);
        string actor = first.ActorId;
        bool Present(string id) => id != here.ViewpointId &&
            here.People.Find(p => p.Id == id && p.CanConverse) is { } person &&
            SocialInteractions.Identified(here, now, person) && !DiscreetAddress.Restricted(here, now, id);
        bool Open(string id) => Present(id) && ProfileTimeline.UsesBaseline(history, actor, id) &&
            CharacterReality.Identity(now, actor, id) is not { State: not "recognized" } &&
            CharacterReality.Identity(now, id, actor) is not { State: not "recognized" } &&
            CharacterDialogue.CanConvey(here, actor, id) && Attention.SoundReaches(here, now, actor, id) &&
            !CharacterDeliberation.Withdrawn(book, now, actor, id);

        if (!Present(actor)) return false;
        if (left.Relay is { Circle: null, MisunderstoodAs: null, Support: false } original &&
            right.Relay is { Circle: null, MisunderstoodAs: null, Support: false } alternate)
        {
            if (first.Topic != second.Topic || original.Expected != alternate.Expected ||
                original.ToId == alternate.ToId || !Open(original.ToId) || !Open(alternate.ToId) ||
                original.OfferedAccount(book, here, now, first, out _) is not { } account ||
                !ReferenceEquals(account, alternate.OfferedAccount(book, here, now, second, out _))) return false;
            return ProfileTimeline.PrefersContact(book, history, actor, original.ToId, alternate.ToId);
        }

        if (left.Inquiry is not { Decision: null } a || right.Inquiry is not { Decision: null, SourceId: { } source } b ||
            left.AfterResult != null || a.Topic != b.Topic || a.Question != b.Question || a.MaxAge != b.MaxAge ||
            a.SourceId == source || !b.Open(now, first.ActorId) || !Open(source) ||
            a.SourceId != null && !Open(a.SourceId)) return false;
        bool Familiar(string id)
        {
            // This actor's actual positive history can favour approaching a
            // familiar source. It cannot predict their answer or permission.
            var plans = ProfileTimeline.Intentions(book, history, actor, id);
            return plans.Any(p => p is { Kind: "reciprocate", Status: "pending" }) &&
                !plans.Any(p => p.Status == "pending" && p.Kind != "reciprocate") &&
                ProfileTimeline.Forecasts(book, history, actor, id).Any(f =>
                    f is { Samples: >= 2, Confidence: >= 60, Expected: "Support" or "Thanks" or "Repair" });
        }
        if (Familiar(source) && (a.SourceId == null || !Familiar(a.SourceId))) return true;
        return a.SourceId != null && !Familiar(a.SourceId) &&
            ProfileTimeline.PrefersContact(book, history, actor, a.SourceId, source);
    }

    internal static bool Witnessed(BookEdition book,Scene site,Reading state,string observer,string? sense = null,
        StoryEventRule? action=null)
    {
        var current=book.ScenesById[state.SceneId];
        if(observer==current.ViewpointId && state.SceneId!=site.Id &&
            (site.PlaceId==null || current.PlaceId!=site.PlaceId))return false;
        if (action?.Initiative?.Relationship!=null && observer!=action.ActorId)
        {
            // A spectator can see the acting person without being able to
            // see the viewpoint. Older editions checked both sightlines.
            if (!SeesActor(site,state,action,observer,state.Minute)) return false;
            if (book.FormatVersion>=BookEdition.PerceptionFormat) return true;
        }
        var here=site.At(state);
        return observer==here.ViewpointId ? WorldRules.CanSense(here,observer,sense ?? "sight") :
            here.People.Any(p=>p.Id==observer &&
                (sense == "hearing" ? WorldRules.Listens(here,p) : WorldRules.Watches(here,p)));
    }

    internal static bool SeesActor(Scene site,Reading state,StoryEventRule rule,string observer,int minute)
    {
        var current = state with {Minute=minute};
        return Attention.Sees(site.At(current),rule.ActorId,observer) &&
            CharacterReality.Identity(current,observer,rule.ActorId) is not {State:not "recognized"};
    }

    internal static Reading Experience(BookEdition book,StoryEventRule rule,Scene site,Reading state,int minute,
        string? traveller = null)
    {
        if(rule.Practice is { } practice)
        {
            var track=site.World!.Development!.First(t=>t.Key==practice.Track && t.Actor(site)==rule.ActorId);
            if(CharacterGrowth.Change(site,state,track,practice.Delta,rule.Id,minute) is { } change)
                state=state with {DevelopmentHistory=[..state.DevelopmentHistory,change]};
        }
        if(rule.Reactions==null)return state;
        var changes=new List<SocialChange>();
        foreach(var response in rule.Reactions)
        {
            var observer=response.ObserverId;
            if(observer == traveller || !Witnessed(book,site,book.FormatVersion >= 25 ? state with { Minute=minute } : state,
                observer,action:rule)) continue;
            if (rule.Initiative?.Reaction!=null && !IndependentReaction.Visible(book,site,state,rule,minute))
                continue;
            var prior=SocialDynamics.Attitude(state,observer,rule.ActorId);
            var attitude=SocialDynamics.Adjust(prior,response.Trust,response.Suspicion,response.Loyalty,response.Reputation);
            changes.Add(new(state.Revision,site.Id,rule.Id,observer,rule.ActorId,"reaction")
                {Minute=minute,Detail=response.Association,Attitude=attitude});
        }
        return changes.Count==0 ? state : state with {SocialHistory=[..state.SocialHistory,..changes]};
    }
}
