using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class NikaPlaytest
{
    internal const string Max = "Max Morrow";
    internal const string Karla = "Karla Reich";
    internal const string Richard = "Richard Reich";

    internal static Scenario Opening(PublishedBook edition, string name)
    {
        var book = edition.Book;
        var picker = edition.Scene(edition.StartReading(PovChoices.PickerScenario(book)).SceneId);
        var entry = PovChoices.ForOpening(book, picker).SingleOrDefault(o => o.Person.Name == name);
        if (entry.Action?.To is not { } target)
            throw new InvalidOperationException($"No opening for {name} in {book.Title} {book.Edition}.");
        return book.Scenarios.Single(s => s.Scene == target);
    }
}
