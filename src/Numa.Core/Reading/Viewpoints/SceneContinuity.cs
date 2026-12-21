namespace Numa.Core;

public sealed record PossessionGuard(string ItemId, string HolderId);
public abstract record PassageClaim(int Start, string Quote, string Alternative);
public sealed record LocationClaim(string ItemId, string PlaceId, string Surface, string ParagraphId, int Start,
    string Quote, string Alternative) : PassageClaim(Start,Quote,Alternative);
public sealed record SituationClaim(string SituationId, decimal Expected, int Start, string Quote, string Alternative,
    decimal? Follows = null) : PassageClaim(Start,Quote,Alternative);

public sealed record ResolvedOpening(string Passage, IReadOnlyList<SpokenSpan> Speech, IReadOnlyList<PassageClaim> Changes)
{
    // Environmental substitutions apply after the edition's continuity edits.
    // Both dialogue and effects use this same second coordinate adjustment.
    internal IReadOnlyList<(int End,int Delta)> EnvironmentOffsets { get; init; } = [];
    internal int EnvironmentPosition(int offset) =>
        offset + EnvironmentOffsets.Where(e => e.End <= offset).Sum(e => e.Delta);

    public int Position(int sourceOffset) => EnvironmentPosition(sourceOffset +
        Changes.Where(c => c.Start + c.Quote.Length <= sourceOffset).Sum(c => c.Alternative.Length - c.Quote.Length));
}

public sealed class SceneArrival
{
    public List<string> Requires { get; init; } = [];
    public PossessionGuard? Held { get; init; }
    public string Passage { get; init; } = "";
    public List<SpokenSpan> Speech { get; init; } = [];
    internal IReadOnlyList<PassageClaim?> Claims { get; set; } = [];
}

public static class SceneContinuity
{
    internal static bool Matches(PossessionGuard? held, Reading state) => held is null ||
        state.PersonalItems.Any(item => item.SourceId == held.ItemId && item.HolderId == held.HolderId &&
            item.Container is null && item.Placement is null);

    public static SceneArrival? Arrival(Scene scene, Reading state) =>
        scene.Arrivals.FirstOrDefault(arrival => arrival.Requires.All(state.Facts.Contains) && Matches(arrival.Held, state));

    public static string Passage(Scene scene, Reading state) =>
        StoryEnvironment.Adapt(scene,SavedOpening(scene,ArrivalIndex(scene,state),ChangedClaims(scene,state)),state.Environment).Passage;

    public static List<int>? ChangedClaims(Scene scene, Reading state)
    {
        if (scene.Claims.Count == 0) return null;
        var arrival = Arrival(scene,state);
        var changes = new List<int>();
        for (var i = 0; i < scene.Claims.Count; i++)
        {
            if (arrival is not null && arrival.Claims[i] is null) continue;
            if (scene.Claims[i] is SituationClaim situation)
            {
                var previous = Situations.Last(state,situation.SituationId,
                    scene.ViewpointId == "source-narrator" ? null : scene.ViewpointId);
                if (previous != null && previous.Value != situation.Expected &&
                    !(scene.ViewpointId == "source-narrator" && situation.Follows.HasValue && previous.Value == situation.Follows))
                    changes.Add(i);
                continue;
            }
            var claim = (LocationClaim)scene.Claims[i];
            var item = state.PersonalItems.FirstOrDefault(p => p.SourceId == claim.ItemId);
            if (item is not null && !(item.Placement is { Preposition: "on" } placed &&
                placed.PlaceId == "place:" + claim.PlaceId && placed.Surface.Equals(claim.Surface,StringComparison.OrdinalIgnoreCase)))
                changes.Add(i);
        }
        return changes.Count == 0 ? null : changes;
    }

    public static IEnumerable<string> VisibleConditions(BookEdition book, Scene scene, Reading state)
    {
        if (scene.Fixtures.Count == 0) yield break;
        foreach (var id in state.Facts)
            if (book.FixtureFacts.TryGetValue(id,out var fact) && scene.Fixtures.Contains(fact.Fixture!))
                yield return fact.Label;
    }

    internal static Reading Enter(BookEdition book, Scene scene, Reading reading)
    {
        var state=StoryProgress.Observe(book,scene,ScenePossessions.Enter(scene,reading));
        state=CharacterProfiles.Observe(scene,state);
        if (ChangedClaims(scene,state) is { } changes && scene.ViewpointId != "source-narrator")
        {
            var observed = changes.Select(i => scene.Claims[i]).OfType<LocationClaim>().Select(c => c.Alternative).Distinct()
                .Where(text => !state.CharacterMemories.Any(m => m.CharacterId == scene.ViewpointId && m.SceneId == scene.Id && m.Item == text))
                .Select(text => new CharacterMemory(scene.ViewpointId,scene.ViewpointId,"observed-detail",text,scene.Id,state.Revision));
            state = state with { CharacterMemories = [..state.CharacterMemories, ..observed] };
        }
        if (scene.Fixtures.Count==0 || Arrival(scene,state) is not { } arrival) return state;
        var observations=new List<CharacterMemory>();
        foreach (var id in arrival.Requires)
        {
            if (!book.FixtureFacts.TryGetValue(id,out var condition)) continue;
            var previous=state.CharacterMemories.LastOrDefault(m=>m.CharacterId==scene.ViewpointId && m.Fixture==condition.Fixture);
            if (previous?.Item==condition.Label && !KnowledgeHistory.Stale(state,previous)) continue;
            observations.Add(new CharacterMemory(scene.ViewpointId,scene.ViewpointId,"fixture-observation",condition.Label,scene.Id,state.Revision)
                { Fixture=condition.Fixture, LocationBound=book.FormatVersion >= 18,
                    ObservedAt=book.FormatVersion >= 18 ? state.Minute : null });
        }
        if (observations.Count > 0) state = state with { CharacterMemories=[..state.CharacterMemories,..observations] };
        return book.FormatVersion >= 21 ? ObservableChanges.Enter(book,scene,state,arrival) : state;
    }

    // Keep portrait offsets tied to the exact saved words. Journal entries can be
    // opened after an object has changed again or another character has taken it.
    public static ResolvedOpening SavedOpening(Scene scene, int? arrivalIndex, IReadOnlyList<int>? changed = null)
    {
        var arrival = arrivalIndex is int i && i >= 0 && i < scene.Arrivals.Count ? scene.Arrivals[i] : null;
        var passage = arrival?.Passage ?? scene.Passage;
        var speech = arrival?.Speech ?? scene.Speech;
        if (changed is not { Count: > 0 }) return new(passage,speech,[]);
        IReadOnlyList<PassageClaim?> claims = arrival?.Claims ?? scene.Claims;
        var edits = changed.Where(n => n >= 0 && n < claims.Count).Distinct().Select(n => claims[n])
            .OfType<PassageClaim>().OrderBy(c => c.Start).ToArray();
        var text = new System.Text.StringBuilder(passage);
        foreach (var claim in edits.Reverse())
            text.Remove(claim.Start,claim.Quote.Length).Insert(claim.Start,claim.Alternative);
        var opening = new ResolvedOpening(text.ToString(),speech,edits);
        return opening with { Speech = speech.Select(s => s with { Start = opening.Position(s.Start) }).ToArray() };
    }

    public static int? ArrivalIndex(Scene scene, Reading state) =>
        Arrival(scene,state) is { } arrival ? scene.Arrivals.IndexOf(arrival) : null;
}
