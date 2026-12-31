using Numa.Core;

namespace Numa.Web.Services;

public sealed record ReadingMapPlace(string Id, string Name, string Kind, MapPoint Point, bool Visited,
    string Availability, string? Timing)
{
    public string? Precision { get; init; }
    public IReadOnlyList<string> Hierarchy { get; init; } = [];
}
public sealed record ReadingMapJourney(string ActionId, string PlaceId, string Label, string Mode,
    int Metres, int Minutes, IReadOnlyList<MapPoint> Path)
{
    public IReadOnlyList<string> Timing { get; init; } = [];
}
public sealed record ReadingMapReader(string PlaceId, string Character, string? Username, bool IsYou);
public sealed record ReadingMapWitness(string PlaceId, string Character, int Chapter);
public sealed record ReadingMap(string Credit, string? Here, string? Viewpoint, IReadOnlyList<string> PeopleHere,
    IReadOnlyList<ReadingMapPlace> Places, IReadOnlyList<ReadingMapJourney> Journeys,
    IReadOnlyList<MapPoint> UnknownPoints)
{
    public IReadOnlyList<ReadingMapReader> Readers { get; init; } = [];
    public IReadOnlyList<ReadingMapWitness> LastSeen { get; init; } = [];
    public IReadOnlyList<MapConnection> Connections { get; init; } = [];
    public int AfterWord { get; init; }
    public int PositionAfterWord { get; init; }
    public int FirstVisibleWord => PositionAfterWord>0 ? PositionAfterWord : AfterWord;

    // An early place citation can identify the current site without revealing
    // anyone encountered later, a future destination or a travel command.
    public ReadingMap? Through(int seenThrough,bool interrupted)
    {
        if (seenThrough<FirstVisibleWord) return null;
        if (!interrupted && seenThrough>=AfterWord) return this;
        if (PositionAfterWord<=0 || Here==null ||
            Places.FirstOrDefault(place=>place.Id==Here) is not { } current) return null;
        return new(Credit,Here,Viewpoint,[],[current with { Hierarchy=[],Timing=null }],[],[]);
    }

    // Both reading modes use the same disclosure boundary. A route is
    // reference material. It has no action ID and cannot authorize a move.
    public ReadingMap WithDetails(StoryGeography map, Func<string, bool>? allowed = null)
    {
        var visible = Places.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var undisclosed = map.Places.Where(p => !visible.Contains(p.Id))
            .Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var places = Places.Select(p =>
        {
            var source = map.Place(p.Id);
            if (source is null) return p;
            var hierarchy = source.Hierarchy;
            if (hierarchy.Any(name => undisclosed.Contains(name) || allowed?.Invoke(name) == false))
                hierarchy = hierarchy.Where(name => !undisclosed.Contains(name) && allowed?.Invoke(name) != false).ToArray();
            return p with { Precision = source.Precision, Hierarchy = hierarchy };
        }).ToArray();
        return this with
        {
            Places = places,
            Connections = map.Connections.Where(c => visible.Contains(c.From) && visible.Contains(c.To))
                .OrderByDescending(c => c.From == Here || c.To == Here).Take(64).ToArray()
        };
    }
}

