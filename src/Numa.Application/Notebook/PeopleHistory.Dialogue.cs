namespace Numa.Web.Services;

public sealed partial class PeopleHistory
{
    public sealed record DialogueLine(string Speaker, string Words, int Block)
    {
        public bool IsQuestion => VisitDialogue.Question(Words);
    }

    public sealed record SharedPassage(Encounter Visit, int VoiceCount, IReadOnlyList<DialogueLine> PersonLines,
        IReadOnlyList<DialogueLine> OtherLines)
    {
        public bool PersonFirst => PersonLines[0].Block < OtherLines[0].Block;
        public int PersonQuestions { get; } = PersonLines.Count(l => l.IsQuestion);
        public int OtherQuestions { get; } = OtherLines.Count(l => l.IsQuestion);

        // The two matches must come from the same stretch of dialogue. A match
        // never implies that one person was addressing or answering the other.
        public DialogueMatch? Match(string byPerson, string byOther, bool personAsked = false, bool otherAsked = false)
        {
            static DialogueLine? FindLine(IReadOnlyList<DialogueLine> lines, string term, bool asked)
            {
                if (string.IsNullOrWhiteSpace(term))
                    return asked ? lines.FirstOrDefault(l => l.IsQuestion) : lines[0];
                return lines.FirstOrDefault(l => PassageSearch.ContainsLabel(l.Words, term));
            }

            // A word filter may select a different line in the same passage.
            if (personAsked && PersonQuestions == 0 || otherAsked && OtherQuestions == 0 ||
                FindLine(PersonLines, byPerson, personAsked) is not { } mine ||
                FindLine(OtherLines, byOther, otherAsked) is not { } other)
                return null;
            return mine.Block < other.Block ? new(this, mine, other) : new(this, other, mine);
        }
    }

    public sealed record DialogueMatch(SharedPassage Passage, DialogueLine Earlier, DialogueLine Later);
    public sealed record SharedVoice(string Name, int Visits, IReadOnlyList<SharedPassage> Passages);

    // Work only from the loaded voices. A known contact can have a sighting in
    // an older turn whose dialogue the reader has not chosen to load yet.
    public IReadOnlyList<SharedVoice> SharedVoices(string name)
    {
        if (Find(name) is not { } person) return [];
        var shared = new Dictionary<string, List<SharedPassage>>(StringComparer.Ordinal);
        foreach (var voice in person.Voices.DistinctBy(v => (v.Turn, v.Source.Turn)))
        {
            var visit = new Encounter(voice.Turn, voice.Source);
            var blocks = Passage(name, visit);
            var lines = new Dictionary<string, List<DialogueLine>>(StringComparer.Ordinal);
            var adjacent = new HashSet<string>(StringComparer.Ordinal);
            DialogueLine? previous = null;

            void Finish()
            {
                foreach (var other in adjacent)
                {
                    if (!shared.TryGetValue(other, out var results)) shared.Add(other, results = []);
                    results.Add(new(visit, lines.Count, lines[name], lines[other]));
                }
                lines.Clear();
                adjacent.Clear();
                previous = null;
            }

            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (previous != null && (VisitDialogue.BreaksExchange(block) ||
                    i - previous.Block > VisitDialogue.NearbyBlocks)) Finish();
                if (VisitDialogue.Speaker(block) is not { } speaker) continue;
                if (previous != null && previous.Speaker != speaker)
                {
                    if (speaker == name) adjacent.Add(previous.Speaker);
                    if (previous.Speaker == name) adjacent.Add(speaker);
                }
                if (!lines.TryGetValue(speaker, out var spoken)) lines.Add(speaker, spoken = []);
                previous = new(speaker, VisitDialogue.Words(block), i);
                spoken.Add(previous);
            }
            Finish();
        }
        return shared.Select(pair => new SharedVoice(pair.Key,
                pair.Value.Select(p => p.Visit.Source.Turn).Distinct().Count(),
                pair.Value.OrderByDescending(p => p.Visit.Turn).ThenByDescending(p => p.Visit.Source.Turn)
                    .ThenByDescending(p => p.PersonLines[0].Block).ToArray()))
            .OrderByDescending(v => v.Visits).ThenByDescending(v => v.Passages.Count)
            .ThenBy(v => v.Name, StringComparer.Ordinal).ToArray();
    }
}
