using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Inspect the validated, assembled package, including world fragments. These
// counts identify places to playtest. They cannot establish reader agency.
internal static class StoryBaseline
{
    internal static void Report(BookCatalog catalog)
    {
        Check.That(catalog.Latest.Count > 0, "supply an edition or an external book catalogue");
        foreach (var edition in catalog.Latest.OrderBy(e => e.Book.Id, StringComparer.Ordinal))
        {
            var book = edition.Book;
            var behavior = EditionBehavior.Inspect(book);
            var scenes = book.Scenes.Where(s => !s.Ending && !PovChoices.IsPicker(book, s)).ToArray();
            var routes = RouteReview.Inspect(book);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schema = 1,
                book.Id,
                book.Edition,
                edition.Digest,
                book.FormatVersion,
                scenes = scenes.Length,
                viewpointIds = routes.Viewpoints,
                singleSceneViewpoints = routes.SingleScene,
                routesWithoutSceneChoices = routes.WithoutChoices,
                routesWithRepeatedMenus = routes.RepeatedMenus,
                routesWithoutPairedChoices = routes.WithoutAlternatives,
                longestRunWithoutPairedChoices = routes.LongestGap,
                scenesWithPeople = scenes.Count(s => s.People.Count > 0),
                scenesWithAgency = behavior.WithAgency,
                scenesWithReality = scenes.Count(s => s.World?.Reality != null),
                scenesWithSocialRules = scenes.Count(s => s.World?.Social != null),
                scenesWithDevelopment = behavior.WithDevelopment,
                scenesWithLegacyMemory = scenes.Count(s => s.Actions.Any(ReadingControls.Memory)),
                behavior.Responses,
                behavior.DelayedResponses,
                behavior.EventRules,
                behavior.Initiatives,
                behavior.ScheduledCharacters,
                hasAuthoredVoice = book.NarrativeStyle?.Voice != null
            }, JsonSerializerOptions.Web));
        }
    }
}
