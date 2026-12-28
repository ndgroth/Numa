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
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public WholeBookReview? WholeBook { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ConnectionStudy? Connections { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public InfluenceStudy? Influence { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public OutlookStudy? Outlook { get; init; }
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
    internal int? RejectAbove { get; init; }
    internal Func<JsonElement,int?>? UniqueId { get; init; }

    public override List<T?> Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Supply an array of records.");
        var result = new List<T?>();
        Dictionary<int,int>? positions = UniqueId == null ? null : [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (result.Count == RejectAbove)
            {
                // Consume an oversized list without saving its contents or
                // turning a completed review into a retryable parse error.
                do { reader.Skip(); } while (reader.Read() && reader.TokenType != JsonTokenType.EndArray);
                return [];
            }
            if (result.Count >= 32) throw new JsonException("Too many literary records.");
            var row = JsonElement.ParseValue(ref reader);
            try
            {
                // Reserve the id before parsing the rest of the verdict.
                // A malformed duplicate still invalidates its counterpart.
                if (UniqueId?.Invoke(row) is int id && positions != null && !positions.TryAdd(id,result.Count))
                {
                    result[positions[id]]=null;
                    result.Add(null);
                    continue;
                }
                result.Add(row.Deserialize<T>(options));
            }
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
    internal static readonly string[] Bases = ["source","inference","hypothesis","proposal"];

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

    internal const string ObserverInstructions = ReadingTask + "\n" + """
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

    internal const string Instructions = """
        NUMA_LITERARY_READING_V1. Return BOTH people and observations in one JSON object.
        Read every numbered paragraph. Keep the cast roles and introductions public and neutral.
        Each cast quote must include that person's exact name. Record hidden motives only in
        observations. Keep up to 12 significant moments across the passage, including brief
        answers, changes of mind, withheld information, quiet routines, loyalties, evidence,
        access, costs, physical custody, places and deadlines. Separate triggers from responses.

        For EACH observation first identify WHO is acting, speaking, thinking or perceiving.
        Put that exact name in observer. Include that name AND the other participants in people.
        For speech, pretense and concealment the speaker is the observer. For hearing a report
        the listener is the observer. For suspicions and guesses about what someone else knows,
        name the person guessing. A stated doubt is source evidence of doubt. Use null only for
        an impersonal event or genuinely uncertain attribution. Presence alone implies no belief.
        Never invent an experience. Use at most four distinct names copied from these paragraphs.

        For a short exchange quote the WHOLE sentence (up to 240 characters). Keep the names,
        the subject and words showing intent together. For longer passages copy a distinctive,
        continuous, verbatim phrase from one paragraph. Write the summary in the source language
        in at most 240 characters. Use basis source for what is shown, including a claim as a
        claim, inference for a supported reading, hypothesis for ambiguity, proposal for a
        possible interaction. Importance 3 is pivotal, 2 recurring, 1 local.
        Allowed kinds are event, choice, promise, clue, revelation, belief, motive, relationship,
        routine, constraint, place, object, institution. Use choice for deliberate deception,
        event for hearing a report, belief for accepting or doubting it, relationship for trust.

        Shape of an observation for a statement to another person, using placeholders:
        {"paragraph":1,"quote":"exact sentence","kind":"event","basis":"source",
        "summary":"what was said","people":["speaker name","listener name"],
        "observer":"speaker name","importance":2}
        Return an empty observations array if no significant moments are supported.
        """;

    // A shifted paragraph ordinal is recoverable only when one exact quote
    // in the supplied window determines the correction without guessing.
    internal static int Locate(ReadingWindow window,int number,string? quote,out string exact)
    {
        exact = quote ?? "";
        if (!StudioSource.Short(quote,240)) return -1;
        if (number >= 1 && number <= window.Paragraphs.Count)
        {
            var text = window.Paragraphs[number-1].Text;
            if (text.Contains(exact,StringComparison.Ordinal)) return number-1;
            // Some readers straighten quotation marks. Compare only within
            // the numbered paragraph and return its original source slice.
            if (exact.IndexOfAny(['"','\'','“','”','’','‘']) >= 0)
            {
                static string Straight(string s) => s.Replace('“','"').Replace('”','"').Replace('’','\'').Replace('‘','\'');
                var paragraph = Straight(text);
                var words = Straight(exact);
                int start = paragraph.IndexOf(words,StringComparison.Ordinal);
                if (start >= 0 && start == paragraph.LastIndexOf(words,StringComparison.Ordinal))
                {
                    exact = text.Substring(start,words.Length);
                    return number-1;
                }
            }
        }
        var index = -1;
        for (var i = 0; i < window.Paragraphs.Count; i++)
        {
            if (!window.Paragraphs[i].Text.Contains(quote!,StringComparison.Ordinal)) continue;
            if (index >= 0) return -1;
            index = i;
        }
        return index;
    }

    // A model can insert spaces inside a name. Only a single matching
    // cast spelling present verbatim in the already located quote can
    // resolve this. Never change a quote, invent an observer or merge names.
    private static Note RebindNames(ReadingWindow window,Note note,IReadOnlyList<CastSighting> people)
    {
        if (note.People is not { Count: > 0 and <= 4 }) return note;
        var result = note;
        foreach (var name in note.People)
        {
            if (name is not { Length: >= 3 and <= 120 } || !name.Contains(' ') ||
                window.Paragraphs.Any(p => p.Text.Contains(name,StringComparison.Ordinal))) continue;
            var spelling = name.Replace(" ","",StringComparison.Ordinal);
            var matches = people.Where(p => p?.Name is { Length: > 0 and <= 120 } &&
                    p.Name.Replace(" ","",StringComparison.Ordinal) == spelling &&
                    note.Quote.Contains(p.Name,StringComparison.Ordinal) &&
                    BookProjectImporter.ContainsPhrase(note.Quote,p.Name))
                .Select(p => p.Name).Distinct().ToArray();
            if (matches is not [var exact]) continue;
            result = result with { Observer=result.Observer == name ? exact : result.Observer,
                People=result.People.Select(n => n == name ? exact : n).ToArray() };
        }
        return result;
    }

    internal static IReadOnlyList<LiteraryObservation> Bind(ReadingWindow window,IReadOnlyList<Note?>? notes,
        IReadOnlyList<CastSighting>? people=null)
    {
        if (notes is null || notes.Count > WindowLimit * 2)
            throw new InvalidDataException("Return up to twelve observations per passage.");
        var result = new List<LiteraryObservation>(notes.Count);
        foreach (var raw in notes)
        {
            if (raw == null) continue;
            var index = Locate(window,raw.Paragraph,raw.Quote,out var exact);
            if (index < 0) continue;
            var note = raw.Quote == exact ? raw : raw with { Quote=exact };
            if (people != null) note = RebindNames(window,note,people);
            var observation = new LiteraryObservation(window.Chapter, new(window.Paragraphs[index].Id, note.Quote),
                note.Kind, note.Basis, note.Summary, note.People, note.Observer, note.Importance);
            if (!Valid(observation) || note.People.Any(name => !window.Paragraphs.Any(p => p.Text.Contains(name, StringComparison.Ordinal))))
                continue;
            result.Add(observation);
        }
        if (result.Count == 0 && notes.Count > 0)
        {
            if (notes.Any(n => n != null && !LiteraryCue.SupportedKind(n.Kind)))
                throw new InvalidDataException($"Every observation needs one of these kinds only: {string.Join(", ",LiteraryCue.Kinds)}.");
            if (notes.Any(UnknownObserver))
                throw new InvalidDataException("In each observation observer must be an exact name in that observation's people array. " +
                    "Use the person doing or thinking the action, even in third-person narration. For a belief, name the believer. " +
                    "For uncertain attribution use null.");
            if (notes.Any(n => n?.People?.Any(name => name != null &&
                !window.Paragraphs.Any(p => p.Text.Contains(name,StringComparison.Ordinal))) == true))
                throw new InvalidDataException("Copy names exactly from the paragraph, including spaces within each name. " +
                    "Never split or join words. Check every name in people and observer against the original text.");
            throw new InvalidDataException("Cite a short exact phrase in its numbered paragraph and only names present in the passage.");
        }
        // A modest overrun needs no second full-text request. The importer
        // counts every dropped observation against the original response.
        return result.Count <= WindowLimit ? result :
            result.OrderByDescending(o=>o.Importance).Take(WindowLimit).ToArray();
    }

    internal static bool UnknownObserver(Note? note) =>
        note is { Observer:{ } observer, People:{ } people } && !people.Contains(observer,StringComparer.Ordinal);

    private static bool Valid(LiteraryObservation observation) =>
        observation is { Importance: >= 1 and <= 3, People.Count: <= 4 } && Bases.Contains(observation.Basis) &&
        LiteraryCue.SupportedKind(observation.Kind) &&
        StudioSource.Short(observation.Summary, 240) && observation.People.All(name => StudioSource.Short(name, 120)) &&
        observation.People.Distinct(StringComparer.Ordinal).Count() == observation.People.Count &&
        (observation.Observer is null || observation.People.Contains(observation.Observer, StringComparer.Ordinal));

    internal static List<string> Problems(LiteraryReading? reading, ImportedBook source)
    {
        if (reading is null) return [];
        if (reading.Connections is {} study && !NarrativeConnections.Valid(study,source))
            return ["Recheck narrative connections against the original passages."];
        if (reading.WholeBook is { } wholeBook && !WholeBookAnalysis.Valid(wholeBook,source))
            return ["Check the whole-book review against the imported paragraphs and rebuild the analysis."];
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
        if (reading.WholeBook?.Hierarchy?.Matches(reading.Observations)==false)
            return ["The chapter map no longer matches the original literary observations."];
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
