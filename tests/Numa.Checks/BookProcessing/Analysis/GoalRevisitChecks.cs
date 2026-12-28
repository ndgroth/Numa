using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class GoalRevisitChecks
{
    private const string Topic="firing temperature";
    private const string Aim="Eren planned to ask Pio about the firing temperature";
    private const string Clue="A slate listed the firing temperature as 860 degrees.";
    private const string First="Uma opened the kiln shed. "+Aim+". "+Clue;
    private const string Need="Eren wanted to help Nia verify the firing temperature but feared passing on a guess";
    private const string Gauge="A dial showed the firing temperature at 840 degrees.";
    private const string Later="Uma entered the glazing room. "+Need+". "+Gauge;
    private const string FirstQuestion="What is the firing temperature?";
    private const string Followup="Can you confirm the firing temperature, Nia?";
    private const string Private="PRIVATE thoughts of a kiln master";
    private const string Purpose="Eren would like to help but wants to avoid reporting a doubtful figure.";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create(bool repeat=false)
    {
        string[] lines=[First,"Uma waited by the cistern.",Later,"Uma opened the garden gate."];
        string[] locations=["Kiln shed","Cistern","Glazing room","Garden"];
        if (repeat)
        {
            lines=[..lines,Later.Replace("glazing room","drying room",StringComparison.Ordinal)];
            locations=[..locations,"Drying room"];
        }
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,locations[i],
            [new("folio-"+i,i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Pottery.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The Kiln","Writer","1904",["Uma"]));
        var host=draft.Cast.Single(c=>c.Name=="Uma");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var citations=lines.Select((line,i)=>new StudioEvidence("folio-"+i,line)).ToArray();
        string[] people=["Eren","Pio","Nia"];
        cast.AddRange(people.Select((name,i)=>new CastProfile("potter-"+i,name,[],"A worker at the kiln.",
            Private,Private,[citations[i==2 ? 2 : 0]])));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            List<string> present=i switch { 0=>["potter-0","potter-1"],2 or 4=>["potter-0","potter-2"],_=>[] };
            scenes.Add(new(10*(i+1),i+1,host.Id,locations[i],locations[i],text,present,[],[citations[i]],[],
                [new("Continue as Uma","The moment passes.","",null,null,"","")])
            {
                SourceContext=text,
                Participants=present.Select(p=>new SceneParticipant(p,true,null,[citations[i]])
                    { CanConverse=true,HearsSpeech=true }).ToList()
            });
        }
        var windows=StudioSource.Windows(source).Count();
        var reading=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(s=>s.Length),
            [new(1,citations[0],"motive","source",Private,["Eren","Pio"],"Eren",3)]) { EmptyWindows=windows-1 };
        return (source,draft with { Scenes=scenes,Cast=cast,Literary=reading },host.Id);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var editor=new Editor();
        var prepared=await InitiativeReview.EnrichAsync(draft,source,editor,folder,null,default);
        Check.That(InitiativeReview.Problems(prepared,source).Count==0 && editor.Writes==1 && editor.Reviews==1 &&
            prepared.Initiatives is { Version:3,Goals:[{ Revisits:[{ Chapter:3,Order:30,ContactId:"potter-2",
                Question:Followup,Purpose:Purpose,Delay:2,MaxAgeMinutes:60 }] }] },
            "two reviewers confirm a continuing aim in an independently cited later encounter");
        return (source,prepared,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-revisit-");
        try
        {
            var folder=temp.FullName;
            var (source,prepared,actor)=await PrepareAsync(folder);
            var baseline=Create().Draft;
            var approved=prepared.Initiatives!;
            var cached=await InitiativeReview.EnrichAsync(baseline,source,StudioModelCalls.CacheOnly,folder,null,default);
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            Check.That(cached.Initiatives?.EvidenceHash==approved.EvidenceHash &&
                InitiativeReview.Problems(saved,source).Count==0 && EditionCompiler.Check(saved,source,[actor]).Count==0,
                "the private approval survives offline resume and draft serialization");
            var idle=new Editor();
            Check.That(await InitiativeReview.EnrichAsync(saved,source,idle,folder,null,default)==saved && idle.Calls==0,
                "a prepared study does not cause new requests");
            var book=EditionCompiler.Rehearse(saved,source,[actor]).Book;
            var json=JsonSerializer.Serialize(book);
            Check.That(book.EventRules.Count==6 && !json.Contains(Private) && !json.Contains(Purpose),
                "only playable questions, observations and necessary rules reach the edition");

            foreach (var mode in new[]{"decline","wrong","earlier","blank","revealed","clock","actor","veto",
                "unauthorized","counterfeit","overlap","ambiguous","missing"})
            {
                var editor=new Editor(mode);
                var dir=Path.Combine(folder,mode);
                var retained=await InitiativeReview.EnrichAsync(baseline,source,editor,dir,null,default);
                await InitiativeReview.EnrichAsync(baseline,source,editor,dir,null,default);
                Check.That(retained.Initiatives is { Version:1,Goals:[{ Revisits:null }] } &&
                    InitiativeReview.Problems(retained,source).Count==0 && editor.Writes==1 && editor.Reviews<=1,
                    "an unsupported later encounter preserves the approved original question and request budget ("+mode+")");
            }
            StudioDraft Alter(StudioDraft copy,Func<AdaptedScene,AdaptedScene> mutate) => copy with
            {
                Scenes=copy.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==3 ? mutate(s) : s).ToList()
            };
            var unstaged=Alter(prepared,s=>s with { Participants=[s.Participants[0]] });
            var different=Alter(prepared,s=>s with { Passage=s.Passage.Replace("glazing room","courtyard") });
            var changed=approved.Goals.Single();
            var invalid=prepared with { Initiatives=approved with { Goals=[changed with
                { Revisits=[changed.Revisits!.Single() with { MaxAgeMinutes=75 }] }] } };
            Check.That(new[]{unstaged,different,invalid}.All(d=>InitiativeReview.Problems(d,source).Count>0),
                "changed participation, local context or approved timing requires fresh review");
            var full=baseline with { EventRules=Enumerable.Range(0,BookEdition.EventRuleLimit-5)
                .Select(i=>new StoryEventRule("existing-"+i,null,"potter-0","site","Already authored.")).ToList() };
            var unavailable=Alter(baseline,s=>s with { Present=[] });
            foreach (var limited in new[]{full,unavailable})
            {
                var editor=new Editor();
                var result=await InitiativeReview.EnrichAsync(limited,source,editor,Path.Combine(folder,"limited"),null,default);
                Check.That(result.Initiatives is { Version:1,Goals:[{ Revisits:null }] } && editor.Writes==0,
                    "a missing contact or insufficient rule capacity stops optional requests before dispatch");
            }
            using var stop=new CancellationTokenSource();
            var cancelling=new Editor(stop:stop);
            await Check.ThrowsAsync<OperationCanceledException>(()=>InitiativeReview.EnrichAsync(baseline,source,
                cancelling,Path.Combine(folder,"cancel"),null,stop.Token),"cancel between proposal and review");
            Check.That(cancelling.Writes==1 && cancelling.Reviews==0,"a cancelled encounter costs no second request");
            CheckBystander();
            await CheckRepeatedAsync(folder);
            Console.WriteLine("Passed continuing goal preparation, source checks, protected motivations, vetoes and offline recovery.");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckBystander()
    {
        var names=new SpeechAttribution.SpeakerIndex([new("host","Anet",[]),
            new("one","Ben",[]),new("two","Jo",[]),new("other","Dara",[])]);
        const string first="“Which flag?” Ben asked.";
        const string second="“The green one,” Jo replied.";
        const string sight="Anet watched Ben hold the flag out for Jo.";
        bool Together(string focus,string a=first,string b=second)
        {
            var scene=new AdaptedScene(1,1,"host","Flags","Field",focus,[],[],[new("c",focus)],[],[]);
            static ParticipationPassage Part(string id,string text,bool last=false) =>
                new(id,text,SceneEvidenceIndex.Narration(text,0,text.Length),last?0:-1);
            return new DialogueAttribution(names).Ongoing(scene,[Part("a",a),Part("b",b),Part("c",focus,true)])
                .Count()==2;
        }
        Check.That(Together(sight) && !Together("Anet watched Ben hold the flag.") &&
            !Together("Anet watched Ben and Jo on the screen.") &&
            !Together("Anet watched Ben and Jo before Jo walked away.") &&
            !Together("Anet remembered watching Ben and Jo.") &&
            !Together("Anet watched Ben and Dara raise the flag.") &&
            !Together(sight,first,"The field was deserted.") &&
            !Together(sight,first,"“The green one,” he replied."),
            "an observer needs the same two locally attributed speakers without a break, departure or remote account");
    }

    private static async Task CheckRepeatedAsync(string folder)
    {
        foreach (var mode in new[]{"local","further"})
        {
            var (source,draft,reader)=Create(mode=="further");
            var prepared=await InitiativeReview.EnrichAsync(draft,source,new Editor(mode),
                Path.Combine(folder,mode),null,default);
            var expected=mode=="local"?1:2;
            Check.That(prepared.Initiatives!.Goals.First().Revisits?.Count==expected &&
                EditionCompiler.Check(prepared,source,[reader]).Count==0,
                "a recurring topic retains its approved encounters in order");
            var package=EditionCompiler.Rehearse(prepared,source,[reader]);
            var book=package.Book;
            var start=package.StartReading($"as-{reader}");
            Reading Wait(Reading state,int minutes) => EditionPlaytest.Restore(
                PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State);
            Reading Next(Reading state) => EditionPlaytest.Restore(StoryEngine.Apply(book,state,
                StoryEngine.Available(book,state).Single(ReadingControls.Continue).Id));
            Reading Advance(Reading state)=>Next(Next(state));
            var later=Advance(Wait(start,2));
            if (mode=="local")
            {
                var current=book.EventRules.First(r=>r.Initiative?.Resumption!=null);
                var local=current.Initiative!.Resumption!.LocalInquiryId;
                var missed=Advance(start);
                Check.That(local!=null && missed.Events.Single(e=>e.Outcome==EventOutcome.Pending).RuleId==local &&
                    later.Events.Single(e=>e.Outcome==EventOutcome.Pending).RuleId==current.Id &&
                    Wait(later,2).SocialHistory.Count(h=>h.Kind=="consultation" && h.SceneId==later.SceneId)==1 &&
                    Wait(missed,2).SocialHistory.Count(h=>h.Kind=="consultation" && h.SceneId==later.SceneId)==1,
                    "an independently supported local question survives skipping but cannot duplicate a returning plan");
            }
            else
            {
                var final=Advance(later);
                Check.That(final.Events.Any(e=>e.Outcome==EventOutcome.Cancelled &&
                    book.EventsById[e.RuleId].SiteSceneId==later.SceneId) &&
                    final.Events.Count(e=>e.Outcome==EventOutcome.Pending)==1 &&
                    Wait(final,2).SocialHistory.Any(h=>h.Kind=="consultation" && h.SceneId==final.SceneId),
                    "a new encounter replaces an unfinished step without acting in two rooms");
                var both=Wait(Advance(Wait(later,2)),2);
                Check.That(both.Events.Count(e=>e.Outcome==EventOutcome.Applied &&
                    book.EventsById[e.RuleId].Initiative?.Resumption!=null)==2 &&
                    InitiativePlaytest.RehearseRevisits(package) is { Proposed:2,Reached:2,Applied:2 },
                    "two distinct decisions can follow the same earlier conversation");
            }
        }
    }

    private sealed class Editor(string mode="",CancellationTokenSource? stop=null) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Writes,Reviews,Calls;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(task==StoryTask.Reasoning && maxTokens<=720 && !json.Contains(Private) &&
                !json.Contains("potter-") && !json.Contains("cistern") && !json.Contains("garden gate"),
                "reviewers receive bounded source evidence without private notes, opaque ids or other locations");
            if (prompt.StartsWith("NUMA_INDEPENDENT_GOAL_REVIEW",StringComparison.Ordinal))
            {
                if (mode=="local" && json.Contains("Nia"))
                    return Reply(new { actor="Eren",source="Nia",purpose="wanted to help",visible="A dial",
                        alreadyKnown=false,approved=true });
                return Reply(new { actor="Eren",source="Pio",purpose="planned to ask",visible="A slate",
                    alreadyKnown=false,approved=true });
            }
            if (prompt.StartsWith("NUMA_INDEPENDENT_GOAL",StringComparison.Ordinal))
            {
                if (mode=="local" && json.Contains("Nia"))
                    return Reply(new { actor="Eren",source="Nia",topic=Topic,objective=Need,observation=Gauge,
                        question="Nia, which firing temperature is right?",delay=2,retryAfter=3 });
                if (json.Contains("Nia")) return Reply(new { actor="",source="",topic="",objective="",observation="",
                    question="",delay=0,retryAfter=0 });
                return Reply(new { actor="Eren",source="Pio",topic=Topic,objective=Aim,observation=Clue,
                    question=FirstQuestion,delay=2,retryAfter=3 });
            }
            Check.That(json.Contains("Eren") && json.Contains("Nia") && json.Contains(Gauge) &&
                !json.Contains("Pio") && !json.Contains(Clue) && !json.Contains(Aim),
                "neither the earlier answer nor a private plan is supplied to the later reviewer");
            if (prompt.StartsWith("NUMA_REVISIT_GOAL_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                if (mode=="missing") return Task.FromResult<JsonElement?>(null);
                return Reply(new { actor=mode=="actor"?"Nia":"Eren",contact="Nia",
                    aim="wanted to help",caution=mode=="overlap"?"to help":"feared passing on a guess",
                    visible=mode=="counterfeit"?"blue lamps":"A dial",persistent=true,
                    independent=mode!="ambiguous",authorized=mode!="unauthorized",@private=true,timing=true,
                    approved=mode!="veto" });
            }
            Check.That(prompt.StartsWith("NUMA_REVISIT_GOAL",StringComparison.Ordinal),"unexpected request");
            Writes++;
            stop?.Cancel();
            token.ThrowIfCancellationRequested();
            object revisit=new { contact=mode=="wrong"?"Pio":"Nia",question=mode=="revealed"?Gauge:Followup,
                purpose=mode=="blank"?"":Purpose,evidence=mode=="earlier"?Aim:Need,observation=Gauge,
                delay=2,maxAgeMinutes=mode=="clock"?1:60 };
            return Reply(new { revisit=mode=="decline"?null:revisit });
        }

        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
