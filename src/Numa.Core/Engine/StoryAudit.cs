namespace Numa.Core;

// Internal continuity records. These can contain private IDs and hypothetical
// outcomes. Never include them in a reader view, prompt or public playtest report.
public sealed record StoryChange(string Kind,string Subject,string Effect,int CauseRevision,IReadOnlyList<string> KnownTo);
public sealed record StoryForecast(int UntilMinute,IReadOnlyList<string> Enabled,IReadOnlyList<string> Disabled,
    IReadOnlyList<string> Consequences,IReadOnlyList<string> Averted);
public sealed record TurnAudit(string Actor,IReadOnlyList<StoryChange> Changes,StoryForecast? Forecast);

public static class StoryAudit
{
    // Review the candidate before saving either text or state. The live reader
    // and Studio share this boundary, including dialogue and side scenes.
    public static Reading Check(BookEdition book, Reading before, Reading candidate, bool inDetour=false)
    {
        if (candidate.Id!=before.Id || candidate.BookId!=book.Id || candidate.Edition!=book.Edition ||
            candidate.Revision!=before.Revision+1 || candidate.Revision!=candidate.Turns.Count ||
            candidate.Turns[^1] is not { } turn || turn.FromSceneId!=before.SceneId ||
            turn.Revision!=candidate.Revision || turn.SceneId!=candidate.SceneId ||
            turn.Minute!=candidate.Minute || turn.Minute<before.Minute ||
            candidate.PersonalItems.DistinctBy(i=>i.Id).Count()!=candidate.PersonalItems.Count ||
            candidate.PersonalItems.Where(i=>i.SourceId!=null).GroupBy(i=>i.SourceId).Any(g=>g.Count()>1) ||
            candidate.PersonalItems.Any(i=>i.HolderId!=null && (i.Consumed || i.Placement!=null)) ||
            candidate.PersonalItems.Any(i=>i.CarrierId!=null &&
                (i.Consumed || i.HolderId!=null || i.Placement!=null || i.Container!=null || i.SourceId==i.CarrierId)) ||
            before.PersonalItems.Any(previous=>!candidate.PersonalItems.Any(i=>i.Id==previous.Id && (!previous.Consumed || i.Consumed))) ||
            candidate.Events.Any(e=>e.Outcome==EventOutcome.Pending && e.DueMinute<=turn.Minute))
            throw new InvalidOperationException("The proposed turn conflicts with the saved reading.");
        var origin = book.FindScene(before.SceneId)!;
        var scene = book.FindScene(candidate.SceneId)!;
        var changes = Changes(book,origin,before,candidate,turn);
        if (changes.Count==0 && !candidate.Events.Any(e=>e.Outcome==EventOutcome.Pending)) return candidate;
        StoryForecast? forecast = null;
        if (!inDetour && candidate.Branch==null && ReadingWorld.Position(candidate)<0 && !scene.Ending)
        {
            if (StoryEngine.Available(book,candidate).Count==0)
                throw new InvalidOperationException("The proposed change leaves no supported way forward.");
            if (before.Branch==null && ReadingWorld.Position(before)<0 && turn.ActionId!="reader-detour" &&
                (changes.Any(c=>c.Kind!="scene") || candidate.Events.Any(e=>e.Outcome==EventOutcome.Pending)))
                forecast = Compare(book,before,candidate);
        }
        var turns = candidate.Turns.ToList();
        turns[^1] = turn with { Audit=new(origin.ViewpointId,changes,forecast) };
        return candidate with { Turns=turns };
    }

