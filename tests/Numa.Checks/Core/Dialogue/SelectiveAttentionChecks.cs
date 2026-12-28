using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task SelectiveAttentionAsync()
    {
        const string page="Roy moved the velin wheel. Two quick clicks came from the frame.";
        const string cue="Two quick clicks";
        const string first="For a second she wanted to hear the little interval again.";
        const string changed="She knew that interval. She was waiting for the answering click.";
        const string stay="She counted under her breath. There was time for a third.";
        const string away="She let the rhythm go and thought of the train.";
        const string hidden="She kept her face still, rehearsing the sound in silence.";
        const string linger="Stay with the detail", redirect="Turn my attention elsewhere", conceal="Keep my interest to myself";
        const string wait="Wait for a third click", measure="Measure the interval", timetable="Read the departure board",
            fold="Fold the tuning card", onward="Return to the studio";
        var (source,original)=PrivateFixture();
        source=source with {Chapters=source.Chapters.Select(c=>c.Number==3 ?
            c with {Paragraphs=[new("s3",3,3,page)]} : c).ToArray()};
        var evidence=new StudioEvidence("s3",page);
        static SceneChoice Choice(string label,string outcome)=>new(label,outcome,"",null,null,"","");
        var scene=new AdaptedScene(3,3,"ina","The signal","Office",page,["roy"],[],[evidence],[],
            [Choice(wait,"Ina waited for the third click."),Choice(measure,"Ina measured the interval."),
                Choice(timetable,"Ina read the departure board."),Choice(fold,"Ina folded the card."),Choice(onward,"Ina went back.")])
            {Participants=[new("roy",true,null,[evidence])]};
        var draft=original with {PrivateDecisions=null,Scenes=[original.Scenes[0],original.Scenes[1],scene,original.Scenes[3]]};
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> fields=new()
        {
            ["inner.kind"]="attention",["inner.cue"]=cue,["inner.thought"]=first,
            ["inner.hope"]="An answer from the wheel.",["inner.fear"]="The prospect of being seen waiting.",
            ["inner.focus.sense"]="hearing",["inner.focus.person"]="roy",["inner.focus.weather"]="rain",
            ["inner.focus.linger"]=stay,["inner.focus.redirect"]=away,["inner.focus.conceal"]=hidden,
            ["inner.focus.scene"]="2",["inner.focus.choice"]="1",["inner.focus.cue"]="lifted the tuning card",
            ["inner.focus.changed"]=changed,["inner.focus.within"]="1",
            ["inner.focus0.choice"]="1",["inner.focus0.path"]="linger",["inner.focus0.memory"]="recalled",
            ["inner.focus1.choice"]="2",["inner.focus1.path"]="linger",["inner.focus1.memory"]="fresh",
            ["inner.focus2.choice"]="3",["inner.focus2.path"]="redirect",
            ["inner.focus3.choice"]="4",["inner.focus3.path"]="conceal"
        };
        var editor=await EditPrivateSceneAsync(draft,source,2,fields);
        Check.That(editor.Form.Contains("inner.focus.linger") && editor.Reopened.Contains(away) &&
            editor.Book.Scenes.Count(s=>s.Interior?.Attention?.Memory?.Changed==changed)==1 &&
            editor.Book.Scenes.SelectMany(s=>s.Actions).Count(a=>a.AfterAttention!=null)==4,
            "the Studio form round-trips the sensory detail, alternate history and four consequences");
        var linked=PrivateDecisionEdit.Apply(draft,2,new FormCollection(fields));
        linked=PrivateDecisionEdit.Apply(linked,3,new FormCollection(new()
        {
            ["inner.kind"]="",["inner.act"]="1",["inner.source"]="3",["inner.focus.required"]="linger",
            ["inner.focus.history"]="recalled"
        }));
        PublishedBook Build(StudioDraft input)
        {
            var package=EditionCompiler.Rehearse(input,source,["ina"]);
            return new(package.Book,package.Guide,"velin",new Dictionary<string,string>());
        }
        var published=Build(linked);
        var book=published.Book;
        Check.That(book.FormatVersion==BookEdition.AttentionFormat,"an attention path selects format 55");
        static SavedRun OpenBook(PublishedBook title)=>PreviewNavigation.Open(title,
            StoryEngine.Start(title.Book,title.Book.Scenarios.Single().Id));
        static async Task<SavedRun> Play(PublishedBook title,SavedRun run,params string[] steps)
        {
            foreach(var step in steps) run=await PreviewNavigation.AdvanceAsync(title,run,null,step,()=>null);
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        }
        bool Can(SavedRun run,string label)=>StoryEngine.ResolveCustom(book,run.State,label)!=null;
        var start=OpenBook(published);
        var recalled=await Play(published,start,Attend,Gesture,Leave);
        var fresh=await Play(published,start,Attend,Leave);
        var expired=await Play(published,start,Attend,Gesture,Stay,Leave);
        var target=published.Scene(recalled.State.SceneId);
        AttentionImpression? Preview(SavedRun save)=>target.Interior!.PreviewAttention(book,target,save.State);
        var prior=JsonSerializer.Serialize(recalled);
        Check.That(Preview(recalled) is {Meaning:changed,EarlierTurn:2} && Preview(fresh) is {Meaning:first,EarlierTurn:null} &&
            Preview(expired)?.Meaning==first && JsonSerializer.Serialize(recalled)==prior,
            "the initial pull reflects the actual cue and its timing without creating a turn");
        var menu=StoryEngine.Suggest(book,recalled.State);
        var attentionChoice=menu.First(a=>a.IsInterior);
        Check.Throws<InvalidOperationException>(()=>new ChoicePage(0,1).Available(published,recalled,menu,null,attentionChoice.Label),
            "a typed response cannot anticipate the detail on the last page");
        Check.That(new ChoicePage(0,1).Available(published,recalled,menu,null,null).All(a=>!a.IsInterior),
            "attention choices wait for the full current passage");
        Check.That(menu.Count<=4 && menu.Any(a=>a.To!=null) && menu.Count(a=>a.IsInterior)==3 &&
            !Can(recalled,wait) && !Can(recalled,measure),"a way onward and three attention paths share the normal menu");
        var stayed=await Play(published,recalled,linger);
        var switched=await Play(published,recalled,redirect);
        var kept=await Play(published,recalled,conceal);
        var newSound=await Play(published,fresh,linger);
        Check.That(Can(stayed,wait) && !Can(stayed,measure) && !Can(stayed,fold) && Can(newSound,measure) && !Can(newSound,wait) &&
            Can(switched,timetable) && !Can(switched,wait) && Can(kept,fold) && !Can(kept,timetable),
            "three private responses and a different history give four different physical choices");
        Check.That(!Can(stayed,redirect) && kept.State.Minute==recalled.State.Minute &&
            kept.State.CharacterMemories.SequenceEqual(recalled.State.CharacterMemories) &&
            kept.State.CharacterBeliefs.SequenceEqual(recalled.State.CharacterBeliefs) &&
            InteriorNote.For(published,kept,4) is {Thought:changed,ResponseToDetail:hidden} &&
            !JsonSerializer.Serialize(kept).Contains(hidden),"concealment gives no bystander a motive or new observation");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(published,switched,wait),
            "custom action cannot undo an exclusive earlier response");
        var visible=await Play(published,stayed,wait);
        var passed=await Play(published,recalled,onward);
        Check.That(Can(visible,Collect) && !Can(passed,Collect) && !Can(await Play(published,kept,fold),Collect) &&
            !Can(await Play(published,newSound,measure),Collect),"only one path earns the later decision");
        var fork=ReaderLibrary.ForkSnapshot(visible,3);
        Check.That(Can(fork,redirect) && !Can(fork,wait),"a fork before attention lacks its consequence");
        var rain=recalled.State with {Environment=new("Rain","Rain covered the clicks.","Rain began.",null,null,3){Kind="rain"}};
        Check.That(StoryEngine.ResolveCustom(book,rain,linger)==null &&
            target.Interior!.PreviewAttention(book,target,rain)==null,"masking weather removes both the cue and response");
        var changedReceipt=stayed.State with {Turns=[..stayed.State.Turns.Take(3),stayed.State.Turns[3] with
            {Interior=stayed.State.Turns[3].Interior! with {AttentionPath="redirect"}}]};
        Check.That(StoryEngine.ResolveCustom(book,changedReceipt,timetable)==null &&
            StoryEngine.ResolveCustom(book,changedReceipt,wait)==null,"changing only the response receipt cannot change the path");
        var obscured=scene with {World=new() {Social=new()
            {Attention=[new(new("ina",cue){SpeakerId="roy",Barrier="glass"},"source",new("s3",cue))]}}};
        var deaf=Build(linked with {Scenes=[linked.Scenes[0],linked.Scenes[1],obscured,linked.Scenes[3]]});
        var behind=await Play(deaf,OpenBook(deaf),Attend,Gesture,Leave);
        Check.That(StoryEngine.ResolveCustom(deaf.Book,behind.State,linger)==null,"recognition does not carry sound through glass");
        fields["inner.focus.conceal"]="";
        Check.Throws<BookValidationException>(()=>Build(PrivateDecisionEdit.Apply(draft,2,new FormCollection(fields))),
            "a concealed outcome needs a matching response");
        fields["inner.focus.conceal"]=hidden;
        fields["inner.focus.cue"]="invented signal";
        Check.Throws<BookValidationException>(()=>Build(PrivateDecisionEdit.Apply(draft,2,new FormCollection(fields))),
            "a changed citation cannot support recall");
        var dir=Directory.CreateTempSubdirectory("numa-selective-attention-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(dir.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            async Task Choose(string label)=>view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            foreach (var label in new[]{Attend,Gesture,Leave}) await Choose(label);
            view=await reader.GetAsync(view.Id);
            Check.That(view.FirstImpression is {Meaning:changed,EarlierTurn:2} && !JsonSerializer.Serialize(view).Contains(changed),
                "reading the current passage shows the private impression without exporting it");
            await Choose(linger);
            view=await reader.GetAsync(view.Id);
            Check.That(view.FirstImpression==null && view.Interior is {ResponseToDetail:stay,EarlierTurn:2},
                "the selected private detail replaces the preview after reload");
            await Choose(wait);
            await Choose(Collect);
            var journal=reader.ReviewDecisions(await reader.GetAsync(view.Id));
            var trace=journal.Trace(6).Steps;
            Check.That(new[]{2,4,6}.All(n=>trace.Any(step=>step.Turn==n)),"the journal traces the real earlier choice, response and further act");
        }
        finally {dir.Delete(true);}
        Console.WriteLine("Passed selective attention, changed meanings, three responses, obscured senses, timing, private journal and forks.");
    }
}
