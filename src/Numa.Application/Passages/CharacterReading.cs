using Numa.Core;

namespace Numa.Web.Services;

public static class CharacterReading
{
    // A prepared choice can have a reviewed AI prefix. Its destination is
    // still the edition's own passage, verified separately before display.
    internal static bool CanLinkChapter(Moment moment) =>
        moment.Source == "authored" || moment is { Source: "ai", Request: null, Detour: null };

    // Keep authored alternate scenes and changed timelines intact. Expand only
    // a verbatim focus excerpt, when entering it on the published route.
    public static Moment Open(PublishedBook edition, Reading state, Moment moment, StoryAction? action = null)
    {
        var role = edition.Scene(moment.SceneId);
        // Strip only a legacy navigation receipt. A standalone character scene
        // may have no linked chapter, but the control is still not its prose.
        if (action is { Passage: "The moment passes." or "The account continues." } && ReadingControls.Continue(action) &&
            moment.Source == "authored" && moment.Text.StartsWith(action.Passage + "\n\n", StringComparison.Ordinal))
            moment = moment with { Text = moment.Text[(action.Passage.Length + 2)..] };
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
