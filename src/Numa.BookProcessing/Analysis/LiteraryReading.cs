using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

// Source names here are evidence, not resolved character IDs. Even a source observation
// describes what the passage establishes, which may be a lie told by a character.
public sealed record LiteraryObservation(int Chapter, StudioEvidence Evidence, string Kind, string Basis,
    string Summary, IReadOnlyList<string> People, string? Observer, int Importance);

public sealed record DevelopmentReview(string? ThreadId, string Decision, string Reason,
    StudioEvidence Earlier, StudioEvidence Later, string Relation, string Interpretation)
{
    // Interpretation and Reason are editorial. Only a separate, independently
    // approved text may travel with the later of two public citations.
    [JsonConverter(typeof(OptionalBehavior)), JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorReading? Behavior { get; init; }

    internal DevelopmentReview CheckBehavior(IEnumerable<string> privateNotes)
    {
        if (Behavior is not { } reading) return this;
        if (Decision is not ("accept" or "arc") || !reading.SupportedBy(Earlier.Quote,Later.Quote))
            return this with { Behavior=null };

        var explanation = StudioSource.Key(reading.Explanation);
        var alternative = reading.Alternative == null ? null : StudioSource.Key(reading.Alternative);
        foreach (var note in privateNotes.Prepend(Reason).Prepend(Interpretation))
        {
            var key = StudioSource.Key(note);
            if (Copied(explanation,key) || alternative != null && Copied(alternative,key))
                return this with { Behavior=null };
        }
        return this;

        static bool Copied(string text,string note) => text == note ||
            note.Length >= 12 && text.Contains(note,StringComparison.Ordinal) ||
            text.Length >= 8 && note.Contains(text,StringComparison.Ordinal);
    }
}

// Drop a malformed optional explanation in a proposal or a draft without
// changing the underlying link, its position or the paid request count.
internal sealed class OptionalBehavior : JsonConverter<BehaviorReading>
{
    public override BehaviorReading? Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        var element = JsonElement.ParseValue(ref reader);
        try { return element.Deserialize<BehaviorReading>(StudioModelCalls.Options); }
        catch (JsonException) { return null; }
    }

    public override void Write(Utf8JsonWriter writer,BehaviorReading value,JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer,value,options);
}

