using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class BenchmarkChecks
{
    internal static async Task RunAsync()
    {
        var complete=Prepare();
        var report=await EditionBenchmark.MeasureAsync(complete);
        var edition=VirtualReaders.Edition(complete);
        var preview=await EditionBenchmark.MeasureAsync(edition);
        Check.That(report.Matches(complete) && report.Matches(edition) && report.Measures.SequenceEqual(preview.Measures) &&
            report is {Routes:1,EligibleRoutes:1,Sampled:1,Played:1} &&
            report.Measures.Select(m=>m.Passed).SequenceEqual([1,0,1,1,1,1,0,0,1,0,0]) &&
            report.Measures.Select(m=>m.Total).SequenceEqual([1,1,3,1,1,1,0,0,1,0,0]),
            "the compiled route proves a distinct later action on just one reloaded path");
        var opening=report.Controls.Single();
        Check.That(BenchmarkReview.Preserves(opening,opening) &&
            !BenchmarkReview.Preserves(opening,opening with {Result=opening.Result with {VerifiedChoices=[]}}) &&
            !BenchmarkReview.Preserves(opening,opening with {Result=opening.Result with {Reloaded=false}}) &&
            !BenchmarkReview.Preserves(opening,opening with {SceneId="somewhere-else"}),
            "A revised adaptation must reproduce the same opening, the reload and every prior exclusive action.");
        var json=JsonSerializer.Serialize(report,StudioWorkspace.Json);
        Check.That(!json.Contains("brass") && !json.Contains("Faye") && !json.Contains("internal-note") &&
            JsonSerializer.Deserialize<EditionBenchmark>(json,StudioWorkspace.Json)!.Matches(complete),
            "the benchmark carries counts without exposing character names, private conditions or commands");
        var cosmetic=Prepare(link:false);
        var same=await EditionBenchmark.MeasureAsync(cosmetic);
        Check.That(same is {Played:1} && same.Measures[3] is {Passed:0,Total:1} &&
            same.Measures[4] is {Passed:0,Total:1} && same.Measures[5] is {Passed:0,Total:1},
            "different opening prose alone cannot earn credit for later access or continuity");
        var unavailable=await EditionBenchmark.MeasureAsync(Prepare(link:false,blocked:true));
        Check.That(unavailable is {EligibleRoutes:1,Sampled:1,Played:0} &&
            unavailable.Measures.Count(m=>m.Sample)==3 && unavailable.Measures.Where(m=>m.Sample).All(m=>m.Total==0),
            "authored choices unavailable together are separate from played pairs");
        var sparse=Prepare(withObject:false);
        var noWorld=await EditionBenchmark.MeasureAsync(sparse);
        Check.That(noWorld.Measures[2] is {Passed:0,Total:3} && !report.Matches(sparse) &&
            !report.Matches(cosmetic) && !report.Matches(edition with {Digest="revision"}),
            "a place name alone is insufficient and a changed book or world invalidates old comparisons");
        var single=await EditionBenchmark.MeasureAsync(Prepare(link:false,single:true));
        Check.That(single.Matches(Prepare(link:false,single:true)) && single.Measures[0].Passed==0 &&
            single.Measures[3].Total==0 && single.Measures.Where(m=>m.Sample).All(m=>m.Total==0) &&
            single.Measures[10] is {Passed:0,Total:1},
            "a short route without a comparison stays unmeasured on cross-chapter and play checks");
        var response=await EditionBenchmark.MeasureAsync(Prepare(link:false,single:true,responds:true));
        var old=report with {Version=1,Measures=report.Measures.Take(6).ToArray()};
        Check.That(old.Matches(complete) && BenchmarkReview.Compare(report,old).Skip(6).All(r=>r.Reference==null),
            "legacy editions keep the original six measurements without inventing comparison data");
        Check.That(response.Measures[1] is {Passed:1,Total:1} && response.Measures[10] is {Passed:1,Total:1} &&
            single.Measures[1] is {Passed:0,Total:1},
            "an established personal response, not merely a named bystander, is measured");
        foreach (var bad in new[]
        {
            report with {Version=99},report with {BookId="foreign"},report with {Edition="previous"},
            report with {Played=report.Sampled+1},report with {Sampled=0},
            report with {Measures=[..report.Measures.Skip(1)]},
            report with {Measures=[report.Measures[0] with {Passed=-1},..report.Measures.Skip(1)]},
            report with {Measures=[report.Measures[0] with {Area="other"},..report.Measures.Skip(1)]},
            report with {Measures=[report.Measures[0] with {Total=4},..report.Measures.Skip(1)]},
            report with {Measures=[report.Measures[0] with {Evidence="changed"},..report.Measures.Skip(1)]}
        }) Check.That(!bad.Matches(complete),"malformed, stale and inconsistent benchmarks cannot be used");
        await Check.ThrowsAsync<OperationCanceledException>(()=>EditionBenchmark.MeasureAsync(edition,new(true)),
            "cancel before selecting or playing routes");
        Console.WriteLine("Passed edition benchmark counts, true exclusivity after reload, sparse routes, privacy and revision checks.");
    }

    private static StoryPackage Prepare(bool link=true,bool blocked=false,bool withObject=true,bool single=false,bool responds=false)
    {
        static Scene At(string id,int chapter,List<StoryAction> actions,bool ending=false)=>new()
        {
            Id=id,Chapter=chapter,Title="The wharf",Location="The wharf",ViewpointName="Faye",
            Passage="Faye stands near the brass marker.",Actions=actions,Ending=ending
        };
        var first=new StoryAction
        {
            Id="one",Label="Copy the marker",Passage="Faye copies the number.",Add=link ? ["internal-note"] : [],
            To=single ? "done" : "middle"
        };
        var book=new BookEdition
        {
            Id="wharf",Title="Along the water",Author="Writer",Edition="1.0",FormatVersion=12,Cover="cover.png",
            Description="An evening walk.",StartScene="begin",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="Third person",Tone="Quiet"},
            Facts=[new(){Id="internal-note",Kind="event",Label="A mark on a slip of paper."}]
        };
        var opening=At("begin",1,[first]);
        if (single) opening.People.Add(new() {Id="guide",Name="Bill",Agency=responds ? new("decline","decline") : null});
        book.Scenes.Add(opening);
        if (!single)
        {
            opening.Actions.Add(new(){Id="two",Label="Watch the water",Passage="Faye watches a ripple.",
                Requires=blocked ? ["internal-note"] : [],To="middle"});
            book.Scenes.Add(At("middle",2,[new(){Id="cross",Label="Cross the bridge",
                Passage="Faye crosses the bridge.",To="other-bank"}]));
            var last=At("other-bank",3,[new(){Id="go",Label="Leave the river",
                Passage="Faye departs.",To="done"}]);
            if (link) last.Actions.Add(new(){Id="match",Label="Compare the copied number",Requires=["internal-note"],
                Remove=["internal-note"],Passage="Both numbers are the same."});
            book.Scenes.Add(last);
        }
        book.Scenes.Add(At("done",single ? 1 : 4,[],true));
        var world=new WorldGuide();
        if (withObject) world.Entries.Add(new WorldEntry
        {
            Id="object",Name="marker",Kind="object",Status="established",PublicFrom=1,
            Description="A brass marker.",Source="Chapter one",InspectAs="the brass marker",Tags=["scene:begin"]
        });
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(world,JsonSerializerOptions.Web));
    }
}
