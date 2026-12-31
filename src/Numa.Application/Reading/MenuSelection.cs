using Numa.Core;

namespace Numa.Web.Services;

// A position request identifies an existing public option. This projection
// has no command authority. Confirmation still uses the normal turn path.
public sealed record MenuSelection(string Message, string? Label = null, ChoiceCard? Choice = null);

public sealed partial class ReaderLibrary
{
    public MenuSelection? ReviewMenuRequest(ReadingView view, string input, int segment,
        ActionBrowser? browser = null, IReadOnlyList<string>? answers = null, ChoicePage? page = null)
    {
        if (MenuReference.Parse(ReaderIntentions.Normalize(input.Trim())) is not { } reference) return null;
        if (view.Ended || view.Personas.Count != 0 || view.Snapshot is not { } row ||
            row.Revision != view.Revision || row.Save.State.Id != view.Id ||
            segment < 0 || segment >= Math.Max(1, view.SourceSegments.Count) ||
            browser != null && !browser.BelongsTo(view)) return new(reference.Missing);

        var book = catalog.For(row.Save).Book;
        var state = row.Save.State;
        var scene = book.FindScene(state.SceneId)?.At(state);
        if (scene == null) return new(reference.Missing);
        // A character may be waiting for an answer, and an author can assign
        // an exact phrase to a command. Both take precedence over numbering.
        if (StoryEngine.NamesPreparedAction(book, state, input) ||
            SocialDynamics.AnswerTarget(scene, state, input) != null) return null;
        if (answers != null)
        {
            var answer = reference.Select(answers);
            return string.IsNullOrWhiteSpace(answer) ? new(reference.Missing) : new(reference.Question, answer);
        }

        var part = view.SourceSegments.ElementAtOrDefault(segment);
        var menu = part?.AfterParagraph != null ? part.Choices : browser?.Choices;
        var choice = menu is not null ? reference.Select(menu) :
            reference.Select(view.ActionChoices(page), StoryEngine.MaximumSuggestions + ReaderSubjects.MaximumAdditionalChoices);
        return choice == null ? new(reference.Missing) : new(reference.Question, choice.Label, choice);
    }
}
