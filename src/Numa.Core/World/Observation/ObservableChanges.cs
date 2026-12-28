using System.Globalization;

namespace Numa.Core;

// A rule translates an observable result into the same topic and wording as
// an inspection. The existence of a private fact alone is never a trigger.
public sealed record ObservationRule(string FactId,string Topic,string Text)
{
    public string? Absent { get; init; }
    public string Sense { get; init; } = "sight";
    public int? ValidForMinutes { get; init; }
}

public static class ObservableChanges
{
    public static (StoryAction Action,Reading State)? Query(BookEdition book,Reading state,string request)
    {
        if (book.FormatVersion < 21 || state.BookId!=book.Id || state.Edition!=book.Edition ||
            request.Length > 240 || request.Any(char.IsControl) ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene,state))
            return null;
        var text=StoryEngine.MatchText(request);
        const string change="why did i change my mind about ";
        const string duties=" promised to do";
        string? reply=null;
        if (text.StartsWith(change,StringComparison.Ordinal))
        {
            var terms=CharacterRecall.SignificantWords(text[change.Length..]).ToHashSet();
            var known=state.CharacterMemories.AsEnumerable().Reverse().Where(m=>m.CharacterId==scene.ViewpointId &&
                m.Topic!=null && CharacterRecall.IsAccount(m) && m.Revision<=state.Revision &&
                ReadingConcepts.Remembered(state,m) && CharacterRecall.SignificantWords(m.Topic).Any(terms.Contains)).Take(64).ToArray();
            var topics=known.Select(m=>m.Topic!).Distinct().Take(2).ToArray();
            if (topics is [var topic] && KnowledgeHistory.Preferred(state,scene.ViewpointId,topic) is { } current &&
                known.FirstOrDefault(m=>m.Revision<current.Revision && !StatementMeaning.Equivalent(m.Item,current.Item)) is { } prior)
            {
                var reason=current.Change switch
                {
                    "caused"=>"After your action", "witnessed"=>"What you witnessed",
                    "discovered"=>"What you found", _ when current.ReportedBy!=null=>"A later report", _=>"A later observation"
                };
                reply=$"{KnowledgeHistory.Dated(state,prior)}\n\n{reason} · {current.Item}";
            }
        }
        else if (text.StartsWith("what has ",StringComparison.Ordinal) && text.EndsWith(duties,StringComparison.Ordinal) &&
            text.Length > 9+duties.Length)
        {
            string name=text[9..^duties.Length];
            var named=state.CharacterMemories.Where(m=>m.CharacterId==scene.ViewpointId && m.SubjectName!=null &&
                m.Revision<=state.Revision && !(m.ReceivedAt>state.Minute) && !(m.ObservedAt>state.Minute) &&
                !CharacterReality.Masked(scene,state,m.SubjectId) && ReadingConcepts.Remembered(state,m) &&
                (StoryEngine.MatchText(m.SubjectName)==name || StoryEngine.MatchText(m.SubjectName).Split(' ')[0]==name))
                .Select(m=>m.SubjectId).Concat(scene.People.Where(p=>!p.Masked && StoryEngine.MatchText(p.Name)==name)
                    .Select(p=>p.Id)).Distinct().Take(2).ToArray();
            if (named is [var person])
            {
                var promises=Negotiations.Known(state,scene.ViewpointId).Where(p=>p.Debtor==person &&
                    p.Status is not ("offered" or "declined" or "countered") &&
                    ReadingReview.VisibleTerms(book,scene,state,p)).Take(4)
                    .Select(p=>$"{p.Terms} · {ReadingReview.PublicStatus(state,scene.ViewpointId,p)}").ToArray();
                if (promises.Length>0) reply=string.Join("\n\n",promises);
            }
        }
        if (reply==null || !PassageSafety.Allows(book,scene,state,reply)) return null;
        var action=new StoryAction { Id=CharacterRecall.ActionId,Label="Review the evidence",Passage=reply,IsReaderControl=true };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    internal static void Validate(BookEdition book,IReadOnlyDictionary<string,FactDefinition> facts)
    {
        if (book.Observations == null) return;
        static bool Text(string? value,int n) => !string.IsNullOrWhiteSpace(value) && value.Length <= n &&
            value.Trim()==value && !value.Any(char.IsControl);
        var index = new Dictionary<string,ObservationRule>(StringComparer.Ordinal);
        if (book.FormatVersion < 21 || book.Observations.Count is 0 or > 256)
            throw new BookValidationException("Observation rules require 1–256 results and format 21.");
        foreach (var rule in book.Observations)
        {
            if (rule==null || !Text(rule.FactId,120) || !index.TryAdd(rule.FactId,rule) ||
                !facts.TryGetValue(rule.FactId,out var fact) || !Text(rule.Topic,80) || !Text(rule.Text,600) ||
                rule.Absent != null && (!Text(rule.Absent,600) || rule.Absent==rule.Text || fact.Fixture!=null) ||
                rule.Sense is not ("sight" or "hearing" or "touch" or "smell") ||
                rule.ValidForMinutes is <1 or >5256000 ||
                !fact.ReaderVisible && fact.Fixture==null)
                throw new BookValidationException("An observation needs a distinct visible fact or fixture, topic, sense and result.");
        }
        book.ObservationByFact=index;
    }

