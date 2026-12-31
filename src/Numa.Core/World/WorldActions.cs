using System.Security.Cryptography;
using System.Text;

namespace Numa.Core;

public static partial class ReadingWorld
{
    public static IReadOnlyList<StoryAction> Available(BookEdition book, Scene scene, Reading state)
    {
        if (state.Additions.Count == 0) return [];
        scene = scene.At(state);
        return Operations(book,scene,state).Where(a =>
            a.WorldAction is { } world && AuthorialIntegrity.AllowsWorldAction(book,scene,state,world) &&
            Allows(book,scene,state,a)).ToArray();
    }

    internal static bool Allows(BookEdition book, Scene scene, Reading state, StoryAction action) =>
        WorldRules.Eligible(book,scene,state,action) && SocialDynamics.Eligible(scene,state,action) &&
        CharacterReality.Eligible(scene,state,action) && !ReadingConcepts.Denied(scene,state,action) &&
        Embodiment.Eligible(scene,state,action) && !WorldLaws.NamesOperation(scene,action.Label) &&
        !StoryEngine.NamesPreparedAction(book,state,action.Label) &&
        PassageSafety.Allows(book,scene,state,action.Label) && PassageSafety.Allows(book,scene,state,action.Passage);

    private static IEnumerable<StoryAction> Operations(BookEdition book, Scene scene, Reading state)
    {
        if (scene.Ending || scene.Interventions.Count != 0 || state.Branch?.EndingRevision != null) yield break;
        int position = Position(state);
        if (position >= 0)
        {
            var home = state.Additions[position];
            var route = home.Detail.Route!;
            if (route.MapWalk is { } walk && book.WalkStops.TryGetValue(walk.Destination,out var stop) &&
                WorldRules.CanSense(scene,scene.ViewpointId,"sight") && state.Minute <= int.MaxValue-stop.Minutes-route.Minutes &&
                !state.WorldHistory.Any(e=>e.Target==position && e.Kind=="inspect"))
                yield return Choice(position,"inspect",stop.Inspect,position,stop.Minutes);
            yield return Choice(position,"back",route.Back,home.Position,route.Minutes);
        }
        Scene? encounter = null;
        for (int i = state.Additions.Count-1; i >= 0; i--)
        {
            var addition = state.Additions[i];
            var detail = addition.Detail;
            bool here = Here(scene,state,addition);
            // A recorded map walk is a visit, not a permanent new exit.
            // The map checks the current origin and eligibility on every departure.
            if (here && detail.Route is { MapWalk: null } route && !route.BlockedBy.Any(k => WorldRules.Active(state,k)) &&
                (route.Requires == null || state.PersonalItems.Any(item => item.HolderId == scene.ViewpointId &&
                    !item.Consumed && item.Name == route.Requires && (item.Container == null || scene.Capabilities?.CanUseStorage != false))))
                yield return Choice(i,"go",route.Go,i,route.Minutes);
            if (here && detail.Resident?.Exchange is { } exchange)
            {
                encounter ??= Encounter(scene,state);
                if (CharacterDialogue.CanQuote(encounter,Identity(i)))
                    yield return CharacterDialogue.LocalSpeech(encounter,state,i,exchange.Question,null,exchange.Label);
            }
            if (detail.Object is not { } affordance || scene.Capabilities?.CanCarry == false) continue;
            var id = Identity(i);
            var item = state.PersonalItems.FirstOrDefault(p => p.SourceId == id);
            if (item?.Consumed == true) continue;
            if (item == null ? here : item.Placement?.PlaceId == Place(state))
            {
                if (state.PersonalItems.Count >= IncidentalActions.MaximumItems && item == null) continue;
                item ??= new PersonalItem(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{state.Id:N}\0{id}")).AsSpan(0,16)),
                    detail.Name,null,scene.Id) { SourceId=id, AcquiredMinute=state.Minute };
                yield return Choice(i,"take",affordance.Take,position,update:item with { HolderId=scene.ViewpointId, Placement=null });
            }
            else if (item?.HolderId == scene.ViewpointId && (item.Container == null || scene.Capabilities?.CanUseStorage != false))
            {
                yield return Choice(i,"use",affordance.Use,position,update:affordance.Consumed
                    ? item with { HolderId=null, Container=null, Consumed=true } : item);
                yield return Choice(i,"leave",affordance.Leave,position,update:item with
                    { HolderId=null, Container=null, Placement=new(Place(state),Location(scene,state),"at") });
            }
        }

        static StoryAction Choice(int index,string kind,WorldOption option,int position,int minutes=0,PersonalItem? update=null) =>
            new() { Id=$"world-{index}-{kind}", Label=option.Label, Passage=option.Outcome, Minutes=minutes,
                WorldAction=new(kind,index,position), ItemUpdate=update };
    }

    public static Reading Perform(BookEdition book, Reading state, string actionId)
    {
        var scene = book.ScenesById[state.SceneId];
        var action = Available(book,scene,state).SingleOrDefault(a => a.Id == actionId) ??
            throw new InvalidOperationException("That action is unavailable here.");
        return StoryEngine.ApplyResolved(book,state,action);
    }

