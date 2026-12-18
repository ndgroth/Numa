namespace Numa.Core;

// Each edition defines a document once by ID. Copies point to their immediate
// source, but custody and deletion subsequently belong to each copy alone.
public sealed record DocumentOperation(string Kind, string Id, string Evidence)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; init; }
    public string? Name { get; init; }
    public string? SourceId { get; init; }
    public string? RecipientId { get; init; }
    public string? Topic { get; init; }
    public string? Text { get; init; }
    public string? Surface { get; init; }
    public string? Found { get; init; }
    public string? Language { get; init; }
}

public sealed record DocumentState(string Id, string Name, string Topic, string Text, string? HolderId)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? KnownAtCarrier { get; init; }
    public string? SourceId { get; init; }
    public string? Language { get; init; }
    public string? Place { get; init; }
    public string? Surface { get; init; }
    public bool Deleted { get; init; }
}

public sealed record DisclosureRequirement(string Topic, string Status)
{
    public string? SubjectId { get; init; }
    public string? Text { get; init; }
    public int MinimumCost { get; init; }
}

// The subject of a speaker's receipt is the person addressed. A listener's
// receipt contains the words they understood and never the speaker's truth.
public sealed record ClaimVersion(string Text, bool Cover = false, string? TruthFact = null, int Cost = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PaidDaysPerWeek { get; init; }
}

public static partial class EvidenceHistory
{
    internal static bool Gated(StoryAction action) =>
        action.Document is { Kind: not ("original" or "find") } or { CarrierId: not null } || action.DisclosureRequires != null ||
        action.Account?.Basis == "cover";

    internal static DocumentState? Latest(Reading state, string id) =>
        state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.Document?.Id == id)?.Document;

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (!Gated(action)) return true;
        var actor = scene.ViewpointId;
        if (action.DisclosureRequires is { } requirement && !Meets(state, actor, requirement)) return false;
        if (action.Account is { Basis: "cover" } cover)
        {
            var language = cover.Language ?? CharacterDialogue.DefaultLanguage(scene, actor);
            if (!state.Facts.Contains(cover.TruthFact!) || !CharacterDialogue.Speaks(scene, actor, language) ||
                !PassageSafety.Allows(book, scene, state, cover.Topic) ||
                !cover.HeardBy.All(id => scene.People.Any(p => p.Id == id && !p.Masked) &&
                    WorldRules.CanSense(scene, id, "hearing") && CharacterDialogue.Understands(scene, id, language)))
                return false;
        }
        if (action.Document is not { } operation) return true;
        if (operation.CarrierId != null && !Carriers.Accessible(book,scene,state,operation.CarrierId)) return false;
        if (operation.Kind is "original" or "find") return true;
        var current = Latest(state, operation.Id);
        if (operation.SourceId != null)
            return current == null && Latest(state, operation.SourceId) is { } source &&
                Carriers.KnowsDocument(book, scene, state,source);
        if (current == null || !Carriers.KnowsDocument(book, scene, state,current)) return false;
        return operation.Kind switch
        {
            "store" => current.CarrierId == null,
            "remove" => current.CarrierId == operation.CarrierId && scene.Capabilities?.CanCarry != false &&
                Embodiment.CanHold(scene, state),
            "move" => ScenePossessions.CanTransfer(scene) && scene.People.Any(p => p.Id == operation.RecipientId && !p.Masked),
            "verify" => WorldRules.CanSense(scene, actor, "sight") &&
                CharacterDialogue.Understands(scene, actor, current.Language) &&
                PassageSafety.Allows(book, scene, state, current.Text),
            _ => true
        };
    }

    internal static Reading Record(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (book.FormatVersion < 16) return state;
        if (action.Account is { } account && account.Basis != "question")
            state = RecordAccount(scene, state, account);
        if (action.Document is not { } op) return state;
        var actor = scene.ViewpointId;
        var prior = Latest(state, op.Id);
        DocumentState document;
        switch (op.Kind)
        {
            case "original":
                // Converging introductions and revisits cannot recreate a lost original.
                if (prior != null) return state;
                document = new(op.Id, op.Name!, op.Topic!, op.Text!, actor) { Language = op.Language, CarrierId=op.CarrierId };
                break;
            case "copy":
            case "send":
                var source = Latest(state, op.SourceId!)!;
                document = new(op.Id, op.Name!, source.Topic, op.Text ?? source.Text, op.RecipientId ?? actor)
                    { SourceId = source.Id, Language = source.Language, CarrierId=op.CarrierId };
                break;
            case "store":
                document = prior! with { CarrierId=op.CarrierId };
                break;
            case "remove":
                document = prior! with { HolderId=actor, CarrierId=null };
                break;
            case "move":
                document = prior! with { HolderId = op.RecipientId, CarrierId=null };
                break;
            case "hide":
                document = prior! with { HolderId = null, Place = IncidentalActions.Place(scene), Surface = op.Surface, CarrierId=null };
                break;
            case "find":
                // Searching is always possible. The menu cannot reveal whether
                // another actor placed anything at the indicated spot.
                if (prior == null || prior.Deleted || !WorldRules.CanSense(scene,actor,"sight") ||
                    !PassageSafety.Allows(book, scene, state, op.Found!) ||
                    (op.CarrierId != null ? prior.CarrierId != op.CarrierId || Carriers.KnowsDocument(book,scene,state,prior) :
                        prior.Place != IncidentalActions.Place(scene) || prior.Surface != op.Surface))
                    return state;
                document = prior with { HolderId = actor, Place = null, Surface = null };
                state = state with { CharacterMemories = [..state.CharacterMemories,
                    new(actor, actor, "event-observation", op.Found!, scene.Id, state.Revision)] };
                break;
            case "delete":
                document = prior! with { HolderId = null, Deleted = true, CarrierId=null };
                break;
            case "verify":
                document = prior!;
                state = Verify(scene, state, document);
                break;
            default:
                throw new InvalidOperationException("Unknown document operation.");
        }
        return Carriers.WithDocument(state,scene,actor,document,op.Kind);
    }

    internal static IEnumerable<string> Visible(BookEdition book, Scene scene, Reading state)
    {
        if (book.FormatVersion < 16) yield break;
        var french = StoryEnvironment.French(book);
        var documents = state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Revision <= state.Revision && s.Document != null)
            .Select(s => s.Document!).DistinctBy(d => d.Id).Where(d => Carriers.KnowsDocument(book,scene,state,d));
        foreach (var document in documents.Take(12))
        {
            if (PassageSafety.Allows(book, scene, state, document.Name))
                yield return (document.CarrierId != null
                    ? french ? "Document accessible · " : "Document available · "
                    : french ? "Document en main · " : "Document held · ") + document.Name;
            else
                yield return french ? "Document reçu" : "Document received";
        }
        var conflicts = state.SocialHistory.AsEnumerable().Reverse().Where(s =>
            s.Revision <= state.Revision && s.ActorId == scene.ViewpointId && s.Kind == "disputed" && s.Claim != null);
        foreach (var conflict in conflicts.DistinctBy(s => s.Key).Take(4))
            if (PassageSafety.Allows(book, scene, state, conflict.Key))
                yield return (french ? "Récits contradictoires · " : "Conflicting accounts · ") + conflict.Key;
    }

    public static IEnumerable<string> VerifiedHere(Scene scene, Reading state) =>
        state.SocialHistory.AsEnumerable().Reverse().TakeWhile(s => s.Revision == state.Revision)
            .Where(s => s.SceneId == scene.Id && s.ActorId == scene.ViewpointId && s.Kind == "verified" && s.Claim != null)
            .Select(s => s.Claim!.Text);
}
