using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class NarrativeOpportunityChecks
{
    private const string First = "I polished the copper compass with my sleeve.";
    private const string Second = "I folded a cloth around the copper compass.";
    private const string Omitted = "Inspect the harbour lanterns";
    private const string Hidden = "The lantern keeper handed me the confidential register.";
    private const string Future = "A stolen crown lay under the bridge.";
    private const string Private = "The pilot took a secret photograph.";
    private const string Page = "The copper compass rested on the chart. The harbour lanterns glimmered beyond the quay.";
    private const string PatternLine = "The same copper compass, polished and wrapped.";
    private const string OmissionLine = "The harbour lanterns were still in view.";
    private const string Owner = "opportunity-check";
    private static readonly GenerationSettings Settings = new(GenerationMode.FullyDynamic,1,1)
        { Model=ReadingModelOption.LocalId, LiteraryDirector=true };

    private static async Task<(PublishedBook Book,SavedRun Save)> RouteAsync(bool other=false,bool protect=false)
    {
        var book = new BookEdition
        {
            Id="survey", Title="The Survey", Author="Writer", Description="A coastal survey.",
            FormatVersion=BookEdition.AuthorPolicyFormat, Edition="1.0", Cover="cover.png", StartScene="port",
            NarrativeStyle=new() { Tense="Past", Perspective="First person", Tone="Quiet" }, IncidentalPolicy=new(),
            AuthorPolicy=protect ? new() { ProtectedScenes=["port","day1"] } : null,
            Characters=[new() { Id="pilot",Name="Kit" },new() { Id="mate",Name="Lee" }],
            Scenes=[new()
            {
                Id="port", Title="Port", Chapter=1, Location="Quay",
                ViewpointId=other ? "mate" : "pilot", ViewpointName=other ? "Lee" : "Kit",
                Passage="A launch waited by the quay.",
                Actions=[
                    new() { Id="clean", Label="Polish the compass", Passage=First },
                    new() { Id="depart", Label="Join the launch", Passage="I stepped aboard.", To="day1" },
                    new() { Id="inspect", Label=Omitted, Passage=Hidden }
                ]
            }]
        };
        for (int i=1;i<=7;i++)
        {
            var mate = other && i==1;
            book.Scenes.Add(new()
            {
                Id="day"+i, Title="Voyage", Chapter=i+1, Location="Launch",
                ViewpointId=mate ? "mate" : "pilot", ViewpointName=mate ? "Lee" : "Kit",
                Passage="Flat water stretched to the horizon.", Actions=[
                    new() { Id="move", Label=i==1 ? "Wrap the compass" : "Follow the coast",
                        Passage=i==1 ? Second : "I noted another inlet.", To="day"+(i+1) },
                    new() { Id="other", Label="Go below", Passage=Private, To="day"+(i+1) }
                ]
            });
        }
        book.Scenes.Add(new()
        {
            Id="day8", Title="Return", Chapter=9, Location="Quay", Passage=Page,
            ViewpointId="pilot", ViewpointName="Kit", Actions=[
                new() { Id="end",Label="Go home",Passage="I went home.",To="home" }]
        });
        book.Scenes.Add(new() { Id="home", Title="Home", Chapter=10, Location="Bridge", Passage=Future,
            ViewpointId="pilot", ViewpointName="Kit", Ending=true });
        var edition = new PublishedBook(book,new WorldGuide(),"survey-test",new Dictionary<string,string>());
        var save = PreviewNavigation.Open(edition,StoryEngine.Start(book));
        foreach (var id in new[] { "clean","depart" }.Concat(Enumerable.Repeat("move",7)))
        {
            if (save.State.SceneId=="port")
            {
                var choices = StoryEngine.Available(book,save.State).Where(a=>a.Id==id || a.Id=="inspect")
                    .Select(ChoiceCard.From).ToList();
                save=save with { Moments=[..save.Moments.SkipLast(1),save.Moments[^1] with { Menu=choices }] };
            }
            save=await PreviewNavigation.AdvanceAsync(edition,save,id,null,()=>null);
        }
        return (edition,save with { Generation=Settings });
    }

    private sealed class Model(string technique,bool approve) : IStoryProvider
    {
        public bool Enabled => true;
        public bool UsesLocalWriting => true;
        public string LocalWritingModel => "opportunity-fixture";
        public List<JsonElement> Inputs { get; } = [];
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Inputs.Add(data);
            static Task<JsonElement?> Reply(object value) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
            if (data.TryGetProperty("literaryDirection",out var director))
            {
                var offered=director.GetProperty("opportunities").EnumerateArray()
                    .FirstOrDefault(c=>c.GetProperty("technique").GetString()==technique);
                var number=offered.ValueKind==JsonValueKind.Object ? offered.GetProperty("number").GetInt32() : 0;
                return Reply(new { pace="steady", focus="detail", opportunity=number,
                    sentence=number==0 ? "" : technique=="pattern" ? PatternLine : OmissionLine });
            }
            Check.That(data.GetProperty("literaryCheck").GetProperty("technique").GetString()==technique,
                "The reviewer was asked about a different opportunity.");
            return Reply(new { grounded=approve, sameMoment=true, voice=true, noPrediction=true, noDisclosure=true,
                noNewAction=true, worthKeeping=true });
        }
    }

    private static async Task Exercise(PublishedBook book,SavedRun save,string technique,bool approve=true,
        bool authorized=true)
    {
        var model=new Model(technique,approve);
        var executor=new AiExecutor();
        using var work=new ReadingWork(new(Owner,save.State.Id,save.State.Revision,book.Digest,Guid.NewGuid()),
            executor:executor,model:ReadingModelOption.LocalId);
        using var bus=work.OpenAgents();
        new StoryWriter(model).RegisterArrival(bus,book,save,Settings);
        await Check.ThrowsAsync<AgentDeclinedException>(() => bus.AskAsync(AgentRole.Prose,
            new NarrativeOpportunities.Find()).AsTask(),"A writer bypassed the director's opportunity contract.");
        var proposals=await bus.AskAsync(AgentRole.Director,new NarrativeOpportunities.Find());
        Check.That(model.Inputs.Count==0,"Identifying opportunities unexpectedly contacted a model.");
        if (authorized)
        {
            Check.That(proposals.Any(p=>p is { Technique:"pattern", EarlierTurn:1 } && p.Evidence==First+" "+Second) &&
                proposals.Any(p=>p is { Technique:"omission", EarlierTurn:null } && p.Evidence.EndsWith(Omitted,StringComparison.Ordinal)),
                "The paired recurrence or repeated witnessed omission was absent.");
        }
        else Check.That(!proposals.Any(p=>p.Technique is "pattern" or "omission"),
            "Private or protected decisions were proposed to a different viewpoint.");
        var step=ReadingIntelligence.Delivered(book,save)!.Value;
        var directed=await bus.AskAsync(AgentRole.Orchestrator,new StoryWriter.DirectArrival(step));
        var current=directed.Moments[^1];
        var accepted=authorized && approve;
        Check.That(model.Inputs.Count==(authorized ? 2 : 1) &&
            current.Direction?.Technique==(accepted ? technique : "none") &&
            current.Direction?.EarlierTurn==(accepted && technique=="pattern" ? 1 : (int?)null) &&
            (!(accepted && technique=="pattern") || current.Direction?.SupportingTurns is [1,3]) &&
            current.Text.Contains(technique=="pattern" ? PatternLine : OmissionLine)==accepted &&
            current.HasSameSavedMenu(save.Moments[^1]) && directed.State==save.State && step.Destination.Passage==Page,
            "The director bypassed review, attributed a skipped outcome or changed the story.");
        if (authorized)
        {
            var cue=model.Inputs[1].GetProperty("literaryCheck");
            Check.That(cue.GetProperty("evidence").GetString()==proposals.Single(p=>p.Technique==technique).Evidence &&
                cue.GetProperty("anchor").GetString() is { Length:>0 } line && Page.Contains(line,StringComparison.Ordinal),
                "The reviewer did not receive the selected proposal and a visible anchor.");
        }
        var trace=executor.Activity.Snapshot(Owner,save.State.Id,book.Digest);
        var nested=trace.Single(x=>x.Recipient==AgentNames.Display(AgentRole.Opportunities) && x.ParentId!=null);
        Check.That(trace.Any(x=>x.ParentId==nested.Id && x.Recipient==AgentNames.Display(AgentRole.Omissions)) &&
            trace.Any(x=>x.ParentId==nested.Id && x.Recipient==AgentNames.Display(AgentRole.Memory)) &&
            trace.Any(x=>x.ParentId==nested.Id && x.Recipient==AgentNames.Display(AgentRole.Payoff)) &&
            trace.All(x=>x.Status==AgentExchangeStatus.Answered),"The director did not consult the evidence handlers.");
        var wire=JsonSerializer.Serialize(new { proposals, model.Inputs });
        Check.That(!wire.Contains(Hidden) && !wire.Contains(Private) && !wire.Contains(Future) &&
            (authorized || !wire.Contains(First) && !wire.Contains(Second) && !wire.Contains(Omitted)) &&
            !JsonSerializer.Serialize(trace).Contains("compass",StringComparison.OrdinalIgnoreCase),
            "The director, reviewer or activity trace disclosed a private, future or unselected passage.");
    }

    internal static async Task RunAsync()
    {
        var (book,save)=await RouteAsync();
        await Exercise(book,save,"pattern");
        var assessment=NarrativeAssessment.Assess(book,save,[]);
        Check.That(assessment.Beats.Count==9 && assessment.Beats.All(b=>b.Turn<=save.State.Revision) &&
            !JsonSerializer.Serialize(assessment).Contains("compass",StringComparison.OrdinalIgnoreCase),
            "The director's rhythm view should include reached turns only and carry no passage text.");
        await Exercise(book,save,"omission");
        await Exercise(book,save,"omission",approve:false);
        var (other,shift)=await RouteAsync(other:true);
        await Exercise(other,shift,"pattern",authorized:false);
        var (locked,restricted)=await RouteAsync(protect:true);
        await Exercise(locked,restricted,"pattern",authorized:false);
        var owners=Enumerable.Range(1,10).ToDictionary(i=>i,i=>i==3 ? "other" : "same");
        var split=book.Book.WithProfileIdentities(new Dictionary<string,IReadOnlyDictionary<int,string>> { ["pilot"]=owners });
        var prior=ReadingIntelligence.RelevantHistory(book with { Book=split },save,split.FindScene("day8")!);
        Check.That(prior.Any(e=>e.Outcome==First) && !prior.Any(e=>e.Outcome==Second),
            "A transition into a replacement profile supplied evidence to an earlier identity.");
    }
}