    public static (StoryAction Action,Reading State) Speak(BookEdition book,Reading state,string target,string words,string? mode)
    {
        if (state.Branch?.EndingRevision != null || state.Additions.Count == 0)
            throw new InvalidOperationException("There is no conversation here.");
        var scene = Encounter(book.ScenesById[state.SceneId],state);
        var person = scene.People.SingleOrDefault(p => p.Id == target);
        var index = person == null ? -1 : state.Additions.FindIndex(a => a.Detail.Name == person.Name);
        if (index < 0 || Identity(index) != target || !AuthorialIntegrity.CanConverse(book,scene,target) ||
            !AuthorialIntegrity.AllowsDetail(book,scene,state.Additions[index].Detail))
            throw new InvalidOperationException("That person is unavailable.");
        var action = CharacterDialogue.LocalSpeech(scene,state,index,words,mode,null);
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    internal static Reading RecordAction(Scene scene, Reading state, StoryAction action)
    {
        if (action.WorldAction is not { } change) return state;
        var entry = new WorldEvent(state.Revision,scene.Id,scene.ViewpointId,Anchor(state),
            change.Destination,change.Target,change.Kind,change.Relationship);
        var resolved = state with { WorldHistory = [..state.WorldHistory,entry] };
        if (change.Words != null) resolved = CharacterDialogue.RememberLocal(Encounter(scene,resolved),resolved,change);
        if (action.ItemUpdate is { } item)
            resolved = resolved with
            {
                CharacterMemories = [..resolved.CharacterMemories,
                    new(scene.ViewpointId,scene.ViewpointId,"observed-detail",action.Passage,scene.Id,state.Revision,ItemId:item.Id)]
            };
        var turns = resolved.Turns.ToList();
        turns[^1] = turns[^1] with { Location=Location(scene,resolved) };
        return resolved with { Turns=turns };
    }
}

public static partial class CharacterDialogue
{
    public static Reading WithLocalReply(Scene scene, Reading state, string target, string reply)
    {
        var partner = scene.People.Single(p => p.Id == target);
        if (state.Turns.LastOrDefault() is not { Speech.Count:1 } turn ||
            turn.Revision != state.Revision || turn.Speech[0].Length != turn.Passage.Length ||
            state.WorldHistory.LastOrDefault() is not { Kind:"talk" } contact ||
            ReadingWorld.Identity(contact.Target) != target || contact.Revision != state.Revision ||
            !CanReply(scene,state,target,out var language))
            throw new InvalidOperationException("The exchange has already ended.");
        var turns = state.Turns.ToList();
        turns[^1] = turn with { Passage=$"{turn.Passage}\n\n“{reply}”",
            Speech=[..turn.Speech,new(turn.Passage.Length+2,reply.Length+2,target)] };
        var memories = state.CharacterMemories.ToList();
        Remember(scene,partner,state.Revision,memories,reply,language,false,answer:true,state);
        return state with { Turns=turns, CharacterMemories=memories };
    }

    internal static StoryAction LocalSpeech(Scene scene, Reading state, int index, string words, string? mode, string? label)
    {
        var target = ReadingWorld.Identity(index);
        var channel = ResolveMode(scene,target,mode);
        var person = Addressee(scene,target,words,channel);
        words = words.Trim();
        if (channel.Signal && !EstablishedSignal(scene,words))
            throw new InvalidOperationException("Try a signal established for this viewpoint.");
        CheckDelivery(scene,state,target,words,channel);
        var exchange = state.Additions[index].Detail.Resident!.Exchange;
        if (channel.Signal || exchange?.Question != words || !CanConvey(scene,target,scene.ViewpointId) ||
            !Attention.SoundReaches(scene,state,target,scene.ViewpointId)) exchange = null;
        var passage = channel.Signal ? SignalText(scene.ViewpointName ?? "Someone",words) : $"“{words}”";
        List<SpokenSpan> speech = channel.Signal ? [] : [new(0,passage.Length,scene.ViewpointId) { Delivery = channel.Delivery }];
        var signal = VisibleResponse(scene,state,target,Profile(scene,target)?.Signal);
        if (exchange is { } approved)
        {
            speech.Add(new(passage.Length+2,approved.Answer.Length+2,target));
            passage += $"\n\n“{approved.Answer}”";
        }
        else if (signal != null) passage += "\n\n" + SignalText(person.Name,signal);
        return new()
        {
            Id=$"world-{index}-talk", Label=label ?? (channel.Signal ? $"Signal to {person.Name}" : $"Speak to {person.Name}"),
            Passage=passage, Speech=speech,
            WorldAction=new("talk",index,ReadingWorld.Position(state),words,channel.Id,exchange?.Answer,exchange?.Relationship)
        };
    }

    internal static Reading RememberLocal(Scene scene,Reading state,WorldAction change)
    {
        var id = ReadingWorld.Identity(change.Target);
        var mode = ResolveMode(scene,id,change.Mode);
        var partner = scene.People.Single(p => p.Id == id);
        var memories = state.CharacterMemories.ToList();
        Remember(scene,partner,state.Revision,memories,change.Words!,mode.Language,mode.Signal,answer:false,state,mode.Delivery);
        if (change.Response is { } reply && TryLanguage(scene,id,scene.ViewpointId,out var language,mode.Language))
            Remember(scene,partner,state.Revision,memories,reply,language,false,answer:true,state);
        else if (VisibleResponse(scene,state,id,Profile(scene,id)?.Signal) is { } signal)
            Remember(scene,partner,state.Revision,memories,signal,null,true,answer:true,state);
        return state with { CharacterMemories=memories };
    }
}
