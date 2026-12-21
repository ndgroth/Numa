using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class MissingRuleChecks
{
    internal static async Task RunAsync()
    {
        const string text="The pane is clear. Each time I hum twice the pane changes colour.";
        const string french="Au bout de trois minutes la teinte disparaît.";
        var proof=new StudioEvidence("window","The pane is clear.");
        var source=new ImportedBook("work.pdf","work",1,[new(1,"Window",[new("window",1,1,text),new("timer",1,1,french)])],[]);
        var draft=new StudioDraft(new("A year","Cabin",["Stay here."],[],[proof]),[],
            [new(1,1,"alix","Cabin","Cabin",text,[],[],[proof],[],[new("Go out","I leave.","",null,null,"","")])]);
        var findings=ImportQuality.Inspect(draft,source).Checks.Where(x=>x.Area=="Possible missing rules").ToArray();
        Check.That(findings.Length==2 && findings.Any(c=>c.Paragraph=="window" && c.Offset==text.IndexOf("Each",StringComparison.Ordinal)) &&
            findings.Any(c=>c.Paragraph=="timer") && findings.All(c=>c.Origin==ImportQualityReport.Proposal),
            "potential rules have exact source positions and no automatic authority");
        var covered=draft with { Scenes=[draft.Scenes[0] with { SituationEvidence=[
            new("tone","Colour","stage",new("window",text),Stage:"Clear")] }] };
        Check.That(ImportQuality.Inspect(covered,source).Issues["Possible missing rules"]==1,
            "a cited situation covers only its own source");
        var edition=new BookEdition
        {
            Id="pane",Edition="1.0",FormatVersion=2,Title="Window",Description="A cabin.",Author="Test",
            Cover="cover.png",StartScene="room",IncidentalPolicy=new(),NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Scenes=[new(){Id="room",Title="Cabin",Location="Cabin",ViewpointName="Alix",Passage=text,
                Actions=[new(){Id="exit",Label="Go out",Passage="I leave.",To="out"}]},
                new(){Id="out",Title="Outside",Location="Road",Passage="A clear morning.",Ending=true}]
        };
        var book=new PublishedBook(edition,new(),"demo",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(book,StoryEngine.Start(edition));
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        var step="Hum twice";
        bool approve=false;
        provider.Reply=(instruction,data)=>
        {
            if(data.TryGetProperty("proposed",out _))
                return JsonSerializer.Serialize(new{grounded=approve,safe=true,consistent=true});
            if(data.TryGetProperty("allowDiscovery",out var allowed) && allowed.GetBoolean())
                return JsonSerializer.Serialize(new { concept=new ConceptRule("Pane colour",text,"Clear",
                    [new("Clear"),new("Tinted")],[new("Clear",step,"Tinted","The pane changes colour.")]) },JsonSerializerOptions.Web);
            if(data.TryGetProperty("choices",out _))return """{"action":"none"}""";
            return "{}";
        };
        Task<SavedRun> Try()=>PreviewNavigation.AdvanceAsync(book,start,null,"Hum twice",()=>writer);
        await Check.ThrowsAsync<InvalidOperationException>(Try,"a failed independent verdict cannot create a mechanism");
        approve=true;
        step="Hum three times";
        await Check.ThrowsAsync<InvalidOperationException>(Try,"a reviewer cannot substitute another request");
        step="Hum twice";
        var changed=await Try();
        Check.That(changed.State.Concepts.Single().Value=="Tinted" && start.State.Concepts.Count==0 &&
            changed.State.Revision==1,"a legacy free request can establish a reviewed rule without a prefix");
        var profile=LiteraryReview.Measure("A recurring objective can span several chapters.");
        var refrain=Enumerable.Range(1,5).Select(i=>$"We reach port {i}. We need a chart for crossing {i+1}.");
        Check.That(!LiteraryReview.Evaluate(profile,"We reach port 6. We need a chart for crossing 7.",refrain).Repeated &&
            LiteraryReview.Evaluate(profile,refrain.First(),refrain).Repeated,"a shared objective can recur while exact recycling is blocked");
        Console.WriteLine("Passed missing rule citations, legacy discovery, intent binding and recurring objectives.");
    }
}
