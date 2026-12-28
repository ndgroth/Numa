using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class OutlookNotebookChecks
{
    private const string Topic = "signal bell";
    private const string First = "Miri grew more confident with the signal bell.";
    private const string Second = "Miri felt surer of the signal bell after another drill.";
    private const string Last = "The broken rope shook Miri's confidence in the signal bell.";
    private const string Known = "Miri knew the signal bell was made of brass.";

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-outlook-notes-");
        try
        {
            var book = Edition();
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(root.FullName,book);
            var published = catalog.Current(book.Id);
            const string owner = "outlook-reader";
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,book.Id),writer,menus);
            Task<ReadingView> Go(ReadingView view,string choice) =>
                reader.ChooseAsync(view.Id,view.Revision,choice,view.SubmissionId);
            static OutlookNote Note(ReadingView view) => view.Notes!.Value.Outlook.Single();
            var start = await reader.StartAsync(book.Id);
            Check.That(Note(start) is { Moments:[{ Chapter:1, Text:First }] } first &&
                first.Summary.Contains("First sign") && start.Notes!.Value.Perspectives is [{ Text:Known }],
                "a first experience discloses no future trend and stays out of the belief list");
            var middle = await Go(start,"drill");
            Check.That(Note(middle).Summary.Contains("Recurring pattern") && Note(middle).Moments.Count == 2,
                "two witnessed changes in separate chapters support a pattern");
            var after = await Go(middle,"climb");
            var saved = (await store.GetAsync(owner,after.Id)).Save;
            var reopened = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;
            var actual = PerspectiveTimeline.Review(published,reopened);
            Check.That(actual.Outlook.Single().Moments.SequenceEqual(Note(after).Moments) &&
                Note(after).Moments.Select(m => m.Text).SequenceEqual([First,Second,Last]) &&
                Note(after).Summary.Contains("Recent reversal") && actual.Perspectives is [{ Text:Known }],
                "the latest reversal and its two earlier sources survive a reload");
            var truncated = reopened with { Moments=[..reopened.Moments.SkipLast(1),reopened.Moments[^1] with { ReadThrough=2 }] };
            Check.That(PerspectiveTimeline.Review(published,truncated).Outlook.Single().Moments.Count == 2,
                "a shortened arrival cannot disclose the current reversal");
            var fork = await reader.ForkAsync(after.Id,0);
            var skipped = await Go(fork,"stairs");
            Check.That(Note(skipped).Summary.Contains("Mixed signs") &&
                Note(skipped).Moments.Select(m => m.Text).SequenceEqual([First,Last]) &&
                Note(await reader.GetAsync(after.Id)).Moments.Count == 3,
                "a skipped experience changes only the fork");
            var comparison = await MatchedHistory.CompareAsync(published,null,["drill","climb"],["stairs"],[]);
            Check.That(comparison.Reloaded && comparison.Steps.Single().Differences.Contains("character outlook") &&
                !JsonSerializer.Serialize(comparison).Contains(Topic),
                "reanalysis distinguishes outlook on matched paths without exporting the evidence");
            var switched = await Go(after,"relief");
            Check.That(switched.Notes!.Value.Outlook.Count == 0,"changing roles never transfers the private history");
            await RenderAsync(Note(after));
            Console.WriteLine("Passed outlook notebook, skipped experience, reloading, route comparison and disclosure.");
        }
        finally { root.Delete(true); }
    }

    private static BookEdition Edition()
    {
        static StoryAction Go(string id,string label,string to) =>
            new() { Id=id,Label=label,Passage="A wave broke against the rocks.",To=to };
        return new()
        {
            Id="watch-tower",Edition="1.0",Title="The Watch",Author="Writer",Cover="cover.png",Description="A watch at sea.",
            FormatVersion=BookEdition.OutlookFormat,StartScene="quay",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Past",Perspective="Third",Tone="Quiet" },
            Characters=[new() { Id="keeper",Name="Miri" },new() { Id="relief-keeper",Name="Joss" }],
            Scenes=[
                new() { Id="quay",Chapter=1,Title="Arrival",Location="Quay",ViewpointId="keeper",ViewpointName="Miri",
                    Passage=$"{First} {Known}",Perspectives=[new(Topic,"confidence-rises",First),new(Topic,"knows",Known)],
                    Actions=[Go("drill","Practise again","yard"),Go("stairs","Take the stairs","top")] },
                new() { Id="yard",Chapter=2,Title="The drill",Location="Yard",ViewpointId="keeper",ViewpointName="Miri",
                    Passage=Second,Perspectives=[new(Topic,"confidence-rises",Second)],
                    Actions=[Go("climb","Climb the tower","top")] },
                new() { Id="top",Chapter=3,Title="The rope",Location="Tower",ViewpointId="keeper",ViewpointName="Miri",
                    Passage=Last,Perspectives=[new(Topic,"confidence-falls",Last)],
                    Actions=[Go("relief","Follow the next keeper","home")] },
                new() { Id="home",Chapter=4,Title="Home",Location="Kitchen",ViewpointId="relief-keeper",ViewpointName="Joss",
                    Passage="Joss took off a damp coat.",Ending=true }
            ]
        };
    }

    private static async Task RenderAsync(OutlookNote changed)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Notebook(ReadingView view,int words,int segment=0)
            {
                var component = await renderer.RenderComponentAsync<ReaderDiscoveries>(
                    ParameterView.FromDictionary(new Dictionary<string,object?>
                    {
                        [nameof(ReaderDiscoveries.View)]=view,[nameof(ReaderDiscoveries.SeenThrough)]=words,
                        [nameof(ReaderDiscoveries.Segment)]=segment
                    }));
                return component.ToHtmlString();
            }
            var notes = new ViewpointNotes([],[],[],[],[],[],[],[],[]) { Viewpoint="Miri",Outlook=[changed] };
            var view = new ReadingView(Guid.NewGuid(),2,"coast","The watch","Tower","Top",3,2,null,
                false,[],[],[],[new(0,"Arrival","Hidden transition",1)],[],[],"Miri")
            {
                ChapterLabels=["I","II","III"], ViewpointId="private-id",Notes=new(() => notes),
                Passages=[new(() => [new("All is still.",0),new("The bell rings.",3)])]
            };
            var sliced = view with
            {
                SourceSegments=[new([new("All is still.",0)],1,[]),new([new("The bell rings.",3)],null,[])],
                Passages=[new(() => throw new InvalidOperationException("Never fetch an uncut passage."))]
            };
            foreach (var hidden in new[] { await Notebook(view,5),await Notebook(sliced,6),
                await Notebook(sliced,5,1),await Notebook(view with { Personas=[new("select","Miri",[],null,1)] },6) })
                Check.That(!hidden.Contains("outlook-timeline") && !hidden.Contains(Topic),
                    "the last unread word, an earlier segment or a role picker conceals the whole outlook");
            var html = WebUtility.HtmlDecode(await Notebook(sliced,6,1));
            Check.That(html.Contains("How I’m changing") && html.Contains("Chapter III") &&
                html.Contains("Recent reversal") && html.Contains("More confidence") && html.Contains("Less confidence") &&
                html.IndexOf(First,StringComparison.Ordinal) >= 0 &&
                html.IndexOf(First,StringComparison.Ordinal) < html.IndexOf(Last,StringComparison.Ordinal) &&
                !html.Contains("Search discoveries") && !html.Contains("private-id") &&
                !html.Contains("Hidden transition") && !html.Contains("confidence-falls"),
                "completed passages reveal ordered evidence and plain language only");
            var boundary = OutlookNote.From(new("boundary","le seuil","private-person","Joss",-1,
                [new("private-scene",2,1,"J’ai reconsidéré <le seuil>.",-1)]),true);
            var framed = notes with { Outlook=[boundary] };
            var french = await Notebook(view with { Notes=new(() => framed) },6);
            var text = WebUtility.HtmlDecode(french);
            Check.That(text.Contains("Comment j’évolue") && text.Contains("Chapitre II") && text.Contains("Joss") &&
                text.Contains("Une limite reconsidérée") && text.Contains("ne signifie pas donner son accord") &&
                text.Contains("<le seuil>") && !french.Contains("<le seuil>") && !text.Contains("private-"),
                "French boundary notes preserve uncertainty and escape text without disclosing keys");
        });
    }
}
