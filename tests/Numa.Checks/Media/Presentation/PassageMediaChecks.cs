using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageMediaChecks
{
    internal static async Task CheckDisconnectAsync()
    {
        using var disconnect = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = disconnect.Token };
        var request = new DefaultEndpointFilterInvocationContext(http);
        var result = await ReaderSetup.ServeMediaAsync(request, async context =>
        {
            await Task.Yield();
            disconnect.Cancel();
            context.HttpContext.RequestAborted.ThrowIfCancellationRequested();
            return Results.Ok();
        });
        Check.That(result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status499ClientClosedRequest },
            "a browser that navigates away cancels outstanding media reads");

        http.RequestAborted = CancellationToken.None;
        var timeout = new OperationCanceledException("store timeout");
        try
        {
            await ReaderSetup.ServeMediaAsync(request, _ => ValueTask.FromException<object?>(timeout));
            throw new InvalidOperationException("The media endpoint swallowed a server-side cancellation.");
        }
        catch (OperationCanceledException ex) when (ReferenceEquals(ex, timeout)) { }
    }

    internal static void Run()
    {
        const string spoken = "“Wait.”";
        const string approved = spoken + " Paper rustled.";
        const string observed = "Rain fell against the roof.";
        const string privateOutcome = "Ada knew which ledger had been stolen.";
        const string setup = "The clerk went to the window.";
        const string later = "Footsteps echoed outside.";
        var study = new Scene
        {
            Id="study",Title="Study",Location="Study",ViewpointName="Ada",ViewpointPortrait="ada.png",Passage="A desk stood by the stairs.",
            Actions=[new() { Id="go",Label="Go to the hall",To="hall",Passage="The door closed.",Add=["raining"] }]
        };
        var hall = new Scene
        {
            Id="hall",Title="Hall",Location="Hall",ViewpointName="Ada",Passage="Birds sang beyond the door.",Ambience="birds",Image="birds.png",
            Arrivals=[new() { Requires=["raining"],Passage=observed }],
            Actions=[new() { Id="switch",Label="Return to the book",To="account",Passage=privateOutcome }]
        };
        var account = new Scene
        {
            Id="account",Title="The clerk",Location="Office",ViewpointId="source-narrator",ViewpointName="The complete book",
            Passage=setup + "\n\n" + later,Interventions=[new("one",setup.Length,"pause")],Image="office.png",
            Actions=[new() { Id="pause",Label="Pause",Passage="The clock ticked." },new() { Id="finish",Label="Finish",Passage="No one spoke.",To="end" }]
        };
        var book = new BookEdition
        {
            Id="media",Edition="1.0",Title="The ledger",Author="Writer",Description="A small mystery.",Cover="cover.png",StartScene=study.Id,
            Facts=[new() { Id="raining",Kind="event",Label="It was raining.",ReaderVisible=true }],
            Scenes=[study,hall,account,new() { Id="end",Title="Home",Location="Street",Passage="They went home.",Ending=true }]
        };
        var edition = new PublishedBook(book,new WorldGuide(),"media",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(edition,edition.StartReading(null));
        var inHall = StoryEngine.Apply(book,opening.State,"go");
        var text = ReaderActions.ComposePassage(book,study,hall,inHall,approved);
        var arrival = new Moment("Go","hall","Hall",0,0,[],text,PassageLayout.Illustration(hall,inHall),null,"ai")
        {
            GeneratedSpeech=[new(0,spoken.Length,"protagonist")], ArrivalIndex=SceneContinuity.ArrivalIndex(hall,inHall)
        };
        var save = new SavedRun(inHall,edition.Digest,[..opening.Moments,arrival],[]);
        var replay = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(save))!;
        var frame = SoundFrame.FromReading(edition,replay);
        Check.That(frame.Outcome == approved && frame.Passage == observed && SoundDirector.Local(frame) is { Ambient:"rain",Effect:"paper" } &&
            frame.Anchors.Any(a=>a.Cue=="paper" && a.Evidence=="Paper rustled"),
            "sound uses the saved outcome and adapted arrival instead of the original action and scene baseline");
        Check.That(PassageLayout.Current(book,replay).Single(b => b.Speaker != null) is { Text:spoken, Portrait:"ada.png" } &&
            PassageLayout.Current(book,replay).Single(b => b.BeginsArrival).Text == observed &&
            replay.Moments[^1].Image is null && PassageLayout.Illustration(hall,opening.State) == "birds.png",
            "the approved words keep their speaker and only the unaltered opening uses the scene plate");
        var firstPage = SoundFrame.FromReading(edition,replay,0,1);
        Check.That(firstPage.Outcome == spoken && firstPage.Passage.Length == 0 && firstPage.Baseline is null &&
            firstPage.Location == study.Location && !firstPage.Arrival && firstPage.VisibleFacts.Length == 0 &&
            frame.Location == hall.Location && frame.Arrival,
            "sound effects and scene ambience stay within the page being read");
        Check.That(SoundDirector.Local(frame with { Outcome="‘The door closed,’ she said.", Passage="« Rain fell all night. »", Anchors=[] }) ==
            new ReadingSound("silence","silence"),"quoted sounds are dialogue, even in a different quotation style");

        var changed = StoryEngine.Apply(book,inHall,"switch");
        var mixed = ReaderActions.ComposePassage(book,hall,account,changed,privateOutcome);
        var transition = new Moment("Resume","account","Office",0,0,[],mixed,account.Image,null,"authored");
        var switched = replay with { State=changed, Moments=[..replay.Moments,transition] };
        var active = SoundFrame.FromReading(edition,switched);
        Check.That(PassageLayout.VisibleText(edition,switched) == setup && active.Passage == setup && active.Outcome is null &&
            !JsonSerializer.Serialize(active).Contains("ledger",StringComparison.Ordinal) &&
            SoundFrame.FromReading(edition,switched,0,2).AtRest,
            "a mixed-viewpoint page omits the previous actor's private outcome and stops before unread source text");
        var blocks = PassageLayout.Current(book,switched);
        var segments = SourceReading.Segments(edition,switched,blocks);
        var word = mixed[..mixed.IndexOf(later,StringComparison.Ordinal)].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Length;
        Check.That(segments[0].Blocks.Single().Text == setup && segments[1].Blocks.Single().WordStart == word &&
            !blocks.Any(b => b.Text.Contains("ledger") || b.Portrait == "ada.png") &&
            !PassageLayout.AllowsArt(edition,switched,"office.png",null,0) &&
            PassageLayout.AllowsArt(edition,switched,"office.png",null,1) &&
            !PassageLayout.AllowsArt(edition,switched,"ada.png",null,1) &&
            PassageLayout.AllowsArt(edition,switched,"ada.png",1,0),
            "speech, inline portraits and plates respect the same viewpoint and source cut while earlier journal portraits survive");
        var oldPage = JournalWindow.From(new(switched, 2, DateTimeOffset.UtcNow), 0, 2);
        Check.That(PassageLayout.AllowsHistoricalArt(edition, oldPage, "ada.png", 1, plate: false) &&
            !PassageLayout.AllowsHistoricalArt(edition, oldPage, "office.png", 1, plate: true),
            "a bounded historical page uses its own attributed portraits and plates");
        Check.That(SoundFrame.FromReading(edition,switched,word,100).AtRest &&
            SoundFrame.FromReading(edition,switched,0,100).Passage == setup &&
            SoundFrame.FromReading(edition,switched,word,word).AtRest &&
            SoundFrame.FromReading(edition,switched,part:2).AtRest,
            "oversized, invalid and future word ranges cannot disclose sounds beyond a decision");
        var page = SoundFrame.FromReading(edition,switched,word,100,part:1);
        Check.That(page.Passage == later && page.Outcome is null,"moving to a later page exposes only its displayed words");
        var scope = new ReaderMediaScope(new EphemeralDataProtectionProvider());
        var ticket = scope.Issue(changed.Id,3,1);
        Check.That(scope.Open(changed.Id,3,ticket) == 1 && scope.Open(changed.Id,3,null) == 0 &&
            scope.Open(changed.Id,2,ticket) < 0 && scope.Open(Guid.NewGuid(),3,ticket) < 0 &&
            scope.Open(changed.Id,3,"invalid") < 0,
            "a later page authorizes media only for its reading and turn");
        CheckAudience();
        CheckWeatherOffsets();
        CheckLinkedPlates();
        Console.WriteLine("Passed coordinated passage sound, speech, illustration and disclosure checks.");
    }

    private static void CheckLinkedPlates()
    {
        const string focus = "Rin untied the boat.";
        const string passage = focus + "\n\nThe ferry came into view.";
        const string plate = "ferry.png";

        static (PublishedBook Edition, SavedRun Run) Open(string words = focus, string? roleImage = null,
            bool interrupted = false, bool sight = true, SceneMedia? media = null)
        {
            var role = new Scene
            {
                Id = "boat", Chapter = 1, ViewpointId = "rin", ViewpointName = "Rin", ViewpointPortrait = "rin.png",
                Passage = words, SourceEntryOffset = 0, Image = roleImage, Media = media,
                World = sight ? null : new() { Senses = ["hearing"] }
            };
            var chapter = new Scene
            {
                Id = "crossing", Chapter = 1, ViewpointId = "source-narrator", Passage = passage, Image = plate,
                Actions = [new() { Id = "enter-boat", To = role.Id }, new() { Id = "wait" }],
                Interventions = interrupted ? [new("p1", focus.Length, "wait")] : [],
                Arrivals = [new() { Requires = ["flood"], Passage = "The jetty was submerged." }]
            };
            var book = new BookEdition
            {
                Id = "ferry", StartScene = role.Id, Scenes = [chapter, role],
                Characters = [new() { Id = "rin", Name = "Rin" }]
            };
            var edition = new PublishedBook(book, new WorldGuide(), "media",
                new Dictionary<string, string> { [plate] = plate, ["rin.png"] = "rin.png", ["boat.png"] = "boat.png" });
            var state = new Reading { SceneId = role.Id };
            var opening = new Moment("Board", role.Id, "Pier", 1, 0, [], words,
                PassageLayout.Illustration(role, state), null, "authored", ViewpointId: role.ViewpointId);
            return (edition, new SavedRun(state, edition.Digest, [CharacterReading.Open(edition, state, opening)], []));
        }

        var (edition, run) = Open();
        var replay = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        Check.That(replay.Moments.Single() is { Text: passage, Image: plate, Narration.SceneId: "crossing" } &&
            PassageLayout.CurrentIllustration(edition, replay) == plate &&
            PassageLayout.AllowsArt(edition, replay, plate, 0, 0, plate: true) &&
            PassageLayout.AllowsArt(edition, replay, "rin.png", null, 0) &&
            !PassageLayout.AllowsArt(edition, replay, "rin.png", 0, 0, plate: true) &&
            PassageLayout.VisibleText(edition, replay) == focus,
            "a linked chapter shows both images without expanding the character's knowledge");
        var oldOpening = replay.Moments[0] with { Image = null };
        var legacy = replay with { Moments = [oldOpening] };
        var edited = legacy with { Moments = [oldOpening with { Text = "Rin chose another boat." }] };
        var moved = replay with { Moments = [oldOpening, replay.Moments[0]] };
        Check.That(PassageLayout.CurrentIllustration(edition, legacy) == plate &&
            PassageLayout.AllowsArt(edition, legacy, plate, 0, 0, plate: true) &&
            !PassageLayout.AllowsArt(edition, edited, plate, 0, 0, plate: true) &&
            !PassageLayout.AllowsArt(edition, moved, plate, 0, 0, plate: true),
            "an older save can recover the verified current plate without backfilling its historical gallery");
        var (own, dedicated) = Open(roleImage: "boat.png");
        Check.That(PassageLayout.CurrentIllustration(own, dedicated) == "boat.png" &&
            !PassageLayout.AllowsArt(own, dedicated, plate, 0, 0, plate: true),
            "the character's own illustration takes precedence over the chapter plate");

        var (limited, blocked) = Open(media: new SceneMedia
        {
            Images = [new("boat.png", new string('A', 64), [], new() { Facts = ["aboard"] })]
        });
        Check.That(blocked.Moments[0].Image is null && PassageLayout.CurrentIllustration(limited, blocked) is null,
            "an unmet character image condition cannot be bypassed with a chapter plate");
        var (uniform, changedLook) = Open(media: new SceneMedia
        {
            Images = [new("uniform.png", new string('A', 64), ["rin"], new() { Facts = ["dressed"] }, "rin")]
        });
        var dressed = changedLook with { State = changedLook.State with { Facts = ["dressed"] } };
        Check.That(PassageLayout.CurrentIllustration(uniform, changedLook) == plate &&
            PassageLayout.CurrentIllustration(uniform, dressed) is null,
            "a newly selected portrait invalidates the unchanged chapter illustration");

        var (cutEdition, cut) = Open(interrupted: true);
        Check.That(cut.Moments.Single().Text == focus && !PassageLayout.AllowsArt(cutEdition, cut, plate, 0, 0, plate: true),
            "a chapter illustration cannot disclose the ferry beyond an unread decision");
        foreach (var (alternate, reading) in new[] { Open(words: "Rin stayed ashore."), Open(sight: false) })
            Check.That(PassageLayout.CurrentIllustration(alternate, reading) is null &&
                !PassageLayout.AllowsArt(alternate, reading, plate, 0, 0, plate: true),
                "a separate passage or a listener without sight cannot inherit the chapter plate");

        var rain = new EnvironmentCondition("Rain", "Rain fell.", "It began to rain.", "rain", null, 1) { Kind = "rain" };
        var side = new ReaderDetour("A break", "Cafe", "The kettle boiled.", []);
        foreach (var changed in new[]
        {
            replay with { State = replay.State with { Environment = rain } },
            replay with { State = replay.State with { Facts = ["flood"] } },
            replay with { Moments = [replay.Moments[0] with { Detour = side }] }
        })
            Check.That(PassageLayout.CurrentIllustration(edition, changed) is null &&
                !PassageLayout.AllowsArt(edition, changed, plate, 0, 0, plate: true),
                "changed weather, an adapted source arrival or a detour invalidates the saved plate");
    }

    private static void CheckWeatherOffsets()
    {
        const string sky = "The sky was clear.";
        const string words = "“Wait.”";
        const string sound = "Paper rustled.";
        const string source = sky + " " + words + " " + sound;
        var scene = new Scene
        {
            Id="pier", Location="Pier", Title="The quay", ViewpointName="Jo", Image="sun.png", Passage=source,
            Speech=[new(sky.Length+1,words.Length,"protagonist")],
            PassageSounds=[new(source.Length-sound.Length,sound.Length,"paper")]
        };
        var book = new BookEdition { Id="weather", Scenes=[scene] };
        var edition = new PublishedBook(book,new WorldGuide(),"media",new Dictionary<string,string>());
        var state = new Reading { SceneId=scene.Id, Environment=new("Rain","Rain fell.","It began to rain.","rain",null,1) { Kind="rain" } };
        var text = SceneContinuity.Passage(scene,state);
        var moment = new Moment(scene.Title,scene.Id,scene.Location,1,0,[],text,scene.Image,null,"authored");
        var run = new SavedRun(state,edition.Digest,[moment],[]);
        Check.That(text.Length != source.Length && PassageLayout.CurrentIllustration(edition,run) is null &&
            PassageLayout.Current(book,run).Single(block=>block.Speaker != null).Text == words &&
            SoundFrame.FromReading(edition,run,0,5).PassageSounds.Length == 0 &&
            SoundFrame.FromReading(edition,run,5,7).PassageSounds.Single().Cue == "paper",
            "a revised opening moves both speech and effects by the edit length without exposing the obsolete plate");
    }

    private static void CheckAudience()
    {
        const string spoken = "“Wait.”";
        const string line = spoken + " she said.";
        static Scene Room(string id,string name,string portrait, List<string>? senses = null) => new()
        {
            Id=id, Title="The meeting", Location="Gallery", ViewpointName="Jo", Image="gallery.png",
            Passage=line, People=[new() { Id=id, Name=name, Portrait=portrait }],
            Speech=[new(0,spoken.Length,id)], World=new() { Senses=senses }
        };
        var a = Room("first","Ada","ada.png");
        var b = Room("second","Lin","lin.png");
        var unseen = Room("third","Kim","kim.png",["hearing"]);
        var unheard = Room("fourth","Mo","mo.png",["sight"]);
        var undisclosed = new Scene
        {
            Id="guest", Passage=spoken+" Eve said.", People=[new() { Id="eve", Name="Eve", Portrait="eve.png" }],
            Interventions=[new("pause",spoken.Length,"interrupt")]
        };
        var book = new BookEdition { Id="audience", Scenes=[a,b,unseen,unheard,undisclosed] };
        var edition = new PublishedBook(book,new WorldGuide(),"media",new Dictionary<string,string>());
        static Moment Open(Scene s) => new(s.Title,s.Id,s.Location,1,0,[],s.Passage,s.Image,null,"authored");
        SavedRun Listen(Scene current) => new(new Reading { SceneId=current.Id },edition.Digest,[Open(a),Open(current)],[]);
        var second = Listen(b);
        var voice = PassageLayout.Current(book,second).Single(block=>block.Speaker != null);
        Check.That(voice.Speaker=="Lin" && voice.Portrait=="lin.png" &&
            voice.Voice != PassageLayout.At(book,second,0).Single(block=>block.Speaker != null).Voice &&
            SoundFrame.FromReading(edition,second) is { Arrival:true, Recent.Length:0 } &&
            !PassageLayout.AllowsArt(edition,second,"ada.png",null,0) && PassageLayout.AllowsArt(edition,second,"lin.png",null,0),
            "a new audience at the same address supplies only its own voice, portraits and current sound");
        var dark = Listen(unseen);
        Check.That(PassageLayout.Current(book,dark).Single(block=>block.Speaker != null) is { Speaker:"Kim", Portrait:null } &&
            !PassageLayout.AllowsArt(edition,dark,"kim.png",null,0) && !PassageLayout.AllowsArt(edition,dark,"gallery.png",null,0) &&
            !SoundFrame.FromReading(edition,dark).AtRest, "hearing a voice does not grant sight of its owner or the room");
        var quiet = Listen(unheard);
        Check.That(PassageLayout.Current(book,quiet).All(block=>block.Voice==block.Narrator && block.VoicedLength==0) &&
            SoundFrame.FromReading(edition,quiet).AtRest, "a non-hearing perspective retains narration without an audible cast or sound effects");
        Check.That(PassageLayout.Current(book,Listen(undisclosed)).All(b=>b.Speaker is null && b.Portrait is null),
            "a name in an unread attribution cannot identify a speaker before a source decision");
    }
}
