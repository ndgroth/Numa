using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task PersonalAdaptationAsync()
    {
        const string skip="Pass the desk", doJob="Set the figures in the ledger", onward="Step into the corridor",
            change="Ask for another assignment", pause="Use the quiet desk", continueOld="Post the spare copy",
            newer="Keep a personal copy", finish="Walk to the station";
        const string routine="The vesper tally";
        const string firstView="She could do the sum in her sleep. She was still afraid to show it.";
        const string reason="If she copied it neatly she could get the last bus.";
        const string ownership="It was the small pleasure of making two columns balance that she wanted to keep.";
        const string objection="Being quick at it gave nobody the right to demand her evenings.";
        var strategy=SelfAssessment.Label("strategic")!;
        var resist=SelfAssessment.Label("resist")!;
        var prefer=SelfAssessment.Label("prefer")!;
        string[] labels=["Copy the vesper tally","Submit the difficult tally","Share the checking","Take a different route"];
        string[] results=["Ina checked the first column.","The supervisor crossed out the figures.",
            "A colleague took the smaller book.","Ina returned the key for the week."];
        string[] meanings=["She learnt where the totals belonged.","The red line still caught her in the throat.",
            "There was less to check alone.","She would have to find another way into the room."];
        string[] effects=["routine","strain","relief","break"];
        string[] pages=["Ina opened the small ledger.",Opening,"The second book lay beside the first.",
            "The office shut for a week.","The tally was waiting on her desk.",
            "The next tally was in her own handwriting.","The last bus was pulling up."];
        var (_,draft)=PrivateFixture();
        var source=new ImportedBook("vesper.md",new string('d',64),pages.Length,pages.Select((p,i)=>
            new ImportedChapter(i+1,$"Entry {i+1}",[new($"s{i+1}",i+1,i+1,p)])).ToArray(),[]);
        static SceneChoice Choice(string label,string text,int time=0)=>new(label,text,"",null,null,"",""){Minutes=time};
        AdaptedScene At(int i,List<SceneChoice> choices)=>new(i,i,"ina",$"Entry {i}","Studio",pages[i-1],
            [],[],[new($"s{i}",pages[i-1])],[],choices);
        draft=draft with { PrivateDecisions=null,Scenes=[
            ..labels.Select((label,i)=>At(i+1,[Choice(label,results[i]),Choice(skip,"Ina passed the desk.")])),
            At(5,[Choice(change,"Ina requested different work."),Choice(pause,"Ina moved to the quiet desk."),
                Choice(doJob,"Ina wrote the figures in the ledger.")]),
            At(6,[Choice(continueOld,"Ina posted a copy."),Choice(newer,"Ina kept a copy."),Choice(onward,"Ina stepped outside.")]),
            At(7,[Choice(continueOld,"Ina posted the second copy."),Choice(finish,"Ina went home.")])]};
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> fields=new()
        {
            ["inner.kind"]="adaptation",["inner.cue"]="waiting on her desk",["inner.thought"]="What did it mean to be good at this?",
            ["inner.hope"]="She could finish early.",["inner.fear"]="They might give her both books.",
            ["inner.arc.routine"]=routine,["inner.arc.familiar"]="2",["inner.arc.sensitive"]="1",["inner.arc.recovery"]="30",
            ["inner.arc.now.mixed"]=firstView,["inner.arc.now.practised"]="The columns were beginning to feel familiar.",
            ["inner.arc.position0.stance"]="strategic",["inner.arc.position0.meaning"]=reason,
            ["inner.arc.position1.stance"]="resist",["inner.arc.position1.meaning"]=objection,
            ["inner.arc.position2.stance"]="prefer",["inner.arc.position2.meaning"]=ownership,
            ["inner.arc.next0.choice"]="1",["inner.arc.next0.stance"]="resist",
            ["inner.arc.next1.choice"]="2",["inner.arc.next1.phase"]="mixed"
        };
        for (int i=0;i<4;i++)
        {
            var key=$"inner.arc.past{i}.";
            fields[key+"order"]=(i+1).ToString();
            fields[key+"choice"]="1";
            fields[key+"effect"]=effects[i];
            fields[key+"cue"]=results[i];
            fields[key+"meaning"]=meanings[i];
        }
        var editor=await EditPrivateSceneAsync(draft,source,4,fields);
        Check.That(editor.Form.Contains("inner.arc.position2.meaning") && editor.Reopened.Contains(reason) &&
            editor.Book.FormatVersion==BookEdition.AdaptationFormat && editor.Book.Scenes.Count(s=>s.Interior?.Adaptation!=null)==1,
            "the ordinary scene editor validates and saves the routine and distinct positions");
        var linked=PrivateDecisionEdit.Apply(draft,4,new FormCollection(fields));
        var again=new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>(fields)
        {
            ["inner.cue"]="her own handwriting",["inner.thought"]="Which part would she miss?",
            ["inner.source"]="5",["inner.act"]="1",["inner.arc.required.stance"]="strategic",
            ["inner.arc.next0.choice"]="2",["inner.arc.next0.stance"]="prefer",["inner.arc.next1.choice"]=""
        };
        linked=PrivateDecisionEdit.Apply(linked,5,new FormCollection(again));
        linked=PrivateDecisionEdit.Apply(linked,6,new FormCollection(new()
        {
            ["inner.kind"]="",["inner.act"]="1",["inner.source"]="5",["inner.arc.required.stance"]="strategic"
        }));
        PublishedBook Build(StudioDraft input)
        {
            var package=EditionCompiler.Rehearse(input,source,["ina"]);
            return new(package.Book,package.Guide,"vesper",new Dictionary<string,string>());
        }
        var published=Build(linked);
        var book=published.Book;
        var opening=PreviewNavigation.Open(published,StoryEngine.Start(book,book.Scenarios.Single().Id));
        async Task<SavedRun> Play(SavedRun run,params string[] steps)
        {
            foreach(var step in steps) run=await PreviewNavigation.AdvanceAsync(published,run,null,step,()=>null);
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        }
        bool Can(SavedRun run,string label)=>StoryEngine.ResolveCustom(book,run.State,label)!=null;
        var both=await Play(opening,labels[0],labels[1],skip,skip);
        var viewScene=book.FindScene(both.State.SceneId)!;
        var history=viewScene.Interior!.Adaptation!.History;
        AdaptationReview? Read(SavedRun run)=>history.Evaluate(book,viewScene,run.State);
        var empty=await Play(opening,skip,skip,labels[2],labels[3]);
        var only=await Play(opening,skip,labels[1],skip,skip);
        var relieved=await Play(opening,labels[0],labels[1],labels[2],skip);
        var broken=await Play(opening,labels[0],labels[1],skip,labels[3]);
        Check.That(Read(both) is {Familiar:true,Sensitive:true,Phase:"mixed",Experiences.Count:2} &&
            Read(only) is {Familiar:false,Sensitive:true,Phase:"guarded"} &&
            Read(relieved) is {Familiar:true,Sensitive:false,Phase:"practised"} &&
            Read(broken) is {Familiar:false,Sensitive:true,Phase:"interrupted"} &&
            Read(empty)==null && !Can(empty,prefer) && Can(empty,doJob),
            "practice and strain survive independently, while relief and interruption require an actual history");
        var recovered=both with {State=both.State with {Minute=both.State.Minute+30}};
        Check.That(Read(recovered) is {Familiar:true,Sensitive:false} && Read(both)!.Sensitive,
            "elapsed story time reduces strain without retroactively changing the earlier reading");
        var offered=StoryEngine.Suggest(book,both.State);
        Check.Throws<InvalidOperationException>(()=>new ChoicePage(0,1).Available(published,both,offered,null,strategy),
            "a self-assessment cannot be selected before the cited passage has been read");
        Check.That(offered.Count==4 && offered.Count(a=>a.Stance!=null)==3 && offered.Any(a=>a.Label==doJob) &&
            !Can(both,pause) && !Can(both,change),"the same mixed history permits choice and does not pick a motive");
        var chosen=await Play(both,strategy);
        var refused=await Play(both,resist);
        var enjoyed=await Play(both,prefer);
        using (var probe=new ProviderStub())
        using (var client=new HttpClient(probe))
        {
            var (writer,menus)=ProviderStub.Services(client,true);
            _=await menus.GenerateAsync(published,enjoyed.State,"What shall I do with the books?");
            Check.That(probe.Calls==0,"a private position cannot become the provider's last-choice hint");
            _=await writer.IsPlausiblePickupAsync(published,enjoyed.State,new("ledger",null));
            var input=probe.LastInput.ToString();
            Check.That(probe.Calls==1 && !new[]{reason,objection,ownership,prefer,firstView}.Any(input.Contains),
                "provider context excludes the private positions, interpretations and the chosen self-description");
        }
        Check.That(InteriorNote.For(published,chosen,5)?.Adaptation is {Position:reason,Review.Reflection:firstView} &&
            Can(chosen,pause) && !Can(chosen,change) && Can(refused,change) && Can(refused,pause) && !Can(enjoyed,change) &&
            !Can(await Play(relieved,strategy),pause) && !Can(chosen,prefer),
            "private position and experience condition distinct real decisions");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(chosen,change),"typed actions cannot claim an unchosen position");
        Check.That(chosen.State.Turns[^1].Participation==null && enjoyed.State.Turns[^1].Participation==null &&
            chosen.State.CharacterMemories.SequenceEqual(both.State.CharacterMemories) &&
            chosen.State.CharacterBeliefs.SequenceEqual(both.State.CharacterBeliefs) &&
            chosen.State.Facts.SequenceEqual(both.State.Facts) && chosen.State.Minute==both.State.Minute &&
            !JsonSerializer.Serialize(chosen).Contains(reason),"no consent, identity, public memory or story facts were inferred");
        var managed=await Play(chosen,doJob);
        var liked=await Play(enjoyed,doJob);
        var opposed=await Play(refused,doJob);
        var skipped=await Play(both,doJob);
        Check.That(new[]{managed,liked,opposed,skipped}.Select(s=>s.State.Turns[^1].Passage).Distinct().Count()==1 &&
            Can(managed,continueOld) && !Can(liked,continueOld) && !Can(opposed,continueOld) && !Can(skipped,continueOld),
            "four indistinguishable actions leave distinct private histories");
        var revised=await Play(managed,prefer);
        Check.That(Can(revised,newer) && !Can(revised,continueOld) &&
            InteriorNote.For(published,revised,7)?.Adaptation is {PreviousTurn:5,Position:ownership} &&
            InteriorNote.For(published,revised,5)?.Adaptation?.Position==reason,
            "a revised self-view replaces earlier eligibility without rewriting the earlier journal");
        var before=ReaderLibrary.ForkSnapshot(revised,6);
        Check.That(Can(await Play(before,onward),continueOld) && !Can(await Play(revised,onward),continueOld),
            "only the branch retaining the earlier position can use it later");
        var substitution=chosen.State with {Turns=[..chosen.State.Turns.Take(4),
            chosen.State.Turns[4] with {Interior=chosen.State.Turns[4].Interior! with {Stance="resist"}}]};
        Check.That(StoryEngine.ResolveCustom(book,substitution,change)==null &&
            StoryEngine.ResolveCustom(book,substitution,pause)==null,"a substituted position cannot change a choice");
        var stale=chosen.State with {Turns=[chosen.State.Turns[0] with {Passage="A different outcome."},..chosen.State.Turns.Skip(1)]};
        Check.That(StoryEngine.ResolveCustom(book,stale,pause)==null,"a changed physical outcome invalidates the dependent path");
        var reducer=new AdaptationHistory(2,2,10);
        Check.That(reducer.Apply(1,0,"strain") && !reducer.Apply(1,0,"strain") &&
            reducer.Apply(2,5,"strain") && reducer.Read(5).Phase=="mixed" &&
            reducer.Apply(3,6,"break") && reducer.Read(6) is {Sensitive:true,Familiar:false} &&
            reducer.Apply(4,7,"routine") && reducer.Read(7).Phase=="guarded" &&
            reducer.Read(15) is {Sensitive:false,Practice:1,Strain:1} && !reducer.Apply(5,4,"routine"),
            "breaks retain strain, partial recovery uses elapsed time, duplicates and backwards time contribute nothing");
        foreach (var other in new[]{"adapt","resigned","uncertain"})
        {
            var option=new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>(fields)
            {
                ["inner.arc.position2.stance"]=other,
                ["inner.arc.position2.meaning"]="It might take her a while to know what to call that feeling."
            };
            var variant=Build(PrivateDecisionEdit.Apply(draft,4,new FormCollection(option)));
            var run=PreviewNavigation.Open(variant,StoryEngine.Start(variant.Book,variant.Book.Scenarios.Single().Id));
            foreach (var action in new[]{labels[0],labels[1],skip,skip,SelfAssessment.Label(other)!})
                run=await PreviewNavigation.AdvanceAsync(variant,run,null,action,()=>null);
            Check.That(run.State.Turns[^1].Interior?.Stance==other && run.State.Turns[^1].Participation==null &&
                StoryEngine.ResolveCustom(variant.Book,run.State,prefer)==null,"other stances remain distinct from preference");
        }
        fields["inner.arc.past1.cue"]="Nothing in this chapter";
        Check.Throws<BookValidationException>(()=>Build(PrivateDecisionEdit.Apply(linked,4,new FormCollection(fields))),
            "a new history needs exact source evidence");
        fields["inner.arc.past1.cue"]=results[1];
        fields["inner.arc.next1.phase"]="unseen";
        Check.Throws<BookValidationException>(()=>Build(PrivateDecisionEdit.Apply(linked,4,new FormCollection(fields))),
            "an unobserved experience can never enable a response");
        var dir=Directory.CreateTempSubdirectory("numa-self-view-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(dir.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            async Task Take(string label)=>view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            foreach (var label in new[]{labels[0],labels[1],skip,skip}) await Take(label);
            view=await reader.GetAsync(view.Id);
            Check.That(view.Routine?.Review.Reflection==firstView && !JsonSerializer.Serialize(view).Contains(firstView),
                "the reader privately sees the experienced context before deciding");
            await Take(strategy);
            await Take(doJob);
            Check.That(view.Routine?.PreviousTurn==5,"the next visit offers a chance to reconsider");
            await Take(prefer);
            view=await reader.GetAsync(view.Id);
            Check.That(view.Interior?.Adaptation?.Position==ownership && !JsonSerializer.Serialize(view).Contains(ownership),
                "self-assessment remains private after a reload");
            await Take(newer);
            var journal=reader.ReviewDecisions(await reader.GetAsync(view.Id));
            var trace=journal.Trace(8).Steps;
            Check.That(new[]{1,2,5,7,8}.All(n=>trace.Any(step=>step.Turn==n)),
                "the journal connects earlier evidence, reassessment and the actual later choice");
        }
        finally {dir.Delete(true);}
        Console.WriteLine("Passed personal adaptation, mixed experience, strategy, refusal, preference, changed self-view, recovery, journal and fork.");
    }
}
