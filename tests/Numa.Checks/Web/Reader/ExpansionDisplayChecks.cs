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
        var store=new MemoryStore();
        var identity=await store.BookOwnerAsync(ExpansionReaderChecks.Owner,"tide");
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider=new ExpansionReaderChecks.Pipeline(credit);
        var library=new ReaderLibrary(catalog,store,identity,new(provider),new(provider,credit),credit);
        var opening=await library.StartAsync("tide");
        var fallback=await library.StartAsync("tide");
        var sensory=await library.StartAsync("tide");
        sensory=await library.CustomAsync(sensory.Id,sensory.Revision,"Open the window",sensory.SubmissionId);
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
            EnvironmentName=Environments.Production,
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
        builder.Services.AddSingleton(new Trial(opening,fallback,unmarked,sensory,()=>provider.Error="unsuitable"));
        builder.Services.AddSingleton(identity.GetAuthenticationStateAsync());
        builder.Services.AddSingleton<ReaderMediaScope>();
        await using var app=builder.Build();
        app.UseStaticFiles();
        app.UseAntiforgery();
        app.MapStaticAssets();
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
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.AddMarkupContent(0,"""
            <!doctype html><html lang="en"><head><base href="/">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <link rel="stylesheet" href="/app.css"><link rel="stylesheet" href="/reader.css">
            <link rel="stylesheet" href="/reader-tools.css"><link rel="stylesheet" href="/solo.css">
            <link rel="stylesheet" href="/dialogue.css">
            <script>window.numaStartup={ready(){}};</script>
            <script src="/reader-tools.js"></script><script src="/personal-notes.js"></script>
            <script type="module" src="/reader-pages.js"></script>
            <script type="module" src="/reader-image.js"></script>
            <script type="module" src="/reading-display.js"></script>
            </head><body><main class="page-width">
            """);
        builder.OpenComponent<Display>(1);
        builder.AddComponentRenderMode(new InteractiveServerRenderMode(prerender:false));
        builder.CloseComponent();
        builder.AddMarkupContent(2,"""</main><script src="/_framework/blazor.web.js"></script></body></html>""");
    }

    public sealed record Trial(ReadingView Opening,ReadingView Fallback,ReadingView Unmarked,ReadingView Sensory,Action Decline);

    public sealed class Display(Trial trial,Task<AuthenticationState> identity) : ComponentBase
    {
        private int example;
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CascadingValue<Task<AuthenticationState>>>(0);
            builder.AddComponentParameter(1,"Value",identity);
            builder.AddComponentParameter(2,"ChildContent",(RenderFragment)(body=>
            {
                body.OpenComponent<SectionOutlet>(0);
                body.AddComponentParameter(1,nameof(SectionOutlet.SectionName),"prompt-options");
                body.CloseComponent();
                if (example<3)
                {
                    body.OpenComponent<Read>(2);
                    body.AddComponentParameter(3,nameof(Read.Id),example switch
                    {0=>trial.Opening.Id,1=>trial.Fallback.Id,_=>trial.Sensory.Id});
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
                }
            }));
            builder.CloseComponent();
        }
    }
}
