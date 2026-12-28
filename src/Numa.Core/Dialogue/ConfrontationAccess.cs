namespace Numa.Core;

// Feasibility only. A successful check never establishes consent, moves
// either person, spends a resource, transfers an item or carries out an act.
public static class ConfrontationAccess
{
    private static bool Current(BookEdition book,Scene scene,Reading state,string actorId) =>
        state.BookId==book.Id && state.Edition==book.Edition && state.Minute>=0 &&
        state.Revision==state.Turns.Count && scene.Id==state.SceneId &&
        ReferenceEquals(scene.Canonical,book.FindScene(state.SceneId)) &&
        ReaderIntentions.Available(scene,state) && scene.ReplyReturn==null &&
        !CharacterReality.Interrupted(state) && Recognized(scene,state,actorId);

    private static bool Recognized(Scene scene,Reading state,string actorId) =>
        actorId!=scene.ViewpointId && !string.IsNullOrWhiteSpace(actorId) &&
        CharacterReality.ActorPresent(scene,state,actorId) && !CharacterReality.Masked(scene,state,actorId) &&
        CharacterReality.Identity(state,actorId,scene.ViewpointId) is not {State:not "recognized"};

    public static bool IsPrivate(Scene scene,Reading state,string actorId)
    {
        var here=scene.At(state);
        return scene.Id==state.SceneId && Recognized(here,state,actorId) &&
            here.Exchanges?.Any(r=>r.TargetId==actorId && r.Address?.CompanyCue!=null)!=true &&
            !here.People.Any(p=>p.Id!=actorId && p.Id!=here.ViewpointId &&
                (Attention.NoticesPair(here,state,actorId,here.ViewpointId,p) ||
                    Attention.ObservesSpeech(here,actorId,p) && Attention.SoundChannel(here,actorId,p.Id)));
    }

    public static bool CanSummon(BookEdition book,Scene scene,Reading state,string actorId,bool requirePrivacy=false)
    {
        if (!Current(book,scene,state,actorId)) return false;
        var here=scene.At(state);
        return here.People.Any(p=>p.Id==actorId && p.CanConverse) &&
            CharacterDialogue.CanConvey(here,actorId,scene.ViewpointId) &&
            Attention.SoundReaches(here,state,actorId,scene.ViewpointId,strict:true) &&
            (!requirePrivacy || IsPrivate(here,state,actorId));
    }

    public static bool CanContact(BookEdition book,Scene scene,Reading state,string actorId,bool requirePrivacy=false)
    {
        if (!Current(book,scene,state,actorId)) return false;
        var here=scene.At(state);
        if (!Attention.WithinReach(here,actorId,scene.ViewpointId) ||
            requirePrivacy && !IsPrivate(here,state,actorId)) return false;

        // A body profile belongs to its own role. Never transfer the
        // viewpoint's hand occupancy or fatigue to the other actor.
        if (scene.PlaceId!=null && book.Chapters!=null)
            foreach (var role in book.Chapters[scene.Chapter])
            {
                if (role.ViewpointId!=actorId || role.PlaceId!=scene.PlaceId || role.HistoryScope!=scene.HistoryScope)
                    continue;
                var actor=role.At(state);
                if (actor.Capabilities?.CanCarry==false || !Embodiment.CanHold(actor,state) ||
                    actor.World?.Body is {} body && Embodiment.Current(body,actor,state).Fatigue>=body.Endurance)
                    return false;
            }
        return true;
    }

    public static bool CanAttempt(BookEdition book,Scene scene,Reading state,string actorId,
        string destinationSceneId,string itemId,string? routeActionId=null,bool requirePrivacy=false)
    {
        if (!CanContact(book,scene,state,actorId,requirePrivacy) || string.IsNullOrWhiteSpace(itemId) ||
            string.IsNullOrEmpty(destinationSceneId) || book.FindScene(destinationSceneId) is not
                {Ending:false,ReplyReturn:null,Interventions.Count:0} destination ||
            destination.ViewpointId!=scene.ViewpointId || destination.HistoryScope!=scene.HistoryScope ||
            destination.Chapter<scene.Chapter) return false;
        var here=scene.At(state);
        var travel=destination.Id!=here.Id;
        var arrival=state;
        if (travel || routeActionId!=null)
        {
            var action=here.Actions.Find(a=>a.Id==routeActionId);
            if (action==null || (action.To ?? here.Id)!=destination.Id || !Movement(action) ||
                !StoryEngine.RouteFeasible(book,here,state,action)) return false;
            // A chapter link alone does not establish a traversable route.
            if (travel && here.World?.Routes.Any(r=>r.ActionId==action.Id)!=true) return false;
            int minutes=WorldRules.Duration(here,action);
            if (travel && minutes<=0 || !Free(book,state,actorId,minutes)) return false;
            arrival=state with { SceneId=destination.Id,Minute=state.Minute+minutes };
        }
        var there=destination.At(arrival);
        return Recognized(there,arrival,actorId) && (!requirePrivacy || IsPrivate(there,arrival,actorId)) &&
            ItemAvailable(book,there,state,actorId,itemId,travel,state);
    }

