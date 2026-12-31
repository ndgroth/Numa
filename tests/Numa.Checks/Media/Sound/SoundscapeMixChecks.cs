using Numa.Web.Services;

namespace Numa.Checks;

internal static class SoundscapeMixChecks
{
    internal static void Run()
    {
        static SoundClip Make(char id,string place,string layer="bed",string time="any",string extra="") =>
            new(new(id,64),"Room air",layer=="detail"?3:90,layer!="detail","local",true,DateTime.UnixEpoch)
                {Keywords=$"soundscape:v1, setting:{place}, layer:{layer}, time:{time}"+extra};
        var original=Make('a',"clinic") with {Keywords="source:room"};
        var day=Make('b',"clinic",extra:", continues:"+original.Id);
        var night=Make('c',"clinic",time:"night");
        var equipment=Make('d',"clinic","texture",extra:", trigger:pump");
        var air=Make('e',"clinic","texture");
        var leaf=Make('f',"action","detail",extra:", trigger:pageturn");
        var denied=Make('0',"clinic") with {Approved=false};
        var weather=Make('1',"interior","texture",extra:", weather:rain");
        var adjacent=Make('2',"waterfront","texture");
        var invalid=day with {Keywords=day.Keywords+", time:night"};
        Check.That(SoundscapeTag.Parse(invalid)==null && SoundscapeTag.Parse(denied)==null &&
            SoundscapeTag.Parse(leaf with {Loop=true})==null,"soundscape validation rejects duplicate and incompatible tags");
        var library=new SoundscapeLibrary([original,day,night,equipment,air,leaf,denied,weather,adjacent]);
        SoundFrame scene=new("Clinic","Arrival","Ren looked at the wall.",null,[],[],[],null,false)
        {
            Daypart="day",Site=new("clinic","verified",4){Signature="private123",Profile="clinic"}
        };
        SoundPlaylist empty=new([],[]);
        SoundPlaylist Plan(SoundFrame f,SoundPlaylist? p=null,bool directed=false) =>
            library.Mix(f,p??empty,directed,_=>null);
        var morning=Plan(scene);
        var evening=Plan(scene with {Daypart="night"});
        Check.That(morning.Layers.Count==2 && morning.Layers[0].Files.SequenceEqual([day.Url]) &&
            morning.Layers[1].Files.SequenceEqual([air.Url]) && morning.Layers.All(l=>l.Word==4) &&
            evening.Layers[0].Files.SequenceEqual([night.Url]) && evening.Layers[0].Gain<morning.Layers[0].Gain &&
            evening.Layers[0].Signature==morning.Layers[0].Signature,"daypart and stable place character respect evidence");
        Check.That(Plan(scene with {Passage="Neither of them spoke."}).Layers.Count==0 &&
            Plan(scene with {EnvironmentKind="quiet"}).Layers.Count==0 &&
            Plan(scene,directed:true).Layers.Count==0 && Plan(scene,empty with {StoppedCues=["room"]}).Layers.Count==0,
            "emotion, explicit quiet and authored rests prevent supplemental layers");
        var pump=new SoundAnchor("custom:47","custom",15,"The pump whirred.",new("infusion pump humming","continuous"));
        Check.That(Plan(scene with {Anchors=[pump]}).Layers.Any(l=>l.Files.Contains(equipment.Url) && l.Word==15),
            "medical devices do not precede the identified sound");
        var window=scene with {Site=new("interior","approximate",2){ Signature="cabin",Neighbour="waterfront",
                Metres=40,NeighbourWord=9 },Changes=[new(7,WindowOpen:true)]};
        Check.That(Plan(window).Layers.Any(l=>l.Files.Contains(adjacent.Url) && l.Space?.RoomBoundary==true && l.Word==9),
            "adjacent exterior waits for the opening and both locations");
        var prior=new SoundLayer(AuthoredSoundPage.BackgroundKey,[original.Url],"background","loop",.6,true)
            {Atmosphere=true,Word=2,Switches=[new(11,[])]};
        var mix=Plan(scene,empty with {Layers=[prior]},directed:true);
        Check.That(mix.Layers is [var loop] && loop.Files.SequenceEqual([original.Url,day.Url]) &&
            loop.Word==2 && loop.Switches is [{Word:11,Files.Length:0}],"reviewed alternate preserves first loop and stop");
        var turn=new SoundAnchor("paper:22","paper",7,"turned the page");
        var page=new SoundLayer(turn.Key,["/sound-library/paper-1.mp3"],"effect","once",.4,true){Word=7};
        Check.That(Plan(scene with {Anchors=[turn]},empty with {Layers=[page]}).Layers[0].Files.Contains(leaf.Url) &&
            Plan(scene,empty with {Layers=[page]}).Layers[0]==page,"an object detail needs visible action evidence");
        Console.WriteLine("Passed layered dayparts, conditional sounds, quiet, disclosed neighbours, loop variants and actions.");
    }
}
