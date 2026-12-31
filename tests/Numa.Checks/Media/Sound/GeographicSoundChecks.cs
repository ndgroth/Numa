using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GeographicSoundChecks
{
    internal static void Run()
    {
        const string prefix = "A confidential exchange. A latch clicked. It ended.\n\n";
        const string evidence = "Ren waited by the rail.";
        const string words = evidence + " Nobody moved. The watch ended.";
        var fixture = new BookCatalog(Program.Fixture("station")).Current("station-at-dawn");
        var book = new BookEdition
        {
            Id="watch",Title="The watch",Author="Writer",Edition="1.0",Cover="cover.png",StartScene="account",
            FormatVersion=22,Description="On watch.",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Past",Perspective="Third person",Tone="Quiet"},
            Characters=[new(){Id="observer",Name="Ren"}],
            Scenes=[
                new(){Id="account",Title="The account",Chapter=1,Location="The crossing",
                    ViewpointId="source-narrator",ViewpointName="Narrator",Passage=prefix+words,
                    Actions=[new(){Id="enter-watch",Label="Follow Ren",Passage="Ren waited.",To="watch"},
                        new(){Id="end",Label="Continue",Passage="It was over.",To="dock"}]},
                new(){Id="watch",Title="The watch",Chapter=1,Location="The crossing",
                    ViewpointId="observer",ViewpointName="Ren",SourceEntryOffset=prefix.Length,Passage=words,
                    Actions=[new(){Id="return",Label="Return",Passage="Ren returned.",To="dock"}]},
                new(){Id="dock",Title="Dock",Chapter=2,Location="The landing",Passage="The day ended.",Ending=true}
            ]
        };
        book.Validate();
        PublishedBook Edition(string kind)
        {
            var map = new StoryGeography { Version=3,Credit="Synthetic",
                Places=[new("site","Saffron Point",kind,new(43.2143,2.51)){Precision="fictional"}],
                Scenes=[MapScene.Cited(book.Scenes[1],"site",evidence)] };
            map.Validate(book);
            return new(book,fixture.Guide,fixture.Digest,fixture.Assets) { Metadata=new(){ReadingMap=map} };
        }
        var edition = Edition("ship");
        var run = PreviewNavigation.Open(edition,edition.StartReading(null) with {SceneId="watch"});
        var before = SoundFrame.FromReading(edition,run,0,4);
        var here = SoundFrame.FromReading(edition,run,0,5);
        var later = SoundFrame.FromReading(edition,run,5,7);
        var end = SoundFrame.FromReading(edition,run,7,10);
        Check.That(run.Moments[^1].SourceOffset == prefix.Length && before.Site == null &&
            here.Site is { Kind:"ship",Word:4 } && later.Site is { Word:null } &&
            SoundFrame.FromReading(Edition("private location"),run,0,5).Site == null,
            "Location sound requires a reached citation in the actual listener's excerpt and an approved place class.");

        var ship = new SoundPart(0,0,new string('d',64),.25,1,0,0,1,1,"neutral") { Mode="loop" };
        var latch = ship with { Mode="once",RecordingId=new string('a',64) };
        SoundPerformance Event(string phrase,SoundPart take) =>
            new("account",$"custom:{book.Scenes[0].Passage.IndexOf(phrase,StringComparison.Ordinal)}:{phrase.Length}",[take]);
        SoundPerformance[] entries=[Event("confidential exchange",ship),Event("latch clicked",latch),
            Event("The watch ended",ship with { Mode="stop" })];
        var quiet = new SoundPlaylist([],[]);
        SoundPlaylist Project(SoundFrame frame,string? kind="ship",SoundPerformance[]? sheet=null) =>
            AuthoredSoundPage.Project(frame,sheet ?? entries,id=>id==ship.RecordingId ? kind : null)?.Mix(quiet,_=>null) ?? quiet;
        var playback = Project(here);
        Check.That(Project(before).Layers.Count==0 && playback.Layers is [{Word:4,Kind:"background"}] &&
            Project(later).Layers is [{Word:null}] && Project(end).Layers is [{Switches:[{Word:9,Files.Length:0}]}] &&
            Project(here,"inn").Layers.Count==0 && Project(here,null).Layers.Count==0 &&
            Project(here with {EnvironmentKind="quiet"}).Layers.Count==0 &&
            Project(here with {EnvironmentChange=true}).Layers.Count==0 &&
            Project(here with {Changes=[new(-1,Hush:true)]}).Layers.Count==0 &&
            Project(here,sheet:[Event("It ended",ship with {Mode="stop"}),..entries]).Layers.Count==0,
            "Restore only a reviewed matching background after evidence. Respect stops, hush and changed environments.");
        var json = JsonSerializer.Serialize(new { here, playback });
        Check.That(!json.Contains("confidential") && !json.Contains("Saffron") && !json.Contains("43.2143") &&
            !json.Contains(latch.RecordingId),"A linked sound exposed offstage prose, location data or a prior one-shot.");
        var waterfront = SoundFrame.FromReading(Edition("waterfront"),run,0,5);
        Check.That(SoundDirector.PlaceLayer(waterfront,[]) is { Key:"coast",Word:4,Outdoors:true } &&
            SoundDirector.PlaceLayer(waterfront with { Baseline="silence" },[]) == null &&
            SoundDirector.PlaceLayer(waterfront with { EnvironmentKind="storm" },[]) == null,
            "Only a disclosed, compatible location can suggest a neutral ambient track.");
        SoundscapeChecks.Run(edition,run,evidence);
    }
}
