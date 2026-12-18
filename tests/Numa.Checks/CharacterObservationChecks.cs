using Numa.Core;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class CharacterObservationChecks
{
    internal static void Run()
    {
        const string shown = "Noor was eleven years old.";
        const string privateText = "Noor belonged to the Amber Chorus.";
        const string reported = "Noor had a long tail.";
        var opening = $"{shown} A voice called, “{reported}”";
        var source = new ImportedBook("Crossroads.pdf",new string('a',64),1,[
            new(1,"The road",[new("p1",1,1,opening + " " + privateText)])],[]);
        var page = new StudioEvidence("p1",opening);
        var scene = new AdaptedScene(1,1,"observer","The meeting","Town",opening,["other"],["Waits."],[page],[],
            [new("Wait","The road cleared.","",null,null,"",""),new("Leave","The light faded.","",null,null,"","")]);
        var draft = new StudioDraft(new("An evening","Town",["Follow the source."],[],[page]),[
            new("observer","Lou",[],"A visitor.","Wait.","Watches.",[page]),
            new("other","Noor",[],"A traveller.","Walk.","Arrives.",[page])
            {
                CharacterDetails = [
                    new("Age","eleven years old",new("p1",shown)),
                    new("Allegation","long tail",new("p1",reported)),
                    new("Membership","Amber Chorus",new("p1",privateText))]
            }],[scene]);
        var temp = Directory.CreateTempSubdirectory("numa-description-");
        try
        {
            var folder = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(folder,"crossroads","1.0","Crossroads","Author",draft,source,["observer"]);
            var package = StoryPackage.Load(folder);
            var view = package.StartReading("as-observer");
            var facts = view.CharacterMemories.Where(m => m.Kind == "character-detail").ToList();
            Check.That(facts is [{ CharacterId:"observer", SubjectId:"other", Item:shown }] &&
                !File.ReadAllText(Path.Combine(folder,"book.json")).Contains("Amber Chorus"),
                "only a description present in the viewpoint's narration becomes an observation");
            var role = package.Book.Scenes.Single(s => s.Id == view.SceneId);
            Check.That(IncidentalActions.MemoriesFor(role,view).Any(m => m.Contains(shown)) &&
                !CharacterRecall.For(role,view,conversationWith:"other").Any(),
                "a personal observation is not automatically a shared line of dialogue");
            var change = new FactDefinition { Id="change", Kind="event", Label="After dark", ReaderVisible=true, KnownTo=["observer"] };
            package.Book.Facts.Add(change);
            role.Arrivals.Add(new() { Requires=[change.Id], Passage="The road was empty." });
            package.Book.Scenarios.Add(new() { Id="dark", Scene=role.Id, Title="After dark", InitialFacts=[change.Id] });
            var after = StoryEngine.Start(package.Book,"dark");
            Check.That(!after.CharacterMemories.Any(m => m.Kind == "character-detail"),
                "a replaced opening does not grant knowledge from the absent description");

            var baseline = FullBookCompiler.BaselineId;
            var complete = draft with
            {
                IncludesCompleteSource = true,
                Cast = [..draft.Cast, new(baseline,"Read the complete book",[],"Original text.","","",[page])],
                Scenes = [scene with { SituationEvidence = [new("meeting","Meeting","encounter",page,Stage:"A voice called")] },
                    scene with { Viewpoint=baseline, Passage=source.Chapters[0].Paragraphs[0].Text, Present=[], Traits=[] }]
            };
            var anchoredFolder = Path.Combine(temp.FullName,"source-entry");
            EditionCompiler.Write(anchoredFolder,"crossroads","1.1","Crossroads","Author",complete,source,["observer"]);
            var anchored = StoryPackage.Load(anchoredFolder).Book.Scenes.Single(s => s.Id == "role.observer.1");
            Check.That(anchored.SourceEntryOffset.HasValue && anchored.CharacterDetails is null,
                "the compiled source-linked viewpoint excludes description spans that assume its entire opening was read");
        }
        finally { temp.Delete(true); }

        var book = CommunicationChecks.Book();
        var original = StoryEngine.Start(book);
        var dock = book.Scenes.First();
        Check.That(!PassageSafety.Allows(book,dock,original,"Spark said, “Here we are.”") &&
            PassageSafety.Allows(book,dock,original,"Spark tilted an ear."),
            "unlabelled generated dialogue cannot give a participant speech through a narrative attribution");
    }
}
