namespace Numa.Core;

// A citation belongs to its observer. Only the observer's own later evidence
// can change the standing of that citation on this reading.
internal sealed record PerspectiveRecord(Scene Scene,int Revision,int? Index,PerspectiveEvidence Evidence,
    bool Current = true)
{
    internal string? Other { get; init; } = Evidence.TowardId == null ? null :
        Scene.People.Find(p => p.Id == Evidence.TowardId && !p.Masked)?.Name;
}

internal static partial class PerspectiveHistory
{
    internal static ushort Observed(BookEdition book,Scene scene,Reading state)
    {
        if (scene.Perspectives.Count == 0 || state.SceneId != scene.Id ||
            state.BookId != book.Id || state.Edition != book.Edition) return 0;
        var present = scene.At(state);
        ushort mask = 0;
        bool Safe(string value) => PassageSafety.Allows(book,present,state,value,visiblePassage:scene.Passage);
        for (int i = 0; i < scene.Perspectives.Count; i++)
        {
            var entry = scene.Perspectives[i];
            if (entry.ParticipantId is { } participant &&
                (present.People.Find(p => p.Id == participant) is not { } person ||
                !SocialInteractions.Recognized(present,state,person) || !Safe(person.Name))) continue;
            if (entry.TowardId is { } id && (CharacterReality.Masked(scene,state,id) ||
                present.People.Find(p => p.Id == id && !p.Masked) is not { } peer || !Safe(peer.Name))) continue;
            if (Safe(entry.Quote) && Safe(entry.Topic)) mask |= (ushort)(1 << i);
        }
        return mask;
    }

    // A return to the same words is not a new decision. Build subject
    // aliases only from witnessed references, never by following a link
    // into an unplayed chapter.
    internal static IReadOnlyList<PerspectiveRecord> For(BookEdition book,Scene here,Reading state,
        string actor,ushort current = 0,IReadOnlyList<AccountReview.Entry>? accounts = null)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != here.Id) return [];
        var records = new List<PerspectiveRecord>();
        var subjects = new Dictionary<(string,int),string>();
        var aliases = new Dictionary<string,string>(StringComparer.Ordinal);
        var latest = new Dictionary<(string,string,string?),int>();
        void Record(PerspectiveRecord row)
        {
            var evidence = row.Evidence;
            var words = StoryEngine.MatchText(evidence.Topic);
            var subject = aliases.GetValueOrDefault(words,words);
            if (evidence is { EarlierSceneId: { } earlier, EarlierIndex:int index } &&
                subjects.TryGetValue((earlier,index),out var prior))
                aliases[words] = subject = prior;
            // An assessment of exposure belongs to the specific ongoing
            // pretense. A skipped passage, another listener or a new claim
            // cannot inherit the earlier actor's concern.
            if (PerspectiveEvidence.Exposure(evidence.Kind) &&
                (!latest.TryGetValue((subject,"presentation",evidence.TowardId),out int start) ||
                 records[start].Scene.Id != evidence.EarlierSceneId || records[start].Index != evidence.EarlierIndex))
                return;
            if (row.Index is int position) subjects.Add((row.Scene.Id,position),subject);
            var key = (subject,PerspectiveEvidence.Lane(evidence.Kind),evidence.TowardId);
            if (key.Item2 == "presentation" &&
                latest.Remove((subject,"exposure",evidence.TowardId),out int retired))
                records[retired] = records[retired] with { Current=false };
            if (latest.TryGetValue(key,out var previous)) records[previous] = records[previous] with { Current=false };
            latest[key] = records.Count;
            records.Add(row);
        }

        OutlookHistory.ActionReceipts? earned = null;
        bool companion = book.FormatVersion >= BookEdition.OutlookFormat && actor != here.ViewpointId;
        void Add(Scene scene,int revision,ushort mask,Turn? departure = null)
        {
            foreach (int i in Enumerable.Range(0,scene.Perspectives.Count)
                .Where(i => (mask & (1 << i)) != 0 && !subjects.ContainsKey((scene.Id,i)))
                .OrderBy(i => scene.Passage.IndexOf(scene.Perspectives[i].Quote,StringComparison.Ordinal)))
            {
                var entry = scene.Perspectives[i];
                if ((entry.ParticipantId ?? scene.ViewpointId) != actor) continue;
                if (entry.ParticipantId != null && (!companion || entry.ExperienceKey == null)) continue;
                if (entry.ExperienceKey != null && (departure == null ||
                    !(earned ??= new(state,actor,companion)).Confirms(scene,departure,entry))) continue;
                Record(new(scene,revision,i,entry));
            }
        }

        // A spoken answer or a checked document precedes the passage
        // reached by that turn, even if they share the same revision.
        using var receipts = Receipts(book,here,state,actor,accounts).OrderBy(r => r.Revision).GetEnumerator();
        bool more = receipts.MoveNext();
        void Through(int revision)
        {
            while (more && receipts.Current.Revision <= revision)
            {
                Record(receipts.Current);
                more = receipts.MoveNext();
            }
        }
        for (int i = Math.Max(0,state.Turns.Count-4096);
            book.FormatVersion >= BookEdition.PerspectiveFormat && i < state.Turns.Count; i++)
        {
            var turn = state.Turns[i];
            if (!turn.ObservedPassage || turn.ObservedPerspectives == 0 ||
                turn.Revision != i+1 || turn.Revision > state.Revision ||
                book.FindScene(turn.FromSceneId) is not { } prior ||
                prior.ViewpointId != actor && (!companion || prior.ViewpointId != here.ViewpointId ||
                    !prior.Perspectives.Any(p => p.ParticipantId == actor)) ||
                prior.Chapter > here.Chapter || prior.HistoryScope != here.HistoryScope) continue;
            Through(i);
            Add(prior,i,turn.ObservedPerspectives,turn);
        }
        Through(state.Revision);
        if (actor == here.ViewpointId && current != 0) Add(here,state.Revision,current);
        return records;
    }

    internal static bool Visible(BookEdition book,Scene here,Reading state,PerspectiveRecord row)
    {
        var entry = row.Evidence;
        var approved = row.Index.HasValue ? entry.Quote : null;
        return entry.ParticipantId == null && (row.Index == null || row.Scene.ViewpointId == here.ViewpointId) &&
            (entry.TowardId == null || !CharacterReality.Masked(here,state,entry.TowardId) &&
                row.Other is { } name && PassageSafety.Allows(book,here,state,name)) &&
            PassageSafety.Allows(book,here,state,entry.Topic,approvedOutcome:approved) &&
            PassageSafety.Allows(book,here,state,entry.Quote,approvedOutcome:approved);
    }

    internal static void Filter(BookEdition book,Scene here,Reading state,List<StoryAction> choices)
    {
        if (!choices.Exists(a => a.PerspectiveRequires != null)) return;
        var required = choices.Select(a => a.PerspectiveRequires).OfType<PerspectiveRequirement>().ToHashSet();
        // Only a completed earlier passage can grant access. A more recent
        // change in this passage can retire that earlier position.
        var current = SceneContinuity.Passage(here,state) == here.Passage ? Observed(book,here,state) : (ushort)0;
        var active = For(book,here,state,here.ViewpointId,current)
            .Where(r => r.Current && r.Index is int i && required.Contains(new(r.Scene.Id,i)) && Visible(book,here,state,r))
            .Select(r => new PerspectiveRequirement(r.Scene.Id,r.Index!.Value)).ToHashSet();
        choices.RemoveAll(a => a.PerspectiveRequires is { } gate && !active.Contains(gate));
    }
}
