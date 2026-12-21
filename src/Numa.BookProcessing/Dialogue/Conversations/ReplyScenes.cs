using Numa.Core;

namespace Numa.BookStudio;

public sealed record ApprovedReply(string Id, string Fingerprint, string Label, string Words)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReplyConsequences? Consequences { get; init; }
}

internal static class ReplyScenes
{
    internal const string OriginalLabel = "Use the original reply";

    internal static StudioDraft Approve(StudioDraft draft, ReplyOpportunity place, string label, string words,
        ReplyConsequences? consequences = null)
    {
        var saved = new ApprovedReply(place.Id, place.Fingerprint, label.Trim(), words.Trim())
            { Consequences = consequences ?? new() };
        Validate(place, saved, draft.Calendar);
        return draft with { ApprovedReplies = [.. (draft.ApprovedReplies ?? []).Where(r => r.Id != place.Id), saved] };
    }

    internal static StudioDraft Withdraw(StudioDraft draft, string id)
    {
        var remaining = (draft.ApprovedReplies ?? []).Where(r => r.Id != id).ToList();
        if (remaining.Count == (draft.ApprovedReplies?.Count ?? 0))
            throw new InvalidDataException("This reply is no longer approved.");
        return draft with { ApprovedReplies = remaining.Count == 0 ? null : remaining };
    }

    internal static string Quoted(ReplyOpportunity place, string words) =>
        place.Original[0] + words + place.Original[^1];

    private static void Validate(ReplyOpportunity place, ApprovedReply saved, StoryCalendar? calendar)
    {
        static bool Plain(string text, int length) => StudioSource.Short(text, length) &&
            text == text.Trim() && !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);
        if (saved.Fingerprint != place.Fingerprint)
            throw new InvalidDataException("The manuscript or speakers changed. Review the reply again.");
        if (!Plain(saved.Label, 80) || StudioSource.Key(saved.Label) == StudioSource.Key(OriginalLabel) ||
            StudioSource.Key(saved.Label) == StudioSource.Key(place.Original))
            throw new InvalidDataException("Give the alternative a distinct action label of up to 80 characters.");
        if (!Plain(saved.Words, 300) || !SpeechAttribution.IsQuotedLine(Quoted(place, saved.Words)) ||
            SpeechAttribution.QuotationRanges(saved.Words).Any() ||
            StudioSource.Key(saved.Words) == StudioSource.Key(place.Original))
            throw new InvalidDataException("Write a different spoken line of up to 300 characters without quotation marks.");
        if (saved.Consequences?.Problem(place.Original[1..^1], saved.Words, calendar) is { } problem)
            throw new InvalidDataException(problem);
    }

    // Re-resolve every approval from the current manuscript. Stored form data never
    // supplies a chapter, character, source offset or original quotation.
    internal static void Bind(BookEdition book, StudioDraft draft, ImportedBook source, CommunicationTimeline? communication)
    {
        if (draft.ApprovedReplies is not { Count: > 0 } saved)
        {
            if (draft.SpeakerReviews is { Count: > 0 }) new SpeakerReview(draft, source).Resolve();
            return;
        }
        if (saved.Any(s => s == null || string.IsNullOrWhiteSpace(s.Id)) ||
            saved.DistinctBy(s => s.Id).Count() != saved.Count)
            throw new InvalidDataException("Each manuscript answer can have only one approved reply scene.");
        var pending = saved.ToDictionary(s => s.Id);
        var chapters = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending)
            .ToDictionary(s => s.Chapter);
        var cast = draft.Cast.ToDictionary(c => c.Id);
        foreach (var row in new ManuscriptDialogue(draft, source).Scan())
        {
            if (row.Reply.Opportunity is not { } place || !pending.Remove(place.Id, out var answer)) continue;
            Validate(place, answer, draft.Calendar);
            if (!chapters.TryGetValue(place.Chapter, out var chapter) || chapter.Interventions.Count >= 64)
                throw new InvalidDataException($"Chapter {place.Chapter} needs an available manuscript intervention.");
            if (row.Pair.Opening.Cue == SpeakerCue.Reviewed)
            {
                Attribute(chapter, cast[place.Speaker], place.OpeningStart, place.Opening.Length);
                Attribute(chapter, cast[place.Respondent], place.Start, place.Original.Length);
            }
            Add(book, chapter, place, answer, cast[place.Speaker], cast[place.Respondent],
                answer.Consequences == null ? null : communication?.AtExchange(row.Pair));
            if (pending.Count == 0) return;
        }
        throw new InvalidDataException("A reply no longer matches an eligible exchange. Review the manuscript dialogue.");
    }

    // The complete-book route and the optional exchange use the same voices.
    // SourceSpeech preserves these exact ranges during any subsequent analysis.
    private static void Attribute(Scene chapter, CastProfile person, int start, int length)
    {
        if (chapter.Speakers.All(s => s.Id != person.Id))
            chapter.Speakers.Add(new(person.Id, person.Name));
        if (chapter.Speech.Any(s => s.Start == start && s.Length == length && s.CharacterId == person.Id)) return;
        if (chapter.Speech.Any(s => s.Start < start + length && start < s.Start + s.Length))
            throw new InvalidDataException($"A voice already covers this passage in chapter {chapter.Chapter}.");
        chapter.Speech.Add(new(start, length, person.Id));
        chapter.Speech.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    private static void Add(BookEdition book, Scene chapter, ReplyOpportunity place, ApprovedReply answer,
        CastProfile speaker, CastProfile respondent, Dictionary<string, CommunicationProfile>? communication)
    {
        var id = "role." + place.Id;
        StoryAction Line(string key, string label, string quote)
        {
            var fact = id + "." + key;
            book.Facts.Add(new() { Id = fact, Kind = "event", Label = $"{respondent.Name} replied {quote}",
                KnownTo = [respondent.Id] });
            return new() { Id = fact, To = chapter.Id, Label = label, Passage = quote, Add = [fact],
                Speech = [new(0, quote.Length, respondent.Id)] };
        }
        var original = Line("original", OriginalLabel, place.Original);
        var alternate = Line("alternate", answer.Label, Quoted(place, answer.Words));
        var entry = new StoryAction { Id = "enter-" + id, To = id, Label = $"Reply as {respondent.Name}",
            Passage = $"The viewpoint shifts to {respondent.Name}.", Forbids = [original.Id, alternate.Id] };
        chapter.Actions.Add(entry);
        chapter.Interventions.Add(new(place.ParagraphId, place.Cut, entry.Id, place.AfterQuote));
        book.Scenes.Add(new()
        {
            Id = id, Title = entry.Label, Chapter = chapter.Chapter, Location = chapter.Location, PlaceId = chapter.PlaceId,
            ViewpointId = respondent.Id, ViewpointName = respondent.Name, Passage = place.Opening,
            Communication = communication,
            People = [new() { Id = speaker.Id, Name = speaker.Name, SubjectName = respondent.Name }],
            Speech = [new(0, place.Opening.Length, speaker.Id)], Actions = [original, alternate],
            SourceEntryOffset = place.Cut, ReplyReturn = new(chapter.Id, entry.Id, place.OpeningStart, place.Start, place.End)
                { Consequences = answer.Consequences }
        });
    }
}
