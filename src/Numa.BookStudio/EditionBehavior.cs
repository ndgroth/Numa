using Numa.Core;

namespace Numa.BookStudio;

// Count rules in the assembled edition, including its world fragments.
// No private draft evidence or simulated outcomes enter this inventory.
public sealed record EditionBehavior(int Scenes, int WithAgency, int WithDevelopment, int Responses,
    int DelayedResponses, int EventRules, int Initiatives, int ScheduledCharacters)
{
    internal static EditionBehavior Inspect(BookEdition book)
    {
        int scenes = 0, agency = 0, development = 0;
        foreach (var scene in book.Scenes)
        {
            if (scene.Ending || PovChoices.IsPicker(book, scene)) continue;
            scenes++;
            if (scene.People.Any(p => p.Agency != null)) agency++;
            if (scene.World?.HasDevelopment == true) development++;
        }
        return new(scenes, agency, development, book.Responses?.Count ?? 0,
            book.Responses?.Count(r => r.Cause != r.Effect) ?? 0, book.EventRules.Count,
            book.EventRules.Count(r => r.Initiative != null), book.Calendar?.Schedules?.Count ?? 0);
    }
}
