using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Intelligence;

// Private invalidation targets. They convey no passage, future choice or
// entitlement to enter a scene. Zero means no precise cause was retained.
internal sealed record ChapterDependency(string SceneId,int Chapter,string Kind,int CauseRevision)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LinkIndex { get; init; }
}

// Ordinals are stable within the exact published digest. They preserve the
// latest known cause of a fact or custody change without storing subject IDs,
// outcomes or a second copy of the journal in each working edition.
internal sealed record ChapterCause(int Slot,int Revision);
internal sealed record DependencyProjection(IReadOnlyList<ChapterDependency> Targets,ChapterCause[]? Sources);

internal static class BookDependencies
{
    private const int Limit = 512;
    private readonly record struct Key(string Type,string Id);
    private sealed record Use(Scene? Scene,string Kind,ActionRule? Rule=null,SceneArrival? Arrival=null,
        int? Claim=null,string? Stage=null);

    // A cancelled first pass leaves no partial edition index. The weak key
    // also lets publication retire an edition without retaining its scenes.
    private sealed class Cache
    {
        private readonly Lock gate = new();
        private Index? ready;
        internal Index Get(BookEdition book,CancellationToken token)
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                return ready ??= new Index(book,token);
            }
        }
    }

    private static readonly ConditionalWeakTable<BookEdition,Cache> Editions = new();

    private sealed class Index
    {
        internal readonly Dictionary<Key,List<Use>> Uses = [];
        internal readonly Key[] Persistent;
        internal readonly Dictionary<Key,int> Slots;
        internal readonly ILookup<(string Origin,string Action),int> Authored;
        internal readonly Dictionary<(string,string?),List<Scene>> Roles = [];
        internal readonly HashSet<string> VisibleArcs;

        private void Add(string type,string id,Use use)
        {
            var key = new Key(type,id);
            if (!Uses.TryGetValue(key,out var uses)) Uses[key] = uses = [];
            uses.Add(use);
        }

        internal Index(BookEdition book,CancellationToken token)
        {
            Authored=(book.AuthorPolicy?.PassageDependencies ?? []).Select((link,i)=>(link,i))
                .ToLookup(p=>(p.link.Origin,p.link.Action),p=>p.i);
            VisibleArcs = book.Arcs.Where(a => a.ReaderVisible).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var scene in book.Scenes)
            {
                token.ThrowIfCancellationRequested();
                if (!ChapterPlan.Supported(book,scene)) continue;
                var role = (scene.ViewpointId,scene.HistoryScope);
                if (!Roles.TryGetValue(role,out var scenes)) Roles[role] = scenes = [];
                scenes.Add(scene);
                foreach (var arrival in scene.Arrivals)
                {
                    var use = new Use(scene,"arrival",Arrival:arrival);
                    foreach (var fact in arrival.Requires) Add("fact",fact,use);
                    if (arrival.Held is { } held) Add("item",held.ItemId,use);
                }
                for (int i=0;i<scene.Claims.Count;i++)
                    switch (scene.Claims[i])
                    {
                        case SituationClaim s: Add("situation",s.SituationId,new(scene,"situation",Claim:i)); break;
                        case LocationClaim p: Add("item",p.ItemId,new(scene,"placement",Claim:i)); break;
                    }
                foreach (var fixture in scene.Fixtures) Add("fixture",fixture,new(scene,"fact"));
                foreach (var transfer in scene.SourceHandoffs) Add("item",transfer.Transfer.ItemId,new(scene,"item"));
                foreach (var change in scene.SituationChanges.Concat(scene.SourceSituations.Select(s => s.Change)))
                    Add("situation",change.SituationId,new(scene,"situation"));
                if (book.BeatIndex != null)
                    foreach (var beat in book.BeatIndex[scene.Id].Where(b => b.Position.ReaderVisible))
                        foreach (var fact in beat.Beat.Requires.Concat(beat.Beat.Forbids))
                            Add("fact",fact,new(scene,"arc"));
                foreach (var action in scene.Actions) IndexAction(action,scene,null);
            }
            // Index a global rule once. Expand its validated applicability
            // only when a confirmed dependency actually touches the rule.
            foreach (var rule in book.Rules)
            {
                token.ThrowIfCancellationRequested();
                IndexAction(rule.Action,null,rule);
                foreach (var id in rule.Visited.Concat(rule.Unvisited)) Add("visited",id,new(null,"rule",rule));
            }
            Persistent=Uses.Keys.Where(k=>k.Type is "fact" or "item")
                .OrderBy(k=>k.Type,StringComparer.Ordinal).ThenBy(k=>k.Id,StringComparer.Ordinal).ToArray();
            Slots=Persistent.Select((key,i)=>(key,i)).ToDictionary(p=>p.key,p=>p.i);
        }

        private void IndexAction(StoryAction action,Scene? scene,ActionRule? rule)
        {
            void Gate(string type,string id,string? stage=null) =>
                Add(type,id,new(scene,rule == null ? type : "rule",rule,Stage:stage));
            foreach (var id in action.Requires.Concat(action.Forbids)) Gate("fact",id);
            foreach (var id in action.VisitsFixtures) Gate("fixture",id);
            foreach (var needed in action.SituationRequires) Gate("situation",needed.SituationId);
            foreach (var effect in action.SituationChanges.Where(s => s.Delta.HasValue || s.Observe || s.Close))
                Gate("situation",effect.SituationId);
            foreach (var arc in action.ArcRequires.Concat(action.ArcChanges.SelectMany(c => c.DependsOn)))
                Gate("arc",arc.ArcId,arc.Stage);
            if (action.Held != null) Gate("item",action.Held.ItemId);
            if (action.Object != null) Gate("item",action.Object.ItemId);
            if (action.Handoff != null) Gate("item",action.Handoff.ItemId);
            if (action.Exchange is { } exchange)
            {
                Gate("item",exchange.GiveId);
                Gate("item",exchange.ReceiveId);
            }
        }
    }

    internal static ILookup<(string Origin,string Action),int> PolicyIndex(BookEdition book,CancellationToken token) =>
        Editions.GetValue(book,static _ => new()).Get(book,token).Authored;

    internal static IReadOnlyList<ChapterDependency> Trace(BookEdition book,Reading state,Scene origin,
        CancellationToken token=default) =>
        Project(book,state,origin,null,token,EmergentThreads.RecentTurnLimit).Targets;

    internal static DependencyProjection Project(BookEdition book,Reading state,Scene origin,ChapterPlan? previous,
        CancellationToken token,int window)
    {
        token.ThrowIfCancellationRequested();
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != origin.Id ||
            !ReferenceEquals(book.FindScene(origin.Id),origin.Canonical) || origin.Ending ||
            !ChapterPlan.Supported(book,origin) || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            state.Revision <= 0 || state.Turns.LastOrDefault() is not { } last || last.Revision != state.Revision ||
            last.SceneId != origin.Id || last.Minute != state.Minute || last.ActionId == "reader-detour") return new([],null);
        var index = Editions.GetValue(book,static _ => new()).Get(book,token);
        if (!index.Roles.TryGetValue((origin.ViewpointId,origin.HistoryScope),out var targets)) return new([],null);
        var owner = book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter);
        bool SameRole(Scene? scene) => scene != null && scene.ViewpointId == origin.ViewpointId &&
            scene.HistoryScope == origin.HistoryScope && book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter) == owner;
        var causes = new Dictionary<Key,int>();
        var foreign = new HashSet<Key>();
        var live = new Dictionary<Key,int>();
        var count=Math.Min(state.Turns.Count,Math.Clamp(window,1,4096));
        int first=state.Revision-count+1;
        // Never bridge a gap in history. This map can carry an older cause
        // forward only when all intervening changes are in the new window.
        if (previous is {CauseMap:{} retained} && previous.ReadingId==state.Id &&
            previous.StoryRevision>=first-1 && previous.StoryRevision<=state.Revision &&
            SameRole(book.FindScene(previous.OriginId)))
            foreach (var entry in retained)
                if ((uint)entry.Slot<index.Persistent.Length && entry.Revision<first)
                    causes[index.Persistent[entry.Slot]]=entry.Revision;
        foreach (var turn in state.Turns.TakeLast(count))
        {
            token.ThrowIfCancellationRequested();
            var from = book.FindScene(turn.FromSceneId);
            if (turn.Revision <= 0 || turn.Revision > state.Revision || from == null) continue;
            bool own = SameRole(from);
            if (own && turn.FromSceneId != turn.SceneId) live.TryAdd(new("visited",turn.FromSceneId),turn.Revision);
            var selected = from.Actions.Find(a => a.Id == turn.ActionId) ??
                book.RulesByAction.GetValueOrDefault(turn.ActionId)?.Action;
            void Cause(Key key,int revision)
            {
                if (!own) { foreign.Add(key); return; }
                foreign.Remove(key);
                causes[key] = revision;
            }
            if (turn.Audit==null && selected != null && !ActionTiming.WasInterrupted(turn) &&
                turn.Attempt?.Result is not ("failure" or "partial"))
            {
                foreach (var id in selected.Add.Concat(selected.EffectiveRemovals)) Cause(new("fact",id),turn.Revision);
                if (selected.Handoff is { } handoff) Cause(new("item",handoff.ItemId),turn.Revision);
                if (selected.Exchange is { } exchange)
                {
                    Cause(new("item",exchange.GiveId),turn.Revision);
                    Cause(new("item",exchange.ReceiveId),turn.Revision);
                }
            }
            foreach (var change in turn.Audit?.Changes ?? [])
            {
                var key=new Key(change.Kind,change.Subject);
                if (!own || turn.Audit?.Actor!=origin.ViewpointId || !change.KnownTo.Contains(origin.ViewpointId))
                    foreign.Add(key);
                else if (change.CauseRevision>0 && change.CauseRevision<=turn.Revision)
                    Cause(key,change.CauseRevision);
            }
        }

        // Reverse lookups are driven by the current state, never by forecast
        // or offered actions. Restoring the starting value removes its impact.
        var initial = book.Scenarios.Find(s => s.Id == state.ScenarioId)?.InitialFacts ?? [];
        var changed = state.Facts.ToHashSet(StringComparer.Ordinal);
        changed.SymmetricExceptWith(initial);
        foreach (var id in changed)
        {
            var key = new Key("fact",id);
            if (foreign.Contains(key) || !book.FactsById.TryGetValue(id,out var fact) ||
                !FactVisibility.ForViewpoint(fact,origin) &&
                !(fact.Fixture != null && origin.Fixtures.Contains(fact.Fixture) && causes.ContainsKey(key))) continue;
            live[key] = causes.GetValueOrDefault(key);
            if (fact.Fixture != null)
            {
                var fixture = new Key("fixture",fact.Fixture);
                live[fixture] = Math.Max(live.GetValueOrDefault(fixture),live[key]);
            }
        }
        foreach (var item in state.PersonalItems)
        {
            if (item.SourceId is not { } id || book.FindScene(item.OriginSceneId) is not { } source ||
                !SameRole(source)) continue;
            var key = new Key("item",id);
            if (foreign.Contains(key) || item.HolderId != origin.ViewpointId && item.OriginalOwnerId != origin.ViewpointId &&
                !causes.ContainsKey(key)) continue;
            if (source.InitialPlacements.Find(p => p.Id == id) is { } original &&
                item.Placement is { Preposition:"on" } placed && placed.PlaceId == IncidentalActions.Place(source) &&
                placed.Surface.Equals(original.Surface,StringComparison.OrdinalIgnoreCase)) continue;
            if (source.Possessions.Find(p => p.Id == id) is { } possession && item.HolderId == possession.HolderId &&
                item.Container == null && item.Placement == null && !item.Consumed) continue;
            live[key] = causes.GetValueOrDefault(key);
        }
        var baseline = new Dictionary<string,decimal?>(StringComparer.Ordinal);
        foreach (var record in state.SituationHistory)
        {
            token.ThrowIfCancellationRequested();
            if (record.Revision > state.Revision || record.Minute > state.Minute ||
                !record.KnownTo.Contains(origin.ViewpointId) || !SameRole(book.FindScene(record.SceneId))) continue;
            var key = new Key("situation",record.SituationId);
            if (record.Revision == 0) baseline[record.SituationId] = record.Value;
            if (record.Revision <= 0 || baseline.TryGetValue(record.SituationId,out var value) && record.Value == value)
                live.Remove(key);
            else live[key] = causes.GetValueOrDefault(key,record.Revision);
        }
        var openingStages = new Dictionary<string,string>(StringComparer.Ordinal);
        var stages = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var progress in state.Progress)
        {
            token.ThrowIfCancellationRequested();
            var change = progress.Change;
            if (progress.Revision < 0 || progress.Revision > state.Revision || !index.VisibleArcs.Contains(change.ArcId) ||
                !change.KnownTo.Contains(origin.ViewpointId) || !SameRole(book.FindScene(progress.SceneId))) continue;
            if (progress.Revision == 0) openingStages[change.ArcId] = change.Stage;
            stages[change.ArcId] = change.Stage;
            var key = new Key("arc",change.ArcId);
            if (openingStages.GetValueOrDefault(change.ArcId) == change.Stage) live.Remove(key);
            else live[key] = progress.Revision;
        }

        var found = new Dictionary<Scene,(string Kind,int Cause,int Weight)>();
        var rules = new Dictionary<ActionRule,int>();
        var claims = new Dictionary<Scene,List<int>?>();
        var arrivals = new Dictionary<Scene,SceneArrival?>();
        void Include(Scene target,Use use,int cause)
        {
            token.ThrowIfCancellationRequested();
            if (target.Chapter <= origin.Chapter || !SameRole(target)) return;
            if (use.Arrival != null)
            {
                if (!arrivals.TryGetValue(target,out var selected))
                    arrivals[target] = selected = SceneContinuity.Arrival(target,state);
                if (selected != use.Arrival) return;
            }
            if (use.Claim is int i)
            {
                if (!claims.TryGetValue(target,out var active))
                    claims[target] = active = SceneContinuity.ChangedClaims(target,state);
                if (active?.Contains(i) != true) return;
            }
            int weight = use.Arrival != null ? 3 : use.Claim != null ? 2 : use.Rule == null ? 1 : 0;
            if (!found.TryGetValue(target,out var prior) || weight > prior.Weight ||
                weight == prior.Weight && cause > prior.Cause) found[target] = (use.Kind,cause,weight);
        }
        foreach (var (key,cause) in live)
        {
            token.ThrowIfCancellationRequested();
            if (!index.Uses.TryGetValue(key,out var uses)) continue;
            foreach (var use in uses)
            {
                if (use.Stage != null && stages.GetValueOrDefault(key.Id) != use.Stage) continue;
                if (use.Scene != null) Include(use.Scene,use,cause);
                else if (use.Rule != null) rules[use.Rule] = Math.Max(cause,rules.GetValueOrDefault(use.Rule));
            }
        }
        foreach (var (rule,cause) in rules)
        {
            var use = new Use(null,"rule",rule);
            foreach (var target in targets)
            {
                token.ThrowIfCancellationRequested();
                if (rule.AppliesTo(target)) Include(target,use,cause);
            }
        }
        // One scene per chapter first. Endings and actual passage edits
        // precede indirect action gates when the whole book exceeds the cap.
        var sources=live.Where(p=>p.Value>0 && index.Slots.ContainsKey(p.Key))
            .Select(p=>new ChapterCause(index.Slots[p.Key],p.Value))
            .OrderByDescending(c=>c.Revision).ThenBy(c=>c.Slot).Take(Limit).ToArray();
        var links=found.GroupBy(p => p.Key.Chapter)
            .SelectMany(g => g.OrderByDescending(p => p.Key.Ending).ThenByDescending(p => p.Value.Weight)
                .ThenByDescending(p => p.Value.Cause).ThenBy(p => p.Key.Id,StringComparer.Ordinal)
                .Select((p,i) => (Scene:p.Key,p.Value,i)))
            .OrderBy(x => x.i).ThenByDescending(x => x.Scene.Ending).ThenByDescending(x => x.Value.Weight)
            .ThenBy(x => x.Scene.Chapter).Take(Limit)
            .Select(x => new ChapterDependency(x.Scene.Id,x.Scene.Chapter,x.Value.Kind,x.Value.Cause)).ToArray();
        return new(links,sources.Length>0 ? sources : null);
    }
}