internal static class ReadingGeography
{
    internal static ReadingMap? For(PublishedBook published, SavedRun reading, Scene scene,
        string? viewpoint, IReadOnlyList<DialoguePartner> contacts)
    {
        var book = published.Book;
        var state = reading.State;
        var current = reading.Moments[^1];
        var position = ReadingWorld.Position(state);
        var walk = position >= 0 && current.Detour?.Visiting == true
            ? state.Additions[position].Detail.Route?.MapWalk : null;
        if (published.Geography is not { } map || state.Branch != null || PovChoices.IsPicker(book, scene) ||
            walk is null && (current.Detour != null || position >= 0)) return null;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var known = new HashSet<string>(StringComparer.Ordinal);
        var connections = walk is null ? map.JourneysFrom(scene.Id) : [];
        var quotes = connections.SelectMany(c => c.Deadlines ?? []).Select(d => d.Evidence).Distinct().ToArray();
        var seen = new HashSet<(string Scene, int Minute, string Quote)>();
        var reached = new Dictionary<int, MapScene>();
        MapScene? here = null;
        var established = new HashSet<string>(StringComparer.Ordinal);
        var after = 0;
        foreach (var (index, moment) in reading.Moments.Index())
        {
            if (moment.Detour != null || book.FindScene(moment.SceneId) is not { } role ||
                role.ViewpointId != scene.ViewpointId || role.HistoryScope != scene.HistoryScope) continue;
            var revision = state.Revision - (reading.Moments.Count - 1 - index);
            var site = Site(map, book, role, moment, revision, out var end);
            // The citation establishes the location. Other places and people
            // can be introduced later, so require a complete visit for those.
            if (site != null && (map.Version < 3 || moment.ReadThrough == null &&
                (moment.SourceOffset is null or 0 || moment.Narration != null)))
            {
                established.Add(site.SceneId);
                if (role.Id == site.SceneId || moment.Narration?.SceneId == site.SceneId)
                    known.UnionWith(site.KnownPlaces);
            }
            // A local reply at the same place can retain a witnessed anchor.
            // Never infer an arrival by matching a repeated location label.
            if (site == null && index > 0 && moment.Location == role.Location &&
                reading.Moments[index-1].SceneId == role.Id) site = reached.GetValueOrDefault(index-1);
            if (site == null) continue;
            reached[index] = site;
            if (index == reading.Moments.Count-1)
            {
                here = site;
                after = end;
            }
            visited.Add(site.PlaceId);
            foreach (var quote in quotes)
                if (moment.JournalText.Contains(quote, StringComparison.Ordinal))
                    seen.Add((moment.SceneId, moment.Minute, quote));
        }
        foreach (var addition in state.Additions)
            if (addition.ViewpointId == scene.ViewpointId && addition.Revision <= state.Revision &&
                addition.Detail.Route?.MapWalk is { } visit) visited.Add(visit.Destination);
        var hereId = walk?.Destination ?? here?.PlaceId;
        var complete = here != null && established.Contains(here.SceneId);
        if (walk != null) visited.Add(walk.Destination);
        known.UnionWith(visited);

        var journeys = new List<ReadingMapJourney>();
        var blocked = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (walk is not null)
        {
            var back = ReadingWorld.Available(book,scene,state).FirstOrDefault(a => a.WorldAction?.Kind == "back");
            if (back is not null)
                journeys.Add(new(back.Id, walk.Origin, back.Label, "walk", walk.Metres, back.Minutes, []));
        }
        else if (complete && connections.Any())
        {
            var available = StoryEngine.Available(book, state).ToDictionary(action => action.Id, StringComparer.Ordinal);
            foreach (var journey in connections)
            {
                var placeId = map.Destination(scene.Id, journey.ActionId)!;
                var timings = map.Timings(book, state, journey.ActionId,
                    (id, minute, quote) => seen.Contains((id, minute, quote))).ToArray();
                if (!available.TryGetValue(journey.ActionId, out var action))
                {
                    var late = timings.FirstOrDefault(t => !t.RoundTrip && t.WorkMinutes == 0 && t.Margin <= 0);
                    var timing = late != null ? Describe(late) : OpportunityWindows.Status(scene, state, journey.ActionId) switch
                    {
                        OpportunityStatus.Expired => "The departure window has closed.",
                        OpportunityStatus.Withdrawn => "This opportunity needs to be checked again.",
                        _ => null
                    };
                    if (timing is not null || !blocked.ContainsKey(placeId)) blocked[placeId] = timing;
                    continue;
                }
                if (!PassageSafety.Allows(book, scene, state, action.Label)) continue;
                known.Add(placeId);
                journeys.Add(new(action.Id, placeId, action.Label, journey.Mode, journey.Metres,
                    WorldRules.Duration(scene, action), journey.Path) { Timing = timings.Select(Describe).ToArray() });
            }
        }
        else if (complete && here is not null)
        {
            foreach (var path in map.WalksFrom(book, state, here))
            {
                known.Add(path.PlaceId);
                journeys.Add(new(path.ActionId, path.PlaceId, path.Label, "walk", path.Metres, path.Minutes, path.Path));
            }
        }
        if (known.Count == 0) return null;

        // Named places and people follow the active viewpoint's disclosure.
        var reachable = journeys.Select(journey => journey.PlaceId).ToHashSet(StringComparer.Ordinal);
        var places = map.Places.Where(place => known.Contains(place.Id) &&
            PassageSafety.Allows(book, scene, state, place.Name)).Select(place =>
                new ReadingMapPlace(place.Id, place.Name, place.Kind, place.Point, visited.Contains(place.Id),
                    place.Id == hereId ? "here" : reachable.Contains(place.Id) ? "available" :
                    blocked.ContainsKey(place.Id) ? "unavailable" : "no-route",
                    reachable.Contains(place.Id) ? null : blocked.GetValueOrDefault(place.Id))).ToArray();
        if (places.Length == 0) return null;
        var visible = places.Select(place => place.Id).ToHashSet(StringComparer.Ordinal);
        if (hereId != null && !visible.Contains(hereId)) hereId = null;
        var present = !complete || hereId == null || walk != null ? Array.Empty<DialoguePartner>() : contacts
            .Where(contact => scene.People.Any(p => p.Id == contact.Id && p.Name == contact.Name &&
                SocialInteractions.Identified(scene,state,p) && WorldRules.Watches(scene,p) &&
                Attention.Sees(scene,p.Id,scene.ViewpointId)) && PassageSafety.Allows(book,scene,state,contact.Name))
            .ToArray();
        journeys.RemoveAll(j => !visible.Contains(j.PlaceId));
        var occupied = places.Select(place => place.Point).ToHashSet();
        var unknown = map.Places.Where(place => place.ShowWhenUnknown).Select(place => place.Point)
            .Distinct().Where(point => !occupied.Contains(point)).ToArray();
        int positionWord=after>0 ? ChoiceWindow.WordCount(current.Text.AsSpan(0,after)) : 0;
        var full=map.Version>=3 && complete && (here!.KnownPlaces.Count>0 || present.Length>0 || journeys.Count>0);
        return new ReadingMap(map.Credit, hereId, viewpoint, present.Select(p => p.Name).Distinct().ToArray(), places, journeys, unknown)
        {
            AfterWord = full ? ChoiceWindow.WordCount(current.Text.AsSpan()) : positionWord,
            PositionAfterWord=map.Version>=3 && hereId!=null ? positionWord : 0,
            LastSeen = Witnesses(book,reading,scene,reached,visible,present)
        }.WithDetails(map, name => PassageSafety.Allows(book,scene,state,name));
    }

