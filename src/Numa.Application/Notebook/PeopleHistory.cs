namespace Numa.Web.Services;

// Keep only the public names and recorded visits of this viewpoint. A voice
// heard before arrival belongs to the previous place, but the recording and
// its media still belong to the turn containing the line.
public sealed partial class PeopleHistory
{
    public sealed record Encounter(int Turn, RecordedVisit Source);
    public sealed class Person
    {
        internal Person(string name) => Name = name;
        public string Name { get; }
        public string? Description { get; internal set; }
        public int ToAnswer { get; internal set; }
        public int AwaitingReply { get; internal set; }
        public int Commitments { get; internal set; }
        public (int Turn, string File)? Portrait { get; internal set; }
        public IReadOnlyList<Encounter> Encounters { get; internal set; } = [];
        internal HashSet<Encounter> Meetings { get; } = [];
        internal List<(int Turn, RecordedVisit Source, int Index, PassageBlock Line)> Voices { get; } = [];
    }

    private readonly ReadingView view;
    private readonly int segment, seenThrough;
    private readonly Dictionary<int, RecordedVisit> visits = [];
    private readonly Dictionary<string, Person> people = new(StringComparer.Ordinal);
    private readonly SortedSet<int> chapters = [];
    private readonly SortedSet<string> locations = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<RecordedVisit> itinerary = [];
    private int cursor;

    public IReadOnlyCollection<Person> People => people.Values;
    public IReadOnlyCollection<int> Chapters => chapters;
    public IReadOnlyCollection<string> Locations => locations;
    public bool HasOlder => cursor > 0;
    public int LoadedVisits => itinerary.Count - cursor;
    public Person? Find(string name) => people.GetValueOrDefault(name);

    public PeopleHistory(ReadingView view, int segment, int seenThrough)
    {
        this.view = view;
        this.segment = segment;
        this.seenThrough = seenThrough;
        if (view.Personas.Count != 0 || segment < 0 || segment >= Math.Max(1, view.SourceSegments.Count) ||
            view.SourceSegments.ElementAtOrDefault(segment)?.AfterParagraph != null ||
            view.Notes?.Value is not { } notes) return;

        itinerary = notes.Visits;
        foreach (var visit in itinerary)
            if ((uint)visit.Turn < (uint)view.History.Count) visits[visit.Turn] = visit;
        foreach (var contact in view.Contacts) Include(contact.Name);
        foreach (var portrait in view.Portraits) Include(portrait.Name);
        foreach (var known in notes.People)
        {
            var person = Include(known.Name);
            person.Description = known.Description;
            foreach (var turn in known.Encounters)
                if (visits.TryGetValue(turn, out var visit)) Record(person, new(turn, visit));
            UpdateEncounters(person);
        }
        foreach (var question in notes.ToAnswer)
            if (question.Person is { Length: > 0 } name) Include(name).ToAnswer++;
        foreach (var question in notes.AwaitingReply)
            if (question.Person is { Length: > 0 } name) Include(name).AwaitingReply++;
        foreach (var duty in notes.Outstanding)
            if (duty.Person is { Length: > 0 } name) Include(name).Commitments++;
        foreach (var agreement in notes.Agreements)
            if (agreement.Person is { Length: > 0 } name) Include(name);
        cursor = itinerary.Count;
        LoadOlder();
    }

    private Person Include(string name)
    {
        if (!people.TryGetValue(name, out var person)) people.Add(name, person = new(name));
        return person;
    }

    private bool Record(Person person, Encounter encounter)
    {
        if (!person.Meetings.Add(encounter)) return false;
        if (encounter.Source.Chapter > 0) chapters.Add(encounter.Source.Chapter);
        if (!string.IsNullOrWhiteSpace(encounter.Source.Location)) locations.Add(encounter.Source.Location);
        return true;
    }

    private static void UpdateEncounters(Person person) => person.Encounters = person.Meetings
        .OrderByDescending(e => e.Turn).ThenByDescending(e => e.Source.Turn).ToArray();

    public void LoadOlder()
    {
        var stop = Math.Max(0, cursor - 12);
        var changed = new HashSet<Person>();
        while (cursor > stop)
        {
            var turn = itinerary[--cursor].Turn;
            if (!visits.TryGetValue(turn, out var visit)) continue;
            var (blocks, arrival) = VisitDialogue.Read(view, turn, segment, seenThrough);
            var prior = visits.GetValueOrDefault(turn - 1);
            for (int i = blocks.Count - 1; i >= 0; i--)
            {
                var source = i < arrival ? prior : visit;
                if (source == null || VisitDialogue.Speaker(blocks[i]) is not { } speaker) continue;
                var person = Include(speaker);
                person.Voices.Add((turn, source, i < arrival ? i : i - arrival, blocks[i]));
                if (Record(person, new(turn, source))) changed.Add(person);
                if (blocks[i].Portrait is { Length: > 0 } file) person.Portrait ??= (turn, file);
            }
        }
        foreach (var person in changed) UpdateEncounters(person);
    }

    public IReadOnlyList<PassageBlock> Passage(string name, Encounter encounter)
    {
        if (Find(name)?.Meetings.Contains(encounter) != true) return [];
        var (blocks, arrival) = VisitDialogue.Read(view, encounter.Turn, segment, seenThrough);
        return AtPlace(blocks, arrival, encounter.Source.Turn == encounter.Turn);
    }

    private static IReadOnlyList<PassageBlock> AtPlace(IReadOnlyList<PassageBlock> blocks, int arrival, bool arrived)
    {
        if (arrival == 0) return blocks;
        return arrived ? blocks.Skip(arrival).ToArray() : blocks.Take(arrival).ToArray();
    }
}
