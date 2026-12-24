using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class SocialHabitImportChecks
{
    internal static void Run()
    {
        const string firstCue = "Ada always paused before answering";
        const string laterCue = "Ada replied in her usual low voice";
        const string privateNote = "An unpublished reason for waiting.";
        var source = new ImportedBook("Crossing.md","crossing",2,[
            new(1,"Arrival",[new("c1",1,1,$"Neri asked Ada about the crossing; {firstCue}.")]),
            new(2,"Return",[new("c2",2,2,$"Neri asked Ada about the return; {laterCue}.")])
        ],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("Crossing","Writer","",["Neri","Ada"]));
        var neri = draft.Cast.Single(p => p.Name == "Neri").Id;
        var ada = draft.Cast.Single(p => p.Name == "Ada");
        Check.That(ada.CharacterDetails is [
            { Label: "Social habit", Value: "always paused before answering", Evidence.ParagraphId: "c1" },
            { Label: "Social habit", Value: "replied in her usual low voice", Evidence.ParagraphId: "c2" }],
            "habitual conduct is recorded in the source's own words without interpreting the actor's intentions");
        var folder = Directory.CreateTempSubdirectory("numa-habits-");
        try
        {
            var path = Path.Combine(folder.FullName,"crossing");
            draft = draft with { Cast = draft.Cast.Select(c => c.Id == ada.Id ? c with
                { PrivateProfile=privateNote, Motivation=privateNote } : c).ToList() };
            EditionCompiler.Write(path,"crossing","1.0","Crossing","Writer",draft,source,[neri,ada.Id]);
            var package = StoryPackage.Load(path);
            var start = package.StartReading("as-" + neri);
            static CharacterMemory[] Observations(Reading s) =>
                s.CharacterMemories.Where(m => m.Kind == "character-detail").ToArray();
            var scene = package.Book.FindScene(start.SceneId)!;
            Check.That(Observations(start) is [var first] && first.CharacterId == neri &&
                first.SubjectId == ada.Id && first.Item == firstCue && first.SceneId == scene.Id &&
                first.Revision == start.Revision && scene.People.Single(p => p.Id == ada.Id).Agency == null &&
                SocialDynamics.Attitude(start,ada.Id,neri).Trust == 0 &&
                Observations(package.StartReading("as-source-narrator")).Length == 0 &&
                !File.ReadAllText(Path.Combine(path,"book.json")).Contains(privateNote, StringComparison.Ordinal),
                "only witnessed text reaches this actor without private notes, inferred trust or item permissions");
            var onward = StoryEngine.Available(package.Book,start)
                .First(a => a.To != null && package.Book.FindScene(a.To) is { Chapter: 2 } next && next.ViewpointId == neri);
            var after = StoryEngine.Apply(package.Book,start,onward.Id);
            var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(after))!;
            Check.That(Observations(restored).Select(m => m.Item).SequenceEqual([firstCue,laterCue]) &&
                Observations(start).Length == 1, "a later habit is learned only on reaching its passage and survives reload");
            var habits = SocialHabits.Observed(package.Book, package.Book.FindScene(restored.SceneId)!, restored, ada.Id);
            Check.That(habits.SequenceEqual([laterCue,firstCue]) && SocialHabits.Hesitates(habits) &&
                SocialHabits.Hesitates(["Mira répond toujours lentement."]) &&
                !SocialHabits.Hesitates([laterCue,"Ada had a slow gait.","Mira said Ada always paused before answering."]),
                "the newest two observations distinguish a pause or slow reply from a quiet voice or appearance");
            var cue = Observations(start).Single();
            var unavailable = start with { CharacterMemories = [
                cue with { Revision = start.Revision + 1 }, cue with { ObservedAt = start.Minute + 1 },
                cue with { ConceptOrigin = 5 }, cue with { Confidential = true }, cue with { ReportedBy = "third" },
                cue with { CharacterId = ada.Id }, cue with { SubjectId = neri }
            ] };
            Check.That(SocialHabits.Observed(package.Book,scene,unavailable,ada.Id).Count == 0,
                "only remembered firsthand observations from this viewpoint at this time are eligible");
            var earlier = StoryPackage.Load(path).Book;
            var legacy = earlier.FindScene(start.SceneId)!;
            legacy.CharacterDetails = null;
            var untouched = start with { CharacterMemories = [] };
            Check.That(SocialHabits.Observed(earlier,legacy,untouched,ada.Id).SequenceEqual([firstCue]),
                "an older edition can use the current disclosed wording without a saved detail or reimport");
            legacy.People.Add(new() { Id = "other", Name = "Ana", Aliases = ["Ada"] });
            Check.That(SocialHabits.Observed(earlier,legacy,untouched,ada.Id).Count == 0,
                "an alias shared with a second present actor cannot identify the speaker");
        }
        finally { folder.Delete(true); }

        var other = new ImportedBook("Cour.md","cour",1,[new(1,"Hall",[
            new("n1",1,1,"Ada secretly hoped for good news. Ada will usually answer softly. Ada might always nod."),
            new("n2",1,1,"Mira said that Ada always paused before answering. “Ada usually answers softly.”"),
            new("n3",1,1,"Ada often replied in secret. Ada always answers softly if asked. Ada always answers softly?"),
            new("n4",1,1,"Kai usually replies softly. Ada is a courier. Ada never waits before speaking."),
            new("n5",1,1,"Mira répond toujours à voix basse."),
            new("n6",1,1,"Neri imagined the exchange; Ada always paused before answering."),
            new("n7",1,1,"According to the diary; Ada usually answered with a quiet nod.")
        ])],[]);
        var cast = new List<CastProfile> { new("a","Ada",["Kai"],"","","",[]), new("b","Mira",["Kai"],"","","",[]) };
        CastEvidence.ReadLocal(other,cast,default);
        Check.That(cast[0].CharacterDetails.All(d => d.Label != "Social habit") &&
            cast[1].CharacterDetails is [{ Label: "Social habit", Evidence.ParagraphId: "n5" }],
            "quoted, reported, ambiguous, conditional, private and speculative statements do not create social habits");
    }
}
