using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SoundscapeChecks
{
    internal static void Run(PublishedBook edition,SavedRun run,string evidence)
    {
        SoundFrame At(bool known,int end=10,double offset=.00045,string id="cabin")
        {
            var map = new StoryGeography { Version=3,Credit="Synthetic",
                Places=[
                    new(id,"Saffron Point cabin","room",new(43.2143,2.51)){Precision="fictional"},
                    new("bay","Twilight bay","waterfront",new(43.2143+offset,2.51)){Precision="fictional"}
                ],
                Scenes=[MapScene.Cited(edition.Book.Scenes[1],id,evidence) with {KnownPlaces=known ? ["bay"] : []}] };
            map.Validate(edition.Book);
            var page = SoundFrame.FromReading(edition with {Metadata=new(){ReadingMap=map}},run,0,end);
            return page with { Daypart="afternoon",Changes=[new(7,WindowOpen:true)] };
        }
        var here = At(true);
        var context = SoundscapeContext.From(here) ?? throw new InvalidOperationException("Missing disclosed cabin.");
        var shut = SoundscapeContext.From(here with { Changes=[new(-1,WindowOpen:false)] });
        var night = SoundscapeContext.From(here with {Daypart="night"});
        Check.That(context is {Setting:"interior",Profile:"cabin",Word:4,Daypart:"day",Indoors:true,
                Signature.Length:24,Neighbour:"waterfront",NeighbourWord:9,Metres:>=49 and <=51,
                NeighbourLevel:>0,Opening:"window"} &&
            shut is {Material:"wood",NeighbourLevel:>0} && shut.NeighbourLevel<context.NeighbourLevel &&
            night!=null && night.Level<context.Level && night.Signature==context.Signature &&
            SoundscapeContext.From(At(true,id:"other"))?.Signature!=context.Signature &&
            SoundscapeContext.From(At(true,offset:.002))?.NeighbourLevel<context.NeighbourLevel,
            "The same room retains its signature. Exposure, daylight, distance and walls change the level.");
        var serialized = JsonSerializer.Serialize(context);
        Check.That(!serialized.Contains("Saffron") && !serialized.Contains("Twilight") && !serialized.Contains("43.2143") &&
            SoundscapeContext.From(At(true,4))==null && SoundscapeContext.From(At(true,8)) is { Neighbour:null } &&
            SoundscapeContext.From(At(false)) is { Neighbour:null } &&
            SoundscapeContext.From(At(true,offset:.03)) is { Neighbour:null } &&
            SoundscapeContext.From(here with {Changes=[new(-1,DoorOpen:true)]}) is { Neighbour:null },
            "Only a disclosed and nearby exterior may pass through a known exterior boundary.");
        var rain=SoundscapeContext.From(here with { Weather=new("rain",["rain"],[]) });
        var stopped=SoundscapeContext.From(here with { Weather=new("rain",[],["rain"]) });
        Check.That(rain is {Weather:"rain"} && rain.Level<context.Level && stopped is {Weather:null} &&
            SoundscapeContext.From(here with { Changes=[new(8,"open"){Profile="beach",Traversed=true}] }) is
                {Setting:"waterfront",Word:8,Moving:true,Neighbour:null} &&
            SoundscapeContext.From(here with { EnvironmentKind="quiet" })==null &&
            SoundscapeContext.From(here with { Baseline="silence" })==null &&
            SoundscapeContext.From(here with { Changes=[new(-1,Hush:true)] })==null &&
            SoundscapeContext.From(here with { Passage="Neither of them spoke." })==null &&
            SoundscapeContext.From(here with { Passage="She remembered a long silence." })!=null,
            "Moves replace the former room. Honor grounded pauses and avoid reviving stopped weather.");

        static AcousticChange? Move(string line) => SoundDirector.Stage(line,0,0,line.Length,[]).SettingChange;
        Check.That(Move("We boarded the train.") is {Word:3, Profile:"train",Traversed:true} &&
            Move("“We boarded the train,” she said.")==null &&
            Move("If we boarded the train we might escape.")==null &&
            Move("He remembered we boarded the train.")==null,
            "Transport ambience requires a reached move. Speech, plans and memories are not evidence.");

        CheckEdition(Program.NikaId,10,"Max Morrow","waterfront","pier");
        CheckEdition("founding-dracula",6,"Mr. Swales","outdoor","cliff");
        CheckEdition("founding-treasure-island",11,"Long John Silver","ship","ship");
    }

    private static void CheckEdition(string id,int chapter,string actor,string setting,string profile)
    {
        if (Program.OptionalBookPath(id) is not { } path) return;
        var edition = BookCatalog.LoadEditionFolder(path).Edition;
        var role = edition.Book.Scenes.Single(s=>s.Chapter==chapter && s.ViewpointName==actor &&
            s.SourceEntryOffset.HasValue && !s.Ending);
        var run = PreviewNavigation.Open(edition,edition.StartReading(PovChoices.PickerScenario(edition.Book)) with {SceneId=role.Id});
        var moment = run.Moments[^1];
        var site = ReadingGeography.Site(edition.Geography!,edition.Book,role,moment,run.State.Revision,out var after);
        var word = ChoiceWindow.WordCount(moment.Text.AsSpan(0,after));
        Check.That(site!=null && word>0,$"{id} has a current location anchor for the listener.");
        var heard = SoundscapeContext.From(SoundFrame.FromReading(edition,run,word-1,word));
        Check.That(heard is not null && heard.Setting==setting && heard.Profile==profile && heard.Word==word-1,
            $"{id} chapter {chapter} expected {setting}/{profile} at word {word-1}, got {heard?.Setting}/{heard?.Profile} at {heard?.Word}.");
        Console.WriteLine($"Passed disclosed {profile} context in {id} chapter {chapter}.");
    }
}