public sealed record LiteraryReading(int Version, string SourceHash, int Windows, int ReviewedWindows,
    long Characters, IReadOnlyList<LiteraryObservation> Observations)
{
    public IReadOnlyList<DevelopmentReview> Reviews { get; init; } = [];
    public int OmittedThreads { get; init; }
    public int RejectedObservations { get; init; }
    public int EmptyWindows { get; init; }
    public int UnverifiedGroups { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int PartialGroups { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int RejectedLinks { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReadingAssessment? Assessment { get; init; }
    public IReadOnlyList<LiteraryObservation> Comparisons { get; init; } = [];
}

// A malformed row is not a malformed envelope. Preserve its slot as null so
// checkpoints record the rejection without storing an invalid interpretation.
internal sealed class LiteraryRows<T> : JsonConverter<List<T?>> where T : class
{
    public override List<T?> Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Supply an array of records.");
        var result = new List<T?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (result.Count >= 32) throw new JsonException("Too many literary records.");
            var row = JsonElement.ParseValue(ref reader);
            try { result.Add(row.Deserialize<T>(options)); }
            catch (JsonException) { result.Add(null); }
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer,List<T?> value,JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer,value,options);
}

internal static partial class LiteraryAnalysis
{
    internal const int Version = 1;
    internal const int WindowLimit = 12;
    internal const int ReviewLimit = 512;

    internal sealed record Note(int Paragraph, string Quote, string Kind, string Basis, string Summary,
        IReadOnlyList<string> People, string? Observer, int Importance);
    internal sealed record WindowReport(List<CastSighting> People,
        [property:JsonConverter(typeof(LiteraryRows<Note>))] List<Note?> Observations);

    private const string ReadingTask = """
        NUMA_LITERARY_READING_V1. Also read EVERY numbered passage for changes and potential consequences,
        including brief dialogue, ambiguous corrections, withheld answers, repeated gestures and quiet routines.
        In the same object add a required "observations" array with at most 12 significant moments:
        {"paragraph":1,"quote":"short exact text","kind":"clue","basis":"source",
         "summary":"what changed here","people":["exact local name"],"observer":null,"importance":3}.
        Include a representative range across the passage. Keep distinct triggers and responses separate.
        Prioritize setup/payoff, evolving motives, loyalties, evidence of what each individual knows or only
        suspects, testimony, promises, access, customs, costs, physical custody, places and deadlines.
        Use one kind: event, choice, promise, clue, revelation, belief, motive, relationship, routine,
        constraint, place, object, institution. Use importance 3 for a pivotal change or clue, 2 for
        a recurring detail or constraint, 1 for local texture. Copy a short distinctive unmodified phrase
        of 4 to 12 words verbatim from that paragraph, without surrounding punctuation or ellipses.
        Use the source language for a summary of up to 240 characters.
        Basis is source for a directly depicted observation (describe a claim as a claim), inference for
        a supported reading, hypothesis for an ambiguous explanation, proposal for a potential interaction.
        Never assume an invented response happened. For people copy up to four distinct names found in
        """;

    // Keep the original instruction byte-for-byte for already reviewed windows.
    internal const string PreviousInstructions = ReadingTask + "\n" + """
        these paragraphs or use []. Observer is one of those names only if a specific person perceives,
        believes or learns this here, otherwise null. Never assume everyone present knows.
        The observations are private and separate from the public introductions. An empty array is valid
        when no such moment is evidenced. Always include both arrays, even if nobody is named.
        """;

    internal const string Instructions = ReadingTask + "\n" + """
        these paragraphs or use []. Set observer to the exact name from people whose experience
        the quote depicts. For a discovery, suspicion, belief, plan, deliberate pretense, concealment,
        or retraction, name the person doing or thinking it. For a guess about another person's
        knowledge, name the person guessing. A stated doubt is source evidence of doubt.
        For a disclosure the speaker is the observer. For hearing a report the listener is the
        observer. Include the other person's exact name in people when supported. Cite separate
        words for separate experiences. Never infer hearing, agreement or knowledge from presence.
        Include the act or thought and its subject together in the exact quote whenever possible.
        Leave observer null for uncertain attribution and general events. Keep observations private
        and separate from public introductions. Always include both arrays, even if empty.
        """;

    // A shifted paragraph ordinal is recoverable only when one exact quote
    // in the supplied window determines the correction without guessing.
    internal static int Locate(ReadingWindow window, int number, string? quote)
    {
        if (!StudioSource.Short(quote,240)) return -1;
        if (number >= 1 && number <= window.Paragraphs.Count &&
            window.Paragraphs[number-1].Text.Contains(quote!,StringComparison.Ordinal)) return number-1;
        var index = -1;
        for (var i = 0; i < window.Paragraphs.Count; i++)
        {
            if (!window.Paragraphs[i].Text.Contains(quote!,StringComparison.Ordinal)) continue;
            if (index >= 0) return -1;
            index = i;
        }
        return index;
    }

    internal static IReadOnlyList<LiteraryObservation> Bind(ReadingWindow window, IReadOnlyList<Note?>? notes)
    {
        if (notes is null || notes.Count > WindowLimit * 2)
            throw new InvalidDataException("Return up to twelve observations per passage.");
        var result = new List<LiteraryObservation>(notes.Count);
        foreach (var note in notes)
        {
            if (note == null) continue;
            var index = Locate(window,note.Paragraph,note.Quote);
            if (index < 0) continue;
            var observation = new LiteraryObservation(window.Chapter, new(window.Paragraphs[index].Id, note.Quote),
                note.Kind, note.Basis, note.Summary, note.People, note.Observer, note.Importance);
            if (!Valid(observation) || note.People.Any(name => !window.Paragraphs.Any(p => p.Text.Contains(name, StringComparison.Ordinal))))
                continue;
            result.Add(observation);
        }
        if (result.Count == 0 && notes.Count > 0)
            throw new InvalidDataException("Cite a short exact phrase in its numbered paragraph and only names present in the passage.");
        // A modest overrun needs no second full-text request. The importer
        // counts every dropped observation against the original response.
        return result.Count <= WindowLimit ? result :
            result.OrderByDescending(o=>o.Importance).Take(WindowLimit).ToArray();
    }

    private static bool Valid(LiteraryObservation observation) =>
        observation is { Importance: >= 1 and <= 3, People.Count: <= 4,
            Basis: "source" or "inference" or "hypothesis" or "proposal" } &&
        LiteraryCue.SupportedKind(observation.Kind) &&
        StudioSource.Short(observation.Summary, 240) && observation.People.All(name => StudioSource.Short(name, 120)) &&
        observation.People.Distinct(StringComparer.Ordinal).Count() == observation.People.Count &&
        (observation.Observer is null || observation.People.Contains(observation.Observer, StringComparer.Ordinal));

    internal static List<string> Problems(LiteraryReading? reading, ImportedBook source)
    {
        if (reading is null) return [];
        if (reading.Version != Version || reading.SourceHash != source.Sha256 ||
            reading.Windows < 1 || reading.ReviewedWindows != reading.Windows || reading.Observations is null ||
            reading.RejectedObservations < 0 || reading.UnverifiedGroups < 0 || reading.EmptyWindows < 0 || reading.EmptyWindows > reading.Windows ||
            reading.PartialGroups < 0 || reading.RejectedLinks < reading.PartialGroups ||
            reading.Observations.Count > (long)reading.Windows * WindowLimit || reading.OmittedThreads < 0 ||
            reading.Reviews is not { Count: <= ReviewLimit } ||
            reading.Comparisons is not { Count: <= RecurringPassages.Limit*2 } || reading.Windows != StudioSource.Windows(source).Count())
            return ["The literary analysis is incomplete or belongs to a different source. Rebuild the manuscript."];
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs.Select(p => (c.Number, p.Id, p.Text)))
            .Select((p, index) => (p.Id, p.Number, p.Text, index)).ToDictionary(p => p.Id, StringComparer.Ordinal);
        if (reading.Characters != paragraphs.Values.Sum(p => (long)p.Text.Length))
            return ["The literary analysis no longer covers the full text."];
        var citations = new Dictionary<StudioEvidence, (int Order, int Offset)>();
        foreach (var item in reading.Observations.Concat(reading.Comparisons))
        {
            if (item?.Evidence?.ParagraphId is not { Length: > 0 } id || !Valid(item) ||
                !paragraphs.TryGetValue(id, out var p) || p.Number != item.Chapter ||
                !StudioSource.Short(item.Evidence.Quote, 240) || !p.Text.Contains(item.Evidence.Quote, StringComparison.Ordinal))
                return ["Check the source, attribution and quotation for each literary observation."];
            citations[item.Evidence] = (p.index, p.Text.IndexOf(item.Evidence.Quote, StringComparison.Ordinal));
        }
        var observed = reading.Observations.ToLookup(o=>o.Evidence);
        if (reading.Assessment is {} assessment)
        {
            bool Supports(ReadingInsight item, StudioEvidence at) => observed[at].Any(o=>
                o.Basis is "source" or "inference" || o.Basis=="hypothesis" && item.Basis=="hypothesis");
            if (!CloseReading.Valid(assessment,citations) || assessment.Findings.Any(f=>
                !Supports(f,f.Evidence) || f.Earlier!=null && !Supports(f,f.Earlier)) ||
                assessment.Findings.DistinctBy(f=>(f.Aspect,f.Evidence,f.Earlier)).Count()!=assessment.Findings.Count)
                return ["Check the literary perspectives, attribution and chronological evidence."];
        }
        var threadIds = new HashSet<string>(StringComparer.Ordinal);
        var retained = new HashSet<(StudioEvidence,StudioEvidence)>();
        foreach (var review in reading.Reviews)
        {
            if (review?.Earlier is null || review.Later is null ||
                !citations.TryGetValue(review.Earlier, out var earlier) || !citations.TryGetValue(review.Later, out var later) ||
                earlier.CompareTo(later) >= 0 || !Relation(review.Relation) || !StudioSource.Short(review.Interpretation, 320) ||
                !StudioSource.Short(review.Reason, 320) || review.Decision is not ("accept" or "withhold" or "omit" or "revise" or "arc" or "compare") ||
                (review.Decision is "accept" or "arc" ? !StudioSource.Short(review.ThreadId, 80) : review.ThreadId != null))
                return ["Check the chronology, decision and source evidence for each literary review."];
            if (review.Decision is "accept" or "arc" &&
                (!threadIds.Add(review.ThreadId!) || !retained.Add((review.Earlier,review.Later)) ||
                    review.Relation=="unresolved" || !observed[review.Earlier].Any(o=>o.Basis=="source") ||
                    !observed[review.Later].Any(o=>o.Basis=="source")))
                return ["A retained development needs two source observations and a unique reviewed connection."];
        }
        return [];
    }
}