    private static IReadOnlyList<ReadingMapWitness> Witnesses(BookEdition book, SavedRun reading, Scene scene,
        Dictionary<int, MapScene> reached, HashSet<string> visible, DialoguePartner[] present)
    {
        var state = reading.State;
        var actors = present.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var reports = new List<ReadingMapWitness>();
        var names = present.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var memory in state.CharacterMemories.AsEnumerable().Reverse().Take(128))
        {
            if (memory.CharacterId != scene.ViewpointId || memory.SubjectId == scene.ViewpointId ||
                memory.SubjectName is not { Length: > 0 } name || memory.Revision < 0 || memory.Revision >= state.Revision ||
                memory.Kind is not ("gave-item" or "received-item" or "observed-signal" or "heard-from" or "said-to") ||
                KnowledgeHistory.LearnedMinute(state,memory) > state.Minute || !ReadingConcepts.Remembered(state,memory) ||
                !actors.Add(memory.SubjectId)) continue;
            var index = reading.Moments.Count-1 - (state.Revision-memory.Revision);
            if (!reached.TryGetValue(index,out var site) || !visible.Contains(site.PlaceId) ||
                reading.Moments[index].SceneId != memory.SceneId || reading.Moments[index].ReadThrough != null ||
                book.FindScene(memory.SceneId) is not { } prior ||
                CharacterReality.Masked(scene,state,memory.SubjectId) || !PassageSafety.Allows(book,scene,state,name) ||
                prior.People.Exists(p => p.Id != memory.SubjectId &&
                    (p.Name.Equals(name,StringComparison.OrdinalIgnoreCase) || p.Aliases.Contains(name,StringComparer.OrdinalIgnoreCase))) ||
                !prior.People.Exists(p => p.Id == memory.SubjectId && !p.Masked && p.Name == name &&
                    WorldRules.Watches(prior,p) && Attention.Sees(prior,p.Id,prior.ViewpointId)) ||
                !names.Add(name)) continue;
            reports.Add(new(site.PlaceId,name,prior.Chapter));
            if (reports.Count == 24) break;
        }
        return reports;
    }

    private static string Describe(JourneyTiming timing)
    {
        var leg = timing.RoundTrip ? "the round trip" : "travel";
        var work = timing.WorkMinutes > 0 ? $" and {timing.WorkMinutes} min for the task" : "";
        var result = timing.Margin switch
        {
            > 0 => $"That leaves {timing.Margin} min to spare.",
            0 => "That takes you right to the deadline. You need to finish earlier.",
            _ => $"That would be {-timing.Margin} min too late."
        };
        return $"{timing.Evidence} Allow {timing.TravelMinutes} min for {leg}{work}. {result}";
    }

    // Older maps allowed linked roles to use their chapter's public map.
    // A reviewed atlas needs a citation for this exact scene and viewpoint.
    internal static MapScene? Site(StoryGeography map, BookEdition book, Scene role, Moment moment, int revision, out int end)
    {
        end = 0;
        if (moment.Detour != null || moment.Location != role.Location) return null;
        var site = map.At(role.Id);
        if (site == null && map.Version >= 3) return null;
        if (site?.AfterOffset == 0) return site;
        if (moment.Narration is { } link)
        {
            if (PassageRepairs.LinkedOpening(book,role,moment,revision) is not { } entry ||
                moment.Repair != null) return null;
            var target = site ?? map.At(entry.Chapter.Id);
            if (target == null || site == null && entry.Chapter.Location != role.Location) return null;
            if (target.AfterOffset == 0) return target;
            var anchor = site == null ? 0 : role.SourceEntryOffset ?? entry.Chapter.Passage.IndexOf(role.Passage, StringComparison.Ordinal);
            var limit = anchor + target.AfterOffset;
            if (anchor < 0 || limit - target.EvidenceLength < entry.Start || limit > entry.End) return null;
            var disclosed = link.PrefixLength + limit - entry.Start;
            if (disclosed > (moment.ReadThrough ?? moment.Text.Length)) return null;
            end = disclosed;
            return target;
        }
        if (site == null)
            return map.EarlierSite(book,role) is { AfterOffset: 0 } earlier ? earlier : null;
        var offset = moment.SourceOffset ?? 0;
        if (moment.ArrivalIndex != null || moment.Repair != null || offset < 0 ||
            site.AfterOffset - site.EvidenceLength < offset) return null;
        var suffix = role.Passage.AsSpan(offset);
        if (!moment.Text.AsSpan().EndsWith(suffix, StringComparison.Ordinal)) return null;
        var position = moment.Text.Length - suffix.Length + site.AfterOffset - offset;
        if (position > (moment.ReadThrough ?? moment.Text.Length)) return null;
        end = position;
        return site;
    }

    internal static Reading? TryWalk(PublishedBook published, SavedRun reading, Scene scene, string actionId)
    {
        if (!actionId.StartsWith("map-walk-", StringComparison.Ordinal) ||
            published.Geography is not { } map || SourceReading.CurrentCut(reading) != null ||
            For(published, reading, scene, null, []) is not { } shown ||
            !shown.Journeys.Any(j => j.ActionId == actionId) ||
            (Site(map,published.Book,scene,reading.Moments[^1],reading.State.Revision,out _) ??
                map.At(scene.Id)) is not { } site || site.PlaceId != shown.Here) return null;
        return map.Walk(published.Book, reading.State, site, actionId);
    }
}
