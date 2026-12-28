using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class SplitEventChecks
{
    private const string Setup="Eda saw the bell wheel begin its regular turn.";
    private const string Origin="Eda felt the gate catch begin to slip.";
    private const string Unchanged="Eda heard the quarter bell ring.";
    private const string Lost="Eda watched the gate swing open.";
    private const string New="The catch held, and the gate stayed shut.";
    private const string Private="PRIVATE reasoning about the gate.";
    private static readonly HistoryStory Story=new(Private,"Keep the gate shut",
        new("Look at the catch",["Check the catch"],"The catch had two small notches."),
        new("Set the plan aside",["Forget the notches"],"Eda lowered her eyes."),
        new("Catch the lever",["Grab the lever"],"Eda caught the lever in both hands."),
        "The weight of the gate pulled at the lever.",
        new("Brace the lever",["Hold the lever steady"],"Eda pressed her shoulder against it."),
        new("Ease the lever down",["Lower the lever"],"Eda let the lever slide into its slot."),
        New,
        new("Leave the catch alone","Eda took her hands away.","A quiet room","The iron was still."),
        new("Hold until it settles","Eda kept the weight on her shoulder.","At rest","The lever stopped trembling."),
        new("Set the second notch","Eda leaned harder and guided the lever into the second notch.",
            "A sure fit","The iron slid home under her shoulder."),PursueMinutes:2,RelentMinutes:1);

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=await ReadAsync(folder,"");
        var writer=new Writer();
        var prepared=await AlternativeHistories.PrepareAsync(draft,source,writer,folder,null,default);
        Check.That(writer.Calls==2 && prepared.Histories is { Paths:[{ RetainedEvent.Quote:Unchanged, Later.Quote:Lost }] },
            "both exact events have their own approval and only one later sentence is prevented");
        return (source,prepared,actor);
    }

    private static async Task<(ImportedBook,StudioDraft,string)> ReadAsync(string folder,string mode)
    {
        var both=mode=="after" ? Lost+" "+Unchanged : Unchanged+" "+Lost;
        if (mode=="incomplete") both+=" Eda heard a knock.";
        if (mode=="fragment") both=Unchanged.TrimEnd('.')+", "+Lost;
        string[] lines=[Setup,Origin,both];
        var source=new ImportedBook("Chime.md",ManuscriptCast.Hash(lines),3,lines.Select((line,i)=>
            new ImportedChapter(i+1,$"Round {i+1}",[new($"turn-{i}",i+1,i+1,line)])).ToArray(),[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The chime","Author","",["Eda"])) with
        {
            Literary=new(1,source.Sha256,3,3,lines.Sum(l=>l.Length),[]){ EmptyWindows=3 }
        };
        var actor=draft.Cast.Single(c=>c.Name=="Eda").Id;
        draft=draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint!=actor ? s : s with
        {
            Location="Clock room",PlaceId="clock-room",Evidence=[new($"turn-{s.Chapter-1}",lines[s.Chapter-1])],
            Passage=lines[s.Chapter-1],SourceContext=lines[s.Chapter-1],Present=[],Participants=[],Speech=[],
            Choices=[s.Choices[0]],InterventionAfter=null,InterventionQuote=null
        }).ToList() };
        var study=await CausalReading.PrepareAsync(draft,source,new Writer(mode),folder,null,default);
        Check.That(CausalReading.Valid(study,source),"the paired citations belong to the same manuscript");
        return (source,study,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-separate-events-");
        try
        {
            var (source,draft,actor)=await PrepareAsync(temp.FullName);
            await ReplayAsync(source,draft,actor,Unchanged+" "+New);
            var baseline=draft with { Histories=null };
            var cached=await AlternativeHistories.PrepareAsync(baseline,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            var path=draft.Histories!.Paths.Single();
            Check.That(cached.Histories!.Paths.Single().Fingerprint==path.Fingerprint &&
                CausalReading.Reviews(draft).Single().Later==path.Later,"the approved event reopens offline");
            var idle=new Writer();
            var continued=await AlternativeHistories.ContinueAsync(draft,source,idle,temp.FullName,null,default);
            var extended=await AlternativeHistories.DevelopAsync(continued,source,[actor],idle,temp.FullName,null,default);
            Check.That(idle.Calls==0 && extended.Histories!.Paths.Single() is {Continuation:null,Future:null} &&
                AlternativeHistories.CausalDescendants(draft,path,true).Count==0,
                "a sentence does not become a whole-paragraph timer or authorize a later continuation");

            foreach (var changed in new[]{ path with { RetainedEvent=path.Earlier },path with { Later=path.RetainedEvent! },
                path with { Story=Story },path with { Viewpoint="visitor" } })
                Check.That(AlternativeHistories.Problems(draft with { Histories=draft.Histories with { Paths=[changed] } },
                    source).Count>0,"switched events, roles, or unapproved replacement text require fresh approval");
            foreach (var mode in new[]{"after","incomplete","fragment","uncertain","rejected","echo","leak","unsafe","missing"})
            {
                var folder=Path.Combine(temp.FullName,mode);
                var (text,other,role)=await ReadAsync(folder,mode);
                var writer=new Writer(mode);
                var result=await AlternativeHistories.PrepareAsync(other,text,writer,folder,null,default);
                if (mode=="after") await ReplayAsync(text,result,role,New+" "+Unchanged);
                else Check.That(result.Histories?.Paths.Count is null or 0 &&
                    writer.Calls==(mode switch { "rejected" or "missing"=>2,"echo" or "leak" or "unsafe"=>1,_=>0 }),
                    "unsafe or unsupported event remains private ("+mode+")");
            }

            var moved=draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==3 ?
                s with { PlaceId="outside" } : s).ToList() };
            Check.That(AlternativeHistories.Problems(moved,source).Count>0 &&
                (await AlternativeHistories.ContinueAsync(moved,source,idle,temp.FullName,null,default))
                    .Histories!.Paths.Count==0 && idle.Calls==0,
                "a newly discovered travel requirement removes only the unsupported proposal");
            Check.That(await AlternativeHistories.PrepareAsync(draft,source,idle,temp.FullName,null,default)==draft &&
                idle.Calls==0,"a saved route is never replaced by another proposal");
            Console.WriteLine("Passed separate event attribution, preserved sentence order, private approval, withdrawal and replay.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task ReplayAsync(ImportedBook source,StudioDraft draft,string actor,string expected)
    {
        Check.That(EditionCompiler.Check(draft,source,[actor]).Count==0 && draft.Histories!.Paths.Single()
            .Story.Reckoning==expected,"the exact source sentence survives on its original side of the change");
        var package=EditionCompiler.Rehearse(draft,source,[actor]);
        var book=package.Book;
        var state=package.StartReading($"as-{actor}");
        Reading Take(Reading start,string input)=>EditionPlaytest.Restore(StoryEngine.Apply(book,start,
            StoryEngine.MatchAction(StoryEngine.Available(book,start),input)!));
        Reading Next(Reading start)=>EditionPlaytest.Restore(StoryEngine.Apply(book,start,
            StoryEngine.Available(book,start).First(a=>a.Topic==null && a.To!=null &&
                book.FindScene(a.To)?.ViewpointId==actor).Id));
        var origin=Next(state);
        var withdrawn=Take(Take(origin,Story.Prepare.Label),Story.Withdraw.Label);
        var original=Next(withdrawn);
        Check.That(Next(origin).SceneId==original.SceneId &&
            book.FindScene(original.SceneId)!.Passage==source.Chapters[2].Paragraphs.Single().Text,
            "withdrawal and skipping keep both original events");
        foreach (var response in new[]{Story.Pursue,Story.Relent})
        {
            var alternative=Take(Take(origin,Story.Commit.Aliases[0]),response.Label);
            Check.That(book.FindScene(alternative.SceneId)!.Passage==expected &&
                book.FindScene(Take(alternative,Story.Close.Label).SceneId)!.Ending,
                "each outcome retains the independent sentence exactly once and has an ending");
        }
        var play=await EditionPlaytest.RunAsync(package,draft,source:source);
        Check.That(play.Histories is { Verified:1,DistinctEndings:3 } &&
            !JsonSerializer.Serialize(book).Contains(Private),"all three endings work with the interpretation kept private");
    }

    private sealed class Writer(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            static object Link(int from)=>new { from,to=3,reason=Private };
            static object Test(int from)=>new { from,to=3,direct=true,necessary=true,mechanism=Private,
                alternative="Another possible trigger." };
            if (prompt.StartsWith("NUMA_CAUSE_FORWARD",StringComparison.Ordinal) ||
                prompt.StartsWith("NUMA_CAUSE_BACKWARD",StringComparison.Ordinal))
            {
                List<object> links=[Link(1)];
                if (mode!="uncertain" || prompt.StartsWith("NUMA_CAUSE_FORWARD",StringComparison.Ordinal))
                    links.Add(Link(2));
                return Reply(new { links });
            }
            if (prompt.StartsWith("NUMA_CAUSE_TEST",StringComparison.Ordinal))
                return Reply(new { observed=new[]{1,2,3},tests=new[]{Test(1),Test(2)} });
            if (prompt.StartsWith("NUMA_CAUSE_EVENTS",StringComparison.Ordinal))
                return Reply(new { events=new[]{ new {from=1,to=3,quote=mode=="fragment"?Unchanged.TrimEnd('.'):Unchanged},
                    new {from=2,to=3,quote=Lost} } });
            Calls++;
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_RETAIN_EVENT_REVIEW"))
            {
                Check.That(json.GetProperty("prior").GetString()==Setup &&
                    json.GetProperty("proposed").GetProperty("reckoning").GetString()==
                    (mode=="after" ? New+" "+Unchanged : Unchanged+" "+New),
                    "the critic checks both events in the assembled text and the independent cause");
                if (mode=="missing") return Reply(new { causal=true,possible=true,localKnowledge=true,distinct=true,
                    compatible=true,language=true });
                return Reply(new { causal=true,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true,
                    independent=mode!="rejected",preserved=true });
            }
            Check.That(prompt.Contains("NUMA_RETAIN_EVENT") && task==StoryTask.Prose &&
                json.GetProperty("consequence").GetString()==Lost &&
                json.GetProperty("retained").GetProperty("text").GetString()==Unchanged &&
                !json.ToString().Contains("PRIVATE") && !json.ToString().Contains(Setup),
                "only the detachable event is replaceable and the writer does not receive private interpretations");
            return Reply(new { story=mode switch
            {
                "echo"=>Story with { Reckoning=New+" "+Unchanged },
                "unsafe"=>Story with { Reckoning=Lost },
                "leak"=>Story with { Dilemma=Unchanged },
                _=>Story
            }});
        }
        private static Task<JsonElement?> Reply(object answer)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
