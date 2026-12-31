using Numa.Core;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PhysicalSoundChecks
{
    internal static void Run()
    {
        CheckTakes();
        CheckEvidence();
        CheckOverlap();
        Console.WriteLine("Passed physical Foley compatibility, visual and hypothetical exclusions, and specific cue priority.");
    }

    private static void CheckTakes()
    {
        static SoundClip Take(char id, string description, string tags) =>
            new(new string(id,64),description,4,false,"local",true,DateTime.UnixEpoch) { Keywords=tags };
        var ship = Take('a',"Hard boot steps overhead in a ship cabin.","source:footsteps wood");
        var hall = Take('b',"Walking footsteps on a carpet runner.","source:footsteps");
        var floor = Take('c',"Walking footsteps on wooden boards.","source:footsteps");
        var buoy = Take('d',"Bronze bell on a floating buoy.","source:bell");
        var library = new FoleyLibraryIndex([ship,hall,floor,buoy,hall with { Id=new string('e',64), Approved=false }]);
        var need = new FoleyNeed("station","footsteps:0","footsteps","Walking footsteps on carpet.",4,false);
        Check.That(library.CompatibleTakes(need) is [var match] && match==hall && library.Choose(need)==hall &&
            !FoleyLibraryIndex.CompatibleContext("footsteps","She walked down the hall.",ship.Keywords,ship.Prompt) &&
            FoleyLibraryIndex.CompatibleContext("footsteps","Below decks he heard boot steps overhead.",ship.Keywords,ship.Prompt),
            "Context applies to import and runtime, with approval, material, footwear and listener perspective preserved");
        var bell = need with {Source="bell", Key="bell:0", Description="A single bell chime."};
        Check.That(library.Choose(bell)==null &&
            library.Choose(bell with { Description="A floating buoy bell." })==buoy &&
            !FoleyLibraryIndex.CompatibleContext("bell","a doorbell rang", "source:bell buoy") &&
            !FoleyLibraryIndex.CompatibleContext("door","The door swung shut.", "door latch releases") &&
            !FoleyLibraryIndex.CompatibleContext("heels","Two pairs of heels descended.","one person walking in heels") &&
            !FoleyLibraryIndex.CompatibleContext("paper","She folded the letter.","source:paper unfolded chart") &&
            !FoleyLibraryIndex.CompatibleContext("paper","He unfolded a note.","source:paper folding"),
            "A specialised bell or paper recording needs evidence of that object and action");
    }

    private static void CheckEvidence()
    {
        static IReadOnlyList<PassageSound> Events(string text, string phrase, string cue)
        {
            var start=text.IndexOf(phrase,StringComparison.Ordinal);
            return SoundDirector.MergeSourceSounds(text,[new(start,phrase.Length,cue)],describeUnmatched:true);
        }
        Check.That(!Events("Suppose the front doorbell rang now.", "doorbell rang","bell").Any(c=>c.Cue=="bell") &&
            !Events("If the doorbell rang, we would know.", "doorbell rang","bell").Any(c=>c.Cue=="bell") &&
            !Events("Through binoculars he saw her walking on the pier.","walking on the pier","footsteps")
                .Any(c=>c.Cue=="footsteps") &&
            Events("He heard footsteps in the distance.","footsteps","footsteps").Any(c=>c.Cue=="footsteps"),
            "An imagined action and a distant sight stay quiet while an explicitly heard distant source plays");
        foreach (var (span,design) in new[]
        {
            ("the chime of the lift arriving", "elevator chime"),
            ("The lift bell went again", "elevator chime"),
            ("the clock downstairs strike one", "clock chiming"),
            ("the little bell rang three times", "three handbell rings")
        })
        {
            var cues=Events("He heard "+span+".",span,"bell");
            Check.That(cues.Count(c=>c.Design?.Description==design)==1 && !cues.Any(c=>c.Cue is "bell" or "clock"),
                "Choose one specific effect for "+span);
        }
    }

    private static void CheckOverlap()
    {
        const string clip="precise.mp3";
        var frame=new SoundFrame("station","queue","The handbell rang. A bell rang.",null,[],[],[],null,false)
        {
            Anchors=[
                new("bell:4","bell",2,"handbell rang"),
                new("custom:4","custom",2,"handbell rang",new("handbell ringing","once")),
                new("bell:21","bell",5,"bell rang")],
            Prepared=new Dictionary<string,SoundPerformance>
            {
                ["bell:4"]=new("station","bell:4",[new(0,0,new string('d',64),.8,1,0,0,1,1,"neutral")])
            }
        };
        var mix = new SoundPlaylist([],["generic.mp3"]) { Layers=[
            new("bell:4",["generic.mp3"],"effect","once",.75,true) { Word=2 },
            new("custom:4",[clip],"effect","once",.75,true) { Word=2 },
            new("bell:21",["generic.mp3"],"effect","once",.75,true) { Word=5 }] };
        var result=SoundPerformances.Apply(mix,frame,_=>null);
        Check.That(result.Layers is [{ Key:"custom:4" },{ Key:"bell:21" }] && result.Effect is [clip],
            "A generic prepared take cannot mask the exact handbell, and a distinct later ring stays in the mix");
    }
}
