using System.Globalization;
using Numa.Foley;

namespace Numa.Checks;

internal static class FoleyMetadataMatchingChecks
{
    internal static void Run()
    {
        static SoundClip Take(int id,string prompt,string tags) =>
            new SoundClip(id.ToString("x64",CultureInfo.InvariantCulture),prompt,3,false,"field library",true,DateTime.UnixEpoch)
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
