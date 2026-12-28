using Numa.Core;

namespace Numa.Web.Services;

public sealed record RecordedVisit(int Turn, string Location, int Chapter, string Title, int Minute);
public sealed record ReadingNote(string Text, int Turn, string? Person = null);
public sealed record AccountNote(ReviewedAccount Account, int Turn);
public sealed record KnownPerson(string Name, string? Description, IReadOnlyList<int> Encounters);
public sealed record WrittenRecord(string Text, string Direction, string? Person, int Turn)
{
    public string? Channel { get; init; }
    public string? Status { get; init; }
    // The reviewed mailbox supplies a story minute only for outstanding replies.
    public int? ReplyDeadline { get; init; }
    public IReadOnlyList<MailFollowUp> FollowUps { get; init; } = [];
    public bool Matches(string query, string direction, MailFollowUpKind? followUp = null)
    {
        if (direction.Length > 0 && Direction != direction) return false;
        if (followUp.HasValue && !FollowUps.Any(f => f.Kind == followUp)) return false;
        var term = query.Trim();
        return term.Length == 0 || Text.Contains(term,StringComparison.OrdinalIgnoreCase) ||
            Person?.Contains(term,StringComparison.OrdinalIgnoreCase) == true ||
            Channel?.Contains(term,StringComparison.OrdinalIgnoreCase) == true ||
            Status?.Contains(term,StringComparison.OrdinalIgnoreCase) == true ||
            FollowUps.Any(f => f.Text.Contains(term,StringComparison.OrdinalIgnoreCase));
    }
}

