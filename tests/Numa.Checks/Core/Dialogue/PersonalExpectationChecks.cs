using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task PersonalExpectationsAsync()
    {
        const string consider="Weigh the earlier encounters", bypass="Leave the register alone";
        const string ask="Ask for a countersignature", wait="Reserve a private session";
        const string act="Compare the two copies", trust="Send the original", close="File the receipt";
        const string later="Bring back the duplicate", exit="Go straight home";
        const string first="Inspect the velin mark", second="Read the cancellation list",
            third="Check the printer's ledger", fourth="Look up the settlement", fifth="Read the new invitation";
        string[] labels=[first,second,third,fourth,fifth];
        string[] outcomes=["The velin seal was intact.","Her name was crossed out.","Both stamps came from the same press.",
            "The payment had been returned.","The new envelope bore her name."];
        string[] meanings=["She took the seal as a promise.","She wondered whether the offer had lapsed.",
            "The old mark might have been a printer’s test.","She could put this contract behind her.",
            "She could try again on her own terms."];
        string[] effects=["supports","challenges","reconsiders","resolves","supports"];
        string[] pages=["Ina found an envelope at the door.",Opening,"An old press stood near the wall.",
            "A ledger lay open beside the window.","Another letter waited on the mat.",
            "Ina held the two copies against the light.","The clerk returned at noon."];
        var (_,draft)=PrivateFixture();
        var source=new ImportedBook("velin.md",new string('c',64),pages.Length,pages.Select((p,i)=>
            new ImportedChapter(i+1,$"Entry {i+1}",[new($"s{i+1}",i+1,i+1,p)])).ToArray(),[]);
        static SceneChoice Choose(string label,string outcome)=>new(label,outcome,"",null,null,"","");
        AdaptedScene At(int i,List<SceneChoice> choices)=>new(i,i,"ina",$"Entry {i}","Studio",pages[i-1],
            [],[],[new($"s{i}",pages[i-1])],[],choices);
        draft=draft with
        {
            Scenes=[..labels.Select((label,i)=>At(i+1,[Choose(label,outcomes[i]),Choose(bypass,"Ina walked past the register.")])),
                At(6,[Choose(ask,"Ina asked for a countersignature."),Choose(wait,"Ina reserved a private session."),
                    Choose(act,"Ina compared the two copies."),Choose(trust,"Ina sent the original."),
                    Choose(close,"Ina filed the receipt."),Choose(bypass,"Ina closed the register.")]),
                At(7,[Choose(later,"Ina brought a duplicate to the clerk."),Choose(exit,"Ina took the road home.")])],
            PrivateDecisions=null
        };
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> fields=new()
        {
            ["inner.kind"]="weighed",["inner.cue"]="two copies",["inner.thought"]="Could she trust the register?",
            ["inner.hope"]="A fresh offer might stand.",["inner.fear"]="It could be another mistake."
        };
        string[] phases=["conflicted","wary","reconsidered","hopeful","resolved"];
        for (int i=0;i<5;i++)
        {
            var key=$"inner.past{i}.";
            fields[key+"order"]=(i+1).ToString();
            fields[key+"choice"]="1";
            fields[key+"effect"]=effects[i];
            fields[key+"cue"]=outcomes[i];
            fields[key+"meaning"]=meanings[i];
            fields[$"inner.response{i}.phase"]=phases[i];
            fields[$"inner.response{i}.choice"]=(i+1).ToString();
        }
        const string conflict="She could trust the stamp. She could hardly trust a line through her name.";
        fields["inner.now.conflicted"]=conflict;
        fields["inner.now.hopeful"]="For once she wanted to send it before she could change her mind.";
        fields["inner.response0.minimum"]="2";
        var saved=await EditPrivateSceneAsync(draft,source,5,fields);
        Check.That(saved.Form.Contains("inner.past4.meaning") && saved.Form.Contains("inner.response4.phase") &&
            saved.Form.Contains("The velin seal was intact."),"the scene editor offers actual cited actions and responses");
        Check.That(saved.Book.Scenes.Count(s=>s.Interior?.Expectation?.Signals.Count==5)==1 &&
            saved.Book.Scenes.SelectMany(s=>s.Actions).Count(a=>a.AfterExpectation!=null)==5 &&
            saved.Reopened.Contains(fields["inner.past0.meaning"].ToString()),
            "the ordinary scene editor saves the history and its choices and reloads the compiled edition");
        draft=PrivateDecisionEdit.Apply(draft,5,new FormCollection(fields));
        draft=PrivateDecisionEdit.Apply(draft,6,new FormCollection(new()
        {
            ["inner.kind"]="",["inner.act"]="1",["inner.source"]="6",["inner.phase"]="conflicted",["inner.minimum"]="2"
        }));
        var package=EditionCompiler.Rehearse(draft,source,["ina"]);
        var book=package.Book;
        var published=new PublishedBook(book,package.Guide,"velin",new Dictionary<string,string>());
        Check.That(book.FormatVersion==BookEdition.ExpectationFormat,"the compiler versions the personal conditions");
        var start=PreviewNavigation.Open(published,StoryEngine.Start(book,book.Scenarios.Single().Id));
        bool Can(SavedRun run,string label)=>StoryEngine.ResolveCustom(book,run.State,label)!=null;
        async Task<SavedRun> Play(SavedRun run,params string[] steps)
        {
            foreach(var step in steps) run=await PreviewNavigation.AdvanceAsync(published,run,null,step,()=>null);
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        }
        var both=await Play(start,first,second,bypass,bypass,bypass);
        Check.That(Can(both,consider) && !Can(both,ask) && Can(both,bypass),"reflection is elective");
        Check.That(!Can(await Play(both,bypass),later),"skipping reflection does not satisfy its dependent action");
        var mixed=await Play(both,consider);
        var note=InteriorNote.For(published,mixed,6);
        var firstScene=book.FindScene(start.State.SceneId)!;
        Check.That(!StoryWriter.CanNarrate(book,firstScene,firstScene.Actions.Single(a=>a.Label==first),
            mixed.State.Turns[0],mixed.State,true),"a later memory keeps its exact source even in dynamic mode");
        Check.That(note?.Expectation is {Phase:"conflicted",Experiences.Count:2,Reflection:conflict} &&
            mixed.State.Minute==both.State.Minute && Can(mixed,ask) && !Can(mixed,wait) && !Can(mixed,trust) &&
            StoryEngine.Suggest(book,mixed.State).Any(a=>a.Label==ask) &&
            !JsonSerializer.Serialize(mixed).Contains(meanings[0]) && !JsonSerializer.Serialize(mixed).Contains(conflict),
            "a private conflict survives reload and earns a particular action");
        var changed=await Play(mixed,ask);
        Check.That(Can(changed,later) && (await Play(changed,later)).State.Turns[^1].Interior?.EarlierRevision==6,
            "a later chapter uses the same earlier reflection");
        var fork=ReaderLibrary.ForkSnapshot(changed,1);
        var hope=await Play(fork,bypass,bypass,bypass,bypass,consider);
        Check.That(Can(hope,trust) && !Can(hope,ask) && !Can(await Play(hope,trust),later) &&
            InteriorNote.For(published,hope,6)?.Expectation?.Reflection==fields["inner.now.hopeful"].ToString(),
            "fork excludes missing counterevidence and changes the meaning of the same original document");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(hope,ask),"typed request cannot bypass phase");
        var wary=await Play(start,bypass,second,bypass,bypass,bypass,consider);
        Check.That(Can(wary,wait) && !Can(wary,trust),"a different history produces a different decision");
        var revised=await Play(start,first,second,third,bypass,bypass,consider);
        Check.That(Can(revised,act) && InteriorNote.For(published,revised,6)?.Expectation?.Experiences[0] is
            {Phase:"hopeful",Status:"reconsidered"} && revised.State.Turns[0].Passage==outcomes[0],
            "reappraisal keeps the original event intact");
        var settled=await Play(start,first,second,third,fourth,bypass,consider);
        var reopened=await Play(start,first,second,third,fourth,fifth,consider);
        Check.That(Can(settled,close) && !Can(settled,act) && Can(reopened,trust) && !Can(reopened,close),
            "resolution can follow reinterpretation and new evidence can reopen the question");
        Check.That(!Can(await Play(start,bypass,bypass,third,fourth,bypass),consider) &&
            !Can(await Play(start,bypass,bypass,bypass,bypass,bypass),consider),"no retrospective event can create a missing past");
        var tampered=mixed.State with {Turns=[mixed.State.Turns[0] with { Passage="A different outcome." },..mixed.State.Turns.Skip(1)]};
        Check.That(StoryEngine.ResolveCustom(book,tampered,ask)==null && StoryEngine.ResolveCustom(book,tampered,wait)==null,
            "a stale receipt cannot be repurposed for another phase");
        var wrong=mixed.State with {Turns=[..mixed.State.Turns.Take(5),mixed.State.Turns[5] with
            { Interior=mixed.State.Turns[5].Interior! with { Owner="roy" } }]};
        Check.That(StoryEngine.ResolveCustom(book,wrong,ask)==null,"no one inherits another viewpoint's expectation");
        fields["inner.response0.minimum"]="5";
        var impossible=PrivateDecisionEdit.Apply(draft,5,new FormCollection(fields));
        Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(impossible,source,["ina"]),
            "a settled conflict cannot require five experiences when no such path can remain conflicted");
        fields["inner.response0.minimum"]="2";
        fields["inner.past1.cue"]="Unrelated material";
        var stale=PrivateDecisionEdit.Apply(draft,5,new FormCollection(fields));
        Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(stale,source,["ina"]),"changed source requires review");
        var dir=Directory.CreateTempSubdirectory("numa-expectations-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(dir.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach (var label in new[]{first,second,bypass,bypass,bypass,consider})
                view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            view=await reader.GetAsync(view.Id);
            Check.That(view.Interior?.Expectation?.Phase=="conflicted" && !JsonSerializer.Serialize(view).Contains(meanings[0]),
                "only the owning reader sees the earlier meanings");
            foreach (var label in new[]{ask,later}) view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            var journal=reader.ReviewDecisions(await reader.GetAsync(view.Id));
            var trace=journal.Trace(8).Steps;
            Check.That(journal.Search("").Single(d=>d.Interior!=null).Interior?.Expectation?.Experiences.Count==2 &&
                new[]{1,2,6,8}.All(n=>trace.Any(step=>step.Turn==n)),"the journal traces both causes and the later act");
        }
        finally { dir.Delete(true); }
        Console.WriteLine("Passed five expectation phases, skipped evidence, fork, resolution, reopening, typed choices, journal and privacy.");
    }

    internal static async Task<(BookEdition Book,string Form,string Reopened)> EditPrivateSceneAsync(
        StudioDraft draft,ImportedBook source,int index,Dictionary<string,Microsoft.Extensions.Primitives.StringValues> values)
    {
        var fields=values.ToDictionary(pair=>pair.Key,pair=>pair.Value.ToString());
        var root=Directory.CreateTempSubdirectory("numa-private-editor-");
        try
        {
            await using var host=new StudioReviewHost(root);
            var project=new StudioProject(Guid.NewGuid(),"Studio","Reader","records","1.0","Today",draft.Scenes[index].Viewpoint,
                source.FileName,source.PageCount,source.Chapters.Count,source.Chapters.Sum(c=>c.Paragraphs.Count),
                DateTimeOffset.UtcNow,Guid.NewGuid().ToString("N"));
            var folder=Directory.CreateDirectory(host.Workspace.Folder(project.Id)).FullName;
            static void Write(string file,object value)=>
                File.WriteAllBytes(file,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            Write(Path.Combine(folder,"project.json"),project);
            Write(Path.Combine(folder,"source.json"),source);
            Write(host.Workspace.DraftPath(project),draft);
            var url=$"/manuscripts/{project.Id}/edit/scene/{index}";
            var html=await host.GetAsync(url);
            var scene=draft.Scenes[index];
            fields["__RequestVerificationToken"]=System.Text.RegularExpressions.Regex.Match(html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            var cookie=string.Join("; ",host.Headers.SetCookie.Select(h=>h!.Split(';')[0]));
            fields["expected"]=project.Draft!;
            fields["title"]=scene.Title;
            fields["location"]=scene.Location;
            fields["passage"]=scene.Passage;
            foreach(var (i,option) in scene.Choices.Index())
            {
                fields[$"action{i}"]=option.Label;
                fields[$"outcome{i}"]=option.Outcome;
            }
            using var request=new FormUrlEncodedContent(fields);
            await host.SendAsync(url,302,request,cookie);
            var revised=host.Workspace.Project(project.Id);
            var edition=StoryPackage.Load(host.Workspace.BuildPath(revised));
            Check.That(revised.Build!=null && revised.Build==revised.Draft && revised.Draft!=project.Draft,
                "the private decision saves only with a successful local build");
            return (edition.Book,html,await host.GetAsync(url));
        }
        finally {root.Delete(true);}
    }
}
