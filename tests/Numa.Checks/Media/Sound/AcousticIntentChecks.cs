using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AcousticIntentChecks
{
    internal static void Run()
    {
        CheckLocalDetails();
        CheckPhotographs();
        static Scene Anchor(string id, string text, string cue = "paper") =>
            new() { Id = id, Passage = text, PassageSounds = [new(0, text.Length, cue)] };
        var book = new BookEdition
        {
            Scenes = [
                new() { Id = "read", Passage = "Ari could hear a page turn. She switched on the tablet.",
                    PassageSounds = [new(0, "Ari could hear a page turn.".Length, "paper")] },
                Anchor("sign", "Ari heard the scratch of a pen."),
                Anchor("post", "I held the envelope up."),
                Anchor("tear", "I tore the paper in two."),
                Anchor("trace", "A finger traced the edge of a page."),
                Anchor("fold", "I folded the letter."),
                Anchor("ambiguous", "She picked it up."),
                Anchor("wish", "I wanted to hear a page turn."),
                Anchor("comparison", "In the time it took someone to turn a page."),
                Anchor("conditional", "If she turned the page I would hear it."),
                Anchor("inaudible", "I turned the page silently."),
                Anchor("virtual", "I turned the page on the tablet."),
                Anchor("absent", "She hadn\u2019t yet turned the page."),
                Anchor("open", "I opened the door.", "door"),
                Anchor("wood", "I opened the wooden door.", "door"),
                Anchor("drawer", "The drawer slid out.", "drawer"),
                new() { Id = "unanchored", Passage = "Ari wrote the date." }
            ]
        };
        var needs = SoundDirector.ImportNeeds(book, default).Where(n => n.Source is "paper" or "door" or "drawer")
            .ToDictionary(n => n.SceneId);
        Check.That(needs.Count == 9 && needs["read"] is { Style: "pageturn", Key: "paper:0" } &&
            needs["sign"].Style == "write" && needs["post"].Style == "envelope" &&
            needs["trace"].Style == "trace" && needs["tear"].Style == "tear" && needs["fold"].Style == "fold" &&
            needs.Values.All(n => !n.CanGenerate && !n.Description.Contains("Ari", StringComparison.Ordinal)),
            "anchored actions retain their onset and a fixed acoustic description without private passage text " +
            string.Join(", ",needs.Select(pair => $"{pair.Key}={pair.Value.Style ?? pair.Value.Source}")));

        static SoundClip Clip(char id,string title,string tags) =>
            new(new string(id,64),title,1,false,"CC0",true,DateTime.UnixEpoch) { Keywords = tags };
        var turn = Clip('a',"Book page turn 12","paper flip rustle pages PAPRHndl PAPER HANDLE");
        var tear = Clip('b',"Paper tear","paper books cover paper tear");
        var open = Clip('c',"Door open","doors locks door open");
        var drawer = Clip('d',"Drawer open","doors locks drawer open");
        var library = new FoleyLibraryIndex([turn,tear,open,drawer,
            Clip('e',"Microwave door open","doors appliance microwave door open"),
            Clip('f',"Drawer close","doors locks drawer close")]);
        Check.That(library.Choose(needs["read"]) == turn && library.Choose(needs["tear"]) == tear &&
            library.Choose(needs["open"]) == open && library.Choose(needs["drawer"]) == drawer &&
            new[] { "sign", "post", "trace", "fold", "wood" }.All(id => library.Choose(needs[id]) is null),
            "a turn cannot stand in for writing, handling, a fold or a tear and explicit material must match");
        Console.WriteLine("Passed local acoustic intent, evidence suppression and action compatibility checks.");
    }

    private static void CheckPhotographs()
    {
        const string image = "They passed the photographs around the table.\n\n" +
            "He was laughing at someone behind the camera. The picture hung in the gallery.";
        var book = new BookEdition { Scenes = [
            new() { Id = "album", Passage = image },
            new() { Id = "live", Passage = "The photographer adjusted the tripod. He was laughing at someone behind the camera." },
            new() { Id = "later", Passage = image + "\n\nHe was laughing again by the time the train arrived." }
        ] };
        var laughs = SoundDirector.ImportNeeds(book, default).Where(n => n.Source == "laugh").ToArray();
        Check.That(laughs.Select(n => n.SceneId).SequenceEqual(["live", "later"]) &&
            laughs[1].Key == $"custom:{image.Length + 2}:15",
            "a photographed reaction stays quiet, while a live photographer and a later reaction remain audible");
    }

    private static void CheckLocalDetails()
    {
        const string crossing = "Slow footsteps rang on the wooden boards, then her heel tapped twice quickly on polished marble.";
        const string storm = "A rumble sounded in the distance.";
        var book = new BookEdition
        {
            Scenes = [
                new() { Id = "crossing", Passage = crossing },
                new() { Id = "entry", Passage = "A distant soft double knock at the door. The door slammed." },
                new() { Id = "steps", Passage = "Rapid footsteps rang across the carpet." },
                new() { Id = "shoe", Passage = "A stiletto clicked." },
                new() { Id = "outside", Passage = storm, PassageSounds = [
                    new(0,storm.Length,"thunderroll"),
                    new(0,storm.Length,"rain") { Design = new("brief patter of rain","once") }
                ] }
            ]
        };
        var needs = SoundDirector.ImportNeeds(book, default).ToLookup(n => n.SceneId);
        Check.That(needs["crossing"].ToArray() is
            [{ Source: "footsteps", Material: "wood", Style: "slow", Seconds: > 4 },
             { Source: "heels", Material: "marble", Seconds: 1, Contacts: 2 }],
            "adjacent steps retain their own surface, pace and contact count");
        Check.That(needs["steps"].Single() is { Material: "carpet", Style: "brisk", Seconds: < 4 },
            "brisk footsteps need a shorter walking take");
        Check.That(needs["shoe"].Single() is { Source: "heels", Material: null, Seconds: 1 },
            "a surface name embedded in a footwear word does not establish a floor");
        Check.That(needs["entry"].ToArray() is
            [{ Source: "door", Style: "knock", Seconds: 1, Contacts: 2 } knock, { Source: "door" } slam] &&
            knock.Description.Contains("soft",StringComparison.Ordinal) && slam.Description.Contains("slam",StringComparison.Ordinal),
            "a quiet pair of knocks and a subsequent slam remain distinct");
        Check.That(needs["outside"].Single(n=>n.Source=="rain") is { Loop: false, Seconds: 3, Style: "light" } &&
            needs["outside"].Single(n=>n.Source=="thunder").Style=="distant",
            "a brief authored shower sharing the words of a distant rumble keeps its own duration");
    }
}
