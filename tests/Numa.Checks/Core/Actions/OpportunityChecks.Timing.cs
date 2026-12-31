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

internal static partial class OpportunityChecks
{
    internal static BookEdition TimedEdition()
    {
        var book = Edition(23, calendar:new() { MinutesPerDay=10, DaysPerYear=2, FirstYear=7 },
            routes:[new("walk",7)]);
        book.Scenes[0].Actions.Insert(0,new()
        {
            Id="repair", Label="Repair the sail", Aliases=["mend the sail"], Minutes=8,
            Passage="The sail was whole.", Timing=new("I set down the needle.") { Activity="sewing" }
        });
        book.Rules.Add(new() { Scenes=["dock"], Action=new()
        {
            Id="measure", Label="Measure the tide", Minutes=2, Passage="The mark had moved."
        } });
        return book;
    }

    internal static async Task ChoiceTimingAsync()
    {
        var book = TimedEdition();
        var start = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        IReadOnlyDictionary<string,ChoiceTiming> Hints(Reading state, params string[] ids) =>
            StoryEngine.Available(book,state).Where(a => ids.Contains(a.Id))
                .Select(a => ChoiceTiming.For(book,scene,state,a)).OfType<ChoiceTiming>().ToDictionary(t => t.Action.Id);
        var hints = Hints(start,"measure","walk","repair","call");
        Check.That(hints["measure"].Minutes==2 && !hints.ContainsKey("call"),
            "shared decisions use the eligible pool and a blocked call has no estimate");
        Check.That(hints["walk"].Minutes==7 && hints["walk"].Estimate!.Contains("travel") &&
            StoryEngine.Apply(book,start,"walk").Minute==7, "the route overrides the action duration");
        Check.That(Hints(start with { Minute=17 },"walk")["walk"].Estimate!.Contains("Year 8, day 1") &&
            !Hints(start with { Minute=int.MaxValue-1 },"walk").ContainsKey("walk"),
            "an edition calendar rolls into a new year without overflowing the story clock");
        var paused = StoryEngine.Apply(book,start,"repair");
        Check.That(hints["repair"].Estimate!.Contains("pause in 3 min") && paused.Minute==3 &&
            paused.Directives.Last().Job?.Remaining==5,"a scheduled interruption differs from total duration");
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(paused))!;
        var resumed = Hints(saved,"repair")["repair"];
        Check.That(resumed.Minutes==5 && resumed.Estimate!.Contains("5 min remaining") &&
            resumed.Estimate.Contains("pause in 2 min") && Hints(start,"repair")["repair"].Minutes==8,
            "saved work reduces only this branch's estimate");
        Console.WriteLine("Passed live work, shared rules, journey estimates, calendar rollover and interruptions.");
        CheckSchedules(book,start,scene);
        await TimingQuestions(book,start,saved);
        await TimingMenu();
    }

    private static async Task TimingMenu()
    {
        var temp = Directory.CreateTempSubdirectory("numa-choice-time-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,TimedEdition());
            var edition = catalog.Current("boat");
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("timing"),writer,menus);
            var reading = PreviewNavigation.Open(edition,StoryEngine.Start(edition.Book));
            reading.Moments[^1] = reading.Moments[^1] with { Menu=[
                new("repair","Repair the sail"),new("walk","Walk home"),new("measure","Check the water level")] };
            await store.WriteAsync("timing",edition,reading,null);
            var view = await reader.GetAsync(reading.State.Id);
            var hints = view.DecisionHints;
            Check.That(hints.Count==3 && hints["measure"].BudgetLabel(2)=="Exact fit" &&
                hints["measure"].BudgetLabel(6)=="4 min to spare" && hints["walk"].BudgetLabel(2)=="5 min over" &&
                hints["repair"].BudgetLabel(8)=="Pause before completion", "time limits account for scheduled stops");
            await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                async Task<string> Render(ReadingView current,ReaderDecisions.Responses? replies=null)
                {
                    var component = await renderer.RenderComponentAsync<ReaderDecisions>(ParameterView.FromDictionary(
                        new Dictionary<string,object?> { [nameof(ReaderDecisions.View)]=current,
                            [nameof(ReaderDecisions.Alternatives)]=replies }));
                    return component.ToHtmlString();
                }
                var inline = await Render(view);
                Check.That(inline.Contains("Reserve a seat") && !inline.Contains("Answer the phone") &&
                    !inline.Contains("Measure the tide") && !inline.Contains("The sail was whole") &&
                    inline.Split("data-choice-key=").Length == view.ActionChoices().Count + 1,
                    "the timing list also includes available related actions and retains the saved wording");
                // With no additional actions the shortest choice takes two minutes.
                var suggestions = view with { Plans = null };
                var html = await Render(suggestions);
                Check.That(html.Contains("Compare story time") && html.Contains("Minutes available") &&
                    html.Contains("5 min longer") && html.Contains("Offer expires") && html.Contains("aria-description=") &&
                    html.Contains("Check the water level") && !html.Contains("Measure the tide") &&
                    !html.Contains("The sail was whole") && !html.Contains("Answer the phone") &&
                    html.Split("data-choice-key=").Length==4, "timing details preserve order, wording, privacy and keyboard actions");
                var tied = suggestions with { DecisionHints=hints.ToDictionary(p => p.Key,p => hints["measure"]) };
                Check.That((await Render(tied)).Contains("Joint shortest") &&
                    !(await Render(view,new("Choose a response",["Answer"]))).Contains("Compare story time"),
                    "ties stay visible and a clarification never inherits the scene timing panel");
            });
            Check.That((await reader.GetAsync(view.Id)).Revision==view.Revision && provider.Calls==0,
                "reviewing choice timing neither takes a turn nor consults a provider");
            Console.WriteLine("Passed reader comparisons, ties, budget margins, warnings and accessible choice descriptions.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task TimingQuestions(BookEdition book, Reading start, Reading saved)
    {
        var edition = new PublishedBook(book,new WorldGuide(),"checks",new Dictionary<string,string>());
        async Task<string> Ask(Reading state,string words)
        {
            var before = PreviewNavigation.Open(edition,state);
            var reply = await PreviewNavigation.AdvanceAsync(edition,before,null,words,() => null);
            Check.That(reply.State.Minute==state.Minute && reply.State.SceneId==state.SceneId &&
                reply.State.Turns[^1].ActionId==CharacterRecall.ActionId && reply.State.Facts.SequenceEqual(state.Facts),
                $"a timing question does not take the action for {words}");
            return reply.Moments[^1].Text;
        }
        Check.That((await Ask(saved,"How long would it take to mend the sail?")).Contains("5 min remaining") &&
            (await Ask(start,"How long does it take to answer the phone?")).Contains("can't match"),
            "named actions honor aliases, save history and speech restrictions");
        var comparison = await Ask(start,"Which is quicker, walk home or measure the tide?");
        Check.That(comparison.Contains("Measure the tide saves 5 min") && !comparison.Contains("The mark had moved") &&
            (await Ask(start,"Which is faster, mend the sail or repair the sail?")).Contains("same choice"),
            "named comparison uses live choice durations and no future text");
        var fits = await Ask(start,"What can I fit in two minutes?");
        Check.That(fits.Contains("Measure the tide") && !fits.Contains("Walk home") &&
            !fits.Contains("Repair the sail") && !fits.Contains("Answer the phone"), "inclusive time budget");
        var actor = book.Scenes[0].ViewpointId;
        var deadline = start with { SocialHistory=[new(0,start.SceneId,"jetty",actor,"peer","team")
            { Team = new("jetty","watch",actor,"peer","Wait at the jetty","accepted") { Deadline=2 } }] };
        var early = await Ask(deadline,"What can I do before my next deadline?");
        Check.That(!early.Contains("Measure the tide") && early.Contains("Reserve a seat") &&
            (await Ask(start,"What fits before my deadline?")).Contains("no upcoming"), "before excludes equality");
        var risks = await Ask(deadline,"What would I miss if I walk home?");
        Check.That(risks.Contains("5 min past") && risks.Contains("expires in 5 min") && !risks.Contains("I walked."),
            "the time cost question combines personal deadlines with known opportunities");
        Console.WriteLine("Passed five English timing questions through normal input, including a resumed branch.");
    }

    private static void CheckSchedules(BookEdition book, Reading start, Scene scene)
    {
        string actor = scene.ViewpointId;
        SocialChange Duty(string worker, string project, int from, int due, string status = "accepted") =>
            new(0,scene.Id,project,worker,"peer","team")
            {
                Team = new(project,"watch",worker,"peer",project,status) { AvailableFrom=from, Deadline=due }
            };
        var duties = start with { SocialHistory=[
            Duty(actor,"closed",0,1), Duty(actor,"closed",0,1,"completed"),
            Duty("other","private",0,1), Duty(actor,"quay",1,2), Duty(actor,"wharf",2,4)
        ] };
        ChoiceTiming Inspect(Reading state,string id) =>
            new ChoiceSchedule(book,scene,state).Inspect(StoryEngine.Available(book,state).Single(a => a.Id==id))!;
        var tight = Inspect(duties,"measure");
        Check.That(tight.Caution=="Due at finish" && Inspect(duties,"walk").Caution=="Past deadline" &&
            Inspect(duties,"reserve").Notices.Any(n => n.Contains("1 min before")) &&
            Inspect(start,"measure").Notices.Count==0, "deadline equality, slack and privacy on separate histories");
        Check.That(tight.Notices.Any(n => n.Contains("opens in 1 min")) &&
            tight.Notices.All(n => !n.Contains("private") && !n.Contains("quay")),
            "disclose the worker's next opening without exposing the terms in a menu");
        Check.That(Inspect(start,"repair").Caution=="Offer expires" &&
            Inspect(start with { Minute=1 },"measure").Caution=="Last call" &&
            Inspect(start,"board").Caution==null,"starting an offer now differs from crossing its warning or expiry");
        var held = StoryEngine.Apply(book,start,"reserve");
        Check.That(Inspect(start,"reserve").Notices.Any(n => n.Contains("8 min after booking")) &&
            Inspect(held,"walk").Notices.Single().Contains("1 min left") && Inspect(held,"repair").Caution=="Hold expires",
            "a hold starts at completion and expires at its own boundary");
        var longAction = new StoryAction { Id="read", Label="Read the chart", Minutes=15 };
        var later = new ChoiceSchedule(book,scene,start).Inspect(longAction)!;
        Check.That(later.Caution=="Offer expires" && later.Notices.Single().Contains("later opening") &&
            Inspect(held,"cancel").Notices.Single().Contains("releases"), "a reopening cannot conceal the lost offer");
        Console.WriteLine("Passed deadline margins, work openings, last calls, reservation clocks and later openings.");
    }
}
