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

internal static class ReaderIntentionChecks
{
    private const string Opening = "The short year begins at the quay. A bell hangs above the white door. I am two years old.";
    private const string Signal = "The bell rings.";
    private const string Sight = "The flag rises.";
    private const string Private = "The glass trembles under my palm.";
    private const string Other = "I stand behind the glass and watch a lamp.";

    private static BookEdition Edition(int version=12,string evidence="A bell hangs") => new()
    {
        Id="quay",Edition="1.0",Title="The short year",FormatVersion=version,StartScene="quay",Author="Writer",
        Description="An invented calendar.",Cover="cover.png",NarrativeStyle=new(){ Perspective="First person",Tense="Present",Tone="Quiet" },
        IncidentalPolicy=new(),Characters=[new() { Id="protagonist",Name="Reed" },new() { Id="keeper",Name="Ren" }],
        Scenarios=[new() { Id="as-keeper",Title="The keeper",Scene="booth" }],
        Scenes=[
            new() { Id="quay",Title="Quay",Location="Station",PlaceId="landing",Chapter=1,Passage=Opening,
                ViewpointName="Reed", People=[new(){ Id="keeper",Name="Ren",CanConverse=true,SubjectName="Reed" }],
                Possessions=[new("red","red seal","protagonist"),new("blue","blue seal","protagonist")],
                ItemUses=[new("red","Inspect the red seal","I study the red seal.",false),
                    new("red","Polish the red seal","Red wax shines.",false),
                    new("blue","Polish the blue seal","Blue wax shines.",false)],
                Actions=[
                    new() { Id="blue-locker",Label="Open the blue locker",Passage="Blue paint flakes away." },
                    new() { Id="red-locker",Label="Open the red locker",Passage="I see a spool of thread.",Add=["thread"] },
                    new() { Id="sound",Label="Listen for footsteps",Passage="The stones echo." },
                    new() { Id="end",Label="Leave the quay",Passage="I leave.",To="end" }
                ] },
            new() { Id="booth",Title="Booth",Location="Station",PlaceId="landing",Chapter=1,Passage=Other,
                ViewpointId="keeper",ViewpointName="Ren",
                Actions=[new() { Id="close",Label="Close up",Passage="I lower the blinds.",To="end" }] },
            new() { Id="end",Title="Evening",Location="Station",Chapter=2,Passage="The boat is gone.",Ending=true }
        ],
        Facts=[new() { Id="thread",Kind="knowledge",Label="There is thread inside.",ReaderVisible=true }],
        Calendar=new()
        {
            FirstYear=12,DaysPerYear=4,MinutesPerDay=10,
            Seasons=[new(1,"Flood"),new(2,"Ebb")],
            Ages=[new("protagonist",10,1,"quay","I am two years old.")],
            Routines=[new("bell","quay",3,10,Signal,evidence,"hearing",true),
                new("flag","quay",3,10,Sight,"the white door","sight"),
                new("bell","booth",3,10,Private,"behind the glass")],
            Moments=[new(["quay","booth"])],
            Passages=[new("quay","Cross the short year","Another short year slips by.",40,"short year"),
                new("quay","Remember the bell","I remember the bell at the door.",0,"A bell hangs","quay")],
            Cues=[new("quay","A gust stirs the bell","A gust rocks the bell.","A bell hangs",
                "Listen to the bell","The echo dies away.")]
        }
    };

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(()=>Edition(11).Validate(),"reading calendars require format 12");
        Check.Throws<BookValidationException>(()=>Edition(evidence:"Unseen words").Validate(),"routines require source evidence");
        var root=Directory.CreateTempSubdirectory("numa-intentions-");
        try
        {
            var folder=root.CreateSubdirectory("quay");
            var assets=folder.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,"cover.png"));
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(Edition(),JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName,"world.json"),"""{"entries":[]}""");
            var catalog=new BookCatalog(root.FullName);
            var book=catalog.Current("quay");
            await ClockWaitChecks.RunAsync(book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (offline,menu)=ProviderStub.Services(http,false);
            var store=new MemoryStore();
            var reader=new ReaderLibrary(catalog,store,new TestIdentity("planner"),offline,menu);
            var run=await reader.StartAsync("quay");
            Check.That(run.Plans?.Time.Contains("Age · 2")==true && run.Plans.Time.First().Contains("Flood",StringComparison.Ordinal) &&
                run.Plans.Events.Single()=="A gust stirs the bell","opening exposes the authored calendar and grounded director event");
            async Task Do(string request) => run=await reader.CustomAsync(run.Id,run.Revision,request,run.SubmissionId);
            try
            {
                await Do("Open the");
                throw new InvalidOperationException("The ambiguous request was committed.");
            }
            catch (ClarificationNeeded question)
            {
                Check.That(question.Options.Count==2 && (await reader.GetAsync(run.Id)).Revision==0,
                    "the question lists only eligible completions and changes no state");
            }
            await Do("direct: A gust stirs the bell");
            await Do("Listen to the bell");
            Check.That(run.Paragraphs[0]=="The echo dies away.","an external event creates a response");
            await Do("Inspect the red seal");
            await Do("Polish it");
            Check.That(run.Paragraphs[0]=="Red wax shines.","the immediate item identity disambiguates a pronoun");
            await Check.ThrowsAsync<ClarificationNeeded>(()=>Do("Listen for"),
                "an incomplete target needs confirmation even when just one choice fits");
            await Do("Listen for footsteps");
            Check.That(run.Paragraphs[0]=="The stones echo.","the complete request resolves locally");
            await Do("Do that again");
            Check.That(run.Paragraphs[0]=="The stones echo.","repetition rechecks the previous eligible action");
            run=await reader.SpeakAsync(run.Id,run.Revision,"keeper","Are we late?");
            await Do("Reply “We should leave.”");
            Check.That(run.Paragraphs[0].Contains("We should leave.",StringComparison.Ordinal),"a reply uses the current interlocutor");
            int beforePlanning=run.Minute;
            await Do("goal: Open the blue locker");
            await Do("always Listen for footsteps");
            await Do("when minute 3 then Open the red locker");
            var intentions=run.Plans!.Intentions;
            Check.That(intentions.Count==3 && intentions.First().ReadyAction==null && run.Minute==beforePlanning,
                "personal intentions coexist while a conditional order waits");
            Check.That(run.Plans.RemainingIntentions == 5 && run.Plans.NextOrderId == intentions[1].Id &&
                run.Plans.NextOrderLabel == "Listen for footsteps",
                "the order preview skips a pending condition and an immediately available personal goal");
            await CheckPanelAsync(run.Plans);
            int beforeWait=run.History.Count-1;
            await Do("Wait 12 minutes then Leave the quay");
            Check.That(!run.Ended && run.Minute==3 && run.Sequence is { Stopped:not null, Next:null } &&
                run.Paragraphs.Contains(Signal) && run.Paragraphs.Contains(Sight) && !run.Paragraphs.Contains(Private) &&
                run.Plans!.Intentions.First().ReadyAction=="red-locker",
                "a deadline interrupts a sequence at the first event and resolves simultaneous perceptions");
            run=await reader.ChoosePersonaAsync(run.Id,run.Revision,run.SectionPersonas.Single().ActionId);
            Check.That(run.Minute==3 && run.Plans!.Intentions.Count==0 && run.Plans.NextOrderId == null &&
                run.Plans.RemainingIntentions == ReaderIntentions.MaximumIntentions && run.Paragraphs.Contains(Private) &&
                !run.KnownFacts.Contains(Signal) && !run.Plans.Time.Contains("Age · 2"),
                "a same-event switch preserves time without transferring intentions or private perceptions");
            run=await reader.ChoosePersonaAsync(run.Id,run.Revision,run.SectionPersonas.Single().ActionId);
            await Do("carry out "+intentions.First().Id);
            Check.That(run.KnownFacts.Contains("There is thread inside.") && run.Plans!.Intentions.Count==2,
                "the eligible ordered action applies once with ordinary effects");
            await Do("carry out "+intentions[1].Id);
            Check.That(run.Plans!.Intentions.First().ReadyAction==null,"a completed recurring instruction does not loop");
            await Do("stay silent");
            Check.That(run.Minute==4 && run.Plans!.Intentions.First().ReadyAction=="sound",
                "silence advances the world and enables the next occurrence");
            await Do("cancel intention "+intentions[1].Id);
            await Do("Remember the bell");
            Check.That(run.Minute==4 && run.Plans!.Intentions.Count==1,"a recollection never rewinds the physical clock");
            await Do("Cross the short year");
            Check.That(run.Minute==44 && run.Plans!.Time.Contains("Age · 3"),"a time jump advances the authored year and birthday");
            var saved=(await store.GetAsync("planner",run.Id)).Save.State;
            Check.That(saved.ClockHistory.Last().Count==4,"a long jump summarizes repeated occurrences");
            var fork=await reader.ForkAsync(run.Id,beforeWait);
            Check.That(fork.Minute==beforePlanning && fork.Plans!.Intentions.Count==3 && fork.Plans.Intentions.First().ReadyAction==null &&
                !fork.KnownFacts.Contains("There is thread inside."),"an earlier fork restores orders, age and knowledge");
            var ordered=await reader.CustomAsync(fork.Id,fork.Revision,"follow orders");
            Check.That(ordered.Paragraphs[0]=="The stones echo." && ordered.Plans!.NextOrderId == null,
                "the previewed order runs once and a pending condition next requires waiting");
            ordered=await reader.CustomAsync(ordered.Id,ordered.Revision,"follow orders");
            Check.That(ordered.Minute==3 && !ordered.KnownFacts.Contains("There is thread inside.") &&
                ordered.Plans!.NextOrderId == intentions[0].Id && ordered.Plans.NextOrderLabel == "Open the red locker",
                "an idle order cycle advances only to the next decision");
            ordered=await reader.CustomAsync(ordered.Id,ordered.Revision,"follow orders");
            Check.That(ordered.KnownFacts.Contains("There is thread inside."),"a newly due condition takes precedence over repetition");
            await CheckEditorAsync(reader, store, book);
            Check.That(provider.Calls==0,"all prepared controls and clarifications work offline");
            await CheckProviderAsync(book,http,provider);
            Console.WriteLine("Passed story calendars, same-event viewpoints, contextual requests, plans, director events and freedom settings.");
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckPanelAsync(ReaderPlans plans)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(ReaderPlans current)
            {
                var component = await renderer.RenderComponentAsync<IntentionPanel>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(IntentionPanel.Plans)] = current }));
                return component.ToHtmlString();
            }
            var html = await Render(plans with { CanNotice = false });
            Check.That(html.Contains("5 of 8 slots available") && html.Contains("order-preview") &&
                html.Contains("Listen for footsteps") && !html.Contains("red-locker") &&
                html.Contains("Conditional order") && !html.Contains("Confirm cancellation") &&
                !html.Contains("Recurring phrase"),
                "the plans panel describes capacity and the next order without exposing internal action IDs");
            var phrases = await Render(plans with
            {
                CanNotice = true, ReviewableIntentions = [101],
                Intentions = [..plans.Intentions,
                    new(101,"Compare the white door",null,false) { Cue = "white door" },
                    new(102,"Reconsider the short year","private-action-id",false) { Cue = "short year" },
                    new(103,"Compare the crossings","private-related-id",false) { Cue = "crossings", Related = true }]
            });
            Check.That(phrases.Contains("Recurring phrase") && phrases.Contains("2 of 8 slots available") &&
                phrases.Contains("Related passage") && phrases.Contains("Draft a connection check") &&
                phrases.Contains("Sending the prompt may use credits") && !phrases.Contains("private-related-id") &&
                phrases.Contains("Saved phrase") && phrases.Contains("Compare the white door") &&
                phrases.Contains("Phrase found") && phrases.Contains("Reconsider the short year") &&
                phrases.Contains(">Compare</button>") && phrases.Contains(">Carry out</button>") &&
                !phrases.Contains("private-action-id"),
                "saved phrases share the plan slots and distinguish a ready comparison without revealing its action ID");
        });
    }

    private static async Task CheckEditorAsync(ReaderLibrary reader, MemoryStore store, PublishedBook book)
    {
        var view = await reader.StartAsync("quay");
        async Task Submit(string request) =>
            view = await reader.CustomAsync(view.Id, view.Revision, request, view.SubmissionId);
        string longest = new('x', ReaderIntentions.MaximumIntentionLength);
        string condition = new('y', ReaderIntentions.MaximumConditionLength);
        Check.That(ReaderIntentions.IntentionError(longest, condition, 0) == null &&
            ReaderIntentions.IntentionError("go", "rain then wind", 0) != null &&
            ReaderIntentions.IntentionError("go", "", 0) != null,
            "the editor accepts both exact limits and catches a missing or ambiguous condition");
        foreach (var (trigger, action) in new[] { (condition + "y", "go"), ("Station", longest + "x"),
            ("Station", "cancel intention 1"), ("...", "go") })
        {
            Check.That(ReaderIntentions.IntentionError(action, trigger, 0) != null, "invalid draft cannot be saved");
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit($"when: {trigger} then {action}"),
                "the command path also rejects the invalid draft");
        }
        await Submit("when: Station then Listen for footsteps");
        var order = view.Plans!.Intentions.Single();
        Check.That(order.ReadyAction == "sound" && view.Revision == 1 && view.Minute == 0,
            "saving the two fields arms the order without carrying it out or advancing story time");
        await Submit("freedom: faithful");
        var saved = (await store.GetAsync("planner", view.Id)).Save;
        saved.Moments[^1] = saved.Moments[^1] with { Menu = [] };
        var undisclosed = ReaderPlans.For(book, saved)!;
        Check.That(undisclosed.NextOrderId == order.Id && undisclosed.NextOrderLabel == null,
            "readiness cannot disclose an action omitted from the public menu");
        for (int i = 1; i < ReaderIntentions.MaximumIntentions; i++) await Submit($"goal: Inspect box {i}");
        Check.That(view.Plans!.RemainingIntentions == 0 &&
            ReaderIntentions.IntentionError("go", null, view.Plans.Intentions.Count) != null,
            "all open plans share capacity in the editor");
        await Check.ThrowsAsync<InvalidOperationException>(() => Submit("goal: Inspect another box"),
            "a full list is also enforced on submission");
        await Submit($"cancel intention {order.Id}");
        Check.That(view.Plans!.RemainingIntentions == 1 && view.Plans.NextOrderId == null &&
            view.Plans.Intentions.All(c => c.Id != order.Id), "confirmed cancellation restores exactly one slot");
    }

    private static async Task CheckProviderAsync(PublishedBook book,HttpClient http,ProviderStub provider)
    {
        var (writer,_)=ProviderStub.Services(http,true);
        var initial=PreviewNavigation.Open(book,book.StartReading(null));
        Task<SavedRun> Next(SavedRun state,string prompt) =>
            PreviewNavigation.AdvanceAsync(book,state,null,prompt,()=>writer);
        provider.Reply=(instruction,input)=>
        {
            Check.That(!input.GetRawText().Contains("The boat is gone",StringComparison.Ordinal) &&
                !input.GetRawText().Contains(Private,StringComparison.Ordinal),"future and other-viewpoint details stay out of the model input");
            if (instruction.Contains("Assess an external event",StringComparison.Ordinal))
                return """{"label":"A distant chime","evidence":"A bell hangs","passage":"A single note drifts over the quay.","response":"Follow the sound","outcome":"The note fades."}""";
            if (instruction.Contains("Independently check this external",StringComparison.Ordinal)) return """{"approved":true}""";
            if (instruction.Contains("Assess the feasibility",StringComparison.Ordinal))
                return """{"local":true,"evidence":"the quay"}""";
            if (instruction.Contains("optional side scene",StringComparison.Ordinal))
                return """{"accepted":true,"title":"Think about departure","location":"Quay","objectChanges":[],"passage":"The water is calm.","choices":[{"label":"Leave for good","outcome":"I leave for good.","commitment":"I leave for good.","next":[{"label":"Rest","outcome":"I sleep."}]},{"label":"Listen","outcome":"Water laps."}]}""";
            if (input.TryGetProperty("context",out _) && input.TryGetProperty("choices",out var options))
                return options.GetArrayLength()==2 ? """{"opening":true,"choices":[true,true,true]}""" :
                    """{"opening":true,"choices":[true]}""";
            return "{}";
        };
        var faithful=await Next(initial,"freedom: faithful");
        int calls=provider.Calls;
        await Check.ThrowsAsync<InvalidOperationException>(()=>Next(faithful,"Imagine departure"),"faithful mode blocks new prose");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Next(faithful,"direct: distant chime"),"faithful mode blocks novel events");
        Check.That(provider.Calls==calls,"a faithful refusal uses no model");
        var direct=await Next(initial,"direct: distant chime");
        Check.That(direct.State.Directives.Last().Event?.Response=="Follow the sound","controlled review unlocks a new event response");
        var guided=await Next(initial,"freedom: guided");
        var guidedScene=await Next(guided,"Imagine departure");
        Check.That(guidedScene.Moments[^1].Detour!.Choices.Single().Commitment==null,"guided mode keeps the reversible choice only");
        var free=await Next(initial,"Imagine departure");
        Check.That(free.Moments[^1].Detour!.Choices.Count==2,"free mode permits the explicitly reviewed divergence");

        const string prompt="try to remember the red locker";
        var opened=await PreviewNavigation.AdvanceAsync(book,initial,null,"Open the red locker",()=>null);
        var strict=await Next(opened,"freedom: faithful");
        calls=provider.Calls;
        var expected=await Next(opened,"recall: the red locker");
        var local=await Next(strict,prompt);
        Check.That(local.Moments[^1].Text==expected.Moments[^1].Text &&
            local.Moments[^1].Text.Contains("I see a spool of thread.",StringComparison.Ordinal) &&
            local.State.Minute==strict.State.Minute && local.State.Facts.SequenceEqual(strict.State.Facts) && provider.Calls==calls,
            "faithful natural recall and explicit recall use the same local episode with a configured writer");
        var prepared=await Next(strict,"Remember the bell");
        Check.That(prepared.Moments[^1].Text.Contains("I remember the bell at the door.",StringComparison.Ordinal),
            "a prepared recollection keeps its authored passage");
        var sequence=await Next(opened,prompt+" then Leave the quay");
        Check.That(sequence.Moments[^1].Text==expected.Moments[^1].Text && sequence.Moments[^1].Sequence?.Next=="Leave the quay" &&
            sequence.State.SceneId=="quay" && provider.Calls==calls,
            "recalling the first step leaves the next action for the reader");

        int declined=0;
        provider.Reply=(instruction,input)=>
        {
            if (instruction.Contains("Assess the feasibility",StringComparison.Ordinal))
                return """{"local":true,"evidence":"the quay"}""";
            if (instruction.Contains("optional side scene",StringComparison.Ordinal) &&
                input.GetProperty("transition").GetString()=="recollection")
            {
                declined++;
                return """{"accepted":false}""";
            }
            return "{}";
        };
        foreach (var branch in new[] { opened,await Next(opened,"freedom: guided") })
        {
            var recalled=await Next(branch,prompt);
            Check.That(recalled.Moments[^1].Text==expected.Moments[^1].Text && recalled.Moments[^1].Detour==null &&
                recalled.State.Minute==branch.State.Minute && recalled.State.Facts.SequenceEqual(branch.State.Facts),
                "declined recollection prose falls back to the character's own episode in Guided and Free");
        }
        Check.That(declined==2,"both modes offered the recollection to the writer before falling back");
        await Check.ThrowsAsync<UnmatchedAction>(()=>Next(opened,"try to remember the lavender orchard"),
            "a declined recollection without evidence cannot add a memory");
        await Check.ThrowsAsync<UnmatchedAction>(()=>Next(opened,"try to remember the red orchard"),
            "a shared word alone cannot stand in for the recalled event");
    }
}
