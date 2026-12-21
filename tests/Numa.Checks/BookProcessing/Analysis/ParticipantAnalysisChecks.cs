using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ParticipantAnalysisChecks
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("numa-participant-check-");
        try
        {
            var source = "No answer. Tom’s mouth watered for the apple, but he stuck to his work. Ben said: Then Tom watched Ben.";
            var ben = Compile(root.FullName, "fence", "Ben", "Tom", source, "Ben said:");
            var tom = ben.Book.Scenes.Single(s => s.Id == "role.lead.1").People.Single();
            Check.That(tom.Agency?.SoughtItems?.SequenceEqual(["apple"]) == true && !tom.ObservesActions,
                "Ben's encounter grounds Tom's interest in the particular apple in an earlier sentence and excludes later attention");
            var huck = Compile(root.FullName, "river", "Huck", "Tom", "Huck started sorrowfully away, and Tom stood looking after him.",
                "Huck started sorrowfully away, and Tom stood looking after him.");
            Check.That(huck.Book.Scenes.Single(s => s.Id == "role.lead.1").People.Single().ObservesActions,
                "a named character watching the departing viewpoint sees visible actions");
            var call = "“Help, Pinocchio, dear little Pinocchio! Save me from death!”";
            var alidoro = Compile(root.FullName, "shore", "Alidoro", "Pinocchio", call, call);
            var shore = alidoro.Book.Scenes.Single(s => s.Id == "role.lead.1");
            Check.That(shore.People.Single() is { HearsSpeech: true, ObservesActions: false, CanConverse:false },
                "an explicitly addressed listener in Pinocchio hears speech without gaining sight of private gestures");
            var reply = Compile(root.FullName, "desk", "Ada", "Liv", "Liv replied to Ada at the desk.","Liv replied to Ada at the desk.");
            Check.That(reply.Book.Scenes.Single(s=>s.Id=="role.lead.1").People.Single().CanConverse,
                "a directly responding counterpart can converse");
            const string response = "Ari called to Pip. Pip barked in reply.";
            var signal = Compile(root.FullName,"signal","Ari","Pip",response,response);
            Check.That(signal.Book.Scenes.Single(s=>s.Id=="role.lead.1").People.Single().CanConverse,
                "a direct nonverbal response establishes a participant without a spoken answer");
            var initial = alidoro.StartReading("as-lead");
            var asked = StoryEngine.Apply(alidoro.Book, initial, shore.Actions.Single(a => a.Label == "Ask for help").Id);
            var nodded = StoryEngine.Apply(alidoro.Book, initial, shore.Actions.Single(a => a.Label == "Nod").Id);
            Check.That(asked.CharacterMemories.Any(m => m.Kind == "heard-action" && m.CharacterId == "other") && nodded.CharacterMemories.Count == 0,
                "the distinction between hearing and seeing carries through to committed memories");
            var report = "“Yesterday Tom watched Ben from the window,” Ben said.";
            var reported = Compile(root.FullName, "reported", "Ben", "Tom", report, report);
            Check.That(!reported.Book.Scenes.Single(s => s.Id == "role.lead.1").People.Single().ObservesActions,
                "reported observations inside dialogue do not make someone a present witness");
        }
        finally { root.Delete(recursive: true); }
    }

    private static StoryPackage Compile(string parent, string id, string lead, string other, string paragraph, string focus)
    {
        var source = new ImportedBook(id + ".pdf", new string('b', 64), 1, [new(1, "An encounter", [new("p1", 1, 1, paragraph)])], []);
        var evidence = new StudioEvidence("p1", focus);
        var scene = new AdaptedScene(1, 1, "lead", "The meeting", "Meeting place", focus, ["other"], ["Attentive."], [evidence], [],
            [new("Ask for help", "A request is made.", "", null, null, "", ""), new("Nod", "A brief nod.", "", null, null, "", "")]);
        var draft = new StudioDraft(new("A historical setting", "Town", ["Follow the source."], [], [evidence]),
            [new("lead", lead, [], "Present.", "Respond.", "Present at this moment.", [evidence]),
             new("other", other, [], "Present.", "Respond.", "Present at this moment.", [evidence])], [scene]);
        var directory = Path.Combine(parent, id);
        EditionCompiler.Write(directory, id, "1.0", "Encounter", "Author", draft, source, ["lead"]);
        return StoryPackage.Load(directory);
    }
}
