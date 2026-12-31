using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record VolumeReference(string BookId, string Edition);

// Each end approves the same edge. An heir receives only the new local fact,
// never a copy of the predecessor's private memories, name or knowledge.
public sealed record VolumeLegacy(VolumeReference Source,VolumeReference Target,string Kind,
    string Predecessor,string Successor,string Trigger,string Result);

// Both packages opt into the same identifiers. A title, display name or matching
// chapter number is never evidence that two characters or objects are the same.
public sealed record VolumeLinks
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<VolumeLegacy>? Legacies { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? StoryOrder { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Agreements { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? NarrativeKeys { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? StableFacts { get; init; }
    [JsonIgnore]
    internal IReadOnlyList<string> Threads=>NarrativeKeys ?? [];
    [JsonIgnore]
    public bool Extended=>StoryOrder!=null || Agreements || NarrativeKeys!=null || StableFacts!=null;
    public VolumeReference? Previous { get; init; }
    public VolumeReference? Next { get; init; }
    public IReadOnlyList<string> ExitScenes { get; init; } = [];
    public IReadOnlyList<string> Characters { get; init; } = [];
    public IReadOnlyList<string> Items { get; init; } = [];
    public IReadOnlyList<string> Facts { get; init; } = [];
    public IReadOnlyList<string> Situations { get; init; } = [];
    public IReadOnlyList<string> Arcs { get; init; } = [];
    public IReadOnlyList<string> Development { get; init; } = [];
}

public sealed record VolumeOrigin(VolumeReference Volume, Guid ReadingId, int Revision,
    IReadOnlyDictionary<string,string>? Conditions)
{
    // A previous reading can take place later in story time. Keep explicitly
    // linked future states outside active facts until the timeline catches up.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DeferredFact>? Future { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DeferredWork>? Pending { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Inherited { get; init; }
}

public sealed record DeferredFact(int Order,string Id,bool Active);
public sealed record DeferredWork(int Order,List<CharacterExperience> Threads,List<SocialChange>? Agreements);

public static class VolumeContinuity
{
    internal static void Validate(BookEdition book)
    {
        if (book.Volumes is not { } link) return;
        if (book.FormatVersion < 10 || link.Previous == null && link.Next == null ||
            link.Next != null && link.Previous?.BookId == link.Next.BookId ||
            link.Characters is not { Count: > 0 } || link.ExitScenes == null ||
            (link.Next != null) != (link.ExitScenes.Count > 0))
            throw new BookValidationException("Links need format 10, returning characters and explicit exits for the next volume.");
        foreach (var target in new[]{link.Previous,link.Next}.OfType<VolumeReference>())
        {
            BookValidator.Identifier(target.BookId,"volumes.bookId");
            if (target.BookId == book.Id || !Version.TryParse(target.Edition,out _))
                throw new BookValidationException("A linked volume needs another book and a pinned edition.");
        }
        Check(link.ExitScenes,book.Scenes.Where(s=>s.Ending).Select(s=>s.Id),"endings");
        Check(link.Characters,book.Characters.Select(c=>c.Id).Concat(book.Scenes.Select(s=>s.ViewpointId))
            .Concat(book.Scenes.SelectMany(s=>s.People.Select(p=>p.Id))).Where(id=>id!="source-narrator"),"characters");
        Check(link.Items,Objects(book).Select(p=>p.Id),"items");
        Check(link.Facts,book.Facts.Select(f=>f.Id),"facts");
        Check(link.Situations,book.Situations.Select(s=>s.Id),"situations");
        Check(link.Arcs,book.Arcs.Select(a=>a.Id),"arcs");
        Check(link.Development,Tracks(book).Select(t=>t.Track.Key),"development");
        if(link.Extended && book.FormatVersion<12 || link.Threads.Count>128 ||
            link.Threads.Any(k=>string.IsNullOrWhiteSpace(k) || k.Trim()!=k || k.Length>80 || k.Any(char.IsControl) ||
                k.StartsWith("automatic/",StringComparison.Ordinal)) || link.Threads.Distinct().Count()!=link.Threads.Count ||
            link.StableFacts!=null && link.StoryOrder==null)
            throw new BookValidationException("Extended chronology needs format 12 and distinct named threads.");
        Check(link.StableFacts ?? [],link.Facts,"stable facts");
        if (link.Legacies is { } legacies)
        {
            if (book.FormatVersion<BookEdition.LegacyFormat || link.StoryOrder==null ||
                legacies.Count is 0 or >64 || legacies.Any(x=>x==null) ||
                legacies.Select(x=>(x.Target,x.Result)).Distinct().Count()!=legacies.Count)
                throw new BookValidationException("Legacies need format 61, a chronology and up to 64 distinct target facts.");
            var here=new VolumeReference(book.Id,book.Edition);
            foreach (var edge in legacies)
            {
                bool sending=edge.Source==here;
                if (edge.Source==null || edge.Target==null ||
                    (sending ? edge.Target!=link.Next : edge.Target!=here || edge.Source!=link.Previous) ||
                    edge.Kind is not ("family" or "generation" or "reputation" or "personal-history") ||
                    edge.Kind is "generation" or "family" && edge.Predecessor==edge.Successor)
                    throw new BookValidationException("A legacy must name its pinned neighbours and a supported consequence.");
                foreach (var key in new[]{edge.Trigger,edge.Result,edge.Predecessor,edge.Successor})
                    BookValidator.Identifier(key,"volumes.legacies");
                var actor=sending ? edge.Predecessor : edge.Successor;
                var fact=book.Facts.FirstOrDefault(f=>f.Id==(sending ? edge.Trigger : edge.Result));
                if (!link.Characters.Contains(actor) || fact is not {ReaderVisible:true} || fact.Kind=="item" ||
                    !Audience(fact).Contains(actor) || !sending &&
                    (Audience(fact).Any(a=>a!=actor) || link.Facts.Contains(edge.Result)))
                    throw new BookValidationException("A legacy needs a visible local fact for its named character and a separate, single-audience result.");
            }
        }

        static void Check(IReadOnlyList<string>? ids, IEnumerable<string> known, string name)
        {
            if (ids is not { Count: <= 256 } || ids.Distinct().Count() != ids.Count || ids.Except(known).Any())
                throw new BookValidationException($"Linked {name} must be distinct and defined in this volume.");
        }
    }

    private static IEnumerable<(string Id,string Name)> Objects(BookEdition book) =>
        book.Scenes.SelectMany(s=>s.Possessions.Select(p=>(p.Id,p.Name)).Concat(s.InitialPlacements.Select(p=>(p.Id,p.Name))));

    private static IEnumerable<(string Actor,DevelopmentTrack Track)> Tracks(BookEdition book,string? scope=null) =>
        book.Scenes.Where(s=>s.HistoryScope==scope).SelectMany(scene=>(scene.World?.Development ?? []).Where(t=>!t.Dependent)
            .Select(t=>(t.Actor(scene),t)));

    public static bool Connects(BookEdition first, Reading state, BookEdition next) =>
        first.Volumes is { Next: { } target } link && target == new VolumeReference(next.Id,next.Edition) &&
        next.Volumes?.Previous == new VolumeReference(first.Id,first.Edition) &&
        state.BookId == first.Id && state.Edition == first.Edition && state.Branch == null &&
        state.Revision == state.Turns.Count && link.ExitScenes.Contains(state.SceneId) &&
        first.ScenesById.GetValueOrDefault(state.SceneId)?.Ending == true &&
        link.StoryOrder.HasValue==next.Volumes.StoryOrder.HasValue &&
        (link.Characters.Intersect(next.Volumes.Characters).Any() ||
         link.StoryOrder<next.Volumes.StoryOrder && (link.Legacies ?? []).Intersect(next.Volumes.Legacies ?? [])
            .Any(e=>e.Target==target));

    public static Reading Continue(BookEdition first, Reading prior, BookEdition next)
    {
        if (!Connects(first,prior,next))
            throw new InvalidOperationException("This reading cannot continue into that edition.");
        var state = new EditionOpening(next).Start(null,opening => Restore(first,prior,next,opening));
        if (!next.ScenesById[state.SceneId].Ending && StoryEngine.Available(next,state).Count == 0)
            throw new InvalidOperationException("The next volume has no opening for these circumstances.");
        return state;
    }

    private static Reading Restore(BookEdition first, Reading prior, BookEdition next, Reading opening)
    {
        var from = first.Volumes!;
        var to = next.Volumes!;
        var people = from.Characters.Intersect(to.Characters).ToHashSet(StringComparer.Ordinal);
        var objects = from.Items.Intersect(to.Items).ToHashSet(StringComparer.Ordinal);
        var linkedFacts = from.Facts.Intersect(to.Facts).ToHashSet(StringComparer.Ordinal);
        var sourceOrder=from.StoryOrder ?? 0;
        var targetOrder=to.StoryOrder ?? 0;
        var earlier=sourceOrder>targetOrder;
        var active=prior.Facts.ToHashSet(StringComparer.Ordinal);
        var stable=(from.StableFacts ?? []).Intersect(to.StableFacts ?? []).ToHashSet(StringComparer.Ordinal);
        var facts = opening.Facts.Except(earlier ? stable : linkedFacts).ToHashSet(StringComparer.Ordinal);
        var firstFacts = first.Facts.ToDictionary(f=>f.Id);
        var nextFacts = next.Facts.ToDictionary(f=>f.Id);
        var future=new List<DeferredFact>();
        var archive=(prior.PreviousVolume?.Future ?? []).ToLookup(e=>e.Id,StringComparer.Ordinal);
        var add=new List<string>();
        foreach (var id in linkedFacts)
        {
            var a = firstFacts[id];
            var b = nextFacts[id];
            if (a.Kind != b.Kind || a.Relationship != b.Relationship || a.Fixture != b.Fixture || a.Label != b.Label ||
                b.ReaderVisible && (!a.ReaderVisible ||
                Audience(b).Except(Audience(a).Intersect(people)).Any()))
            {
                if(from.StoryOrder!=null || active.Contains(id))throw Incompatible();
                continue;
            }
            var records=archive[id].Where(e=>e.Order>sourceOrder).OrderBy(e=>e.Order).ToArray();
            future.AddRange(records.Where(e=>e.Order>targetOrder));
            if(earlier && !stable.Contains(id))
            {
                future.Add(new(sourceOrder,id,active.Contains(id)));
                continue;
            }
            bool present=records.LastOrDefault(e=>e.Order<=targetOrder)?.Active ?? active.Contains(id);
            if(present)add.Add(id);
        }
        if(future.Count>4096)throw Incompatible();
        foreach(var id in add)
        {
            facts.ExceptWith(next.ExclusiveFacts.GetValueOrDefault(id,[]));
            facts.Add(id);
        }
        var inherited=new List<string>();
        if (sourceOrder<targetOrder)
        foreach (var edge in (from.Legacies ?? []).Intersect(to.Legacies ?? []))
        {
            if (edge.Source!=to.Previous || edge.Target!=from.Next || !active.Contains(edge.Trigger)) continue;
            if (next.ExclusiveFacts.GetValueOrDefault(edge.Result,[]).Any(id=>id!=edge.Result && facts.Contains(id)))
                throw Incompatible();
            if (facts.Add(edge.Result)) inherited.Add(edge.Result);
        }

        var keys=from.Threads.Intersect(to.Threads).ToHashSet(StringComparer.Ordinal);
        bool commitments=from.Agreements && to.Agreements;
        // An intervening prequel must opt in as well. Drop a link as soon as
        // either side omits its actors or its key. Relative deadlines are
        // frozen while visiting an earlier period, with minute zero as epoch.
        DeferredWork Capture(Reading state,int order,bool agreements)
        {
            var threads=new List<CharacterExperience>();
            if(keys.Count!=0)
                foreach(var e in NarrativeDepth.Current(state).Reverse())
                    if(e.Narrative is {Automatic:false} note && people.Contains(e.ActorId) && keys.Contains(e.Key))
                        threads.Add(e with { SceneId="",Minute=0,SourceRevision=0,Revision=0,
                            Narrative=note with {Opened=0,VisibleToReader=false,
                                Due=note.Due is int due?Math.Max(0,due-state.Minute):null} });
            return new(order,threads,agreements?Negotiations.Carry(state,new Reading(),people).SocialHistory:null);
        }
        var pending=(prior.PreviousVolume?.Pending ?? []).Where(e=>e.Order>sourceOrder)
            .Select(e=>Capture(new Reading{ExperienceHistory=e.Threads,SocialHistory=e.Agreements ?? []},
                e.Order,commitments && e.Agreements!=null)).OrderBy(e=>e.Order).ToList();
        var arrived=pending.Where(e=>e.Order<=targetOrder).ToList();
        pending.RemoveAll(e=>e.Order<=targetOrder);
        if(earlier && (keys.Count>0 || commitments))pending.Add(Capture(prior,sourceOrder,commitments));
        if(pending.Count>16 || pending.Sum(w=>w.Threads.Count+(w.Agreements?.Count ?? 0))>512)throw Incompatible();
        VolumeOrigin Origin(IReadOnlyDictionary<string,string>? changes)=>
            new(to.Previous!,prior.Id,prior.Revision,changes)
                {Future=future.Count>0?future:null,Pending=pending.Count>0?pending:null,
                 Inherited=inherited.Count>0?inherited:null};
        if(earlier)
            return opening with {PreviousVolume=Origin(null),Facts=[..facts.Order(StringComparer.Ordinal)]};

        // The sequel's clock can restart at zero. Negative timestamps preserve elapsed time.
        int? Rebase(int? minute) => minute is int at
            ? (int)Math.Clamp((long)opening.Minute - prior.Minute + at, int.MinValue, int.MaxValue) : null;

        var names = Objects(next).Where(p=>objects.Contains(p.Id)).ToLookup(p=>p.Id,p=>p.Name);
        var items = new List<PersonalItem>();
        foreach (var item in prior.PersonalItems.Where(i=>i.SourceId != null && objects.Contains(i.SourceId)))
        {
            if (names[item.SourceId!].Any(n=>!n.Equals(item.Name,StringComparison.OrdinalIgnoreCase)) ||
                new[]{item.HolderId,item.LentBy,item.OriginalOwnerId}.OfType<string>().Any(id=>!people.Contains(id)))
                throw Incompatible();
            // The new volume has its own clock. Preserve age and custody, including
            // consumed or left-behind items, so the first encounter cannot respawn them.
            var placement = item.Placement;
            if (placement?.PlaceId.StartsWith("scene:",StringComparison.Ordinal) == true)
                placement = placement with { PlaceId = $"volume:{first.Id}:{placement.PlaceId}" };
            items.Add(item with { OriginSceneId=opening.SceneId, Placement=placement, AcquiredMinute=Rebase(item.AcquiredMinute) });
        }
        var conditions = prior.ItemConditions?.Where(p=>objects.Contains(p.Key)).ToDictionary(StringComparer.Ordinal);
        if (conditions is { Count: 0 }) conditions = null;

        var situations = from.Situations.Intersect(to.Situations).ToHashSet(StringComparer.Ordinal);
        var history = new List<SituationRecord>();
        foreach (var (record,audience) in Reports(prior.SituationHistory,situations,r=>r.SituationId,r=>r.KnownTo,people))
        {
            var a = first.SituationsById[record.SituationId];
            var b = next.SituationsById[record.SituationId];
            if (a.SubjectId != b.SubjectId || a.CounterpartyId != b.CounterpartyId ||
                !people.Contains(a.SubjectId) || a.CounterpartyId != null && !people.Contains(a.CounterpartyId) ||
                a.Kind != b.Kind || a.Unit != b.Unit || a.Label != b.Label || a.ShowValue != b.ShowValue ||
                !a.Levels.SequenceEqual(b.Levels) || record.Value < b.Minimum || record.Value > b.Maximum)
                throw Incompatible();
            history.Add(new(record.SituationId,record.Value,0,opening.Minute,SituationCause.Volume,first.Id,opening.SceneId,audience));
        }

        var arcs = from.Arcs.Intersect(to.Arcs).ToHashSet(StringComparer.Ordinal);
        var progress = new List<ArcProgress>();
        foreach (var (record,audience) in Reports(prior.Progress,arcs,r=>r.Change.ArcId,r=>r.Change.KnownTo,people))
        {
            var change = record.Change;
            var oldArc = first.Arcs.Single(a=>a.Id==change.ArcId);
            var newArc = next.Arcs.Single(a=>a.Id==change.ArcId);
            if (newArc.Kind != oldArc.Kind || newArc.ReaderVisible && !oldArc.ReaderVisible) throw Incompatible();
            progress.Add(new(new ArcChange(change.ArcId,change.Stage,change.Status)
                { KnownTo=audience, ReaderLabel=change.ReaderLabel },opening.SceneId,0));
        }

        var skills = from.Development.Intersect(to.Development).ToHashSet(StringComparer.Ordinal);
        var exitScope=first.ScenesById[prior.SceneId].HistoryScope;
        var oldTracks = Tracks(first,exitScope).DistinctBy(t => (t.Actor,t.Track.Key))
            .ToDictionary(t => (t.Actor,t.Track.Key), t => t.Track);
        var tracks = Tracks(next).Where(t => oldTracks.TryGetValue((t.Actor,t.Track.Key),out var old) && t.Track.SameScale(old))
            .Select(t => (t.Actor,t.Track.Key)).ToHashSet();
        var development = prior.DevelopmentHistory.AsEnumerable().Reverse()
            .Where(d=>people.Contains(d.ActorId) && skills.Contains(d.Key) && d.Revision<=prior.Revision &&
                !(d.PractisedAt>prior.Minute) && first.FindScene(d.SceneId)?.HistoryScope==exitScope)
            .DistinctBy(d=>(d.ActorId,d.Key))
            .Select(d=>tracks.Contains((d.ActorId,d.Key))
                ? new CharacterDevelopment(d.ActorId,d.Key,d.Level,d.Level,opening.SceneId,"previous-volume",0)
                    { PractisedAt = Rebase(d.PractisedAt) }
                : throw Incompatible()).Reverse().ToList();
        var work=Capture(prior,sourceOrder,commitments);
        var narrations=arrived.Prepend(work).SelectMany(w=>w.Threads).Reverse()
            .DistinctBy(e=>(e.ActorId,e.Key)).Reverse()
            .Select(e=>e with {Minute=opening.Minute,SceneId=opening.SceneId,Narrative=e.Narrative! with
                {Due=e.Narrative.Due is int due?(int)Math.Min(int.MaxValue,opening.Minute+(long)due):null}}).ToList();
        var restored=opening with
        {
            PreviousVolume=Origin(conditions),
            Facts=[..facts.Order(StringComparer.Ordinal)], PersonalItems=items, ItemConditions=conditions,
            SituationHistory=history, Progress=progress, DevelopmentHistory=development, ExperienceHistory=narrations
        };
        // The latest explicit commitment snapshot is authoritative. Replaying
        // an older copy as well would resurrect agreements already fulfilled.
        var agreements=arrived.LastOrDefault(w=>w.Agreements!=null)?.Agreements ?? work.Agreements;
        return agreements==null ? restored : Negotiations.Carry(new Reading{SocialHistory=agreements},restored,people);

    }

    private static IEnumerable<string> Audience(FactDefinition f) => f.Relationship is { } relation ? [relation.From] :
            f.KnownTo.Count == 0 ? ["protagonist"] : f.KnownTo;

    // Keep the latest actual state plus each returning observer's last report.
    // Replacing an old observation with the latest truth leaks off-screen events.
    private static IEnumerable<(T Entry,List<string> Audience)> Reports<T>(List<T> entries,
        HashSet<string> allowed, Func<T,string> key, Func<T,IReadOnlyList<string>> viewers, HashSet<string> people)
    {
        if (allowed.Count == 0) return [];
        var current = new HashSet<string>();
        var seen = new HashSet<(string,string)>();
        var retained = new List<(T,List<string>)>();
        for (var i = entries.Count-1; i >= 0; i--)
        {
            var entry = entries[i];
            var id = key(entry);
            if (!allowed.Contains(id)) continue;
            var audience = viewers(entry).Where(p=>people.Contains(p) && seen.Add((id,p))).ToList();
            if (current.Add(id) || audience.Count != 0) retained.Add((entry,audience));
        }
        retained.Reverse();
        return retained;
    }

    private static InvalidOperationException Incompatible() =>
        new("The editions disagree about a returning character, object or commitment.");
}