    private static CharacterMemory Receipt(Reading state,string viewer,string scene,string topic,
        string words,string change,int minute,string? fixture=null,int? duration=null) =>
        new(viewer,viewer,"account-observed",words,scene,state.Revision)
        {
            Change=change, Topic=topic, Fixture=fixture, ObservedAt=minute,
            EvidenceSource="observation/"+viewer+"/"+topic,
            ValidUntil=duration is int expiry ? (int)Math.Min(int.MaxValue,(long)minute+expiry) : null
        };

    public static bool CanObserve(BookEdition book,Scene scene,string observer,ObservationRule rule) =>
        book.FactsById.TryGetValue(rule.FactId,out var fact) &&
        (fact.Fixture is { } fixture ? scene.Fixtures.Contains(fixture) :
            FactVisibility.ForObserver(fact,observer)) && WorldRules.CanSense(scene,observer,rule.Sense);

    private static void Notice(BookEdition book,Scene local,Reading state,List<CharacterMemory> output,
        string observer,string id,bool added,string change,int minute)
    {
        if (!book.ObservationByFact.TryGetValue(id,out var rule) ||
            !CanObserve(book,local,observer,rule) ||
            (added ? rule.Text : rule.Absent) is not { } words) return;
        var fact=book.FactsById[id];
        if (output.Any(m => m.CharacterId==observer && m.Topic==rule.Topic && m.Item==words && m.ObservedAt==minute))
            return;
        output.Add(Receipt(state,observer,local.Id,rule.Topic,words,change,minute,fact.Fixture,rule.ValidForMinutes));
    }

    internal static Reading Action(BookEdition book,Scene scene,Reading before,Reading after,StoryAction action)
    {
        if (book.ObservationByFact.Count==0 || action.Add.Count+action.EffectiveRemovals.Count==0) return after;
        var added=new List<CharacterMemory>();
        void Record(string id,bool present)
        {
            if (!book.ObservationByFact.TryGetValue(id,out var rule)) return;
            Notice(book,scene,after,added,scene.ViewpointId,id,present,"caused",after.Minute);
            foreach (var witness in after.CharacterMemories.Skip(before.CharacterMemories.Count))
                if (witness.SceneId==scene.Id && witness.SubjectId==scene.ViewpointId &&
                    (witness.Kind=="witnessed-action" && rule.Sense=="sight" ||
                     witness.Kind=="heard-action" && rule.Sense=="hearing" ||
                     action.Hearing!=null && witness.TriggerActionId==action.Id && rule.Sense=="hearing" &&
                     witness.Kind is "heard-from" or "overheard-speech"))
                    Notice(book,scene,after,added,witness.CharacterId,id,present,"witnessed",after.Minute);
        }
        foreach (var id in action.Add.Except(before.Facts)) Record(id,true);
        foreach (var id in action.EffectiveRemovals.Intersect(before.Facts)) Record(id,false);
        return added.Count==0 ? after : after with { CharacterMemories=[..after.CharacterMemories,..added] };
    }

    internal static Reading Enter(BookEdition book,Scene scene,Reading state,SceneArrival arrival)
    {
        if (book.ObservationByFact.Count==0) return state;
        var seen=new List<CharacterMemory>();
        foreach (var id in arrival.Requires)
            if (book.FixtureFacts.ContainsKey(id)) Notice(book,scene,state,seen,scene.ViewpointId,id,true,"discovered",state.Minute);
        return Append(state,seen);
    }

    internal static void ObserveEvent(BookEdition book,Scene site,Reading state,StoryEventRule rule,
        string observer,string change,int minute,List<CharacterMemory> memories)
    {
        if (book.ObservationByFact.Count==0) return;
        var additions=new List<CharacterMemory>();
        foreach (var id in rule.Add) Notice(book,site,state,additions,observer,id,true,change,minute);
        foreach (var id in rule.Remove) Notice(book,site,state,additions,observer,id,false,change,minute);
        memories.AddRange(additions);
    }

