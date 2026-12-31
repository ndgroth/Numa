using System.Globalization;
using Numa.Foley;

namespace Numa.Checks;

internal static class FoleyMetadataMatchingChecks
{
    internal static void Run()
    {
        FoleyMatchingChecks.CheckReusedSceneIds();
        static SoundClip Take(int id,string prompt,string tags,int seconds = 3) =>
            new SoundClip(id.ToString("x64",CultureInfo.InvariantCulture),prompt,seconds,false,"field library",true,DateTime.UnixEpoch)
                { Keywords=tags };
        var need = new FoleyNeed("platform","custom:21","viola","Bowed viola without drums.",3,false,Style:"bowed");
        var approved = Take(1,"Bowed viola.","source:viola bowed");
        var denied = new[]
        {
            approved with { Approved=false },
            approved with { Model=SoundClip.CastModel+"v1" },
            approved with { Keywords="source:viola directed" },
            approved with { Keywords="source:viola source:flute" },
            approved with { Keywords="no source:viola" },
            approved with { Keywords="viola bowed" },
            approved with { Keywords="source:viola",Prompt="Bowed strings, no viola." },
            approved with { Prompt="Bowed viola and drums." }
        };
        Check.That(new FoleyLibraryIndex(denied).Choose(need) is null,
            "custom source labels keep exclusions, provenance, cast and approval constraints");
        Check.That(new FoleyLibraryIndex([approved]).Choose(need) == approved,
            "a newly labelled source is reusable without a code change");

        foreach (var (source, contact, sequence, walk) in new[]
        {
            ("heels", "one heel tap", "two heel taps", "high heels walking"),
            ("footsteps", "one footstep", "three footsteps", "walking footsteps")
        })
        {
            var tap = Take(10, contact, $"source:{source} wood", 2);
            var steps = Take(11, walk, "wood", 2);
            var isolated = new FoleyNeed("dock","contact",source,contact,1,false,Material:"wood",Contacts:2);
            var walking = isolated with { Description=walk, Seconds=4, Contacts=1 };
            var counted = new FoleyLibraryIndex([Take(12, sequence, "wood", 2), Take(13, contact, "wood double", 2)]);
            Check.That(counted.Choose(isolated) is null && counted.Choose(walking) is null,
                $"a recorded count cannot replace one {source} contact or a walking sequence");
            Check.That(new FoleyLibraryIndex([tap]).Choose(walking) is null &&
                new FoleyLibraryIndex([steps]).Choose(isolated) is null &&
                new FoleyLibraryIndex([tap, steps]).Choose(isolated) == tap &&
                new FoleyLibraryIndex([tap, steps]).Choose(walking) == steps,
                $"a walk and a single {source} contact stay distinct at overlapping recording durations");
        }
        var knock = new FoleyNeed("dock","knock","door","one door knock",1,false,Style:"knock",Contacts:3);
        var once = Take(14,"Knocked once on a door.","",1);
        Check.That(new FoleyLibraryIndex([once]).Choose(knock) == once &&
            new FoleyLibraryIndex([Take(15,"Three knocks on a door.","",1), Take(16,"Door knock.","repeated",1),
                Take(17,"Single door knock.","",3)]).Choose(knock) is null,
            "each scheduled knock needs one short contact even when several knocks are requested");
        var gentle = knock with { Description = "one soft door knock" };
        Check.That(new FoleyLibraryIndex([Take(18,"One loud knock on a door.","",1)]).Choose(gentle) is null &&
            new FoleyLibraryIndex([once]).Choose(gentle) == once,
            "an explicitly loud recording contradicts a soft knock while a neutral take can be mixed quietly");

        var directory = Directory.CreateTempSubdirectory("numa-matching-");
        try
        {
            var path = Path.Combine(directory.FullName,"strings.matching.json");
            File.WriteAllText(path,"""
                {
                  "version":1,
                  "sources":[{"name":"viola","all":[{"labels":["orchestral"]},{"words":["viola"]}]}],
                  "styles":[{"name":"bowed","sources":["viola"],"all":[{"words":["arco","bowed"]}]}],
                  "profiles":{"viola":{"rotation":2}}
                }
                """);
            var first = Take(2,"Warm arco viola.","orchestral");
            var second = Take(3,"Viola, arco.","orchestral");
            var strings = new FoleyLibraryIndex([first,second,Take(4,"Viola plucked.","orchestral"),
                Take(5,"Arco, without viola.","orchestral")],directory.FullName);
            Check.That(strings.Choose(need)==first && strings.Choose(need,1)==second && strings.Choose(need,2)==first,
                "new metadata rules combine labels, style and variation");
            var door = Take(6,"A wooden door opening.","wood");
            var opening = need with { Source="door", Style=null, Description="Opening the door." };
            var standard = new FoleyLibraryIndex([door],directory.FullName);
            Check.That(standard.Choose(opening)==door && standard.Choose(opening with {Description="Closing the door."})==null,
                "an extension retains the default action constraints");
            File.WriteAllText(path,"""{"version":1,"sources":[{"name":"viola","all":[]}]}""");
            Check.Throws<InvalidDataException>(()=>new FoleyLibraryIndex([approved],directory.FullName),
                "a source rule without evidence cannot claim arbitrary recordings");
        }
        finally { directory.Delete(recursive:true); }
        Console.WriteLine("Passed metadata source discovery, compatibility rules, variation and conservative exclusions.");
    }
}
