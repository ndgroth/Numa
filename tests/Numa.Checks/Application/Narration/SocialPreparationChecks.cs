using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SocialPreparationChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-social-preparation-");
        try { await CheckAsync(temp.FullName); }
        finally { temp.Delete(true); }
    }

    private static async Task CheckAsync(string directory)
    {
        const string first = "Ana asked Noor to wait. Noor answered Ana in short sentences.";
        const string second = "Noor called to Ana at the door.";
        const string hidden = "The next day the reserve fund went missing.";
        var source = new ImportedBook("room.pdf",new string('a',64),2,
            [new(1,"The wait",[new("p1",1,1,first + " " + hidden)]),new(2,"The return",[new("p2",2,2,second)])],[]);
        CastProfile Person(string id,string name) => new(id,name,[],"A visitor to the hall.","",hidden,[new("p1",first)]);
        AdaptedScene Scene(int chapter,string line) => new(chapter,chapter,"ana","The interview","The hall",line,["noor"],[],
            [new("p"+chapter,line)],[],[new("Continue","Time passes.","",null,null,"","")]);
        var draft = new StudioDraft(new("1911","The hall",["Stay in period."],[],[new("p1",first)]),
            [Person("ana","Ana"),Person("noor","Noor")],[Scene(1,first),Scene(2,second)]);
        var cache = Path.Combine(directory,"cache");
        var provider = new SocialProvider();
        var prepared = await SocialPreparation.EnrichAsync(draft,source,provider,cache);
        var replay = await SocialPreparation.EnrichAsync(draft,source,new Offline(),cache);
        Check.That(provider.Composed==2 && provider.Reviewed==2 && replay.Scenes[0].Choices.Count==2 &&
            prepared.Scenes[1].SocialNotes is {Count:0} && prepared.Scenes[1].Choices.Count==1,
            "approved social proposals and quiet scenes both survive an offline import retry");
        var edition = Path.Combine(directory,"edition");
        EditionCompiler.Write(edition,"meeting","1.0","The wait","A Writer",prepared,source,["ana"]);
        var book = new BookCatalog(edition).Current("meeting");
        var initial = book.StartReading("as-ana");
        var scene = book.Scene(initial.SceneId);
        Check.That(scene.ViewpointTraits.Contains("Ana hopes Noor will wait.") &&
            scene.People.Single() is {CanConverse:true, HearsSpeech:true, ObservesActions:false, SpeechCue:"Short sentences."} &&
            book.Book.Characters.Single(c=>c.Id=="ana").PublicDescription?.Contains("hopes") != true, "the motivation stays in viewpoint and audible speech belongs to the addressee");
        var action = StoryEngine.Available(book.Book,initial).Single(a=>a.EmotionalEffect!=null);
        var step = StoryEngine.Apply(book.Book,initial,action.Id);
        Check.That(step.SceneId==initial.SceneId && step.Minute==initial.Minute && !StoryEngine.Available(book.Book,step).Any(a=>a.Id==action.Id),
            "the optional social encounter stays in place and cannot be farmed");
        var memory = step.CharacterMemories.Single(m=>m.Kind=="emotional-encounter");
        Check.That(memory.CharacterId=="noor" && memory.SubjectId=="ana" && memory.Emotion=="relieved" &&
            step.Facts.Any(f=>book.Book.Facts.Any(def=>def.Id==f && def.Relationship?.From=="ana")),
            "the observed request changes the recipient's memory and the actor's directed stance");
        var onward=scene.Actions.Single(a=>a.Label=="Continue");
        var alternative=StoryEngine.Apply(book.Book,initial,onward.Id);
        var later=StoryEngine.Apply(book.Book,JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(step))!,onward.Id);
        Check.That(StoryEngine.Available(book.Book,later).Any(a=>a.Label=="Ask Noor if she can stay") &&
            !StoryEngine.Available(book.Book,alternative).Any(a=>a.Label=="Ask Noor if she can stay"),
            "only the reading that took the social action sees its reunion after a save round-trip");
        await Check.ThrowsAsync<InvalidDataException>(()=>SocialPreparation.EnrichAsync(draft,source,new Offline(),Path.Combine(directory,"empty")),
            "an unavailable preparation is distinct from a reviewed quiet scene");
        var partial = await SocialPreparation.EnrichAsync(draft,source,new SocialProvider(reject:true),Path.Combine(directory,"partial"));
        Check.That(partial.Scenes[0].SocialNotes is {Count:1} && partial.Scenes[0].Participants.Count==0 &&
            partial.Scenes[0].Choices.All(c=>c.EmotionalReaction==null),
            "individually verified notes survive a rejected encounter while unsupported witnesses and reactions stay out");
        foreach (bool complete in new[]{true,false})
        {
            var broken = new IncompleteProvider(complete);
            var result = await SocialPreparation.EnrichAsync(draft,source,broken,Path.Combine(directory,$"incomplete-{complete}"));
            Check.That(broken.CompletionCalls==1 && broken.Reviews==2 &&
                result.Scenes[0].SocialNotes is {Count:1} && result.Scenes[0].Participants.Count==1 &&
                result.Scenes[0].Choices.Any(c=>c.EmotionalReaction!=null)==complete,
                "incomplete optional entries retain approved siblings and only a fully completed encounter is compiled");
        }
        await CheckSameChapterAsync(directory,draft);
        await CheckReunionAsync(directory,draft,source);
        Console.WriteLine("Passed social generation, scoped knowledge, witnessed choices and later behavior.");
    }

    private static async Task CheckReunionAsync(string directory,StudioDraft draft,ImportedBook source)
    {
        var saved = draft with { Scenes=draft.Scenes.Select(s=>s with {SocialNotes=[]}).ToList() };
        var model = new ReunionProvider();
        string cache=Path.Combine(directory,"later-meetings");
        var upgraded=await SocialPreparation.PrepareReunionsAsync(saved,source,model,cache);
        var reloaded=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(upgraded))!;
        var resumed=await SocialPreparation.PrepareReunionsAsync(reloaded,source,new Offline(),cache);
        var cached=await SocialPreparation.PrepareReunionsAsync(saved,source,new Offline(),cache);
        Check.That(model.Calls==2 && resumed.ReunionsPrepared && cached.Scenes[0].Choices.Count==2,
            "a saved draft gains one separately verified optional encounter, with no repeat request on resume");
        string path=Path.Combine(directory,"reunion-upgrade");
        EditionCompiler.Write(path,"the-visitors","1.0","The wait","A Writer",resumed,source,["ana"]);
        var published=new BookCatalog(path).Current("the-visitors");
        var start=published.StartReading("as-ana");
        var first=published.Scene(start.SceneId);
        var take=first.Actions.Single(c=>c.EmotionalEffect!=null);
        var chosen=StoryEngine.Apply(published.Book,start,take.Id);
        var forward=first.Actions.Single(c=>c.Label=="Continue");
        var reunion=StoryEngine.Apply(published.Book,JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(chosen))!,forward.Id);
        var skipped=StoryEngine.Apply(published.Book,start,forward.Id);
        Check.That(StoryEngine.Available(published.Book,reunion).Any(c=>c.IsEmotionalFollowup) &&
            StoryEngine.Available(published.Book,skipped).All(c=>!c.IsEmotionalFollowup),
            "the later social choice is earned only by the reader who tried the prepared alternative");
        var reviser=new ReunionProvider(revise:true);
        var repaired=await SocialPreparation.PrepareReunionsAsync(saved,source,reviser,Path.Combine(directory,"reunion-repair"));
        Check.That(reviser.Calls==4 && repaired.Scenes[0].Choices[^1].Outcome=="Ana thanked Noor for waiting.",
            "an unrecorded object transfer gets one independently verified verbal alternative");
        foreach (bool safe in new[]{true,false})
        {
            var split=new ReunionProvider(revise:true,approveContact:safe);
            var verified=await SocialPreparation.PrepareReunionsAsync(saved with {ReunionsPrepared=true},source,split,Path.Combine(directory,$"split-{safe}"));
            var effect=verified.Scenes[0].Choices.Select(c=>c.EmotionalReaction?.Effect).OfType<EmotionalEffect>().SingleOrDefault();
            Check.That(split.Calls==5 && (effect!=null)==safe,"an unsafe immediate contact never enters the edition");
            if (effect is null) continue;
            Check.That(effect.IsValid && effect.FollowupLabel=="" && !(effect with {FollowupLabel="Say what happened"}).IsValid &&
                !(effect with {FollowupPassage="Tell her."}).IsValid && !(effect with {FollowupAliases=["talk"]}).IsValid,
                "a behavior-only effect has no partial action or aliases");
            var editionDirectory=Path.Combine(directory,"visible-reunion");
            EditionCompiler.Write(editionDirectory,"the-visit","1.0","The wait","A Writer",verified,source,["ana"]);
            var book=new BookCatalog(editionDirectory).Current("the-visit");
            var initial=book.StartReading("as-ana");
            var scene=book.Scene(initial.SceneId);
            var selected=StoryEngine.Apply(book.Book,initial,scene.Actions.Single(a=>a.EmotionalEffect!=null).Id);
            var onward=scene.Actions.Single(a=>a.Label=="Continue").Id;
            var later=StoryEngine.Apply(book.Book,JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(selected))!,onward);
            var bypassed=StoryEngine.Apply(book.Book,initial,onward);
            var meeting=book.Scene(later.SceneId);
            Check.That(EmotionalContinuity.ObservableBehavior(book.Book,meeting,later).Single()==effect.LaterBehavior &&
                !EmotionalContinuity.ObservableBehavior(book.Book,meeting,bypassed).Any() &&
                StoryEngine.Available(book.Book,later).All(a=>a.Label.Length>0 && !a.IsEmotionalFollowup),
                "approved behavior appears only after the actual contact; an unsupported offscreen follow-up is never offered");
        }
    }

    private sealed class ReunionProvider(bool revise=false, bool? approveContact=null) : IStoryProvider
    {
        public int Calls;
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!data.Contains("at the door") && !data.Contains("reserve fund"),
                "reunion composition and review use only the earlier source moment");
            if(prompt.Contains("NUMA_REUNION_COMPONENTS"))
            {
                Check.That(data.Contains("offscreen answer") && task==StoryTask.Reasoning,
                    "the component reviewer receives the actual finding and revised proposal");
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {
                    contactAndMemory=approveContact!.Value,laterBehavior=true,followup=false }));
            }
            bool review=prompt.Contains("NUMA_REUNION_REVIEW");
            string reply=review
                ? (revise && Calls==2 ? """{"accept":false,"reason":"The outcome transfers an untracked letter."}""" : """{"accept":true,"reason":""}""")
                : """{"action":{"citation":"q1","label":"Thank Noor for waiting","outcome":"Ana thanked Noor for waiting.","emotion":"relieved","memory":"Ana thanked her for waiting.","laterBehavior":"Noor nodded a greeting.","followupLabel":"Ask Noor if she can stay","followupPassage":"Noor gave her answer without hesitation."}}""";
            if (revise && Calls==1) reply=reply.Replace("Ana thanked Noor for waiting.","Ana handed Noor a letter.");
            if (approveContact!=null && Calls==3)
                reply=reply.Replace("Ask Noor if she can stay","Ask Noor what she discovered")
                    .Replace("Noor gave her answer without hesitation.","Noor told Ana what she had found while Ana was away.");
            if (approveContact!=null && Calls==4)
                reply="""{"accept":false,"reason":"The follow-up presumes an offscreen answer."}""";
            if (revise && Calls==3) Check.That(data.Contains("untracked letter") && data.Contains("verbal reply"),
                "recomposition receives the review finding and a narrower action scope");
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>(reply));
        }
    }

    private static async Task CheckSameChapterAsync(string directory,StudioDraft draft)
    {
        const string earlier = "Ana was alone under the clock.";
        const string later = "Noor gave Ana a sealed envelope in the hall.";
        var source = new ImportedBook("room.pdf",new string('b',64),1,
            [new(1,"The hall",[new("opening",1,1,earlier),new("letter",1,1,later)])],[]);
        var scenes = new[] { earlier,later }.Select((line,index) => draft.Scenes[index] with
        {
            Chapter = 1, Passage = line, Evidence = [new(index==0 ? "opening":"letter",line)],
            Present = index==0 ? [] : ["noor"]
        }).ToList();
        var provider = new SameChapterProvider();
        var prepared = await SocialPreparation.EnrichAsync(draft with { Scenes=scenes },source,provider,Path.Combine(directory,"same-chapter"));
        Check.That(provider.Composed==2 && provider.Reviewed==2 && prepared.Scenes.All(s=>s.SocialNotes?.Count==0),
            "same-chapter scenes are considered separately and an empty reviewed encounter can pass");
    }

    private sealed class SameChapterProvider : IStoryProvider
    {
        public bool Enabled => true;
        public int Composed, Reviewed;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            bool review=data.TryGetProperty("evidence",out var original);
            var scenes=(review ? original : data).GetProperty("scenes");
            Check.That(scenes.GetArrayLength()==1,"a model call receives exactly one source moment");
            var id=scenes[0].GetProperty("id").GetInt32();
            if(id==0)Check.That(!data.GetRawText().Contains("sealed envelope"),"later same-chapter evidence is excluded from composition and review");
            if(review)
            {
                Interlocked.Increment(ref Reviewed);
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{accept=true,reason=""}));
            }
            Check.That(id==0 ? task==StoryTask.Reasoning && maxTokens<1100 : task==StoryTask.Prose,
                "solitary notes use the smaller reasoning request and encounters with another character use prose");
            Interlocked.Increment(ref Composed);
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {
                scenes=new[]{ new { id, notes=Array.Empty<object>(),witnesses=Array.Empty<object>() } }
            }));
        }
    }

    private sealed class Offline : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default) =>
            throw new InvalidOperationException("An offline playtest called the provider.");
    }

    private sealed class IncompleteProvider(bool complete) : IStoryProvider
    {
        private readonly SocialProvider fixture = new();
        private JsonNode? validInteraction;
        public bool Enabled => true;
        public int CompletionCalls, Reviews;
        public async Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_SOCIAL_COMPLETION",StringComparison.Ordinal))
            {
                Interlocked.Increment(ref CompletionCalls);
                Check.That(task==StoryTask.Prose && maxTokens<=750,"repair requests one bounded interaction");
                return JsonSerializer.SerializeToElement(new { interaction=complete ? validInteraction : null });
            }
            if (prompt.Contains("NUMA_SOCIAL_REVIEW",StringComparison.Ordinal))
            {
                var scene=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).GetProperty("proposal").GetProperty("scenes")[0];
                if (scene.GetProperty("id").GetInt32()==0)
                    Check.That(scene.GetProperty("notes").GetArrayLength()==1 && scene.GetProperty("witnesses").GetArrayLength()==1 &&
                        (scene.GetProperty("interaction").ValueKind==JsonValueKind.Object)==complete,
                        "independent review receives exactly the usable notes, witnesses and encounter");
                Interlocked.Increment(ref Reviews);
                return JsonSerializer.SerializeToElement(new {accept=true,reason=""});
            }
            var original=await fixture.AskAsync(task,prompt,input,maxTokens,token);
            var report=JsonNode.Parse(original!.Value.GetRawText())!;
            var proposal=report["scenes"]![0]!;
            if (proposal["id"]!.GetValue<int>()==0)
            {
                validInteraction=proposal["interaction"]!.DeepClone();
                proposal["interaction"]!["laterBehavior"] = null;
                proposal["notes"]!.AsArray().Add(JsonNode.Parse("""{"kind":"belief","text":null}"""));
                proposal["witnesses"]!.AsArray().Add(JsonNode.Parse("""{"personId":"visitor","hears":true,"citation":"q99"}"""));
            }
            return JsonSerializer.SerializeToElement(report);
        }
    }

    private sealed class SocialProvider(bool reject=false) : IStoryProvider
    {
        public bool Enabled => true;
        public int Composed, Reviewed;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!data.GetRawText().Contains("reserve fund"),"future wording and private author dossiers are excluded before the model call");
            string response;
            if(prompt.Contains("NUMA_SOCIAL_SELECTION",StringComparison.Ordinal))
            {
                var which=data.GetProperty("proposal").GetProperty("id").GetInt32();
                response=which==0 ? """{"notes":[0],"witnesses":[],"interaction":false}""" : """{"notes":[],"witnesses":[],"interaction":false}""";
            }
            else if(prompt.Contains("NUMA_SOCIAL_REVIEW",StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Reviewed);
                Check.That(task==StoryTask.Reasoning,"separate reasoning review");
                response=reject ? """{"accept":false,"reason":"The listener could not hear that exchange."}""" : """{"accept":true,"reason":""}""";
            }
            else
            {
                Interlocked.Increment(ref Composed);
                var included=data.TryGetProperty("source",out var prior) ? prior : data;
                var id=included.GetProperty("scenes")[0].GetProperty("id").GetInt32();
                response=id==1 ? """{"scenes":[{"id":1,"notes":[],"witnesses":[],"interaction":null}]}""" :
                    """
                    {"scenes":[{"id":0,"notes":[{"kind":"motive","text":"Ana hopes Noor will wait.","basis":"inferred","citation":"q1"}],
                     "witnesses":[{"personId":"noor","hears":true,"sees":false,"converses":true,"citation":"q1","speechCue":"Short sentences."}],
                     "interaction":{"personId":"noor","citation":"q1","label":"Thank Noor for waiting","outcome":"Ana thanked Noor for waiting.",
                     "emotion":"relieved","memory":"Ana thanked her for waiting.","laterBehavior":"Noor nodded a greeting.",
                     "followupLabel":"Ask Noor if she can stay","followupPassage":"Noor gave her answer without hesitation.",
                     "stance":"Ana appreciated Noor's patience."}}]}
                    """;
            }
            return Task.FromResult<JsonElement?>(JsonDocument.Parse(response).RootElement.Clone());
        }
    }
}
