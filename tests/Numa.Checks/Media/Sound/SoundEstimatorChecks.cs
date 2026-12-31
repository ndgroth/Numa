using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SoundEstimatorChecks
{
    internal static async Task RunAsync()
    {
        const string privateText="Undisclosed object and location";
        var frame=new SoundFrame("Quay","Ferry","The bell rang. A panel moved.",null,[],[],[],null,false)
        {
            Chapter=8,Anchors=[new("bell:2","bell",19,"bell rang"),
                new("custom:4","custom",24,"panel moved",new("small sliding metal panel","continuous"))],
            FocusScene=new() {Passage=privateText}
        };
        var bell=new SoundLayer("bell:2",[privateText],"effect","once",.9,true)
        {
            Word=19,Performance=[
                new(0,0,privateText,.9,.95,-.2,0,2,2,"wood"),
                new(1,0,privateText,.8,1.08,-.3,0,2,2,"wood"),
                new(0,750,privateText,.9,1,0,.4,2,1,"wood")]
        };
        var wind=new SoundLayer("wind",[privateText],"background","loop",.6,true){Space=new(new(-.2,4),new(.25,2))};
        var paper=new SoundLayer("paper:1",[privateText],"effect","once",.5,true)
            {Word=19,Pulses=3,Variation=new(1,1.6,.72,1,.94,1.06)};
        var plan=new SoundPlaylist([],[]){Layers=[wind,bell,paper]};
        var result=SoundEstimator.Evaluate(frame,plan,default);
        Check.That(result is {Layers:3,Loops:1,Missing:1,Overlaps:1,Adjustments:2,Truncated:false} &&
            result.Placements.Any(p=>p is {Cue:"bell",Word:19,Pulses:3,Tracks:2,MinRate:.95,MaxRate:1.08,
                MinGap:.75,MaxGap:.75,Pan:-.2,ToPan:.4,Action:"Review"}) &&
            result.Placements.Any(p=>p is {Cue:"paper",MinGap:1,MaxGap:1.6,Pulses:3}) &&
            result.Placements.Any(p=>p is {Cue:"wind",Metres:4,ToMetres:2,Repeat:"loop"}) &&
            result.Placements.Any(p=>p is {Cue:"custom",Word:24,Repeat:"loop",Action:"Add"}) &&
            !JsonSerializer.Serialize(result).Contains(privateText,StringComparison.Ordinal),
            "Estimate diverged from accepted track timing, spatial motion or safe missing cues.");
        Check.That(SoundEstimator.Evaluate(frame,plan with {StoppedCues=["custom"]},default).Missing==0 &&
            SoundEstimator.Evaluate(frame with {Restrained=true},plan,default).Missing==0 &&
            SoundEstimator.Evaluate(frame with {EnvironmentKind="quiet"},plan,default).Placements.Count==0 &&
            SoundEstimator.Evaluate(frame with {AtRest=true},plan,default).Layers==0,
            "An estimate suggested a stopped, quiet, unobservable or suppressed sound.");
        var moved=bell with {Word=15};
        Check.That(SoundEstimator.Evaluate(frame,new([],[]){Layers=[moved]},default).Placements[0].Action=="Update" &&
            SoundEstimator.Align(frame,moved,frame.Anchors[0])==moved &&
            SoundEstimator.Align(frame,bell with {Word=null,Performance=null},frame.Anchors[0]).Word==19 &&
            SoundEstimator.Align(frame,wind,frame.Anchors[0])==wind,
            "The mixer failed to restore an exact onset or moved an existing performance.");
        var normalized=SoundEstimator.Evaluate(frame with {Anchors=[]},new([],[]){Layers=[
            wind with {Gain=.002},wind,paper with {Gain=.03,Variation=new(0,200,.5,1,.4,2)}]},default);
        Check.That(normalized.Placements is [{Gain:.01},{Gain:.1,MinRate:1,MaxRate:1}],
            "The estimate counted a duplicate layer or missed the browser's nominal gain and rate bounds.");
        var full=SoundEstimator.Evaluate(frame,new([],[]){Layers=Enumerable.Range(0,35)
            .Select(i=>wind with {Key=$"wind:{i}"}).ToArray()},default);
        Check.That(full is {Layers:SoundPlayback.MaximumLayers,Truncated:true} &&
            full.Placements.Count==SoundPlayback.MaximumLayers,"Overlong plans escaped the page budget.");
        Check.Throws<OperationCanceledException>(()=>SoundEstimator.Evaluate(frame,plan,new(true)),
            "A cancelled assessment published a result.");

        var fixture=new BookCatalog(Program.Fixture("station")).Current("station-at-dawn");
        var book=new BookEdition
        {
            Id="toll",Title="Toll",Author="Writer",Edition="1.0",Cover="cover.png",StartScene="ferry",
            Description="A crossing.",FormatVersion=StorySound.DescribedFormat,IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Past",Perspective="First person",Tone="Quiet"},
            Scenes=[new(){Id="ferry",Title="Ferry",Location="Landing",Chapter=1,Passage="I waited. The bell rang.",
                PassageSounds=[new(14,9,"bell")],Actions=[new(){Id="go",Label="Go",Passage="I boarded.",To="boat"}]},
                new(){Id="boat",Chapter=2,Title="Boat",Location="Deck",Passage="We sailed.",Ending=true}]
        };
        book.Validate();
        var edition=new PublishedBook(book,fixture.Guide,fixture.Digest,fixture.Assets);
        var reading=PreviewNavigation.Open(edition,edition.StartReading(null));
        var before=SoundFrame.FromReading(edition,reading,0,2);
        var after=SoundFrame.FromReading(edition,reading,2,5);
        var preview=SoundEstimator.Preview(after,edition,default);
        Check.That(!SoundEstimator.Preview(before,edition,default).Placements.Any(p=>p.Cue=="bell") &&
            preview.Placements.Any(p=>p is {Cue:"bell",Word:4,Action:"Keep"}),
            "The estimate exposed a future cue or lost the absolute reading anchor.");

        var offline=new SoundSheetPlaybackChecks.Offline(new(1,book.Id,book.Edition,edition.Digest,[]));
        using var settings=new ConfigurationManager();
        using var director=new SoundDirector();
        using var library=new OpenSoundLibrary(offline,enabled:false,atmosphereDiscovery:false);
        using var effects=new ContextSoundEffects(offline,settings,
            new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>()),offline,new TestSoundBudget());
        var mixer=new SoundEnrichment(director,library,effects,offline,offline,offline);
        var harbour = new SoundPart(0,0,new string('d',64),.25,1,0,0,1,1,"neutral") { Mode="loop" };
        var chime = harbour with { RecordingId = new string('b',64), Mode="once", Gain=.52 };
        var sounds = new SoundPerformanceSheet(1,book.Id,book.Edition,edition.Digest,[
            new("ferry","custom:0:9",[harbour]), new("ferry","custom:10:8",[harbour with { Mode="stop" }]),
            new("ferry","custom:14:9",[chime])]);
        sounds.Validate(edition);
        var reviewed = new SoundSheetPlaybackChecks.Offline(sounds);
        Task<SoundPlaylist> Play(SoundFrame page) => mixer.PlanAsync("baseline",page,edition.Digest,true,
            ()=>throw new InvalidOperationException("Authored recordings must play locally."),_=>null,file=>file,
            default,reviewed,continuousAmbience:true);
        var firstPage = await Play(before);
        var nextPage = await Play(after);
        var firstLoop = firstPage.Layers.Single(l=>l.Key==AuthoredSoundPage.BackgroundKey);
        var continuation = nextPage.Layers.Single(l=>l.Key==AuthoredSoundPage.BackgroundKey);
        Check.That(firstLoop is {Word:1,Switches:null} &&
            firstLoop.Files.SequenceEqual([SoundClip.PlaybackUrl(harbour.RecordingId)]) &&
            continuation is {Word:null,Switches:[{Word:3,Files.Length:0}]} &&
            !JsonSerializer.Serialize(firstPage).Contains(chime.RecordingId,StringComparison.Ordinal) &&
            nextPage.Layers.Count(l=>l.Word==4 && l.Kind=="effect")==1 &&
            nextPage.Layers.Any(l=>l is {Word:4,Performance:[var take]} && take.File==SoundClip.PlaybackUrl(chime.RecordingId)),
            "The reviewed loop must carry, stop on its word and leave exactly one audible bell.");
        var silent = await Play(after with {EnvironmentKind="quiet"});
        Check.That(!JsonSerializer.Serialize(silent).Contains(chime.RecordingId,StringComparison.Ordinal),
            "An explicit quiet environment suppresses the recorded event.");
        var executor=new AiExecutor();
        var job=new ReadingJob("reader",Guid.NewGuid(),1,edition.Digest,Guid.NewGuid());
        SoundEstimate? delivered=null;
        using (new ReadingWork(job,executor:executor){SoundReceipt=estimate=>delivered=estimate})
        {
            var mixed=await mixer.PlanAsync("baseline",after,edition.Digest,true,
                ()=>throw new InvalidOperationException("The estimate requested a provider."),_=>null,file=>file,default);
            Check.That(delivered!=null && delivered.Placements.SequenceEqual(preview.Placements) &&
                mixed.Layers.Count==delivered.Layers && !JsonSerializer.Serialize(mixed).Contains("Placements",StringComparison.Ordinal) &&
                executor.Activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest).Any(t=>
                    t.Sender==AgentNames.Display(AgentRole.Media) && t.Recipient==AgentNames.Display(AgentRole.SoundEstimator) &&
                    t.Status==AgentExchangeStatus.Answered) &&
                executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest).Count==0,
                "The local preview or scoped receipt disagreed with the rendered mix.");
        }
        await executor.ForgetAsync(job.Owner,job.ReadingId);
        Console.WriteLine("Passed mixer estimates, visible anchors, multi-track timing, pitch ranges, silence, cancellation and scoped playback.");
    }
}