    private static Reading Append(Reading state,List<CharacterMemory> candidates)
    {
        if (candidates.Count==0) return state;
        var fresh=candidates.Where(m => !state.CharacterMemories.AsEnumerable().Reverse()
            .TakeWhile(old => old.Revision==state.Revision).Any(old=>old.CharacterId==m.CharacterId &&
                old.Topic==m.Topic && old.Item==m.Item && old.Change!=null)).ToList();
        return fresh.Count==0 ? state : state with { CharacterMemories=[..state.CharacterMemories,..fresh] };
    }

    internal static Reading AfterTurn(BookEdition book,Scene origin,Scene destination,Reading before,Reading state)
    {
        var seen = new List<CharacterMemory>();
        var actor=origin.ViewpointId;
        foreach (var record in state.SituationHistory.Skip(before.SituationHistory.Count))
        {
            if (!book.SituationsById.TryGetValue(record.SituationId,out var definition) || !definition.ShowValue) continue;
            var amount = record.Value is decimal value ? value.ToString(CultureInfo.InvariantCulture) +
                (definition.Unit==null ? "" : " "+definition.Unit) : "closed";
            foreach (var person in record.KnownTo)
                seen.Add(Receipt(state,person,record.SceneId,definition.Label,definition.Label+" · "+amount,
                    record.Observation || record.Cause==SituationCause.Entry ? "discovered" :
                    record.Cause==SituationCause.Action && person==actor ? "caused" : "witnessed",record.Minute));
        }

        // A transfer can be known to both parties and to an actual witness.
        // Never tell a former holder what another owner subsequently did.
        foreach (var item in state.PersonalItems)
        {
            var prior=before.PersonalItems.Find(i=>i.Id==item.Id);
            if (item==prior || item.SourceId==null && state.PersonalItems.Count(i=>i.Name==item.Name)>1) continue;
            var observers = state.CharacterMemories.Skip(before.CharacterMemories.Count)
                .Where(m=>m.ItemId==item.Id && m.Kind is "received-item" or "witnessed-handoff" or "gave-item")
                .Select(m=>m.CharacterId).ToHashSet(StringComparer.Ordinal);
            if (prior?.HolderId==actor || item.HolderId==actor) observers.Add(actor);
            if (destination.ViewpointId!=actor && item.HolderId==destination.ViewpointId) observers.Add(destination.ViewpointId);
            foreach (var observer in observers)
            {
                var place = item.Consumed ? "used up" : item.HolderId==observer ?
                    item.Container==null ? "carried" : "in "+item.Container :
                    item.Placement is { } p ? p.Preposition+" "+p.Surface : "no longer held";
                var change=prior==null && item.OriginSceneId!=origin.Id ? "discovered" : observer==actor ? "caused" : "witnessed";
                seen.Add(Receipt(state,observer,change=="discovered" ? destination.Id : origin.Id,
                    item.Name,item.Name+" · "+place,change,state.Minute) with { ItemId=item.Id });
            }
        }
        // A scheduled worker can remember their own booking. Other characters
        // require an observable event outcome or a later report.
        foreach (var occurrence in state.Events)
        {
            if (occurrence.Bookings?.LastOrDefault() is not { } booking ||
                booking.Revision!=state.Revision && occurrence.ResolvedRevision!=state.Revision ||
                !book.EventsById.TryGetValue(occurrence.RuleId,out var rule) ||
                rule.Appointment==null || string.IsNullOrWhiteSpace(rule.Topic)) continue;
            var status=occurrence.Outcome switch
            {
                EventOutcome.Applied => "completed",
                EventOutcome.Cancelled when booking.Status!="missed" => "cancelled",
                _ => booking.Status
            };
            seen.Add(Receipt(state,booking.ActorId,rule.SiteSceneId,rule.Topic,
                $"{rule.Topic} · {status} · minute {booking.Due}","discovered",
                Math.Min(state.Minute,occurrence.ResolvedMinute ?? booking.Start)));
        }
        foreach (var entry in state.SocialHistory.Skip(before.SocialHistory.Count))
        {
            if (entry.Promise is not { } agreement) continue;
            foreach (var observer in agreement.Audience.Distinct())
            {
                var deadline=agreement.Deadline is int due ? $" · due minute {due}" : "";
                seen.Add(Receipt(state,observer,entry.SceneId,agreement.Terms,
                    agreement.Terms+" · "+agreement.Status+deadline,
                    observer==actor && agreement.Debtor==actor && entry.Message==null ? "caused" : "witnessed",entry.Minute));
            }
        }
        return Append(state,seen);
    }
}
