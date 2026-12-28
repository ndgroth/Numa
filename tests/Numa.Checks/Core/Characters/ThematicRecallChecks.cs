using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ThematicRecallChecks
{
    internal static async Task RunAsync()
    {
        const string first="Liv and Mara, both adults, had agreed to a private ritual. Mara took the lead. Liv liked the feel of her leather gloves. Liv still wanted Mara close. She wanted to stop now.";
        const string second="Liv heard the brass clasp click as she shut the case. She was still wearing the leather gloves.";
        const string association="Liv remembered pressing her gloved fingers together while she spoke.";
        const string laterAction="Check the stitching she had felt";
        const string reply="Mara put down the belt and took a step back.";
        const string label="Listen for the clasp again";
        const string thought="The sound took Liv back to that afternoon. She remembered the space Mara had left between them.";
        var a=new StudioEvidence("first",first);
        var b=new StudioEvidence("second",second);
        var source=new ImportedBook("story.md","case",2,[
            new(1,"The fitting",[new("first",1,1,first)]),new(2,"The case",[new("second",2,2,second)])],[]);
        SceneChoice Act(string command,string outcome)=>new(command,outcome,"",null,null,"","");
        var stop=Act("Call a halt","Liv pressed her gloved fingers together. Liv asked Mara to stop.") with {ChoiceEvidence=a,
            Participation=new(new("mara","ritual","private"),"refused","Liv asked Mara to stop.")};
        Wearable Gloves(string citation)=>new("pair","gloves",citation){Material="leather"};
        var contact=Gloves("Liv liked the feel of her leather gloves.");
        var reminder=Gloves("She was still wearing the leather gloves.") with
        {
            Reminders=[new("touch",new("sight",association){Evidence="She was still wearing the leather gloves."})]
        };
        CitedSceneWorld Body(StudioEvidence source,Wearable item,string action,WearRequirement rule) =>
            new(){Body=new(new("designer","Standing",2,4,[new(action){Wear=rule}]){Wardrobe=[item]},"source",source)};
        var draft=new StudioDraft(new("Today","The studio",["A quiet room."],[],[a]),
            [new("liv","Liv",[],"A designer.","","",[a]),new("mara","Mara",[],"A musician.","","",[a])],
            [new(1,1,"liv","The fitting","Studio",first,["mara"],[],[a],[],[stop,Act("Go home","Liv went home.")])
                {Participants=[new("mara",true,null,[a]){CanConverse=true,HearsSpeech=true}],
                 World=Body(a,contact,stop.Label,new("pair"){Encounter=new("touch","sight","Liv pressed her gloved fingers together."){PartnerId="mara"}})},
            new(2,2,"liv","The case","Hall",second,[],[],[b],[],[Act("Carry the case outside","Liv went outside."),
                Act(laterAction,"The seam had left a thin line along her finger.") with {Local=true}])
                {World=Body(b,reminder,laterAction,new("pair"){Recall="touch"})}])
            {CastIdentities=new(1,[],[new("liv","Liv","liv","bound"),new("mara","Mara","mara","bound")],[],[])};
        var record=new CastRelationship("mara","Mara","liv","Liv","Ch. 1",1,1,[1],
            new Dictionary<string,string>{{"respect","High"},{"control","None shown"},{"delight","Unknown"}},
            "PRIVATE interpretation","PRIVATE proposal","profile.md","hash","evidence",null,null,null);
        const string privateNote="PRIVATE reasons for reconsidering.";
        var report=new CastRelationshipReport(1,[record],[])
            {Psychology=new Dictionary<string,ProfileAspect[]>{{"Mara",[new("privateIntentions",null,privateNote)]}}};
        var review=new ResponseReview(report);
        var at=review.Sites(draft,record).Single(s=>s.Choice==1);
        var recall=new RecallPlan(2,"brass clasp click",label,thought);
        StudioDraft Approve(RecallPlan plan,string trait="respect") =>
            review.Approve(draft,record,at,at,null,null,trait,reply,null,false,recall:plan);
        foreach (var invalid in new[]{recall with {Order=1},recall with {Cue="another case"},
            recall with {Passage=record.MotiveAndLimits},recall with {Passage=privateNote}})
            Check.Throws<InvalidDataException>(()=>Approve(invalid),"invalid or private cue cannot supply an earned recollection");
        Check.Throws<InvalidDataException>(()=>Approve(recall,"delight"),"an unknown private motive cannot justify the reply");
        var approved=Approve(recall);
        review.Validate(approved);
        var package=EditionCompiler.Rehearse(approved,source,["liv"]);
        var book=package.Book;
        Check.That(AgencyPlaytest.CheckResponses(package,default) is {Trials:[{RecallPlayed:true}]},
            "response coverage tests the earned choice in the later encounter");
        Check.That(book.FormatVersion==BookEdition.ThematicFormat &&
            !JsonSerializer.Serialize(book).Contains("PRIVATE"),"compile the observable response only");
        var target=book.Scenarios.Single();
        var before=package.StartReading(target.Id);
        var choices=StoryEngine.Available(book,before);
        var id=choices.Single(c=>c.Label==stop.Label).Id;
        var heard=EditionPlaytest.Restore(StoryEngine.Apply(book,before,id));
        var skipped=StoryEngine.Apply(book,before,choices.Single(c=>c.Label=="Go home").Id);
        var menu=StoryEngine.Suggest(book,heard);
        var earned=menu.Single(c=>c.Label==label);
        var laterSite=book.FindScene(heard.SceneId)!;
        Check.That(Embodiment.Visible(book,laterSite,heard).Contains(association) &&
            !Embodiment.Visible(book,laterSite,skipped).Contains(association) &&
            StoryEngine.Available(book,heard).Any(a=>a.Label==laterAction) &&
            !StoryEngine.Available(book,skipped).Any(a=>a.Label==laterAction),
            "an article, an earned association and a refusal retain their separate meanings");
        Check.That(menu.Count<=4 && menu.Any(c=>c.To!=null) && heard.Turns[^1].Passage.EndsWith(reply) &&
            heard.Turns[^1].Participation?.Kind=="refused" &&
            StoryEngine.MatchAction(StoryEngine.Available(book,skipped),label)==null,
            "a witnessed refusal stays a refusal and a private memory can be available in the other person's absence");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,skipped,earned.Id),
            "a guessed command cannot grant a memory");
        var taken=StoryEngine.Apply(book,heard,earned.Id);
        Check.That(taken.Turns[^1].OfferRevision==1 &&
            !StoryEngine.Available(book,EditionPlaytest.Restore(taken)).Any(a=>a.Label==label) &&
            !StoryWriter.CanNarrate(book,book.FindScene(heard.SceneId)!,earned,taken.Turns[^1],taken,true),
            "save the earned wording once, even with live generation");
        var altered=heard with { Turns=[heard.Turns[0] with { Passage="Liv went home." }] };
        Check.That(!StoryEngine.Available(book,altered).Any(a=>a.Label==label),"a substituted outcome invalidates the association");
        var temp=Directory.CreateTempSubdirectory("numa-personal-cue-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("reader"),writer,menus);
            var opening=await reader.StartAsync(book.Id,target.Id);
            var later=await reader.ChooseAsync(opening.Id,opening.Revision,id,opening.SubmissionId);
            var typed=await reader.CustomAsync(later.Id,later.Revision,label,later.SubmissionId);
            var saved=await reader.GetAsync(typed.Id);
            var journal=reader.ReviewDecisions(saved);
            Check.That(saved.History[2].EarlierChoiceTurn==1 && saved.History[2].Text.Contains(thought) &&
                journal.Trace(2).Steps.Select(s=>s.Turn).SequenceEqual([1,2]),
                "the typed choice and journal point to the earlier reply after reload");
        }
        finally {temp.Delete(true);}
        Console.WriteLine("Passed a reviewed reaction, independent private association, skip, typed decision and journal replay.");
    }
}
