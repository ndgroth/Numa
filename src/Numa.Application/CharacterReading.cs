using Numa.Core;

namespace Numa.Web.Services;

public static class CharacterReading
{
    // Keep authored alternate scenes and changed timelines intact. Expand only
    // a verbatim focus excerpt, when entering it on the published route.
    public static Moment Open(PublishedBook edition, Reading state, Moment moment, StoryAction? action = null)
    {
        var role = edition.Scene(moment.SceneId);
        if (role.ViewpointId == "source-narrator" || state.Environment is not null || state.Branch is not null ||
            moment.ArrivalIndex is not null || moment.ChangedClaims is { Count: > 0 } ||
            moment.Source != "authored" || moment.Request is not null || moment.SourceOffset is not null ||
            !moment.Text.EndsWith(role.Passage, StringComparison.Ordinal)) return moment;

        var prefix = moment.Text[..^role.Passage.Length];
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
            else if (ReadingControls.Continue(action) && action.Passage == "The moment passes.") prefix = "";
        }

        if (PovChoices.ChapterOpening(edition.Book, role) is not { } entry ||
            SceneContinuity.ChangedClaims(entry.Chapter, state) is { Count: > 0 }) return moment;
        var (chapter, start, end) = entry;
        return moment with
        {
            Text = prefix + chapter.Passage[start..end],
            Narration = new(chapter.Id, prefix.Length),
            SourceOffset = start
        };
    }
}