// Built only when a notebook is opened. Do not retain the edition, private cast
// or state in this projection, and never reconstruct someone else's viewpoint.
public sealed record ViewpointNotes(IReadOnlyList<RecordedVisit> Visits, IReadOnlyList<KnownPerson> People,
    IReadOnlyList<ReadingNote> Discoveries, IReadOnlyList<ReadingNote> Relationships,
    IReadOnlyList<ReadingNote> Placements, IReadOnlyList<WrittenRecord> Mail,
    IReadOnlyList<string> Calendar, IReadOnlyList<string> Commitments, IReadOnlyList<string> Nearby)
{
    public string? Viewpoint { get; init; }
    public IReadOnlyList<string> Progress { get; init; } = [];
    public int Unread { get; init; }
    public IReadOnlyList<CommitmentNote> Outstanding { get; init; } = [];
    public IReadOnlyList<AgreementTimeline> Agreements { get; init; } = [];
    public IReadOnlyList<ReadingNote> ToAnswer { get; init; } = [];
    public IReadOnlyList<ReadingNote> AwaitingReply { get; init; } = [];
    public IReadOnlyList<ReadingNote> Overheard { get; init; } = [];
    public IReadOnlyList<AccountNote> Accounts { get; init; } = [];
    public IReadOnlyList<PerspectiveNote> Perspectives { get; init; } = [];
    public IReadOnlyList<OutlookNote> Outlook { get; init; } = [];
    public IReadOnlyList<string> OtherObservations { get; init; } = [];
    public int PlayableChapters { get; init; }

    public IEnumerable<WrittenRecord> VisibleMail(ReadingView view, int segment, int seenThrough)
    {
        var current = view.History.Count - 1;
        IReadOnlyList<PassageBlock>? shown = null;
        foreach (var message in Mail)
        {
            if (message.Turn < 0 || message.Turn > current) continue;
            if (message.Turn == current && message.Direction == "Received")
            {
                shown ??= ReadingPaths.SeenPassage(view, current, segment, seenThrough);
                if (!shown.Any(b => b.Text.Contains(message.Text, StringComparison.Ordinal))) continue;
            }
            yield return message;
        }
    }

    internal static ViewpointNotes For(PublishedBook published, SavedRun save, Scene scene,
        IReadOnlyList<FactDefinition> visible, IReadOnlyList<DialoguePartner> contacts,
        IEnumerable<string> observations, IReadOnlyList<AccountReview.Entry> reviewed)
    {
        var state = save.State;
        var observer = scene.ViewpointId;
        var book = published.Book;
        var current = save.Moments.Count - 1;
        var visits = new List<RecordedVisit>();
        var discoveries = new List<ReadingNote>();
        var relationships = new List<ReadingNote>();
        var placed = new Dictionary<Guid, ReadingNote>();
        var sightings = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);
        var names = new Dictionary<string,string>(StringComparer.Ordinal);
        var descriptions = new Dictionary<string,string>(StringComparer.Ordinal);
        var evidence = visible.Where(f => f.Kind != "item").ToDictionary(f => f.Id, StringComparer.Ordinal);
        var found = new Dictionary<string,int>(StringComparer.Ordinal);
        var completeScene = save.Moments[^1].Detour == null && !PovChoices.IsPicker(book,scene);
        int TurnOf(int revision) => current - (state.Revision - revision);
        bool Visible(string value) => PassageSafety.Allows(book, scene, state, value);

        void Remember(string name, int turn)
        {
            if (string.IsNullOrWhiteSpace(name) || turn < 0 || turn > current) return;
            if (!sightings.TryGetValue(name, out var seen)) sightings[name] = seen = [];
            seen.Add(turn);
        }

        // Index only the labels already disclosed to this reader. The scene
        // reached by a turn determines whose visit it is, not its origin.
        for (var i = 0; i <= current; i++)
        {
            var moment = save.Moments[i];
            var site = book.FindScene(moment.SceneId);
            if (site == null || site.ViewpointId != observer || PovChoices.IsPicker(book,site)) continue;
            visits.Add(new(i, moment.Location, moment.Chapter, moment.Detour?.Title ?? site.Title, moment.Minute));
            foreach (var id in moment.Facts)
                if (evidence.ContainsKey(id)) found.TryAdd(id, i);
            if (i == 0 || moment.ViewpointId != observer || moment.PersonalItems is not { } items) continue;
            var turn = state.Turns.ElementAtOrDefault(state.Revision - current + i - 1);
            if (turn?.ActionId == "place-incidental-item" && save.Moments[i-1].PersonalItems is { } before)
            {
                foreach (var item in items.Where(x => x.Placement != null))
                    if (before.Any(x => x.Id == item.Id && x.HolderId == observer))
                    {
                        var where = item.Placement!;
                        placed[item.Id] = new($"{item.Name} · {where.Preposition} the {where.Surface}", i);
                    }
            }
            foreach (var item in items)
                if (item.HolderId == observer) placed.Remove(item.Id);
        }

        if (completeScene)
        {
            foreach (var contact in contacts)
            {
                Remember(contact.Name, current);
                if (!contact.Id.StartsWith("alias:", StringComparison.Ordinal)) names[contact.Id] = contact.Name;
            }
            foreach (var person in scene.People)
            {
                if (CharacterReality.Masked(scene,state,person.Id)) continue;
                if (!contacts.Any(p => p.Name == person.Name) &&
                    !save.Moments[^1].JournalText.Contains(person.Name,StringComparison.Ordinal)) continue;
                names[person.Id] = person.Name;
                Remember(person.Name, current);
                var profile = book.Characters.Find(c => c.Id == person.Id);
                // Only an already identified, scene-visible person can supply
                // a public description. No name expansion from the cast index.
                if (profile?.Name == person.Name && profile.PublicDescription is { Length: > 0 } description &&
                    Visible(description)) descriptions[person.Name] = description;
            }
        }
        foreach (var memory in state.CharacterMemories.AsEnumerable().Reverse().Where(m =>
            m.CharacterId == observer && m.SubjectName != null && m.SubjectId != observer &&
            m.Revision <= state.Revision && KnowledgeHistory.LearnedMinute(state, m) <= state.Minute &&
            ReadingConcepts.Remembered(state,m)).Take(128))
        {
            if (AccountReview.Covers(memory) || CharacterReality.Masked(scene,state,memory.SubjectId)) continue;
            var name = memory.SubjectName!;
            var index = TurnOf(memory.Revision);
            if (index < 0 || !Visible(name)) continue;
            names.TryAdd(memory.SubjectId,name);
            if (memory.Kind is "said-to" or "heard-from" or "sent-signal" or "observed-signal" or
                "gave-item" or "received-item" or "declined-offer" or "declined-request" or "accepted-apology")
                Remember(name, index);
            var description = KnowledgeHistory.Describe(state, memory);
            if (Visible(description)) relationships.Add(new(description, index, name));
        }

        foreach (var fact in evidence.Values)
        {
            if (fact.Relationship is { } relation)
            {
                if (!CharacterReality.Masked(scene,state,relation.To))
                    relationships.Add(new(fact.Label, found.GetValueOrDefault(fact.Id, current), names.GetValueOrDefault(relation.To)));
            }
            else discoveries.Add(new(fact.Label, found.GetValueOrDefault(fact.Id, -1)));
        }
        var mail = Correspondence.Review(book,scene,state).Where(m => TurnOf(m.Revision) >= 0).Take(128)
            .Select(m => new WrittenRecord(m.Text,m.Direction,m.Person,TurnOf(m.Revision))
                { Channel=m.Channel, Status=m.Status, ReplyDeadline=m.ReplyDeadline, FollowUps=m.FollowUps }).ToArray();
        var questions = completeScene ? SocialDynamics.ReviewQuestions(book,scene,state)
            .Where(q => q.Open && TurnOf(q.Revision) >= 0).OrderByDescending(q => q.Revision).ToArray() : [];
        ReadingNote[] Pending(bool incoming) => questions.Where(q => q.Incoming == incoming).Take(32)
            .Select(q => new ReadingNote(q.Text,TurnOf(q.Revision),q.Person)).ToArray();
        var outstanding = completeScene ? ReadingReview.Commitments(book,scene,state).Take(32).ToArray() : [];
        var accounts = reviewed.Select(a => new AccountNote(a.Row, TurnOf(a.Row.Revision))).ToArray();
        foreach (var note in accounts)
            if (note.Turn >= 0 && note.Account.Speaker is { } speaker)
                relationships.Add(new(note.Account.Text, note.Turn, speaker));
        foreach (var person in questions.Select(q => q.Person).Concat(outstanding.Select(c => c.Person))
            .Concat(mail.Select(m => m.Person)).OfType<string>())
            if (!sightings.ContainsKey(person)) sightings[person] = [];
        foreach (var note in relationships)
            if (note.Person != null && !sightings.ContainsKey(note.Person)) sightings[note.Person] = [];
        var people = sightings.Select(pair => new KnownPerson(pair.Key, descriptions.GetValueOrDefault(pair.Key),
            pair.Value.Reverse().ToArray())).OrderByDescending(person => person.Encounters.FirstOrDefault(-1)).ToArray();
        var agenda = completeScene && ReaderIntentions.Available(scene,state)
            ? StoryTime.Visible(book,scene,state).Distinct().Take(32).ToArray() : [];
        var commitments = completeScene ? Negotiations.Visible(book,scene,state) : [];
        var progress = completeScene && scene.Interventions.Count == 0
            ? CharacterGrowth.Visible(book, scene, state)
                .Concat(StoryEngine.CurrentBeats(book, state)
                    .Where(beat => beat.ReaderVisible)
                    .Select(beat => $"{beat.ArcTitle} · {beat.BeatTitle}"))
                .Where(Visible).Distinct().Take(12).ToArray()
            : [];
        var placements = placed.Values.Where(p => Visible(p.Text)).OrderByDescending(p => p.Turn).ToArray();
        var history = PerspectiveTimeline.Review(published,save,reviewed);
        return new(visits, people, discoveries.OrderByDescending(n => n.Turn).ToArray(),
            relationships.Distinct().OrderByDescending(n => n.Turn).ToArray(), placements, mail, agenda, commitments,
            completeScene ? IncidentalActions.VisiblePlacements(scene,state).Where(Visible).ToArray() : [])
        {
            Viewpoint = DialogueCast.Viewpoint(book, scene)?.Name,
            Unread = completeScene ? Correspondence.Unread(state,observer) : 0,
            Outstanding = outstanding,
            Agreements = completeScene ? ReadingReview.History(book, scene, state) : [],
            ToAnswer = Pending(true),
            Accounts = accounts,
            Perspectives = history.Perspectives,
            Outlook = history.Outlook,
            // Accounts have their own disclosure, correction and freshness checks.
            // The broad KnownFacts summary must not put a withdrawn report back here.
            OtherObservations = observations.Except(evidence.Values.Select(f => f.Label)).Where(Visible).ToArray(),
            Overheard = completeScene ? SocialDynamics.Overheard(book,scene,state)
                .Where(h => TurnOf(h.Revision) >= 0).Take(32).Select(h =>
                    new ReadingNote(h.Note,TurnOf(h.Revision),h.Person)).ToArray() : [],
            AwaitingReply = Pending(false),
            Progress = progress,
            PlayableChapters = book.Characters.Any(person => person.Id == observer)
                ? published.Coverage(observer).Count : 0
        };
    }
}