    private static List<StoryChange> Changes(BookEdition book,Scene origin,Reading before,Reading next,Turn turn)
    {
        int revision=turn.Revision;
        var changes = new List<StoryChange>();
        var actor=origin.ViewpointId;
        void Note(string kind,string subject,string effect,IReadOnlyList<string> audience,int? cause=null) =>
            changes.Add(new(kind,subject,effect,cause ?? revision,audience));
        if (before.SceneId!=next.SceneId) Note("scene",before.SceneId,next.SceneId,[actor]);
        if (turn.Participation is { } decision)
            Note("participation",decision.Scope.PartnerId,decision.Kind,[actor],decision.AgreementRevision);
        if (before.Environment!=next.Environment) Note("environment",origin.Id,next.Environment?.Kind ?? "reset",[actor]);
        var touched = next.Events.Where(e=>e.CauseRevision==revision || e.ResolvedRevision==revision ||
            e.Decisions?.LastOrDefault()?.Revision==revision);
        if (book.FormatVersion >= 25) touched = touched.OrderBy(e=>e.ResolutionOrder ?? int.MaxValue);
        var events = touched.ToArray();
        var applied=events.Where(e=>e.ResolvedRevision==revision && e.Outcome==EventOutcome.Applied).ToArray();
        foreach (var e in events)
        {
            // Seeing the trigger does not imply knowledge of a later outcome.
            var rule=book.EventsById[e.RuleId];
            var audience=e.Outcome==EventOutcome.Applied
                ? next.CharacterMemories.Skip(before.CharacterMemories.Count).Where(m=>m.EventId==e.RuleId)
                    .Select(m=>m.CharacterId).Append(e.Bookings?.LastOrDefault()?.ActorId ?? rule.ActorId)
                    .Distinct(StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();
            Note("event",e.RuleId,e.Outcome.ToString(),audience,e.CauseRevision);
        }
        foreach (var id in before.Facts.Except(next.Facts).Concat(next.Facts.Except(before.Facts)))
        {
            var definition=book.Facts.First(f=>f.Id==id);
            var occurrence=applied.LastOrDefault(e=>book.EventsById[e.RuleId].Add.Contains(id) ||
                book.EventsById[e.RuleId].Remove.Contains(id) ||
                book.EventsById[e.RuleId].Add.Any(added=>book.ExclusiveFacts.GetValueOrDefault(added,[]).Contains(id)));
            var audience = !definition.ReaderVisible ? Array.Empty<string>() :
                definition.Relationship is { } relation ? [relation.From] :
                definition.KnownTo.Count==0 ? ["protagonist"] : definition.KnownTo.ToArray();
            Note("fact",id,next.Facts.Contains(id) ? "established" : "cleared",audience,occurrence?.CauseRevision);
        }
        foreach (var item in next.PersonalItems)
        {
            var prior = before.PersonalItems.Find(i=>i.Id==item.Id);
            if (prior==item) continue;
            var holders = new[]{prior?.HolderId,item.HolderId,actor}.OfType<string>().Distinct().ToArray();
            Note("item",item.SourceId ?? item.Id.ToString("N"),item.Consumed ? "consumed" :
                item.Placement?.PlaceId ?? item.HolderId ?? item.CarrierId ?? "released",holders);
        }
        if (turn.ConditionChanges!=null)
            foreach (var (id,value) in turn.ConditionChanges)
                Note("condition",id,value ?? "restored",turn.Attempt?.Target==id ? [actor] : []);
        foreach (var s in next.SituationHistory.Skip(before.SituationHistory.Count))
            Note("situation",s.SituationId,s.Cause+" · "+s.SourceId,s.KnownTo,s.Cause==SituationCause.Event
                ? applied.LastOrDefault(e=>e.RuleId==s.SourceId)?.CauseRevision : null);
        foreach (var p in next.Progress.Skip(before.Progress.Count))
            Note("arc",p.Change.ArcId,p.Change.Stage,p.Change.KnownTo);
        foreach (var d in next.DevelopmentHistory.Skip(before.DevelopmentHistory.Count))
            Note("development",d.Key,$"{d.AfterInactivity ?? d.Previous} → {d.Level}",[d.ActorId]);
        foreach (var c in next.Concepts.Skip(before.Concepts.Count))
            Note("concept",c.Origin.ToString(System.Globalization.CultureInfo.InvariantCulture),c.Value,c.KnownTo,c.Origin);
        foreach (var c in next.Corrections.Skip(before.Corrections.Count))
            Note("correction",c.Key,c.Kind,[c.ActorId]);
        foreach (var b in next.BodyHistory.Skip(before.BodyHistory.Count))
            Note("body",b.Key,b.Posture,[b.ActorId]);
        foreach (var d in next.Directives.Skip(before.Directives.Count))
            Note("directive",d.Kind,d.Reference?.ToString() ?? d.Kind,[d.ActorId],d.Reference);
        foreach (var c in next.ClockHistory.Skip(before.ClockHistory.Count))
            Note("clock",c.Key,c.Interrupted ? "interrupted" : "elapsed",[c.ActorId]);
        foreach (var s in next.SocialHistory.Skip(before.SocialHistory.Count))
            Note("social",s.Key,s.Kind,[s.ActorId]);
        foreach (var e in next.ExperienceHistory.Skip(before.ExperienceHistory.Count))
            Note(e.Kind,e.Key,e.State,[e.ActorId],e.SourceRevision);
        foreach (var m in next.CharacterMemories.Skip(before.CharacterMemories.Count))
            Note("memory",m.SubjectId,m.Kind,[m.CharacterId],m.EventId==null ? null :
                next.Events.FindLast(e=>e.RuleId==m.EventId && e.Outcome==EventOutcome.Applied)?.CauseRevision);
        foreach (var b in next.CharacterBeliefs.Except(before.CharacterBeliefs))
            Note("belief",b.SubjectId,b.Kind,[b.CharacterId]);
        foreach (var t in next.CharacterTraits.Except(before.CharacterTraits))
            Note("trait",t.SubjectId,t.Kind,[t.CharacterId]);
        foreach (var a in next.Additions.Skip(before.Additions.Count))
            Note("discovery",a.Detail.Name,a.Detail.Kind,[a.ViewpointId]);
        foreach (var e in next.WorldHistory.Skip(before.WorldHistory.Count))
            Note("interaction",e.Target.ToString(System.Globalization.CultureInfo.InvariantCulture),e.Kind,[e.ActorId]);
        if (next.Branch!=before.Branch && next.Branch!=null)
            Note("branch",next.SceneId,next.Branch.EndingRevision!=null ? "ended" :
                before.Branch==null ? "committed" : "continued",[actor],next.Branch.Revision);
        if (turn.Attempt is { } attempt) Note("attempt",attempt.Key,attempt.Result,[actor]);
        return changes;
    }

    // Compare at equal story time. Simulate waiting in both branches through at
    // most four upcoming deadlines within four hours of the candidate. A forecast
    // can neither publish future discoveries nor fire a real event.
    private static StoryForecast Compare(BookEdition book, Reading before, Reading after)
    {
        var ceiling = (int)Math.Min(int.MaxValue,(long)after.Minute+240);
        var deadlines = before.Events.Concat(after.Events).Where(e=>e.Outcome==EventOutcome.Pending &&
            e.DueMinute>after.Minute && e.DueMinute<=ceiling).Select(e=>e.DueMinute)
            .Distinct().Order().Take(4).Prepend(after.Minute).ToArray();
        var idle = before;
        var acted = after;
        foreach (var minute in deadlines)
        {
            idle=Wait(book,idle,minute);
            if (minute>after.Minute) acted=Wait(book,acted,minute);
        }
        static IEnumerable<string> Effects(Reading state,int revision) =>
            state.Events.Where(e=>e.ResolvedRevision>revision && e.Outcome==EventOutcome.Applied)
                .Select(e=>e.RuleId).Concat(state.Facts.Select(f=>"fact."+f));
        var inactive=Effects(idle,before.Revision).ToHashSet(StringComparer.Ordinal);
        var active=Effects(acted,before.Revision).ToHashSet(StringComparer.Ordinal);
        var oldActions=StableChoices(book,idle);
        var newActions=StableChoices(book,acted);
        return new(deadlines[^1],newActions.Except(oldActions).Take(24).ToArray(),
            oldActions.Except(newActions).Take(24).ToArray(),active.Except(inactive).Take(24).ToArray(),
            inactive.Except(active).Take(24).ToArray());
    }

    private static string[] StableChoices(BookEdition book, Reading reading) =>
        StoryEngine.Available(book,reading).Where(a=>!a.IsIncidental || a.Attempt!=null)
            .Select(a=>reading.SceneId+"/"+a.Id).ToArray();

    internal static Reading Wait(BookEdition book,Reading state,int minute)
    {
        if (state.Revision==int.MaxValue || !book.HasMessages && !state.Events.Any(e=>e.Outcome==EventOutcome.Pending))
            return state with { Minute=minute };
        var scene = book.FindScene(state.SceneId)!.At(state);
        var turn = new Turn { Revision=state.Revision+1,Minute=minute,FromSceneId=scene.Id,SceneId=scene.Id,ActionId="_forecast" };
        var simulated=state with { Revision=turn.Revision,Minute=minute,Turns=[..state.Turns,turn] };
        return Correspondence.Deliver(book, StoryEvents.Advance(book,scene,scene,simulated));
    }
}
