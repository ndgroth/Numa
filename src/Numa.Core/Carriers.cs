namespace Numa.Core;

// A stable source ID can represent a container, keyring or device. Descendants
// follow it by reference, so moving a carrier never rewrites its contents.
public sealed record CarrierOperation(string Kind, string CarrierId, string Evidence)
{
    public string? ItemId { get; init; }
    public string? MessageId { get; init; }
    public string? Found { get; init; }
}

public static partial class Carriers
{
    private static PersonalItem? Item(Reading state, string id) =>
        state.PersonalItems.Find(i => i.SourceId == id);

    internal static bool Accessible(BookEdition book, Scene scene, Reading state, string id)
    {
        if (scene.Capabilities?.CanUseStorage == false) return false;
        for (int level = 0; level <= IncidentalActions.MaximumItems; level++)
        {
            if (book.FactsById.TryGetValue(id,out var fact) && fact.Kind == "item")
                return state.Facts.Contains(id) && FactVisibility.ForViewpoint(fact,scene);
            var item = Item(state,id);
            if (item?.Consumed == true) return false;
            if (item?.CarrierId is { } outer)
            {
                if (!Familiar(state,scene.ViewpointId,item,outer)) return false;
                id = outer;
                continue;
            }
            return WorldRules.CanReach(scene,state,id) && IncidentalActions.VisibleInScene(scene,state,id);
        }
        return false;
    }

    internal static bool KnowsDocument(BookEdition book, Scene scene, Reading state, DocumentState document)
    {
        if (document.Deleted) return false;
        if (document.CarrierId is not { } carrier) return document.HolderId == scene.ViewpointId;
        // A new holder must look inside before a hidden document can be used.
        return (document.KnownAtCarrier?.Contains(scene.ViewpointId) ?? document.HolderId == scene.ViewpointId) &&
            Accessible(book,scene,state,carrier);
    }

