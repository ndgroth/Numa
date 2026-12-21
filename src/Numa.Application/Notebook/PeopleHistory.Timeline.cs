namespace Numa.Web.Services;

public sealed partial class PeopleHistory
{
    public enum InteractionKind { Dialogue, Relationship, OpenQuestion, Agreement, Correspondence }

    public sealed class Interaction
    {
        private readonly PeopleHistory history;
        public InteractionKind Kind { get; }
        public string Label { get; }
        public string Text { get; }
        public int Minute { get; }
        public int? Turn { get; }
        public RecordedVisit? Source { get; }
        private readonly int? block;

        internal Interaction(PeopleHistory history, InteractionKind kind, string label, string text,
            int minute, int? turn, RecordedVisit? source, int? block = null)
        {
            this.history = history;
            Kind = kind;
            Label = label;
            Text = text;
            Minute = minute;
            Turn = turn;
            Source = source;
            this.block = block;
        }

        public bool Matches(string query) => string.IsNullOrWhiteSpace(query) ||
            PassageSearch.ContainsLabel(Text, query) || PassageSearch.ContainsLabel(Label, query) ||
            Source != null && PassageSearch.ContainsLabel(Source.Location, query);

        // Loading earlier dialogue rebuilds the projection. Text alone is
        // insufficient when the same words occur twice in one conversation.
        internal bool SameRecord(Interaction other) => history == other.history &&
            Kind == other.Kind && Turn == other.Turn && Source == other.Source && block == other.block &&
            Minute == other.Minute && Label == other.Label && Text == other.Text;

        // A note identifies a turn, not necessarily a verbatim quotation.
        // For speech we know both the side of the arrival and the exact block.
        public (IReadOnlyList<PassageBlock> Blocks, int Focus) Context()
        {
            if (Turn is not int turn || Source == null) return ([], 0);
            var (blocks, arrival) = VisitDialogue.Read(history.view, turn, history.segment, history.seenThrough);
            if (block is int index)
                return (AtPlace(blocks, arrival, Source.Turn == turn), index);
            if (arrival > 0 && !history.visits.ContainsKey(turn - 1))
                blocks = AtPlace(blocks, arrival, true);
            for (var i = 0; i < blocks.Count; i++)
                if (blocks[i].Text.Contains(Text, StringComparison.Ordinal)) return (blocks, i);
            return (blocks, 0);
        }
    }

    // Use explicitly attributed records only. A mention of a name in someone
    // else's words is not evidence that the two people met.
    public IReadOnlyList<Interaction> Timeline(string name)
    {
        if (Find(name) is not { } person || view.Notes?.Value is not { } notes) return [];
        var records = new List<Interaction>();
        foreach (var (turn, source, index, line) in person.Voices.AsEnumerable().Reverse())
            records.Add(new(this, InteractionKind.Dialogue, "Spoken", VisitDialogue.Words(line),
                visits[turn].Minute, turn, source, index));

        void IncludeNotes(IReadOnlyList<ReadingNote> entries, InteractionKind kind, string label)
        {
            foreach (var note in entries.Reverse())
                if (note.Person == name && visits.TryGetValue(note.Turn, out var visit))
                    records.Add(new(this, kind, label, note.Text, visit.Minute, note.Turn, visit));
        }
        IncludeNotes(notes.Relationships, InteractionKind.Relationship, "Relationship");
        IncludeNotes(notes.ToAnswer, InteractionKind.OpenQuestion, "Waiting for your answer");
        IncludeNotes(notes.AwaitingReply, InteractionKind.OpenQuestion, "You asked");
        foreach (var letter in notes.VisibleMail(view, segment, seenThrough).Reverse())
            if (letter.Person == name && visits.TryGetValue(letter.Turn, out var visit))
                records.Add(new(this, InteractionKind.Correspondence, letter.Direction, letter.Text,
                    visit.Minute, letter.Turn, visit));
        foreach (var agreement in notes.Agreements.Where(a => a.Person == name))
            foreach (var step in agreement.Steps)
            {
                if (step.Minute > view.Minute || step.Revision > view.Revision) continue;
                var turn = view.History.Count - 1 - (view.Revision - step.Revision);
                var visit = turn is int t ? visits.GetValueOrDefault(t) : null;
                records.Add(new(this, InteractionKind.Agreement, "Agreement", step.Description,
                    step.Minute, visit?.Turn, visit));
            }
        return records.OrderBy(r => r.Minute).ThenBy(r => r.Turn).ToArray();
    }
}
