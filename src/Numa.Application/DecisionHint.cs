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

    public string BudgetLabel(int minutes) =>
        Minutes > minutes ? $"{Minutes-minutes} min over" :
        PauseAfter != null ? "Pause before completion" :
        Minutes == minutes ? "Exact fit" : $"{minutes-Minutes} min to spare";

    internal static IReadOnlyDictionary<string,DecisionHint> For(BookEdition book, Scene scene, Reading state,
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
        if (menu.Count == 0 || available.Count == 0) return result;
        var schedule = new ChoiceSchedule(book,scene,state);
        foreach (var choice in menu)
        {
            if (available.FirstOrDefault(a => a.Id == choice.Id) is not { } action ||
                schedule.Inspect(action) is not { } timing) continue;
            result[choice.Id] = new(timing.Minutes)
            {
                Estimate = timing.Estimate, Notices = timing.Notices, Caution = timing.Caution, PauseAfter = timing.Stop
            };
        }
        return result;
    }
}