    private static MessageRecord? Message(Reading state, string id) =>
        state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.Message?.Id == id)?.Message;

    public static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (action.Message is { } op)
        {
            if (op.CarrierId != null && (!Accessible(book,scene,state,op.CarrierId) ||
                !Fits(book,scene,state,op.CarrierId))) return false;
            if (op.AttachmentId != null && (EvidenceHistory.Latest(state,op.AttachmentId) is not { } source ||
                !KnowsDocument(book,scene,state,source))) return false;
            if (op.Kind is "read" or "understand" or "ignore" &&
                Message(state,op.Id)?.CarrierId is { } holder && !Accessible(book,scene,state,holder)) return false;
            if (op.Kind == "forward" && Message(state,op.SourceId!)?.CarrierId is { } original &&
                !Accessible(book,scene,state,original)) return false;
        }

        if (action.Document is { CarrierId: { } container, Kind: "store" or "copy" or "original" } &&
            !Fits(book,scene,state,container)) return false;
        if (action.Carrier is not { } operation) return true;
        if (!Accessible(book,scene,state,operation.CarrierId)) return false;
        if (operation.Kind == "inspect")
            return WorldRules.CanSense(scene,scene.ViewpointId,"sight");
        if (operation.MessageId != null)
            return Message(state,operation.MessageId) is { RecipientStatus: not null } current &&
                current.CarrierId == operation.CarrierId && current.Recipient == scene.ViewpointId &&
                Embodiment.CanHold(scene,state) && scene.Capabilities?.CanCarry != false;
        var item = Item(state,operation.ItemId!);
        if (item == null || item.Consumed || item.LentBy != null) return false;
        if (operation.Kind == "detach")
            return item.CarrierId == operation.CarrierId && scene.Capabilities?.CanCarry != false &&
                Embodiment.CanHold(scene,state) && Familiar(state,scene.ViewpointId,item,operation.CarrierId);
        if (item.HolderId != scene.ViewpointId || item.Placement != null || item.CarrierId != null ||
            scene.Capabilities?.CanCarry == false) return false;
        // An ancestor cannot be packed inside one of its descendants.
        for (string? ancestor = operation.CarrierId; ancestor != null; ancestor = Item(state,ancestor)?.CarrierId)
            if (ancestor == item.SourceId) return false;
        return Fits(book,scene,state,operation.CarrierId,Size(book,item));
    }

    // Count each live physical letter and document once, independent of how
    // many times it has been opened, checked or moved in the reading.
    private static bool Fits(BookEdition book, Scene scene, Reading state, string id, int size = 1)
    {
        var name = Item(state,id)?.Name ?? scene.InitialPlacements.Find(p => p.Id == id)?.Name;
        if (name == null || PhysicalItems.Type(book,name)?.Capacity is not { } capacity) return true;
        var records = state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Revision <= state.Revision);
        int used = state.PersonalItems.Where(i => !i.Consumed && i.CarrierId == id).Sum(i => Size(book,i)) +
            records.Select(s => s.Document).OfType<DocumentState>().DistinctBy(d => d.Id).Count(d => d.CarrierId == id) +
            records.Select(s => s.Message).OfType<MessageRecord>().DistinctBy(m => m.Id).Count(m => m.CarrierId == id);
        return used + size <= capacity;
    }

    private static int Size(BookEdition book, PersonalItem item) => PhysicalItems.Type(book,item.Name)?.Size ?? 1;

    private static bool Familiar(Reading state, string actor, PersonalItem item, string carrier) =>
        state.CharacterMemories.Any(m => m.CharacterId == actor && m.ItemId == item.Id && m.Fixture == carrier &&
            m.Revision >= item.AttachedAt && m.Kind is "observed-detail" or "event-observation" &&
            ReadingConcepts.Remembered(state,m));

    internal static Reading Record(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (book.FormatVersion < 18) return state;
        var actor = scene.ViewpointId;
        if (action.Message is { AttachmentId: { } sourceId } outgoing)
        {
            var source = EvidenceHistory.Latest(state,sourceId)!;
            var copy = source with { Id = Attachment(outgoing.Id), SourceId = sourceId, HolderId = null,
                Place = null, Surface = null, CarrierId = null };
            state = WithDocument(state,scene,actor,copy,"attach");
        }
        if (action.Message is { Kind:"understand" } opened &&
            Message(state,opened.Id) is { AttachmentId: not null } &&
            EvidenceHistory.Latest(state,Attachment(opened.Id)) is
                { HolderId:null, CarrierId:null, Place:null, Deleted:false } enclosed)
            state = WithDocument(state,scene,actor,enclosed with { HolderId = actor },"receive");

        if (action.Carrier is not { } operation) return state;
        if (operation.MessageId != null)
        {
            var message = Message(state,operation.MessageId);
            if (message == null || message.DeliveryMinute != null || message.Recipient != actor ||
                message.CarrierId != operation.CarrierId) return state;
            if (operation.Kind == "inspect")
            {
                if (message.RecipientStatus != null || !PassageSafety.Allows(book,scene,state,operation.Found!)) return state;
                state = Notice(scene,state,operation.Found!);
                message = message with { RecipientStatus = "delivered" };
            }
            else message = message with { CarrierId = null };
            return state with { SocialHistory = [..state.SocialHistory,
                new(state.Revision,scene.Id,message.Id,actor,message.Sender,"message")
                    { Minute=state.Minute, Message=message }] };
        }
        var item = Item(state,operation.ItemId!);
        if (operation.Kind == "inspect")
            return item?.CarrierId == operation.CarrierId && !item.Consumed &&
                PassageSafety.Allows(book,scene,state,operation.Found!,approvedOutcome:item.Name) &&
                !Familiar(state,actor,item,operation.CarrierId)
                ? Notice(scene,state,operation.Found!,item.Id,operation.CarrierId) : state;
        var attached = operation.Kind == "attach";
        var moved = item! with { HolderId = attached ? null : actor, Container = null,
            Placement = null, CarrierId = attached ? operation.CarrierId : null, AttachedAt = attached ? state.Revision : 0 };
        state = state with { PersonalItems = state.PersonalItems.Select(i => i.Id == moved.Id ? moved : i).ToList() };
        return attached ? Notice(scene,state,action.Passage,moved.Id,operation.CarrierId,observed:true) : state;
    }

    internal static string Attachment(string id) => "attachment." + id;

    internal static Reading WithDocument(Reading state, Scene scene, string actor, DocumentState document, string kind)
    {
        if (document.CarrierId != null)
        {
            // Only the carrier has a physical holder. Recording who knows where
            // the file is avoids leaving a stale owner when the carrier moves.
            var known = document.KnownAtCarrier ?? [];
            document = document with { HolderId=null,
                KnownAtCarrier=known.Contains(actor) ? known : [..known,actor] };
        }
        else if (document.KnownAtCarrier != null)
            document = document with { KnownAtCarrier=null };
        var entry = new SocialChange(state.Revision,scene.Id,document.Id,actor,document.HolderId ?? actor,"document")
            { Document = document, Response = kind, Minute = state.Minute };
        return state with { SocialHistory = [..state.SocialHistory,entry] };
    }

    private static Reading Notice(Scene scene, Reading state, string text, Guid? item = null, string? carrier = null,
        bool observed = false) =>
        state with { CharacterMemories = [..state.CharacterMemories,
            new(scene.ViewpointId,scene.ViewpointId,observed ? "observed-detail" : "event-observation",
                text,scene.Id,state.Revision,ItemId:item) { Fixture=carrier }] };
}
