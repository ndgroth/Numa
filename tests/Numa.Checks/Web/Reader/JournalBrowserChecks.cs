using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

// Host the real journal in an isolated circuit with no account, PostgreSQL
// or provider endpoints. The in-memory reading belongs to this process.
[Route("/")]
public sealed class JournalBrowserChecks : ComponentBase
{
    internal static async Task RunAsync()
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var library = new ReaderLibrary(new BookCatalog(Program.Fixture("station")), store,
            await store.BookOwnerAsync("journal-browser", "station-at-dawn"), writer, menus);
        var before = await library.StartAsync("station-at-dawn");
        for (var i = 0; i < 14; i++)
            before = await library.CustomAsync(before.Id, before.Revision, "wait 1 minute", before.SubmissionId);

        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var personal = new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("reader-a"),writer,menus);
        var karla = await personal.StartAsync(Program.NikaId,"as-karla-reich");
        foreach (var choice in new[] { "view-karla-reich-1-a","view-karla-reich-2-a","view-karla-reich-3-a","view-karla-reich-4-recall" })
            karla = await personal.ChooseAsync(karla.Id,karla.Revision,choice,karla.SubmissionId);
        var journal = personal.ReviewDecisions(await personal.GetAsync(karla.Id));

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(ReadingJournal).Assembly.GetName().Name
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.WebHost.UseUrls("http://127.0.0.1:0").UseStaticWebAssets();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddSingleton(library);
        builder.Services.AddSingleton(before);
        builder.Services.AddSingleton(catalog.Current(Program.NikaId));
        builder.Services.AddSingleton(journal);
        await using var app = builder.Build();
        app.UseStaticFiles();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapRazorComponents<JournalBrowserChecks>().AddInteractiveServerRenderMode();

        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await app.StartAsync(limit.Token);
        try
        {
            var start = new ProcessStartInfo("python")
            {
                UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory),
                ArgumentList = { "-B", "tests/browser/journal_navigation.py", app.Urls.Single() }
            };
            using var browser = Process.Start(start) ?? throw new InvalidOperationException("Python did not start.");
            try { await browser.WaitForExitAsync(limit.Token); }
            finally { if (!browser.HasExited) browser.Kill(entireProcessTree: true); }
            Check.That(browser.ExitCode == 0, "the journal browser regression completed");
        }
        finally { await app.StopAsync(); }

        var after = await library.GetAsync(before.Id);
        Check.That(after.Revision == before.Revision + 4 && after.Bookmarks.Count == 0 && after.Minute == before.Minute &&
            after.History.SequenceEqual(before.History) && after.Choices.SequenceEqual(before.Choices) && provider.Calls == 0,
            "only two bookmark additions and removals were saved, with no new turn or provider calls");
        Check.That((await personal.GetAsync(karla.Id)).Revision == karla.Revision && (await personal.RunsAsync()).Count == 1,
            "The browser replayed a saved suggestion without creating a path or changing the reading.");
        Console.WriteLine("Passed interactive journal navigation, decision previews, bookmark focus, search and private shared pages.");
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.AddMarkupContent(0, """
            <!doctype html><html lang="en"><head><base href="/">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css"><link rel="stylesheet" href="/reader.css">
            <link rel="stylesheet" href="/reading-journal.css"><link rel="stylesheet" href="/reading-context.css">
            <link rel="stylesheet" href="/personal-notes.css">
            <link rel="stylesheet" href="/shared-history.css">
            <script>window.numaPages = { seenThrough: () => 0, dialog: (d, open) => open ? d.showModal() : d.close() };</script>
            <script src="/personal-notes.js"></script>
            </head><body><main class="page-width"><div class="reading-room" data-panel="Journal">
            """);
        builder.OpenComponent<JournalPanel>(1);
        builder.AddComponentRenderMode(new InteractiveServerRenderMode(prerender: false));
        builder.CloseComponent();
        builder.AddMarkupContent(2, """</div></main><script src="/_framework/blazor.web.js"></script></body></html>""");
    }

    public sealed class JournalPanel(ReaderLibrary library, ReadingView opening, DecisionJournal journal) : ComponentBase
    {
        private ReadingView view = opening;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ReadingJournal>(0);
            builder.AddComponentParameter(1, nameof(ReadingJournal.View), view);
            builder.AddComponentParameter(2, nameof(ReadingJournal.Bookmark),
                EventCallback.Factory.Create<ReadingJournal.BookmarkChange>(this, BookmarkAsync));
            builder.CloseComponent();

            // Simulate an unread current page. Earlier turns use the real saved passages.
            builder.OpenElement(3, "div");
            builder.AddAttribute(4, "hidden", true);
            builder.AddAttribute(5, "data-paginate", "");
            builder.AddAttribute(6, "data-page-key", $"{view.Id:N}/{view.Revision}/0");
            builder.OpenComponent<SectionOutlet>(7);
            builder.AddComponentParameter(8, nameof(SectionOutlet.SectionName), "personal-notes");
            builder.CloseComponent();
            builder.CloseElement();
            builder.OpenComponent<PersonalNotes>(9);
            builder.SetKey(view.Revision);
            builder.AddComponentParameter(10, nameof(PersonalNotes.View), view);
            builder.CloseComponent();
            builder.OpenComponent<SharedPanel>(11);
            builder.CloseComponent();
            builder.OpenElement(12,"div");
            builder.AddAttribute(13,"class","decision-detail");
            builder.OpenComponent<ConsequencePanel>(14);
            builder.AddComponentParameter(15,nameof(ConsequencePanel.Entry),journal.Search("",true).Single(d => d.Turn == 1));
            builder.AddComponentParameter(16,nameof(ConsequencePanel.Trace),journal.Trace(1));
            builder.AddComponentParameter(17,nameof(ConsequencePanel.ChapterLabel),(Func<int,string>)(n => n.ToString()));
            builder.AddComponentParameter(18,nameof(ConsequencePanel.Compare),
                (Func<int,int,CancellationToken,Task<DecisionReplay>>)journal.CompareAsync);
            builder.CloseComponent();
            builder.CloseElement();
        }

        private async Task BookmarkAsync(ReadingJournal.BookmarkChange change)
        {
            Check.That(ReferenceEquals(view, change.Displayed), "the displayed bookmark belongs to this view");
            view = await library.WithSnapshot(view).SetBookmarkAsync(view.Id, view.Revision,
                view.History.Count - 1, change.Turn, change.Saved);
        }
    }

    public sealed class SharedPanel(PublishedBook book) : ComponentBase
    {
        private readonly PairedStory story = book.SharedStories.First(s => s.IsChapterReading);
        private SharedRoom room = null!;
        private SharedBook card = null!;
        private bool saved;
        private SharedView Current => SharedLibrary.CurrentView(room, card, story, null);

        protected override void OnInitialized()
        {
            var state = SharedReading.Start(story, false);
            int[] open = [.. Enumerable.Range(2, story.Roles.Length - 2)];
            foreach (var section in story.Sections.Take(2))
            foreach (var page in Enumerable.Range(0, section.Views[0].Pages.Length))
            {
                var next = new SharedCommand(SharedMove.Next, state.Section, page);
                state = state.Apply(story, 0, next, open).Apply(story, 1, next, open);
            }
            card = new(book.Book.Id, book.Book.Title, book.Book.Edition, story.Title, story.Roles, "",
                story.Fingerprint, story.Roles, story.JointDecisions, true);
            room = new(Guid.NewGuid(), card.Id, card.Edition, card.Fingerprint, 0, false, false, 0, state, open, true, false);
        }

        private void Edit(SharedHistory.MarkChange change)
        {
            var next = room.State!.Apply(story, room.Seat, change.Command, room.OpenSeats);
            Check.That(next.Section == 2 && next.Positions == room.State.Positions && next.Journal == room.State.Journal,
                "editing a shared page leaves both readers at their current passage");
            room = room with { State = next, Revision = room.Revision + 1 };
        }

        private void ReplacePin()
        {
            // Both changes arrive in one poll, with the same number of saved pages.
            Edit(new(Current, Current.Memories.Single().FirstPage!, false));
            Edit(new(Current, Current.History[0].FirstPage!, true));
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "section");
            builder.AddAttribute(1, "class", "pair-shell");
            builder.OpenComponent<SharedHistory>(2);
            builder.AddComponentParameter(3, nameof(SharedHistory.Reading), Current);
            builder.AddComponentParameter(4, nameof(SharedHistory.Saved), saved);
            builder.AddComponentParameter(5, nameof(SharedHistory.SavedChanged),
                EventCallback.Factory.Create<bool>(this, value => saved = value));
            builder.AddComponentParameter(6, nameof(SharedHistory.ChangeMark),
                EventCallback.Factory.Create<SharedHistory.MarkChange>(this, Edit));
            builder.CloseComponent();
            builder.OpenElement(7, "button");
            builder.AddAttribute(8, "onclick", EventCallback.Factory.Create(this, ReplacePin));
            builder.AddContent(9, "Simulate another tab");
            builder.CloseElement();
            builder.CloseElement();
        }
    }
}
