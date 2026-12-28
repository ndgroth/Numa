using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class CharacterRealityChecks
{
    private const string Guess="Mira thinks the courier is asking her to hurry.";
    private const string Words="How late is it?";

    private static CharacterRealityRules WithCue(string sense="sight",string words=Cue)
    {
        var rules=Rules();
        return rules with
        {
            Impressions=[..rules.Impressions,new("cuff","mira","clue",words)
                { Sense=sense,Interpretation=Guess,CorrectionKey="thread",RetentionMinutes=2 }],
            Subtext=[rules.Subtext.Single() with { Cue=words,Observation="cuff",Sense=sense }],
            Gates=[new("know",new("cuff","interpreted")),new("stay",new("cuff","observed"))],
            Dispositions=[..rules.Dispositions,new("hurry","mira","fear","She has time.","Time seems short.")
                { Stimulus="cuff",Threshold=1 }]
        };
    }

    private static async Task CheckSubtextAsync()
    {
        const int version=BookEdition.SubtextFormat;
        var rules=WithCue();
        var book=Edition(version,rules);
        var scene=book.Scenes[0];
        var start=StoryEngine.Start(book);
        bool Can(Reading before,string label)=>StoryEngine.ResolveCustom(book,before,label)!=null;
        Reading Act(Reading before,string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,before,id));
        var first=Act(start,"alarm");
        var corrected=Act(first,"stitch");
        var expired=Act(Act(first,"wait"),"wait");
        var response=SocialDynamics.Transcript(first)!;
        Check.That(!PassageSafety.Allows(book,scene,start,Cue) && !PassageSafety.Allows(book,scene,start,Guess) &&
            !Can(start,"Recognize the messenger") && Can(first,"Recognize the messenger") && !Can(first,"Adopt the motion") &&
            response.Detail==Cue+"\n\n“"+Words+"”\n\n"+Guess && response.Speech is [var span] &&
            response.Detail.Substring(span.Start,span.Length)=="“"+Words+"”" &&
            first.ExperienceHistory.Last(e=>e.Key=="hurry").Level==1 && first.ExperienceHistory.Last(e=>e.Key=="nerves").Level==2 &&
            !first.Facts.Any() && !JsonSerializer.Serialize(first).Contains(Private),
            "a delivered cue earns a personal reading and one stimulus without repeating the action or saving a purpose");
        Check.That(!Can(corrected,"Recognize the messenger") && Can(corrected,"Adopt the motion") &&
            !PassageSafety.Allows(book,scene,corrected,Guess) && PassageSafety.Allows(book,scene,corrected,Cue) &&
            !PassageSafety.Allows(book,scene,corrected,Private) && !PassageSafety.Allows(book,scene,expired,Cue) &&
            !Can(expired,"Recognize the messenger") && !Can(expired,"Adopt the motion") &&
            !PassageSafety.Allows(book,book.Scenes[1],Act(first,"follow"),Private) &&
            !PassageSafety.Allows(book,book.Scenes[1],Act(first,"follow"),Guess) &&
            !PassageSafety.Allows(book,book.Scenes[1],Act(first,"follow"),Cue) &&
            PassageSafety.Allows(book,book.Scenes[2],Act(first,"finish"),Cue) &&
            !CharacterReality.Visible(book,book.Scenes[1],Act(first,"follow")).Contains(Guess) &&
            SocialDynamics.Transcript(first)?.Detail==response.Detail,
            "correction, expiry and a different viewpoint cannot expose a motive or rewrite a saved interpretation");
        var attention=new AttentionRule("mira","The courier waits.") { SpeakerId="keeper",Barrier="wall" };
        var wall=Edition(version,rules,[attention]);
        var blocked=StoryEngine.Apply(wall,StoryEngine.Start(wall),"alarm");
        var glass=Edition(version,rules,[attention with { Barrier="glass" }]);
        var silent=StoryEngine.Apply(glass,StoryEngine.Start(glass),"alarm");
        var door=Edition(version,rules,[attention with { Barrier="door",Fragments=[new(Words,"How late")] }]);
        var fragment=StoryEngine.Apply(door,StoryEngine.Start(door),"alarm");
        Check.That(SocialDynamics.Transcript(blocked)==null && !blocked.ExperienceHistory.Any(e=>e.Key=="cuff") &&
            !PassageSafety.Allows(wall,wall.Scenes[0],blocked,Cue) &&
            SocialDynamics.Transcript(silent)?.Detail?.Contains(Cue)==true &&
            SocialDynamics.Transcript(silent)?.Detail?.Contains(Words)==false &&
            SocialDynamics.Transcript(fragment)?.Detail?.Contains("How late")==true &&
            SocialDynamics.Transcript(fragment)?.Detail?.Contains(Cue)==false &&
            !fragment.ExperienceHistory.Any(e=>e.Key=="cuff") &&
            !new[]{blocked,silent,fragment}.Any(s=>s.SocialHistory.Any(h=>h.Kind=="inquiry")),
            "a named listener can see through glass, hear a fragment through a door, and receive neither through a wall");
        const string click="Two clicks come from the clasp.";
        var shout=Edition(version,WithCue("hearing",click),[attention with { Barrier="door" }],
            [new("keeper","mira","shout",Words)]);
        var loud=StoryEngine.Apply(shout,StoryEngine.Start(shout),"alarm");
        Check.That(SocialDynamics.Transcript(loud)?.Detail=="“"+Words+"”" &&
            !loud.ExperienceHistory.Any(e=>e.Key=="cuff") && !PassageSafety.Allows(shout,shout.Scenes[0],loud,click),
            "raising a voice does not amplify a separate sound");
        var bystander=Edition(version,rules,lines:[new("keeper","tess","say",Words)],senses:["sight"]);
        var watching=StoryEngine.Apply(bystander,StoryEngine.Start(bystander),"alarm");
        Check.That(SocialDynamics.Transcript(watching)?.Detail==Cue+"\n\n"+Guess &&
            !watching.CharacterMemories.Any(m=>m.CharacterId=="mira" && m.Item==Words) &&
            watching.CharacterMemories.Any(m=>m.CharacterId=="tess" && m.Item==Words),
            "an observer can notice the gesture without receiving another listener's conversation");
        var hidden=Edition(version,rules,[attention],lines:[new("keeper","tess","say",Words)]);
        var missed=StoryEngine.Apply(hidden,StoryEngine.Start(hidden),"alarm");
        var again=StoryEngine.Apply(hidden,missed,"alarm");
        Check.That(SocialDynamics.Transcript(missed)==null &&
            again.CharacterMemories.Count(m=>m.CharacterId=="tess" && m.Item==Words)==1 &&
            !again.ExperienceHistory.Any(e=>e.Key=="cuff"),
            "a privately completed exchange cannot be replayed until the viewpoint witnesses it");
        var failed=Edition(version,rules,lines:[new("keeper","tess","say","Please answer."),
            new("tess","rex","say","All is well.")]);
        var abandoned=StoryEngine.Apply(failed,StoryEngine.Start(failed),"alarm");
        Check.That(!abandoned.ExperienceHistory.Any(e=>e.Key=="cuff") &&
            !abandoned.CharacterMemories.Any(m=>m.Item=="Please answer.") && SocialDynamics.Transcript(abandoned)==null,
            "a later impossible beat rolls back the cue, the interpretation and the words");
        Check.Throws<BookValidationException>(Edition(version-1,rules).Validate,"an observation binding requires a new package");
        Check.Throws<BookValidationException>(Edition(version,rules with
            { Subtext=[rules.Subtext.Single() with { Observation="light" }] }).Validate,"the observer must own the exact clue");
        Check.Throws<BookValidationException>(Edition(version,rules with
            { Impressions=rules.Impressions.Select(i=>i.Key=="cuff" ? i with { ActionId="alarm" } : i).ToArray() }).Validate,
            "an attempted action cannot independently award a gesture");
        using var provider=new ProviderStub();
        using var client=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(client,true);
        async Task<string> Prompt(BookEdition edition,Reading reading)
        {
            var sample=new PublishedBook(edition,new(),"seal",new Dictionary<string,string>());
            _=await writer.IsPlausiblePickupAsync(sample,reading,new("parcel",null));
            return provider.LastInput.ToString();
        }
        var unseen=await Prompt(wall,blocked);
        var observed=await Prompt(book,first);
        var understood=await Prompt(book,corrected);
        Check.That(provider.Calls==3 && !unseen.Contains(Cue) && !unseen.Contains(Guess) &&
            observed.Contains(Cue) && observed.Contains("Viewpoint interpretation") && observed.Contains(Guess) &&
            understood.Contains(Cue) && !understood.Contains(Guess) &&
            !new[]{unseen,observed,understood}.Any(s=>s.Contains(Private) || s.Contains(Name)),
            "provider requests mark interpretations, drop them on correction and exclude unobserved evidence and private goals");
        await SubtextStudioAsync();
        Console.WriteLine("Passed witnessed, misread, corrected and expired conversation cues, barriers, rollback and provider disclosure.");
    }

    private static async Task SubtextStudioAsync()
    {
        const string passage="Mira waits for the ferry. The courier checks a loose cuff before every crossing.";
        const string request="Ask when the boat leaves";
        const string examine="Inspect the loose thread";
        const string hurry="Hurry to the gangway";
        const string stay="Wait for the bell";
        var source=new ImportedBook("Crossing.md",new string('b',64),1,
            [new(1,"The quay",[new("p",1,1,passage)])],[]);
        var citation=new StudioEvidence("p",passage);
        static SceneChoice Local(string title,string outcome) => new(title,outcome,"",null,null,"","") { Local=true };
        var scene=new AdaptedScene(1,1,"mira","The quay","Pier",passage,["keeper"],[],[citation],[],
            [Local(hurry,"Mira runs."),Local(stay,"Mira sits."),Local(examine,"The seam is coming apart."),
             Local(request,"Mira asks about the boat."),new("Leave the quay","Mira leaves.","",null,null,"","")])
        {
            Participants=[new("keeper",true,null,[citation]) { HearsSpeech=true,CanConverse=true }],
            World=new()
            {
                Social=new() { Conversations=[new(new("deflect","ferry",
                    [new("keeper","mira","say",Words)]) { ActionId=request },"inferred",citation)] },
                Reality=new(new()
                {
                    Subtext=[new("deflect",Private,Cue) { Observation="gesture" }],
                    Impressions=[new("gesture","mira","clue",Cue) { Interpretation=Guess,CorrectionKey="thread" },
                        new("thread","mira","clue","The thread is frayed.") { ActionId=examine }],
                    Gates=[new(hurry,new("gesture","interpreted")),new(stay,new("gesture","observed"))]
                },"inferred",citation)
            }
        };
        var draft=new StudioDraft(new("Today","Pier",["An ordinary crossing."],[],[citation]),
            [new("mira","Mira",[],"A passenger.","","",[citation]),
             new("keeper","The courier",[],"A traveller.","","",[citation])],[scene]);
        var issues=EditionCompiler.Check(draft,source,["mira"]);
        Check.That(issues.Count==0,string.Join(" ",issues));
        var package=EditionCompiler.Rehearse(draft,source,["mira"]);
        var book=package.Book;
        var temp=Directory.CreateTempSubdirectory("numa-subtext-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var library=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("passenger"),writer,menus);
            var first=await library.StartAsync(book.Id,book.Scenarios.Single().Id);
            Task<ReadingView> Act(ReadingView v,string label)=>library.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var asked=await Act(first,request);
            var restored=await library.GetAsync(asked.Id);
            var checkedThread=await Act(restored,examine);
            var early=await library.ForkAsync(checkedThread.Id,0);
            bool Available(ReadingView view,string choice)=>StoryEngine.ResolveCustom(book,view.Snapshot!.Save.State,choice)!=null;
            Check.That(book.FormatVersion==BookEdition.SubtextFormat && !Available(first,hurry) &&
                restored.Paragraphs.Contains(Cue) && restored.Paragraphs.Contains(Guess) && !restored.Paragraphs.Contains(Private) &&
                Available(restored,hurry) && !Available(restored,stay) && Available(checkedThread,stay) &&
                !Available(checkedThread,hurry) && !Available(early,hurry) && !Available(early,stay) &&
                Available(await Act(early,request),hurry) && provider.Calls==0,
                "Studio compiles a cited cue into a real reader exchange with distinct actions after correction and a clean fork");
        }
        finally { temp.Delete(true); }
    }
}
