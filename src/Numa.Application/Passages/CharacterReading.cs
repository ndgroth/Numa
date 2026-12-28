using Numa.Core;

namespace Numa.Web.Services;

public static class CharacterReading
{
    // A prepared choice can have a reviewed AI prefix. Its destination is
    // still the edition's own passage, verified separately before display.
    internal static bool CanLinkChapter(Moment moment) =>
        moment.Source == "authored" || moment is { Source: "ai", Request: null, Detour: null };

    // Keep an appended line relative to the actual arrival. Historical
    // journal windows have the moment's receipts even when earlier turns
    // and their social history have already fallen outside the window.
    internal static SpokenSpan? ArrivalSpeech(BookEdition book, Scene origin, Scene role, Turn? turn,
        Moment moment, out int opening)
    {
        opening = 0;
        if (moment is not { Source: "authored", GeneratedSpeech: [.., var span], CharacterMemories: { } memories,
                Narration: null, SourceOffset: null, ArrivalIndex: null, ChangedClaims: not { Count: > 0 }, Detour: null } ||
            turn == null || turn.SceneId != role.Id || turn.FromSceneId != origin.Id || origin.Id == role.Id ||
            origin.ViewpointId != role.ViewpointId || moment.ViewpointId != role.ViewpointId ||
            origin.HistoryScope != role.HistoryScope || role.ViewpointId == "source-narrator" ||
            origin.Actions.Find(a => a.Id == turn.ActionId) is not { } link ||
            !ReadingControls.Continue(link) || !PersonalSignal.Performed(origin, link, turn) ||
            PovChoices.ChapterOpening(book, role) != null) return null;

        var text = moment.Text;
        if (text.StartsWith(turn.Passage + "\n\n", StringComparison.Ordinal))
            opening = turn.Passage.Length + 2;
        if (!text.AsSpan(opening).StartsWith(role.Passage, StringComparison.Ordinal) ||
            span.Start < opening + role.Passage.Length + 2 || span.Length < 3 || span.Start != text.Length - span.Length ||
            !text.AsSpan(span.Start - 2, 2).SequenceEqual("\n\n") || !SpeechAttribution.IsQuotedLine(text[span.Start..]) ||
            !role.People.Exists(p => p.Id == span.CharacterId && p.CanConverse)) return null;

        // A quotation alone cannot name a speaker. Check both direct
        // receipts against the exact saved words and delivery revision.
        string words = text.Substring(span.Start + 1, span.Length - 2);
        return ExchangeReceipt.DirectDelivery(memories, turn.Revision, role.Id, turn.Minute,
            span.CharacterId, role.ViewpointId, words) ? span with { Start = span.Start - opening } : null;
    }

    // Keep authored alternate scenes and changed timelines intact. Expand only
    // a verbatim focus excerpt, when entering it on the published route.
    public static Moment Open(PublishedBook edition, Reading state, Moment moment, StoryAction? action = null)
    {
        var role = edition.Scene(moment.SceneId);
        // Strip only a legacy navigation receipt. A standalone character scene
        // may have no linked chapter, but the control is still not its prose.
        if (action is { Passage: "The moment passes." or "The account continues." } && ReadingControls.Continue(action) &&
            moment.Source == "authored" && moment.Text.StartsWith(action.Passage + "\n\n", StringComparison.Ordinal))
        {
            int cut = action.Passage.Length + 2;
            var speech = moment.GeneratedSpeech;
            if (speech is { Count: > 0 } && state.Turns.LastOrDefault() is { } turn &&
                edition.Book.FindScene(turn.FromSceneId) is { } origin &&
                ArrivalSpeech(edition.Book, origin, role, turn, moment, out _) != null)
                speech = speech.Where(s => s.Start >= cut).Select(s => s with { Start = s.Start - cut }).ToList();
            moment = moment with { Text = moment.Text[cut..], GeneratedSpeech = speech };
        }
        if (role.ViewpointId == "source-narrator" || state.Environment is not null || state.Branch is not null ||
            moment.ArrivalIndex is not null || moment.ChangedClaims is { Count: > 0 } ||
            !CanLinkChapter(moment) || moment.Request is not null || moment.SourceOffset is not null ||
            !moment.Text.EndsWith(role.Passage, StringComparison.Ordinal)) return moment;

        var prefix = moment.Text[..^role.Passage.Length];
        if (moment.Source == "ai" && (action is null || prefix.Length == 0)) return moment;
        if (action is not null)
        {
            var origin = edition.Scene(state.Turns[^1].FromSceneId);
            if (origin.Id == role.Id) return moment;
            if (origin.ViewpointId != role.ViewpointId)
            {
                if (!PovChoices.IsPicker(edition.Book, origin) && !action.Id.StartsWith("enter-", StringComparison.Ordinal) &&
                    !action.Id.StartsWith("at-role.chapter.", StringComparison.Ordinal))
                    return moment;
                prefix = "";
            }
        }

        if (PovChoices.ChapterOpening(edition.Book, role) is not { } entry ||
            SceneContinuity.ChangedClaims(entry.Chapter, state) is { Count: > 0 }) return moment;
        var (chapter, start, end) = entry;
        return moment with
        {
            Text = prefix + chapter.Passage[start..end],
            Narration = new(chapter.Id, prefix.Length),
            SourceOffset = start,
            Image = moment.Image ?? PassageLayout.ChapterIllustration(role, chapter, start, end, state)
        };
    }
}
