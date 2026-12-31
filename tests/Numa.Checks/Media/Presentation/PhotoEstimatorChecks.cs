using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class PhotoEstimatorChecks
{
    internal static async Task RunAsync()
    {
        foreach (bool linked in new[]{false,true})
        {
            var edition=PassageRepairChecks.Edition(linked) with
            {
                Assets=new Dictionary<string,string>{{"pier.png","fixture"},{"bell.png","fixture"}}
            };
            var first=PreviewNavigation.Open(edition,edition.StartReading(null));
            var save=await PreviewNavigation.AdvanceAsync(edition,first,"carry",null,()=>null);
            var baseline=Estimate(edition,save);
            var original=PassageLayout.Insets(edition,save).Single();
            var inset=baseline.Placements.Single(p=>p.Kind=="Inset");
            Check.That(baseline.Decision=="Retain" && baseline.Placements.Any(p=>p is {Kind:"Plate",Side:"rail"}) &&
                inset is {Decision:"Retain",Side:"right"} &&
                inset.Word==original.Word,"Photo estimates must follow approved plates and inset anchors.");
            var revised=PassageRepairs.Apply(edition,save,
                [new(0,"Sol took the red launch.".Length,"Sol stayed at the pier instead of boarding the launch.")])!;
            var changed=Estimate(edition,revised);
            var shifted=changed.Placements.Single(p=>p.Kind=="Inset");
            Check.That(shifted.Word>original.Word && shifted.Word==PassageLayout.Insets(edition,revised).Single().Word &&
                shifted.Paragraph==inset.Paragraph && shifted.Decision=="Retain" &&
                Estimate(edition,revised,end:shifted.Word).Placements.All(p=>p.Kind!="Inset") &&
                Estimate(edition,revised,start:shifted.Word).Placements.Single()==shifted,
                "A revised arrival must rebase a reached inset, never expose it on an earlier leaf.");
            var replay=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(revised))!;
            Check.That(changed.Placements.SequenceEqual(Estimate(edition,replay).Placements) &&
                Estimate(edition,save,part:1).Decision=="Withhold" &&
                Estimate(edition,save with {EditionDigest="other"}).Decision=="Withhold",
                "A replay changed placement or an unavailable source slice supplied art.");
            var missing=edition with { Assets=new Dictionary<string,string>{{"pier.png","fixture"}} };
            Check.That(Estimate(missing,save).Placements.Any(p=>p is {Kind:"Inset",Decision:"Update"}),
                "Missing approved inset assets must be flagged for review.");
            if (!linked)
            {
                var rain=await PreviewNavigation.AdvanceAsync(edition,save,null,"it starts raining",()=>null,environment:true);
                Check.That(Estimate(edition,rain).Placements.Any(p=>p is {Kind:"Plate",Decision:"Update"}),
                    "A new weather turn must assess the prior setting even without another arrival.");
                var wet=save with {State=save.State with
                {
                    Environment=new("Rain","Rain wets the deck.","It begins to rain.","rain",null,save.State.Revision){Kind="rain"}
                }};
                var forecast=Estimate(edition,wet);
                Check.That(forecast.Placements.Any(p=>p is {Kind:"Inset",Decision:"Update"}) &&
                    forecast.Placements.Any(p=>p is {Kind:"Plate",Decision:"Update"}) &&
                    PassageLayout.Insets(edition,wet).Count==0 && PassageLayout.CurrentIllustration(edition,wet)==null,
                    "A changed environment needs new review. A photo estimate cannot restore unauthorized assets.");
            }
            var json=JsonSerializer.Serialize(changed);
            Check.That(new[]{"pier.png","bell.png","Sol","compass","brass","launch","fixture"}.All(s=>!json.Contains(s,StringComparison.Ordinal)),
                "A private name, path or source phrase escaped into photo estimates.");
            Check.Throws<OperationCanceledException>(()=>PhotoEstimator.Evaluate(edition,save,0,0,20,new(true)),
                "A cancelled illustration estimate ran.");
        }

        var book=ProfileMemoryChecks.Room();
        book.Scenes[0].Actions[0]=new(){Id="open-locker",Label="Inspect the latch",Passage="Sol opens the box by the old winch."};
        book.Validate();
        var published=new PublishedBook(book,new(),"view",new Dictionary<string,string>());
        var opening=PreviewNavigation.Open(published,StoryEngine.Start(book));
        var action=await PreviewNavigation.AdvanceAsync(published,opening,"open-locker",null,()=>null);
        Check.That(Estimate(published,opening).Decision=="Withhold" &&
            Estimate(published,action).Placements is [{Decision:"Add",Kind:"Plate",Subject:"Visible action"}],
            "A distinct resolved action can justify an illustration. Quiet pages should stay quiet.");
        await DetailAsync(false);
        await DetailAsync(true);
        Console.WriteLine("Passed plate and inset estimates, linked and revised anchors, missing assets, privacy and cancellation.");
    }

    private static async Task DetailAsync(bool restricted)
    {
        var book=ProfileMemoryChecks.Room();
        book.Scenes[0].Actions[0]=new(){Id="step",Label="Go to the workshop",Passage="Sol arrives at the workshop.",To="shop"};
        const string lead="The light catches the edge of the wooden table.";
        string opening=string.Join(' ',Enumerable.Repeat(lead,8));
        book.Scenes.Add(new()
        {
            Id="shop",Location="Workshop",Title="The workshop",Chapter=2,ViewpointId="sol",ViewpointName="Sol",
            Passage=opening+"\n\nSol opens the box on the bench.",Image="table.png",
            World=restricted ? new(){Senses=["hearing"]} : null,
            Actions=[new(){Id="stay",Label="Wait",Passage="Sol waits.",Minutes=1}]
        });
        book.Validate();
        var edition=new PublishedBook(book,new(),"view",new Dictionary<string,string>{{"table.png","fixture"}});
        var first=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var save=await PreviewNavigation.AdvanceAsync(edition,first,"step",null,()=>null);
        var estimate=Estimate(edition,save);
        if (restricted)
            Check.That(estimate is {Decision:"Withhold",Placements.Count:0},"Without sight, no photo or placement is proposed.");
        else
        {
            var detail=estimate.Placements.Single(p=>p.Kind=="Inset");
            Check.That(estimate.Placements.Count==2 && estimate.Placements[0] is {Kind:"Plate",Decision:"Retain"} &&
                detail is {Decision:"Add",Side:"right",Paragraph:>=2} && detail.Word>60 &&
                Estimate(edition,save,end:detail.Word).Placements.All(p=>p.Decision=="Retain"),
                "A later visible action should invite a separate inset without replacing the approved plate or anticipating it.");
        }
    }

    private static PhotoEstimate Estimate(PublishedBook edition,SavedRun save,int part=0,int start=0,int? end=null) =>
        PhotoEstimator.Evaluate(edition,save,part,start,end ?? ChoiceWindow.WordCount(save.Moments[^1].Text),default);
}
