using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AcousticIntentChecks
{
    internal static void Run()
    {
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
}
