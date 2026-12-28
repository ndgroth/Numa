using Numa.Core;

namespace Numa.Web.Services;

// Display metadata is derived only for the current menu. Do not copy future
// scenes, the text of a commitment, or the outcome into the reader.
public sealed record DecisionHint(int Minutes, string? Warning = null, string? Label = null)
{
    public string? Estimate { get; init; }
    public IReadOnlyList<string> Notices { get; init; } = [];
    public string? Caution { get; init; }
    public int? PauseAfter { get; init; }
    public bool ChangesChapter { get; init; }
    public string? ChapterJump { get; init; }
    public string? EarlierChoice { get; init; }
    internal bool RequiresFinalPage { get; init; }

    internal static string? Reason(BookEdition book, Scene scene, Reading state, StoryAction action) =>
        ReadingConnections.EarlierChoice(book,scene,state,action) is { } earlier
            ? StoryEnvironment.French(book) ? $"Après votre choix « {earlier} »" : $"After you chose “{earlier}”"
            : null;

    public string BudgetLabel(int minutes) =>
        Minutes > minutes ? $"{Minutes-minutes} min over" :
        PauseAfter != null ? "Pause before completion" :
        Minutes == minutes ? "Exact fit" : $"{minutes-Minutes} min to spare";

    internal static IReadOnlyDictionary<string,DecisionHint> For(PublishedBook published, Scene scene, Reading state,
        IReadOnlyList<ChoiceCard> menu, IReadOnlyList<StoryAction> available, ReaderDetour? detour)
    {
        var result = new Dictionary<string,DecisionHint>();
        if (detour is not null)
        {
            for (int i = 0; i < detour.Choices.Count; i++)
            {
                var choice = detour.Choices[i];
                var warning = ReaderDetours.Warning(detour, choice);
                if (warning is not null && menu.Any(c => c.Id == $"detour-{i}"))
                    result[$"detour-{i}"] = new(0, warning, choice.Label);
            }
            return result;
        }
        if (available.Count == 0 || menu.Count == 0 && scene.Interventions.Count == 0) return result;
        var schedule = new ChoiceSchedule(published.Book,scene,state);
        var ids = menu.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var action in available)
        {
            if (!ids.Contains(action.Id) && !ReadingControls.AtIntervention(scene,action.Id) ||
                schedule.Inspect(action) is not { } timing) continue;
            var chapter = action.To is { } target ? published.Book.FindScene(target)?.Chapter : null;
            var changesChapter = chapter is > 0 && scene.Chapter > 0 && chapter != scene.Chapter;
            result[action.Id] = new(timing.Minutes, Warning: action.IsAlternateEnding ? "Ending" : null)
            {
                RequiresFinalPage = action.ContinuationOf != null,
                EarlierChoice = Reason(published.Book,scene,state,action),
                ChangesChapter = changesChapter,
                ChapterJump = !action.IsAlternateEnding && changesChapter && chapter is int next && next != scene.Chapter + 1
                    ? $"Moves to chapter {published.Metadata.ChapterLabel(next)}" : null,
                Estimate = timing.Estimate, Notices = timing.Notices, Caution = timing.Caution, PauseAfter = timing.Stop
            };
        }
        return result;
    }
}
