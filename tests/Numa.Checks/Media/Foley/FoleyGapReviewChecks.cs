using System.Text.Json;
using Numa.Core;
using Numa.Foley;

namespace Numa.Checks;

internal static class FoleyGapReviewChecks
{
    private sealed record Source(BookEdition Book,string Digest) : ISoundEdition;

    private sealed class Offline(FoleyInventory inventory) : IFoleyPreparationStore, IFoleySemanticSearch
    {
        public Task<FoleyInventory> InventoryAsync(ISoundEdition edition,CancellationToken token) =>
            Task.FromResult(inventory);
        public Task<int> AppendAsync(ISoundEdition edition,IReadOnlyList<SoundPerformance> additions,CancellationToken token)
            => throw new InvalidOperationException("An audit cannot write placements.");
        public Task<IReadOnlyDictionary<string,IReadOnlyList<FoleyMatch>>> SearchAsync(
            IReadOnlyList<string> descriptions,CancellationToken token)
            => throw new InvalidOperationException("The gap model must fit locally.");
    }

    internal static async Task RunAsync()
    {
        var source=new Source(new BookEdition
        {
            Id="market",Edition="1.0.0",Scenes=[new Scene
            {
                Id="pier",Chapter=7,Passage="Private prose for the analyst only. A light comes on down the stairs.",
                PassageSounds=[new(0,7,"door"),new(10,4,"door"),new(16,3,"bell"),new(26,3,"bell")]
            }]
        },new string('c',64));
        static SoundClip Take(char key,string description,string tags,bool loop=false,int seconds=2) =>
            new(new string(key,64),description,seconds,loop,"fixture",true,DateTime.UnixEpoch) { Keywords=tags };
        var door=Take('a',"Door opening","source:door");
        var buoy=Take('b',"An old bell on a floating buoy","source:bell");
        SoundClip[] clips=[door,buoy,
            Take('c',"studio reference","soundscape:v1, setting:waterfront, layer:bed, time:any",true,12),
            Take('d',"studio reference","soundscape:v1, setting:pier, layer:texture, time:night",true,7)];
        var opening=new FoleyNeed("pier","door:0","door","door opening",8,false);
        var ring=new FoleyNeed("pier","bell:16","bell","single bell chime",2,false);
        FoleyNeed[] needs=[opening,opening with {Key="door:10"},ring,ring with {Key="bell:26"}];
        var once=FoleyPreparation.Place(opening,door).Parts[0] with {Mode="once"};
        SoundPerformance[] events=[new("pier","custom:0:7",[once]),
            FoleyPreparation.Place(needs[1],door), FoleyPreparation.Place(ring,buoy)];
        var inventory=new FoleyInventory(clips,events,new HashSet<(string,string)>(),false);
        var offline=new Offline(inventory);
        var review=new FoleyPreparation(offline,null!,offline);
        FoleySetting[] settings=[new("pier",7,"waterfront","pier")];
        var report=await review.AuditAsync(source,needs,settings,default);
        var bell=report.Items.Single(i=>i.Source=="bell");
        Check.That(report is {Cues:4,Covered:2,AuthoredPlacements:1,ReviewedExamples:2,UnassignedExamples:2} &&
            bell is {Uses:2,Conflicts:1,CompatibleTakes:0,EditorialAffinity:<.5} &&
            report.Items.Single(i=>i.Source=="door") is {EditorialAffinity:>.5,Action:"Check short recordings"},
            "An overlap counts once. Editorial examples train a local model. Context and usable duration matter.");
        Check.That(report.Items.Any(i=>i is {Layer:"bed",Source:"pier",CompatibleTakes:1,Action:"Review the broader setting fallback"}) &&
            report.Items.Any(i=>i is {Layer:"texture",Action:"Check time-of-day coverage"}) &&
            report.Items.Any(i=>i is {Layer:"detail",Uncovered:1}) &&
            !JsonSerializer.Serialize(report).Contains("Private prose",StringComparison.Ordinal) &&
            !JsonSerializer.Serialize(report).Contains("studio reference",StringComparison.Ordinal),
            "Mapped settings distinguish dedicated beds, timed textures and missing details without source text");
        var sheet=new SoundPerformanceSheet(1,source.Book.Id,source.Book.Edition,source.Digest,[events[0]]);
        var staged=await review.AuditAsync(source,needs,settings,default,sheet);
        Check.That(staged is {Placements:1,Covered:1} && staged.Items.All(i=>i.EditorialAffinity==null),
            "A staged register takes precedence and small samples do not produce an affinity");
        var repeat=sheet with { Events=[events[0],new("pier","custom:10:4",[once]),
            new("pier","custom:16:3",[once]),new("pier","custom:20:3",[once with { Mode="stop" }])] };
        var authored=await review.AuditAsync(source,[],[],default,repeat);
        Check.That(authored is { AuthoredPlacements:4,Stops:1,FrequentAuthoredTakes:[{ Uses:3,FirstChapter:7 }] },
            "Authored motif reviews include custom-only sheets and exclude stops from repetition");
        var clipped=FoleyGapReview.Assess(source,needs,inventory with {Truncated=true},
            new FoleyLibraryIndex(clips),settings,[],default);
        Check.That(clipped.PartialLibrary && clipped.Items.All(i=>i.Action!="Review a missing take"),
            "Incomplete libraries cannot justify new recording requests");
        Console.WriteLine("Passed offline sound coverage, reviewed overlaps, local training, setting variants and report privacy.");
    }
}
