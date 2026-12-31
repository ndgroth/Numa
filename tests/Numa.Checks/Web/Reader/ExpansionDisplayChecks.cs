using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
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
using Numa.Web.Components;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

// An isolated interactive reading with a local, non-graphic provider double.
// No account creation, database, external media or paid provider is involved.
[Route("/expansion-display")]
public sealed class ExpansionDisplayChecks : ComponentBase
{
    internal static async Task RunAsync()
    {
        var source=JsonSerializer.SerializeToNode(ExpansionReviewChecks.Fixture().Book,JsonSerializerOptions.Web)!;
        source["cover"]="cover.png";
        source["formatVersion"]=Numa.Core.BookEdition.AdaptationFormat;
        var scenes=source["scenes"]!.AsArray();
        scenes[1]=JsonSerializer.SerializeToNode(new Scene
        {
            Id="shore",Chapter=2,Title="Shore",Location="The shore",ViewpointId="lia",ViewpointName="Lia",
            Passage="The tide had turned. A brass ring tapped twice against the mast.",
            Interior=new("attention","A brass ring tapped twice","There was a pause just where she expected it.",
                "The familiar sound.","Missing the launch.")
            {
                Attention=new("hearing","She counted the missing beat.","She listened for the engine instead.")
                    {Conceal="She kept her eyes on the water."}
            },
            Actions=[
                new(){Id="look",Label="Inspect the mast",Passage="Lia found a fresh mark.",To="home",
                    AfterInterior="shore",AfterAttention=new("linger")},
                new(){Id="leave",Label="Walk back up the beach",Passage="Lia went up the steps.",To="home"}]
        },JsonSerializerOptions.Web);
        scenes.Add(JsonSerializer.SerializeToNode(new Scene
        {
            Id="home",Chapter=3,Title="Home",Location="The house",ViewpointId="lia",ViewpointName="Lia",
            Passage="The door stood open. Lia stopped to check the chain.",
            Interior=new("adaptation","check the chain","Was she always going to check every fastening?",
                "She might catch a fault in time.","It would spoil the walk home.")
            {
                Adaptation=new(new("Checking the fittings",2,1,[
                    new("room","out","opened the window","routine","She had learnt how the catch worked."),
                    new("shore","look","found a fresh mark","strain","The ring had worn through the paint.")]),
                    [new("strategic","She could finish the round before the light went."),
                     new("resist","She would let somebody else take the next round.")])
                    { Reflections=new Dictionary<string,string>{{"mixed","Her hands knew the work. She still dreaded finding another mark."}} }
            },
            Actions=[
                new(){Id="swap",Label="Exchange the evening round",Passage="Lia changed the roster.",To="end",
                    AfterInterior="home",AfterAdaptation=new("resist","mixed")},
                new(){Id="stop",Label="Go inside",Passage="Lia went inside.",To="end"}]
        },JsonSerializerOptions.Web));
        scenes.Add(JsonSerializer.SerializeToNode(new Scene
        {
            Id="end",Chapter=4,Title="Rest",Location="The house",ViewpointId="lia",ViewpointName="Lia",
            Passage="The lamps were lit.",Ending=true
        },JsonSerializerOptions.Web));
        scenes.Add(JsonSerializer.SerializeToNode(new Scene
        {
            Id="watch",Chapter=3,Title="Watch",Location="Signal cabin",ViewpointId="lia",ViewpointName="Lia",
            Passage="The hatch stood open. Lia read the watch log.\n\n"+string.Join("\n\n",
                Enumerable.Range(1,40).Select(i=>$"Entry {i}. The light swept the outer harbour twice. No vessel replied.")),
            Actions=[new(){ Id="shut", Label="Close the hatch", Passage="The hatch clicked shut.", To="end" }]
        },JsonSerializerOptions.Web));
        scenes.Add(JsonSerializer.SerializeToNode(new Scene
        {
            Id="signals",Chapter=3,Title="Signals",Location="Signal cabin",ViewpointId="lia",ViewpointName="Lia",
            Passage="The hatch stood open. The brass bell hung beside the watch log.",
            Actions=[
                new(){ Id="latch", Label="Close the hatch", Passage="The hatch clicked shut.", To="end" },
                new(){ Id="ring", Label="Ring the bell", Passage="The bell rang once.", To="end" },
                new(){ Id="sign", Label="Sign the log", Passage="Lia signed the log.", To="end" },
                new(){ Id="finish", Label="Continue as Lia", Passage="The moment passes.", To="end" }]
        },JsonSerializerOptions.Web));
        source["scenarios"]=JsonSerializer.SerializeToNode(new Scenario[] {
            new() { Id="watch",Title="Take the watch",Scene="watch" },
            new() { Id="signals",Title="Watch the signals",Scene="signals" }
        },JsonSerializerOptions.Web);
        // The arrival on the shore has authored interiority. Include an ordinary
        // narration choice so that the reader can prepare it while the page is open.
        source["scenes"]![0]!["actions"]!.AsArray().Insert(0,JsonSerializer.SerializeToNode(
            new StoryAction { Id="close",Label="Close the door",Passage="The door clicked shut.",To="end" },
            JsonSerializerOptions.Web));
        source["scenes"]![0]!["treatments"]=JsonSerializer.SerializeToNode(new Numa.Core.LiteraryTreatment[]
        {
            new("sensory",1,ExpansionReviewChecks.Cue,"A loose shutter rattled once against the frame.")
                {AllowRephrasing=true,Preserve="shutter"},
            new("psychology",2,ExpansionReviewChecks.Cue,"It still surprised her that she had been the first to ask.")
        },JsonSerializerOptions.Web);
        source["scenes"]![0]!["contentNotice"]=JsonSerializer.SerializeToNode(
            new ContentNotice("A private moment between two adults.",2,0,1)
            { AdultsOnly=true,Summary="The friends were together in the room." },JsonSerializerOptions.Web);
        var catalog=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(source));
        var store=new PrivateReadingFixture();
        var identity=await store.BookOwnerAsync(ExpansionReaderChecks.Owner,"tide");
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider=new ExpansionReaderChecks.Pipeline(credit);
        var delayed=new DelayedWriting(provider,credit);
        var library=new ReaderLibrary(catalog,store,identity,new(delayed),new(provider,credit),credit);
        var opening=await library.StartAsync("tide");
        var fallback=await library.StartAsync("tide");
        var sensory=await library.StartAsync("tide");
        delayed.JournalReading=sensory.Id;
        sensory=await library.SetGenerationAsync(sensory.Id,sensory.Revision,new(GenerationMode.FullyDynamic,32,68)
            {Model=ReadingModelOption.LocalId,CharacterJournal=true});
        sensory=await library.WithSnapshot(sensory).ChooseAsync(sensory.Id,sensory.Revision,"out",sensory.SubmissionId);
        sensory=await library.ReviewArrivalAsync(sensory,default);
        sensory=await library.SetGenerationAsync(sensory.Id,sensory.Revision,GenerationSettings.Authored);
        Check.That(ReaderLibrary.Reflections(await library.GetAsync(sensory.Id)) is [{Revision:1,Name:"Lia"}],
            "The personal journal must survive reload and opt-out before opening the browser.");
        async Task<ReadingView> Watch(bool prepare,string scenario="watch")
        {
            var start=await library.StartAsync("tide",scenario);
            var active=await library.SetGenerationAsync(start.Id,start.Revision,new(GenerationMode.FullyDynamic,32,68)
            {
                Model=ReadingModelOption.LocalId,PrepareChoices=prepare
            });
            delayed.Holds.Add(active.Id,new());
            return active;
        }
        ReadingView[] watches=[await Watch(true),await Watch(false),await Watch(true,"signals"),await Watch(true)];
        source["scenes"]![0]!.AsObject().Remove("expansion");
        var plain=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(source));
        var plainStore=new MemoryStore();
        var unmarked=await new ReaderLibrary(plain,plainStore,await plainStore.BookOwnerAsync(ExpansionReaderChecks.Owner,"tide"),
            new(provider),new(provider,credit),credit)
            .StartAsync("tide");
        Check.That(unmarked.AudienceAge>=18 && !unmarked.ExpansionAvailable,"adult guidance alone cannot enable expansion");
        var eligible=opening with { Generation=new(GenerationMode.FullyDynamic,32,68) { Explicit=true } };
        Check.That(opening.BriefPassage!=null && Read.ExpansionEnabled(eligible,true,false) &&
            !Read.ExpansionEnabled(eligible,false,false) && !Read.ExpansionEnabled(eligible,true,true) &&
            !Read.ExpansionEnabled(eligible with { AudienceAge=null },true,false) &&
            !Read.ExpansionEnabled(eligible with { ExpansionAvailable=false },true,false) &&
            !Read.ExpansionEnabled(eligible with { ChoiceWindows=new Dictionary<string,ChoiceWindow>() },true,false) &&
            !Read.ExpansionEnabled(eligible with { Generation=GenerationSettings.Authored },true,false),
            "only a confirmed, signed-in, fully dynamic personal passage with unrestricted offsets can use explicit wording");

        var builder=WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName=Environments.Development,
            ApplicationName=typeof(Read).Assembly.GetName().Name
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.WebHost.UseUrls("http://127.0.0.1:0").UseStaticWebAssets();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddAuthorizationCore();
        builder.Services.AddSingleton(library);
        // The Settings country field uses device storage. The signed-in reader and its
        // per-reading settings use the in-memory identity below and never query PostgreSQL.
        builder.Services.AddSingleton(_ => new PostgresReadingStore(
            "Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
        builder.Services.AddScoped(sp => new AccountView(new TestIdentity("device"),
            sp.GetRequiredService<PostgresReadingStore>(),library,sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
        builder.Services.AddSingleton(new Trial(opening,fallback,unmarked,sensory,watches,()=>provider.Error="unsuitable"));
        builder.Services.AddSingleton(identity.GetAuthenticationStateAsync());
        builder.Services.AddSingleton<ReaderMediaScope>();
        await using var app=builder.Build();
        app.UseStaticFiles();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapGet("/story-calls",()=>provider.StoryCalls.Count);
        app.MapGet("/waiting/{index:int}",(int index)=>
            delayed.Holds[watches[index].Id].Started.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        app.MapGet("/switched/{index:int}",(int index)=>
        {
            var hold=delayed.Holds[watches[index].Id];
            return Task.WhenAll(hold.Cancelled.Task,hold.Foreground.Task).WaitAsync(TimeSpan.FromSeconds(10));
        });
        app.MapPost("/release/{index:int}",(int index)=>delayed.Holds[watches[index].Id].Release.TrySetResult());
        app.MapRazorComponents<ExpansionDisplayChecks>().AddInteractiveServerRenderMode();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await app.StartAsync(limit.Token);
        try
        {
            var start=new ProcessStartInfo("python")
            {
                UseShellExecute=false, CreateNoWindow=true,
                WorkingDirectory=NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory),
                ArgumentList={ "-B","tests/browser/expansion_display.py",app.Urls.Single() }
            };
            using var browser=Process.Start(start) ?? throw new InvalidOperationException("Python did not start.");
            try { await browser.WaitForExitAsync(limit.Token); }
            finally { if (!browser.HasExited) browser.Kill(entireProcessTree:true); }
            Check.That(browser.ExitCode==0,"the reader expansion browser check completed");
        }
        finally { await app.StopAsync(); }

        var restored=await library.GetAsync(opening.Id);
        Check.That(await library.PlaceAsync(restored)==null,"A withdrawn cross-device position survived the browser test.");
        Check.That(!provider.StoryCalls.IsEmpty && provider.StoryCalls.All(call=>
            call?.Model==ReadingModelOption.LocalId && call.ReadingId==opening.Id),
            "only the selected local model can prepare narration for an unchosen alternative");
        Check.That(!restored.Generation.Explicit && restored.ExplicitPassage==null &&
            provider.WordingCalls==2 &&
            restored.Choices.Select(c=>c.Id).SequenceEqual(opening.Choices.Select(c=>c.Id)) &&
            restored.Minute==opening.Minute && restored.History.SequenceEqual(opening.History) &&
            provider.Calls.Count(c=>c.Charge.ReadingId==opening.Id)==3 &&
            provider.Calls.Where(c=>c.Charge.ReadingId==opening.Id).DistinctBy(c=>c.Charge.Operation).Count()==1,
            "reading versions, consent, pagination and replay preserve the original and charge a single simulated operation");
        var original=await library.GetAsync(fallback.Id);
        Check.That(provider.Calls.Count(c=>c.Charge.ReadingId==fallback.Id)==1 && !original.CanExpand &&
            original.ExplicitPassage==null && original.Paragraphs.SequenceEqual(fallback.Paragraphs),
            "a declined expansion stays on the original without another request on reload");
        Console.WriteLine("Passed adult confirmation, Live AI switch, spend review, expansion display, brief and original controls, reload and opt-out.");
        var selected=await library.GetAsync(sensory.Id);
        Check.That(selected.Interior?.Adaptation is {Review.Phase:"mixed",Position:"She would let somebody else take the next round."} &&
            selected.Choices.Any(c=>c.Label=="Exchange the evening round") && selected.Minute==sensory.Minute &&
            !provider.Calls.Any(c=>c.Charge.ReadingId==sensory.Id),"the private response survived the browser interaction");
        Console.WriteLine("Passed first impression, exclusive attention responses and earned action in the personal reader.");
        Console.WriteLine("Passed private reassessment of a routine, visible history and consequent action in the personal reader.");
        foreach (var before in watches)
        {
            var after=await library.GetAsync(before.Id);
            Check.That(after.Ended && after.History.Count==before.History.Count+1 &&
                after.Revision==before.Revision+1,"a slow local choice must commit exactly once");
        }
        var switched=delayed.Holds[watches[2].Id];
        Check.That(switched.Cancelled.Task.IsCompletedSuccessfully && switched.Foreground.Task.IsCompletedSuccessfully &&
            switched.BackgroundCalls==1,"switching to another action must cancel the first draft and clear the queue");
        var withdrawn=delayed.Holds[watches[3].Id];
        Check.That(withdrawn.Cancelled.Task.IsCompletedSuccessfully && withdrawn.Foreground.Task.IsCompletedSuccessfully,
            "The activity panel must cancel preparation while leaving an on-demand action available.");
        Console.WriteLine("Passed AI activity shortcut, live queue, cancellation and confirmed turn protection.");
        Console.WriteLine("Passed pending choice and page controls during prepared and on-demand local writing.");
    }

    private sealed class Hold
    {
        internal TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Foreground { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int BackgroundCalls;
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // The browser releases the selected request only after inspecting both controls.
    // A background draft carries a cancellation token. On demand the provider starts
    // for the first time in the foreground, without a preparation token.
    private sealed class DelayedWriting(ExpansionReaderChecks.Pipeline provider,AiCreditAccess credit) : IStoryProvider
    {
        internal Guid JournalReading { get; set; }
        internal Dictionary<Guid,Hold> Holds { get; }=[];
        public bool Enabled => provider.Enabled;
        public bool UsesLocalWriting => provider.UsesLocalWriting;
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token=default) =>
            provider.ReadingModelsAsync(token);
        public Task<bool> ExpansionReadyAsync(CancellationToken token=default) => provider.ExpansionReadyAsync(token);
        public Task<JsonElement?> AskExpansionAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default) => provider.AskExpansionAsync(task,prompt,input,schema,maxTokens,token);
        public Task<JsonElement?> AskTreatmentAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default) => provider.AskTreatmentAsync(task,prompt,input,schema,maxTokens,token);
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default) =>
            provider.AskAsync(task,prompt,input,maxTokens,token);
        public async Task<JsonElement?> AskStoryAsync(StoryTask task,string prompt,object input,int maxTokens,
            CancellationToken token=default)
        {
            if (credit.Current?.ReadingId == JournalReading)
            {
                var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
                if (data.TryGetProperty("characterJournal",out _))
                    return JsonSerializer.SerializeToElement(new {evidence="opened the window",entry="I opened the window."});
                if (data.TryGetProperty("journalCheck",out _))
                    return JsonSerializer.SerializeToElement(new {firstPerson=true,faithful=true,@private=true,
                        voice=true,noNewFacts=true,noPrediction=true});
                return null;
            }
            if (credit.Current?.ReadingId is not Guid reading || !Holds.TryGetValue(reading,out var hold))
                return await provider.AskStoryAsync(task,prompt,input,maxTokens,token);
            Check.That(UsesLocalWriting,"The delayed turn must remain local.");
            if (token.CanBeCanceled) Interlocked.Increment(ref hold.BackgroundCalls);
            else hold.Foreground.TrySetResult();
            hold.Started.TrySetResult(token.CanBeCanceled);
            try { await hold.Release.Task.WaitAsync(TimeSpan.FromSeconds(30),token); }
            catch (OperationCanceledException) when(token.IsCancellationRequested)
            {
                hold.Cancelled.TrySetResult();
                throw;
            }
            return null;
        }
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.AddMarkupContent(0,"""
            <!doctype html><html lang="en"><head><base href="/">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css"><link rel="stylesheet" href="/reader.css">
            <link rel="stylesheet" href="/reader-tools.css"><link rel="stylesheet" href="/solo.css">
            <link rel="stylesheet" href="/reading-journal.css">
            <link rel="stylesheet" href="/personal-notes.css">
            <link rel="stylesheet" href="/reading-status.css">
            <link rel="stylesheet" href="/dialogue.css"><link rel="stylesheet" href="/ambient-light.css">
            <script>window.numaStartup={ready(){},showDialog:dialog=>dialog.showModal()};</script>
            <script type="module" src="/dialogs.js"></script>
            <script src="/reader-tools.js"></script><script src="/personal-notes.js"></script>
            <script type="module" src="/reader-pages.js"></script>
            <script type="module" src="/reading-status.js"></script>
            <script type="module" src="/reader-image.js"></script>
            <script type="module" src="/reading-display.js"></script>
            </head><body><main class="page-width">
            """);
        builder.OpenComponent<Display>(1);
        builder.AddComponentRenderMode(new InteractiveServerRenderMode(prerender:false));
        builder.CloseComponent();
        builder.AddMarkupContent(2,"""</main><script src="/_framework/blazor.web.js"></script></body></html>""");
    }

    public sealed record Trial(ReadingView Opening,ReadingView Fallback,ReadingView Unmarked,ReadingView Sensory,
        ReadingView[] Watches,Action Decline);

    public sealed class Display(Trial trial,Task<AuthenticationState> identity) : ComponentBase
    {
        private int example;
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CascadingValue<Task<AuthenticationState>>>(0);
            builder.AddComponentParameter(1,"Value",identity);
            builder.AddComponentParameter(2,"ChildContent",(RenderFragment)(body=>
            {
                if (example==4+trial.Watches.Length)
                {
                    body.OpenComponent<DesignGallery>(0);
                    body.CloseComponent();
                    return;
                }
                body.OpenComponent<SectionOutlet>(0);
                body.AddComponentParameter(1,nameof(SectionOutlet.SectionName),"prompt-options");
                body.CloseComponent();
                if (example<3+trial.Watches.Length)
                {
                    body.OpenComponent<Read>(2);
                    body.AddComponentParameter(3,nameof(Read.Id),example switch
                    {0=>trial.Opening.Id,1=>trial.Fallback.Id,2=>trial.Sensory.Id,_=>trial.Watches[example-3].Id});
                    body.CloseComponent();
                    body.OpenElement(4,"button");
                    body.AddAttribute(5,"onclick",EventCallback.Factory.Create(this,()=>{trial.Decline(); example++;}));
                    body.AddContent(6,"Next test case");
                    body.CloseElement();
                }
                else
                {
                    body.OpenComponent<ReaderGeneration>(7);
                    body.AddComponentParameter(8,nameof(ReaderGeneration.View),trial.Unmarked);
                    body.AddComponentParameter(9,nameof(ReaderGeneration.ConfirmedAdult),true);
                    body.CloseComponent();
                    body.OpenElement(10,"button");
                    body.AddAttribute(11,"onclick",EventCallback.Factory.Create(this,()=>example++));
                    body.AddContent(12,"Design gallery");
                    body.CloseElement();
                }
                body.OpenComponent<SettingsLauncher>(13);
                body.CloseComponent();
                body.OpenComponent<SectionOutlet>(30);
                body.AddComponentParameter(31,nameof(SectionOutlet.SectionName),"ai-activity");
                body.CloseComponent();
                if (example==2)
                {
                    body.OpenComponent<SectionOutlet>(14);
                    body.AddComponentParameter(15,nameof(SectionOutlet.SectionName),"reader-tools");
                    body.CloseComponent();
                }
            }));
            builder.CloseComponent();
        }
    }

    // Keep Settings state outside the reading, just as the real layout does.
    public sealed class SettingsLauncher : ComponentBase
    {
        private bool open;
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0,"button");
            builder.AddAttribute(1,"onclick",EventCallback.Factory.Create(this,()=>open=true));
            builder.AddContent(2,"Settings");
            builder.CloseElement();
            if (!open) return;
            builder.OpenComponent<SettingsDialog>(3);
            builder.AddComponentParameter(4,nameof(SettingsDialog.OnClose),EventCallback.Factory.Create(this,()=>open=false));
            builder.CloseComponent();
        }
    }
}
