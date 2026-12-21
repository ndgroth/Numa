namespace Numa.Core;

public sealed record WorldOption(string Label, string Outcome);
public sealed record WorldRoute(string Evidence, WorldOption Go, WorldOption Back, int Minutes)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WalkReceipt? MapWalk { get; init; }
    public string? Requires { get; init; }
    public IReadOnlyList<string> BlockedBy { get; init; } = [];
}
public sealed record WorldObject(string Evidence, WorldOption Take, WorldOption Leave, WorldOption Use, bool Consumed);
public sealed record WorldExchange(string Label, string Question, string Answer, string Relationship);
public sealed record WorldResident(string Evidence, CommunicationProfile Communication, WorldExchange? Exchange = null);
public sealed record WorldAction(string Kind, int Target, int Destination, string? Words = null, string? Mode = null,
    string? Response = null, string? Relationship = null);
public sealed record WorldEvent(int Revision, string SceneId, string ActorId, int Anchor, int Position,
    int Target, string Kind, string? Relationship = null);

public static partial class ReadingWorld
{
    private static int Anchor(Reading state) =>
        state.Branch?.Chapters.LastOrDefault()?.Revision ?? state.Branch?.Revision ?? 0;

    public static int Position(Reading state) =>
        state.WorldHistory.LastOrDefault() is { } last && last.SceneId == state.SceneId && last.Anchor == Anchor(state)
            ? last.Position : -1;

    public static string Location(Scene scene, Reading state)
    {
        int position = Position(state);
        return position >= 0 ? state.Additions[position].Detail.Name :
            state.Branch?.Chapters.LastOrDefault()?.Location ?? scene.Location;
    }

    private static string Place(Reading state) => $"world:{state.SceneId}:{Anchor(state)}:{Position(state)}";

    private static bool Here(Scene scene, Reading state, WorldAddition addition) =>
        addition.SceneId == scene.Id && addition.ViewpointId == scene.ViewpointId &&
        addition.Anchor == Anchor(state) && addition.Position == Position(state);

    public static string Identity(int index) => $"world:{index}";

