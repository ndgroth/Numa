using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ImageAlternateChecks
{
    private sealed class Transport : HttpMessageHandler
    {
        internal readonly List<JsonElement> Calls=[];
        internal Func<int,HttpResponseMessage> Respond= _=>throw new InvalidOperationException();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var json=JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(token));
            Check.That(request.RequestUri!.AbsoluteUri=="https://openrouter.ai/api/v1/images" &&
                request.Headers.Authorization?.Parameter=="router-test","the alternate stays on the same image service");
            Calls.Add(json);
            return Respond(Calls.Count);
        }
    }

    private static async Task<ReaderImagePlan> Plan(string age)
    {
        var book=new BookEdition
        {
            FormatVersion=12,Id="tides",Edition="1.0",StartScene="quay",Title="West",Author="Fixture",
            Description="One afternoon.",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="Third person",Tone="Quiet"},
            Characters=[new(){Id="protagonist",Name="Ren",ReadingVoice=new(){Age=age}}],
            Scenes=[new(){Id="quay",Title="Arrival",Location="Quay",ViewpointName="Ren",ViewpointPortrait="actor.jpg",
                Passage="A letter rests on the board.",Actions=[new(){Id="open",Label="Read the letter",
                    Passage="A green stamp shows when the letter is unfolded."}]}]
        };
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>{{"actor.jpg","unused"}});
        var first=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var read=await PreviewNavigation.AdvanceAsync(edition,first,null,"Read the letter",()=>null);
        return ReaderImagePlan.For(edition,read,0)!;
    }

    internal static async Task RunAsync()
    {
        var scene=await Plan("adult");
        var young=await Plan("teen");
        Check.That(scene.Reference=="actor.jpg" && scene.IllustratedBrief!.Contains("green stamp") &&
            scene.IllustratedBrief.Contains("reference shows") && young.IllustratedBrief==null &&
            !JsonSerializer.Serialize(scene).Contains("IllustratedBrief"),"only public illustration evidence enters the alternate");
        using var wire=new Transport();
        using var http=new HttpClient(wire);
        var images=new OpenRouterImages(http);
        var selected=new ModelTaskSettings("fixture/primary",null,"high"){AdultModel="fixture/drawing"};
        var png=await File.ReadAllBytesAsync(Program.Fixture("station","assets","cover.png"));
        static HttpResponseMessage Result(object json,HttpStatusCode status=HttpStatusCode.OK)=>
            new(status){Content=JsonContent.Create(json)};
        HttpResponseMessage Success()=>Result(new{data=new[]{new{b64_json=Convert.ToBase64String(png),media_type="image/png"}}});
        static HttpResponseMessage Decline()=>Result(new {error=new{code="content_policy_violation"}},HttpStatusCode.BadRequest);
        Task<CandidateImage> Generate(ModelTaskSettings? model=null,ReaderImagePlan? plan=null,CancellationToken token=default)=>
            images.GenerateReaderAsync(model??selected,"router-test",plan??scene,[[1,2,3]],token);
        wire.Respond=_=>Success();
        OpenRouterImages.ValidateReference(png,"image/png");
        await images.GenerateReaderAsync(selected,"router-test",scene,[png],CancellationToken.None);
        Check.That(wire.Calls.Single().GetProperty("input_references")[0].GetProperty("image_url")
            .GetProperty("url").GetString() == "data:image/png;base64," + Convert.ToBase64String(png),
            "The reference preserves its original PNG bytes and media type.");
        wire.Calls.Clear();
        Check.That((await Generate()).Bytes.SequenceEqual(png) && wire.Calls.Count==1,"a successful image incurs one call");
        foreach(var rejection in new Func<HttpResponseMessage>[] {
            Decline, ()=>Result(new{data=new[]{new{finish_reason="content_filter"}}}),
            ()=>Result(new{error=new{metadata=new{raw="""{"error":{"code":"image_generation_refused"}}"""}}},HttpStatusCode.UnprocessableEntity)})
        {
            wire.Calls.Clear();
            wire.Respond=n=>n==1 ? rejection() : Success();
            var result=await Generate();
            Check.That(wire.Calls.Count==2 && result.Bytes.SequenceEqual(png) &&
                wire.Calls[0].GetProperty("model").GetString()=="fixture/primary" &&
                wire.Calls[0].GetProperty("quality").GetString()=="high" &&
                wire.Calls[1].GetProperty("model").GetString()=="fixture/drawing" &&
                !wire.Calls[1].TryGetProperty("quality",out _) &&
                wire.Calls[1].GetProperty("aspect_ratio").GetString()=="2:3" &&
                wire.Calls[1].GetProperty("input_references").GetRawText()==wire.Calls[0].GetProperty("input_references").GetRawText() &&
                wire.Calls[1].GetProperty("prompt").GetString()==scene.IllustratedBrief,
                "a declared model refusal uses a single drawing retry with the approved reference and independent quality");
        }
        foreach(var status in new[]{400,401,402,403,429,500})
        {
            wire.Calls.Clear();
            wire.Respond=_=>Result(new{error=new {code=status==403?"content_filter":"denied"}},(HttpStatusCode)status);
            await Check.ThrowsAsync<HttpRequestException>(()=>Generate(),"a service failure stays terminal");
            Check.That(wire.Calls.Count==1,"no new billable attempt for a service error");
        }
        wire.Calls.Clear();
        wire.Respond=_=>Result(new{error=new{code=403,metadata=new{raw="""{"code":"content_filter"}"""}}});
        await Check.ThrowsAsync<FormatException>(()=>Generate(),"a wrapped service block cannot authorize a retry");
        Check.That(wire.Calls.Count==1,"a nested model code cannot override a service block");
        wire.Calls.Clear();
        wire.Respond=n=>n==1 ? Decline() : Success();
        await Generate(selected with {AdultImageQuality="medium"});
        Check.That(wire.Calls[1].GetProperty("quality").GetString()=="medium","the alternate's own quality applies");
        wire.Respond=_=>Decline();
        foreach(var normal in new Func<Task<CandidateImage>>[]{
            ()=>Generate(selected with{AdultModel=null}),()=>Generate(selected with{AdultModel=selected.Model}),
            ()=>Generate(plan:young),
            ()=>images.GenerateAsync("fixture/author","router-test",scene.Brief)})
        {
            wire.Calls.Clear();
            await Check.ThrowsAsync<HttpRequestException>(normal,"no eligible reader alternate");
            Check.That(wire.Calls.Count==1,"unconfigured, ineligible and authoring paths cannot trigger an alternate");
        }
        wire.Calls.Clear();
        await Check.ThrowsAsync<HttpRequestException>(()=>Generate(),"a second decline returns to the current illustration");
        Check.That(wire.Calls.Count==2,"no third attempt");
        wire.Calls.Clear();
        using var cancellation=new CancellationTokenSource();
        wire.Respond=_=>{cancellation.Cancel();return Decline();};
        await Check.ThrowsAsync<OperationCanceledException>(()=>Generate(token:cancellation.Token),"cancellation stops the image request");
        Check.That(wire.Calls.Count==1,"cancellation cannot trigger the alternate");
        Console.WriteLine("Passed reader-only image alternates, reference protection, refusal routing and cancellation.");
    }
}
