using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RecurringSoundChecks
{
    internal static async Task RunAsync(PublishedBook book)
    {
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(new Offline(),enabled:false);
        async Task<SoundLayer[]> Plan(string text, PassageSound? authored=null, string? supplied=null)
        {
            var cues = SoundDirector.MergeSourceSounds(text,authored is null ? [] : [authored],describeUnmatched:true);
            var frame = new SoundFrame("Lobby","Afternoon",text,null,[],[],[],null,false)
            {
                AnchoredFoley=true,
                PassageSounds=authored is null ? [] : [authored],
                Anchors=cues.Select(c => new SoundAnchor($"{c.Cue}:{c.Start}",c.Cue,
                    Regex.Count(text.AsSpan(0,c.Start+c.Length),@"\S+")-1,
                    text.Substring(c.Start,c.Length),c.Design)).ToArray()
            };
            var plan = await SoundPlayback.BaselineAsync(frame,director,library,default,_=>supplied);
            return plan.Layers.Where(l=>l.Kind=="effect").ToArray();
        }

        async Task<SoundLayer> FromBook(int chapter,string cue,string phrase,int after=0)
        {
            var scene = book.Book.Scenes.Single(s=>s.Chapter==chapter && !s.Ending && s.ViewpointId=="source-narrator");
            var source = scene.PassageSounds!.Single(c=>c.Cue==cue &&
                scene.Passage.AsSpan(c.Start,c.Length).Contains(phrase,StringComparison.OrdinalIgnoreCase));
            var fragment = scene.Passage.Substring(source.Start,Math.Min(scene.Passage.Length-source.Start,source.Length+after));
            return (await Plan(fragment,source with {Start=0})).Single(l=>l.Key==cue+":0");
        }

        Check.That(await FromBook(89,"paper","several sheets") is
            {Repeat:"once",Pulses:3,Word:>=0,Variation:{MinGap:>=1,MaxGap:<=2}},
            "a sequence of sheets has separate, bounded page turns");
        Check.That(await FromBook(26,"custom","Mavis rang") is {Pulses:<=1} &&
            await FromBook(26,"custom","Mavis rang",110) is
                {Repeat:"once",Pulses:2,Word:>=0,Variation:{MinGap:>=1.5,MaxGap:<=2.5}},
            "only visible evidence of an unanswered call adds another ring");
        Check.That(await FromBook(25,"custom","double note") is {Repeat:"once",Pulses:<=1} &&
            await FromBook(25,"paper","mouthpiece") is {Repeat:"once",Pulses:<=1},
            "one message alert and one paper movement stay separate from ringing and page turns");

        foreach (var (sentence,pulses) in new[]
        {
            ("She turned two pages.",2), ("She turned seven pages.",4),
            ("She did not answer, then turned three pages.",3),
            ("He leafed through the ledger.",3), ("The phone rang twice.",2),
            ("A distant telephone kept ringing at the far end of the lobby.",3)
        })
        {
            var layer=(await Plan(sentence)).Single();
            Check.That(layer.Repeat=="once" && layer.Pulses==pulses && layer.Word>0 &&
                layer.Variation is { MinGap:>=1,MaxGap:<=2.5 },
                "counted paper and phone events start at their visible cue and end after a short sequence");
        }
        foreach (var sentence in new[]
        {
            "She turned a page.", "The phone rang once.", "The phone was ringing. He picked it up.",
            "The phone kept ringing until she answered.", "The phone was ringing when the line cut out."
        })
            Check.That((await Plan(sentence)).Single() is {Repeat:"once",Pulses:<=1},
                "a single contact or interrupted call cannot repeat");

        var adjacent = await Plan("The phone rang twice. The phone rang again.");
        Check.That(adjacent.Length==2 && adjacent.All(l=>l.Pulses<=1) &&
            adjacent.Select(l=>l.Key).Distinct().Count()==2,
            "nearby phone anchors already have their own distinct onsets");
        Check.That((await Plan("She turned several pages.",supplied:"paper.mp3")).Single() is { Pulses:<=1 },
            "an edition recording owns its own timing");
        foreach (var text in new[]
        {
            "He would have turned three pages.", "She remembered turning several pages.",
            "The photograph showed someone turning the pages.", "She had been asked to try turning several pages.",
            "She used to sit by the window, turning the pages of a book.", "She flipped through the pages on a tablet.",
            "She said, “I turned several pages.”", "He never turned three pages.", "The photograph showed a phone ringing."
        })
            Check.That((await Plan(text)).Length==0,"imagined, quoted, photographed and digital actions stay silent");
        Console.WriteLine($"Passed {book.Book.Title} page turns and unanswered telephone cues.");
    }

    private sealed class Offline : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("Unexpected recording lookup.");
    }
}
