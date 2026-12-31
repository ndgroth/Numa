using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ChapterJumpChecks
{
    internal sealed class Developer(string owner) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, owner), new Claim(ChapterJumpService.LocalDeveloper, "true")], "checks"))));
    }

    internal static async Task RunAsync()
    {
        foreach (var environment in new[] { Environments.Production, Environments.Development })
        {
            await using var app = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment }).Build();
            var context = new DefaultHttpContext { RequestServices = app.Services };
            context.Request.Host = new("localhost");
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            Check.That(ChapterJumpService.Available(context) == app.Environment.IsDevelopment(), "only a development host enables jumps");
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1");
            Check.That(!ChapterJumpService.Available(context), "a remote connection cannot use developer tools");
        }

        var directory = Directory.CreateTempSubdirectory("numa-chapter-jump-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(directory.FullName, StudioRouteChecks.Edition());
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var store = new MemoryStore();
            const string owner = "train-reader";
            ChapterJumpService Service(AuthenticationStateProvider who) =>
                new(new ReaderLibrary(catalog, store, who, writer, menus), store, catalog, who);
            var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner), writer, menus);
            var original = await reader.StartAsync(catalog.Latest.Single().Book.Id);
            var service = Service(new Developer(owner));
            await Check.ThrowsAsync<InvalidOperationException>(() => Service(new TestIdentity(owner)).OptionsAsync(original.Id, default),
                "ordinary connections cannot list future viewpoints");
            await Check.ThrowsAsync<KeyNotFoundException>(() => Service(new Developer("another")).StartAsync(original.Id, 1, "protagonist", default),
                "cannot replay another reader’s book");
            await Check.ThrowsAsync<InvalidOperationException>(() => service.DiscardAsync(original.Id, default),
                "a normal save cannot be discarded by the debug dialog");
            await Check.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(original.Id, 2, "missing", default),
                "a forged chapter and role pair cannot create a save");
            await Check.ThrowsAsync<OperationCanceledException>(() => service.StartAsync(original.Id, 2, "protagonist", new(true)),
                "a cancelled replay never writes a partial reading");
            Check.That((await reader.RunsAsync()).Count == 1, "failed jumps left only the original");
            var chapter = (await service.OptionsAsync(original.Id, default)).Single(c => c.Number == 2);
            var debug = await reader.OpenAsync(await service.StartAsync(original.Id, 2, chapter.Viewpoints.Single().Id, default));
            Check.That(debug.DebugSourceId == original.Id && debug.Chapter == 2 && debug.History.Count == 3 &&
                debug.Choices.Any(c => c.Id == "upgrade") && debug.KnownFacts.All(f => f != "Private condition"),
                "a real decision unlocks the private prerequisite while preserving disclosure");
            var advanced = await reader.ChooseAsync(debug.Id, debug.Revision, "upgrade");
            var fork = await reader.ForkAsync(advanced.Id, 1);
            Check.That(advanced.Chapter == 3 && advanced.DebugSourceId == original.Id && fork.DebugSourceId == original.Id &&
                fork.Chapter == 1 && fork.Choices.Any(c => c.Id == "stamp-pass"), "debug turns and earlier forks remain playable and marked");
            var nested = await service.StartAsync(advanced.Id, 1, "protagonist", default);
            foreach (var id in new[] { nested, advanced.Id, fork.Id })
                Check.That(await service.DiscardAsync(id, default) == original.Id, "each discard returns to the original");
            Check.That((await reader.RunsAsync()).Single().Id == original.Id &&
                (await reader.GetAsync(original.Id)).Revision == original.Revision && provider.Calls == 0,
                "discarding the playtests leaves the original unchanged");
            var last = await service.StartAsync(original.Id, 1, "protagonist", default);
            await reader.DeleteAsync(original.Id);
            Check.That(await service.DiscardAsync(last, default) is null && (await reader.RunsAsync()).Count == 0,
                "when the original was deleted separately, discard returns to the bookshelf");
        }
        finally { directory.Delete(recursive: true); }
        Console.WriteLine("Passed development access, journal, replay, fork and discard checks.");
    }

    internal static async Task EditionAsync(BookCatalog catalog, string id, bool all)
    {
        var edition = catalog.Current(id);
        const string owner = "chapter-playtest";
        var store = new MemoryStore();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var actor = new Developer(owner);
        var reader = new ReaderLibrary(catalog, store, actor, writer, menus);
        var service = new ChapterJumpService(reader, store, catalog, actor);
        var source = await reader.StartAsync(id, PovChoices.PickerScenario(edition.Book));
        var chapters = await service.OptionsAsync(source.Id, default);
        Check.That(chapters.Count == edition.TotalChapters && chapters.All(c =>
            c.Viewpoints.DistinctBy(v => v.Name).Count() == c.Viewpoints.Count), "each chapter has distinct labels for its playable viewpoints");
        async Task Jump(int number, string name)
        {
            var choice = chapters.Single(c => c.Number == number).Viewpoints.Single(role => role.Name == name);
            var timer = Stopwatch.StartNew();
            var target = await service.StartAsync(source.Id, number, choice.Id, default);
            var view = await reader.GetAsync(target);
            var save = (await store.GetAsync(owner, target)).Save;
            Check.That(view.Chapter == number && view.ViewpointId == choice.Id && view.DebugSourceId == source.Id &&
                view.Personas.Count == 0 && view.Passage.Count > 0 && !view.Ended && view.History.Count == save.State.Revision + 1 &&
                save.Moments.All(m => m.Source == "authored" && m.Menu?.Count <= StoryEngine.MaximumSuggestions) &&
                save.State.Turns.All(turn => turn.SceneId == save.Moments[turn.Revision].SceneId),
                "the requested chapter has actual prose, menus and a complete journal");
            if (number > 1 && name is "Max" or "Original narration")
                Check.That(save.State.Revision > 0 && save.Moments[0].Chapter == 1, "later chapters have their earlier story history");
            Console.WriteLine($"{edition.Book.Title} {edition.Book.Edition}, {name} chapter {number}, {save.State.Revision} turns in {timer.ElapsedMilliseconds} ms.");
        }
        if (id == Program.NikaId)
        {
            await Jump(1, "Max");
            await Jump(42, "Hugo Ellery");
            await Jump(30, "Karla");
            await Jump(78, "Max");
            await Jump(edition.TotalChapters, "Original narration");
        }
        else await Jump(edition.TotalChapters, "Original narration");
        Check.That(provider.Calls == 0 && (await reader.GetAsync(source.Id)).Revision == source.Revision,
            "jumping uses no story provider or live reading turns");
        if (!all) return;
        var failures = new List<string>();
        foreach (var chapter in chapters)
        {
            foreach (var role in chapter.Viewpoints)
            {
                try { await ChapterReading.ReplayAsync(edition, chapter.Number, role.Id, default); }
                catch (InvalidOperationException ex) { failures.Add($"{chapter.Number} · {role.Name} · {ex.Message}"); }
            }
        }
        Check.That(failures.Count == 0, $"{failures.Count} unreachable jumps in {id}\n{string.Join('\n', failures.Take(10))}");
        Console.WriteLine($"Passed all {chapters.Sum(c => c.Viewpoints.Count)} chapter and viewpoint pairs in {edition.Book.Title}.");
    }
}
