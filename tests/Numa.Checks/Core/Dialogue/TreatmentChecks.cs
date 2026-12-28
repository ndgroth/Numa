using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    private const string Detail="The walls took the edge off the note. She could still feel the quiet underneath it.";
    private const string Version="The note lost its edge against the walls. Underneath it she could still feel the quiet.";
    private const string Unsent="This private note must stay in the editorial file.";
    private static LiteraryTreatment SampleTreatment()=>new("sensory",2,"the closed booth",Detail)
        { Preserve="the quiet", MaximumWords=32, AllowRephrasing=true };

    private sealed class WordingProvider(AiCreditAccess? credit=null):IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls { get; private set; }
        public string? Refuse { get; set; }
        public Task<bool> ExpansionReadyAsync(CancellationToken token=default)=>Task.FromResult(true);
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default)=>Task.FromResult<JsonElement?>(null);
        public Task<JsonElement?> AskTreatmentAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            Check.That(credit==null || credit.Current is { ReadingId:not null,ReadingLimitCents:68,MaximumCents:32 },
                "both wording calls must have the same reading and turn budget");
            return AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
        }
        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            Calls++;
            string data=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!data.Contains(Unsent) && !data.Contains(Later) && data.Contains("cadence") &&
                data.Contains("the quiet") && maxTokens<=480 && !data.Contains("choice.") && !data.Contains("earlierOrder"),
                "only local wording, constraints and voice measurements leave the service");
            if (task==StoryTask.Prose)
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { paragraph=Refuse=="anchor" ?
                    "The sound was lost in the heavy curtains and she turned away." : Version }));
            var votes=schema.GetProperty("required").EnumerateArray()
                .ToDictionary(k=>k.GetString()!,k=>k.GetString()!=Refuse);
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(votes));
        }
    }

    internal static async Task TreatmentsAsync()
    {
        var (source,draft)=Fixture();
        var scene=draft.Scenes[0];
        var option=SampleTreatment();
        var approved=TreatmentReview.Bind(draft,source,scene,Anchor,option,Unsent,null,null);
        draft=TreatmentReview.Change(draft,scene,option.Kind,option.Level,approved);
        var alternate=option with {Kind="emotion",Level=1,Paragraph="It was the quiet that made her hesitate.",AllowRephrasing=false};
        draft=TreatmentReview.Change(draft,scene,alternate.Kind,alternate.Level,
            TreatmentReview.Bind(draft,source,scene,Anchor,alternate,null,null,null));
        var later=draft.Scenes[1];
        var memory=new LiteraryTreatment("memory",1,"the studio log","She remembered how she had called off the recording herself.");
        draft=TreatmentReview.Change(draft,later,memory.Kind,memory.Level,TreatmentReview.Bind(draft,source,later,Log,
            memory,null,scene.Order,scene.Choices.FindIndex(c=>c.Label==Withdraw)));
        var after=new LiteraryTreatment("aftermath",1,"Ina went home.","The room seemed very quiet without the sound of the recorder.");
        draft=TreatmentReview.Change(draft,scene,after.Kind,after.Level,TreatmentReview.Bind(draft,source,scene,Anchor,
            after,null,null,null,scene.Choices.FindIndex(c=>c.Label==Leave)));
        var book=EditionCompiler.Rehearse(draft,source,["ina"]).Book;
        Check.That(book.HasTreatments && book.FormatVersion==51 && !JsonSerializer.Serialize(book).Contains(Unsent),
            "publish approved words but keep intent private");
        var old=JsonSerializer.SerializeToNode(book,JsonSerializerOptions.Web)!;
        old["formatVersion"]=50;
        Check.Throws<BookValidationException>(()=>old.Deserialize<BookEdition>(JsonSerializerOptions.Web)!.Validate(),
            "format 50 cannot silently read optional paragraphs");
        var invalid=draft with { Scenes=[scene with {Passage=scene.Passage+" Rain fell."},later] };
        Check.Throws<InvalidDataException>(()=>EditionCompiler.Rehearse(invalid,source,["ina"]),"changed paragraph needs approval");
        Check.Throws<InvalidDataException>(()=>TreatmentReview.Bind(draft,source,scene,Anchor,option with {Cue="elsewhere"},null,null,null),
            "reject a cue from outside the scene");
        var writer=new WordingProvider();
        var critic=new WordingProvider();
        Check.That(await TreatmentWriting.ProposeAsync(writer,critic,scene.Passage,option,default)==Version &&
            writer.Calls==1 && critic.Calls==1,"independent review accepts a faithful alternative");
        writer.Refuse="anchor";
        Check.That(await TreatmentWriting.ProposeAsync(writer,critic,scene.Passage,option,default)==null &&
            critic.Calls==1,"a missing protected phrase prevents a second call");
        writer.Refuse=null;
        critic.Refuse="speakerAndViewpoint";
        Check.That(await TreatmentWriting.ProposeAsync(writer,critic,scene.Passage,option,default)==null,
            "a rejected viewpoint cannot reach the reader");
        await TestTreatmentsPage(draft,source);
        await TestTreatmentReader(book);
        Console.WriteLine("Passed treatment comparison, source review, alternatives, per-kind levels, conditional passages, provider review, replay, fork and offline decisions.");
    }

    private static async Task TestTreatmentsPage(StudioDraft draft,ImportedBook source)
    {
        var root=Directory.CreateTempSubdirectory("numa-treatment-workspace-");
        try
        {
            await using var host=new StudioReviewHost(root);
            var project=new StudioProject(Guid.NewGuid(),"Studio","Reader","duet","1.0","Today","ina",
                "duet.md",1,2,2,DateTimeOffset.UtcNow,Guid.NewGuid().ToString("N"));
            var folder=Directory.CreateDirectory(host.Workspace.Folder(project.Id)).FullName;
            void Write(string file,object value)=>File.WriteAllBytes(file,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            Write(Path.Combine(folder,"project.json"),project);
            Write(Path.Combine(folder,"source.json"),source);
            Write(host.Workspace.DraftPath(project),draft);
            var url=$"/manuscripts/{project.Id}/treatments/0";
            var html=await host.GetAsync(url+"?select=0");
            Check.That(html.Contains(Detail) && html.Contains("Compare treatments") && html.Contains(Unsent),
                "editor sees the approved text and its private purpose");
            var token=Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            var cookie=string.Join("; ",host.Headers.SetCookie.Select(h=>h!.Split(';')[0]));
            using var request=new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["__RequestVerificationToken"]=token,["expected"]=project.Draft!,["Kind"]="sensory",["Level"]="2",
                ["Citation"]="0",["Cue"]="the closed booth",["Paragraph"]=Version,["Preserve"]="the quiet",["Words"]="32",
                ["operation"]="compare"
            });
            var compared=WebUtility.HtmlDecode(await host.SendAsync(url,200,request,cookie));
            Check.That(compared.Contains("<mark>"+Version+"</mark>") && compared.Contains(Detail) &&
                host.Workspace.Project(project.Id).Draft==project.Draft,"side by side comparison cannot publish or change the source");
            async Task Apply(string action,int expected)
            {
                var latest=host.Workspace.Project(project.Id);
                using var change=new FormUrlEncodedContent(new Dictionary<string,string>
                {
                    ["__RequestVerificationToken"]=token,["expected"]=latest.Draft!,["Kind"]="sensory",["Level"]="2",
                    ["Citation"]="0",["Cue"]="the closed booth",["Paragraph"]=Version,["Preserve"]="the quiet",["Words"]="32",
                    ["operation"]=action,["Reviewed"]="true"
                });
                await host.SendAsync(url,302,change,cookie);
                var revised=host.Workspace.Project(project.Id);
                var edition=StoryPackage.Load(host.Workspace.BuildPath(revised));
                Check.That(revised.Build!=null && revised.Build==revised.Draft && revised.Draft!=latest.Draft &&
                    edition.Book.Scenes.Sum(s=>s.Treatments?.Count ?? 0)==expected,
                    "the validated Studio build contains only reviewed paragraphs");
            }
            await Apply("approve",4);
            await Apply("withdraw",3);
        }
        finally {root.Delete(true);}
    }

    private static async Task TestTreatmentReader(BookEdition book)
    {
        var root=Directory.CreateTempSubdirectory("numa-treatment-reader-");
        try
        {
            var library=await SocialDynamicsChecks.CouncilCatalogAsync(root.FullName,book);
            var store=new MemoryStore();
            var identity=await store.BookOwnerAsync("wording",book.Id);
            var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
            var fake=new WordingProvider(credit);
            var reader=new ReaderLibrary(library,store,identity,new(fake),new(fake,credit),credit);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            var choices=view.Treatments!;
            Check.That(choices.Options.Count==2 && choices.Select(0,null)==null &&
                choices.Select(1,null)?.Kind=="emotion" && choices.Select(2,null)?.Kind=="sensory" &&
                choices.Select(2,new Dictionary<string,int>{{"sensory",0}})?.Kind=="emotion" &&
                choices.Read(choices.Select(2,null)!).Contains(Detail),"levels, caps and original are independent");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.RephraseAsync(view.Id,view.Revision,"sensory",2),
                "an authored reading cannot spend");
            var enabled=await reader.SetGenerationAsync(view.Id,view.Revision,new(GenerationMode.FullyDynamic,32,68));
            var changed=await reader.RephraseAsync(view.Id,enabled.Revision,"sensory",2);
            var replay=await reader.RephraseAsync(view.Id,enabled.Revision,"sensory",2);
            Check.That(fake.Calls==2 && changed.Revision==replay.Revision &&
                (await reader.GetAsync(view.Id)).Treatments?.Options[0].Rephrased==Version &&
                changed.History.SequenceEqual(view.History) && changed.Minute==view.Minute &&
                changed.Paragraphs.SequenceEqual(view.Paragraphs) && changed.Choices.Select(c=>c.Id).SequenceEqual(view.Choices.Select(c=>c.Id)) &&
                !ReaderLibrary.Export((await store.GetAsync("wording",view.Id)).Save).Contains(Version),
                "the optional wording stays off the story and replays without a second charge");
            var fork=await reader.ForkAsync(view.Id,0);
            Check.That(fork.Treatments!.Options.All(o=>o.Rephrased==null),"a fork drops paid wording");
            async Task<ReadingView> Act(ReadingView v,string label)=>await reader.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var skipped=await Act(fork,Leave);
            var withdrawn=await Act(await Act(await Act(changed,Accept),Withdraw),Leave);
            Check.That(skipped.Treatments?.Options.Single().Kind=="aftermath" &&
                withdrawn.Treatments?.Options.Count==2 && withdrawn.Treatments.Options.Any(o=>o.Kind=="memory") &&
                (await reader.GetAsync(withdrawn.Id)).Treatments?.Options.Any(o=>o.Kind=="memory")==true,
                "only a witnessed decision can enable the later treatment");
        }
        finally {root.Delete(true);}
    }
}