    private static bool FitsInteractions(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<WorldDetail> details, string visible)
    {
        scene = scene.At(state);
        var commands = scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action))
            .SelectMany(a => a.Aliases.Append(a.Label).Append(a.Id)).Select(StoryEngine.MatchText)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var addition in state.Additions)
            foreach (var label in Labels(addition.Detail)) commands.Add(StoryEngine.MatchText(label));
        var places = new HashSet<string>(StringComparer.Ordinal);
        foreach (var detail in details)
        {
            if (Labels(detail).Any(label => !commands.Add(StoryEngine.MatchText(label)) ||
                WorldLaws.NamesOperation(scene,label) || PhysicalItems.NamesUse(book,scene,label))) return false;
            if (detail.Route == null && detail.Resident == null && detail.Object == null && detail.At == null) continue;
            if (scene.Ending || scene.Interventions.Count != 0 || scene.ViewpointId == "source-narrator" ||
                detail.At != null && !places.Contains(detail.At)) return false;
            bool Supported(string evidence) => !string.IsNullOrWhiteSpace(evidence) && evidence.Length is >= 3 and <= 240 &&
                evidence.Any(char.IsLetterOrDigit) && (detail.Observation.Contains(evidence,StringComparison.Ordinal) ||
                    visible.Contains(evidence,StringComparison.Ordinal));
            if (detail.Route is { } route)
            {
                if (route.MapWalk is not null || detail.Kind != "place" || detail.At != null || !Supported(route.Evidence) ||
                    !Valid(route.Go) || !Valid(route.Back) || route.Minutes is < 1 or > 1440 ||
                    route.BlockedBy is not { Count: <= 8 } || !route.BlockedBy.All(EnvironmentCondition.KnownKind) ||
                    route.Requires is { } key && !details.Any(d => d.Object != null && d.Name == key) &&
                        !state.PersonalItems.Any(i => i.HolderId == scene.ViewpointId && i.Name == key) &&
                        !state.Additions.Any(a => a.ViewpointId == scene.ViewpointId && a.Detail.Object != null && a.Detail.Name == key))
                    return false;
                places.Add(detail.Name);
            }
            if (detail.Object is { } item && (detail.Kind != "object" || !Supported(item.Evidence) ||
                !Valid(item.Take) || !Valid(item.Leave) || !Valid(item.Use) || scene.Capabilities?.CanCarry == false ||
                item.Take.Label.IndexOf(detail.Name,StringComparison.OrdinalIgnoreCase) < 0 ||
                item.Use.Label.IndexOf(detail.Name,StringComparison.OrdinalIgnoreCase) < 0)) return false;
            if (detail.Resident is { } person)
            {
                if (detail.Kind != "person" || !Supported(person.Evidence) ||
                    person.Communication is not { IsValid:true, Speaks:not null, Understands:not null }) return false;
                var profile = person.Communication;
                if (profile.Speaks.Concat(profile.Understands).Any(language =>
                    !person.Evidence.Contains(language,StringComparison.OrdinalIgnoreCase))) return false;
                if (person.Exchange is { } exchange && (!Short(exchange.Label,120) || !Short(exchange.Question,240) ||
                    !Short(exchange.Answer,360) || !Short(exchange.Relationship,180) ||
                    !exchange.Answer.Contains(exchange.Relationship,StringComparison.Ordinal) ||
                    !CharacterDialogue.CanQuote(Encounter(scene,[(0,detail)]),Identity(0)))) return false;
            }
        }
        return true;

        static bool Short(string? text,int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max &&
            text == text.Trim() && !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);
        static bool Valid(WorldOption? option) => option != null && Short(option.Label,120) && Short(option.Outcome,480);
    }

    private static IEnumerable<string> Labels(WorldDetail detail)
    {
        yield return detail.Recall;
        if (detail.Route is { } route)
        {
            yield return route.Go.Label;
            yield return route.Back.Label;
        }
        if (detail.Object is { } item)
        {
            yield return item.Take.Label;
            yield return item.Leave.Label;
            yield return item.Use.Label;
        }
        if (detail.Resident?.Exchange is { } talk) yield return talk.Label;
    }

    // A projection contains only residents of this node. Unseen people in the
    // published scene cannot witness a private conversation on a side route.
    public static Scene Encounter(Scene scene, Reading state) => Encounter(scene.At(state),
        state.Additions.Select((a,i) => (a,i)).Where(x => x.a.Detail.Resident != null && Here(scene,state,x.a))
            .Select(x => (x.i,x.a.Detail)),Location(scene,state));

    private static Scene Encounter(Scene scene, IEnumerable<(int Index, WorldDetail Detail)> residents, string? location = null)
    {
        var communication = new Dictionary<string,CommunicationProfile>(scene.Communication ?? [],StringComparer.Ordinal);
        var people = new List<ScenePerson>();
        foreach (var (index,detail) in residents)
        {
            var id = Identity(index);
            communication[id] = detail.Resident!.Communication;
            people.Add(new() { Id=id, Name=detail.Name, SubjectName=scene.ViewpointName,
                CanConverse=true, HearsSpeech=true, ObservesActions=true });
        }
        return new Scene
        {
            Id=scene.Id, ViewpointId=scene.ViewpointId, ViewpointName=scene.ViewpointName, CastProfiles=scene.CastProfiles,
            ManuscriptLanguage=scene.ManuscriptLanguage ?? "ordinary", Location=location ?? scene.Location,
            World=scene.World?.Senses == null ? null : new() { Senses=scene.World.Senses }, Capabilities=scene.Capabilities,
            Communication=communication, People=people, Ending=scene.Ending
        };
    }

    public static bool NamesObject(Reading state,string name) => state.Additions.Any(a =>
        a.Detail.Object != null && StoryEngine.MatchText(a.Detail.Name) == StoryEngine.MatchText(name));

    public static bool NamesInteraction(Reading state,string request)
    {
        if (state.Additions.Count == 0) return false;
        var desired = StoryEngine.MatchText(request);
        return state.Additions.Any(a => Labels(a.Detail).Skip(1).Any(label => StoryEngine.MatchText(label) == desired));
    }

    private static IEnumerable<string> CurrentDetails(Scene scene, Reading state, BookEdition? book)
    {
        if (scene.Id != state.SceneId) yield break;
        scene = scene.At(state);
        if (state.Branch is { EndingRevision:null } active && active.Chapters.LastOrDefault() is { } chapter)
            yield return chapter.Objective;
        if (state.Additions.Count == 0) yield break;
        foreach (var connection in state.WorldHistory.AsEnumerable().Reverse()
            .Where(e => e.Relationship != null && e.ActorId == scene.ViewpointId).DistinctBy(e => e.Target).Take(6))
            yield return $"{state.Additions[connection.Target].Detail.Name} · {connection.Relationship}";
        foreach (var person in Encounter(scene,state).People.Take(8)) yield return $"{person.Name} · {Location(scene,state)}";
        if (book == null) yield break;
        foreach (var action in Available(book,scene,state).Take(12))
            yield return action.Minutes == 0 ? action.Label : $"{action.Label} · {action.Minutes} min";
    }
}