    internal static bool Movement(StoryAction action)=>!action.IsIncidental && !ReadingControls.Utility(action) &&
        action.Participation==null && action.ParticipationRequires==null && action.Team==null &&
        action.TeamRequires==null && action.Timing==null && action.Handoff==null && action.Exchange==null &&
        action.Carrier==null && action.Inspection==null && action.Message==null && action.Account==null &&
        action.Hearing==null && action.Speech.Count==0;

    internal static bool Free(BookEdition book,Reading state,string actor,int minutes=1) =>
        minutes<=int.MaxValue-state.Minute && (book.Schedules is not {} schedule ||
            schedule.NextFree(state,actor,null,state.Minute,minutes,state.Minute)!=null);

    // The projected visit determines physical state. The original visit
    // determines what the actor can know before setting out.
    internal static bool ItemAvailable(BookEdition book,Scene site,Reading state,string actor,string id,bool travel,
        Reading knowledge)
    {
        if (site.World?.OutOfReach.Contains(id)==true || WorldRules.ItemCondition(state,id)!=null ||
            WorldRules.UnderExposure(site,state,id)) return false;
        var item=state.PersonalItems.Find(i=>i.SourceId==id);
        if (item is {Consumed:true} or {CarrierId:not null} or {Container:not null} or {LentBy:not null}) return false;
        if (item?.HolderId!=null)
            return item.HolderId==actor && item.Placement==null &&
                (!travel || knowledge.PersonalItems.Any(i=>i.Id==item.Id && i.SourceId==id &&
                    i.HolderId==actor && i.Placement==null && i.Container==null && i.CarrierId==null &&
                    !i.Consumed && i.LentBy==null && (i.AcquiredMinute==null || i.AcquiredMinute<=knowledge.Minute))) &&
                site.Possessions.Any(p=>p.Id==id && p.Name==item.Name);
        if (site.InitialPlacements.Find(p=>p.Id==id) is not {} anchor ||
            !WorldRules.AtInitialSurface(site,state,id) || !WorldRules.CanReach(site,state,id) ||
            !WorldRules.CanSense(site,actor,"sight")) return false;
        if (item!=null && item.Name!=anchor.Name) return false;
        bool Names(string text,string name)=>WorldStudy.FindPhrase(text,name,StringComparison.OrdinalIgnoreCase)>=0;
        if (!travel && Names(SceneContinuity.Passage(site,state),anchor.Name)) return true;

        // An unopened destination is never a source of knowledge. The actor
        // needs a current fact naming the item and place or their own dated
        // observation there. Actual custody above still takes precedence.
        if (knowledge.Facts.Any(key=>(ReferenceEquals(knowledge,state) || state.Facts.Contains(key)) &&
            book.FactsById.TryGetValue(key,out var fact) &&
            fact.KnownTo.Contains(actor) && fact.Kind is "knowledge" or "memory" &&
            Names(fact.Label,anchor.Name) && Names(fact.Label,site.Location))) return true;
        return knowledge.CharacterMemories.TakeLast(4096).Any(m=>m.CharacterId==actor && m.ReportedBy==null &&
            m.Kind is "observed-detail" or "event-observation" or "account-observed" &&
            m.Revision<=knowledge.Revision && book.FindScene(m.SceneId) is {} prior &&
            prior.HistoryScope==site.HistoryScope && prior.Chapter<=book.ScenesById[knowledge.SceneId].Chapter &&
            ScheduleIndex.SamePlace(site,prior) &&
            KnowledgeHistory.Current(state,m) && KnowledgeHistory.LearnedMinute(knowledge,m)<=knowledge.Minute &&
            (item!=null && m.ItemId==item.Id || Names(m.Item,anchor.Name) && Names(m.Item,anchor.Surface)));
    }
}
