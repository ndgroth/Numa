using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SectionViewpointChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var edition = catalog.Latest.Single();
        var book = edition.Book;
        const string owner = "section-reader";
        var store = new MemoryStore();
        await store.GrantBookAsync(owner, book.Id, default);
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        ReaderLibrary Reader(MemoryStore saves) => new(catalog, saves, new TestIdentity(owner, registered: true), writer, menus);
        var reader = Reader(store);
        var picker = await reader.StartAsync(book.Id, PovChoices.PickerScenario(book));
        Check.That(picker.Personas.Any(role => role.IsManuscript) && picker.Personas.Any(role => !role.IsManuscript),
            "the opening offers the full manuscript and character readings");
        var start = book.Scenarios.Single(s => edition.Scene(s.Scene).ViewpointId == FullBookCompiler.BaselineId);
        var view = await reader.StartAsync(book.Id, start.Id);
        var chapters = book.Scenes.Count(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending && s.HistoryScope == null);
        int illustrated = 0, entries = 0;
        for (int chapter = 1; chapter <= chapters; chapter++)
        {
            var save = (await store.GetAsync(owner, view.Id)).Save;
            var scene = edition.Scene(save.State.SceneId);
            Check.That(scene.Chapter == chapter && view.Choices.Count <= 4, "chapter order and suggestion limit");
            var actions = ReadingControls.AfterInterventions(scene, StoryEngine.Available(book, save.State));
            var expected = SourceReading.SectionViewpoints(book, scene.At(save.State))
                .Where(r => r.Person.Id != scene.ViewpointId && actions.Any(a => a.Id == r.Action.Id))
                .Select(r => r.Action.To).ToHashSet();
            var actual = view.SectionPersonas.Select(p => actions.Single(a => a.Id == p.ActionId)).ToArray();
            Check.That(expected.SetEquals(actual.Select(a => a.To)) && actual.Length == expected.Count &&
                view.SectionPersonas.Select(p => p.DisplayName).Distinct().Count() == actual.Length,
                $"every available encounter has a distinct entry in chapter {chapter}");
            entries += actual.Length;
            foreach (var action in actual.Where(a => a.To != null && edition.Scene(a.To).Insets is { Count: > 0 }))
            {
                // Fork in memory so visiting an illustration never advances the control reading.
                var branch = new MemoryStore();
                await branch.GrantBookAsync(owner, book.Id, default);
                await branch.WriteAsync(owner, edition, save, null);
                var visitor = Reader(branch);
                var reopened = await visitor.GetAsync(view.Id);
                var visit = await visitor.ChoosePersonaAsync(reopened.Id, reopened.Revision, action.Id, reopened.SubmissionId);
                var again = await visitor.GetAsync(visit.Id);
                var preview = await PreviewNavigation.AdvanceAsync(edition, save, action.Id, null, () => null);
                Check.That(again.Insets.Count > 0 && preview.State.SceneId == action.To &&
                    (await branch.GetAsync(owner, visit.Id)).Save.State.SceneId == action.To,
                    $"reader and Studio reach the same illustrated visit in chapter {chapter}");
                illustrated++;
            }
            var next = view.ContinueReading ?? throw new InvalidDataException($"No continuation in chapter {chapter}.");
            view = await reader.ChooseAsync(view.Id, view.Revision, next.Id, view.SubmissionId);
        }
        Check.That(edition.Scene((await store.GetAsync(owner, view.Id)).Save.State.SceneId).Ending && provider.Calls == 0,
            "the complete reading reaches its ending offline");
        Console.WriteLine($"Passed {book.Title} · {picker.Personas.Count} visible openings, {chapters} chapters, " +
            $"{entries} section entries and {illustrated} illustrated visits.");
    }
}
