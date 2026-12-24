using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioStoryThreadChecks
{
    internal static async Task RunAsync()
    {
        var source=new ImportedBook("Crossings.pdf","threads-fixture",8,Enumerable.Range(1,8).Select(n=>
            new ImportedChapter(n,$"Crossing {n}",n switch
            {
                1 => [new("dial-a",1,1,"Ada pushed the peg along the tide board by hand."),
                    new("token-a",1,1,"Each new ferryman knotted a red cord on the rail.")],
                8 => [new("dial-b",8,8,"A float now moved the peg at both landings."),
                    new("token-b",8,8,"The children now tied the cords themselves at the summer fair.")],
                _ => [new($"interlude-{n}",n,n,"The passengers made their way across the river.")]
            })).ToArray(),[]);
        var root=Directory.CreateTempSubdirectory("numa-story-threads-");
        try
        {
            await CheckSingleParagraph(root.FullName);
            foreach (var count in new[]{0,1,2})
            {
                var provider=new ThreadProvider(count);
                var cache=Path.Combine(root.FullName,count.ToString());
                var threads=await StudioStoryThreads.AnalyzeAsync(source,provider,cache);
                Check.That(threads.Count==count && threads.All(t=>t.Beats.Count==2) && provider.Calls==2,
                    "separated changes are analyzed across windows and only supported developments survive");
                Check.That(StudioStoryThreads.Problems(threads,source).Count==0,"generated thread citations match source order");
                var draft=FullBookCompiler.CreateDraft(source,new("Crossings","Author","",[]){ Threads=threads });
                var output=Path.Combine(root.FullName,$"edition-{count}");
                EditionCompiler.Write(output,"crossings","1.0.0","Crossings","Author",draft,source,[FullBookCompiler.BaselineId]);
                var package=StoryPackage.Load(output);
                var reading=package.StartReading("as-source-narrator");
                Check.That(package.Book.Arcs.Count==count && StoryEngine.Available(package.Book,reading).Any(a=>a.To!=null),
                    "the reading route is playable with exactly the supported developments, even zero");
                if (threads.FirstOrDefault()?.Connection is { } connection)
                {
                    Reading ReachLast(Reading r)
                    {
                        while(package.Book.Scenes.Single(s=>s.Id==r.SceneId).Chapter<8)
                            r=StoryEngine.Apply(package.Book,r,StoryEngine.Available(package.Book,r).First(a=>a.To!=null).Id);
                        return r;
                    }
                    var ignored=ReachLast(reading);
                    var decision=StoryEngine.Apply(package.Book,reading,
                        StoryEngine.ResolveCustom(package.Book,reading,connection.Opening.Label)!);
                    var followed=ReachLast(StoryAudit.Check(package.Book,reading,decision));
                    var returnAction=StoryEngine.ResolveCustom(package.Book,followed,connection.Followup.Label);
                    Check.That(returnAction!=null && StoryEngine.ResolveCustom(package.Book,ignored,connection.Followup.Label)==null &&
                        StoryEngine.Apply(package.Book,followed,returnAction).SceneId==ignored.SceneId,
                        "an early choice earns its material payoff eight sections later without displacing the main path");
                    var resumed=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(followed))!;
                    var current=package.Book.FindScene(resumed.SceneId)!;
                    var followup=StoryEngine.Available(package.Book,resumed).Single(a=>a.Id==returnAction);
                    Check.That(DecisionHint.Reason(package.Book,current,resumed,followup)==$"After you chose “{connection.Opening.Label}”" &&
                        DecisionHint.Reason(package.Book,current,ignored,followup)==null &&
                        DecisionHint.Reason(package.Book,current,ReachLast(decision),followup)==null,
                        "an imported choice cites its actual earlier decision after reload, without exposing a private thread or an unplayed outcome");
                    if (count==2)
                    {
                        var other=connection.Alternative ?? throw new InvalidDataException("Lost the second path.");
                        var book=package.Book;
                        var second=StoryEngine.ResolveCustom(book,reading,other.Opening.Aliases.Single())!;
                        var first=StoryEngine.ResolveCustom(book,reading,connection.Opening.Label)!;
                        var start=StoryEngine.Apply(book,reading,second);
                        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,start,first),"The first choice is now closed.");
                        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,StoryEngine.Apply(book,reading,first),second),
                            "The second choice is also closed on the opposite path.");
                        var later=ReachLast(EditionPlaytest.Restore(start));
                        var earned=StoryEngine.ResolveCustom(book,later,other.Followup.Label)!;
                        Check.That(earned!=null && StoryEngine.ResolveCustom(book,ignored,other.Followup.Label)==null &&
                            StoryEngine.ResolveCustom(book,followed,other.Followup.Label)==null &&
                            StoryEngine.ResolveCustom(book,later,connection.Followup.Label)==null,
                            "Each history earns only its own response after reload. Skipping earns neither.");
                        var result=StoryEngine.Apply(book,later,earned!);
                        Check.That(result.Turns[^1].Passage==other.Followup.Passage &&
                            StoryEngine.ResolveCustom(book,result,other.Followup.Label)==null,
                            "The earned response has its own wording and can be used once.");
                        var duplicate=connection with {Alternative=other with {Opening=connection.Opening}};
                        Check.That(StudioStoryThreads.Problems([threads[0] with {Connection=duplicate}],source).Count==1,
                            "Overlapping commands cannot identify distinct alternatives.");
                        foreach (var invalid in new[]
                        {
                            other.Opening with {Aliases=["..."]},
                            other.Opening with {Label="Examine the peg"},
                            other.Opening with {Passage=connection.Followup.Passage}
                        })
                            Check.That(StudioStoryThreads.Problems([threads[0] with {Connection=connection with
                                {Alternative=other with {Opening=invalid}}}],source).Count==1,
                                "Neither empty commands, equivalent commands nor repeated outcomes identify a new path.");
                        var prior=connection with {Alternative=null};
                        var revised=connection with {Opening=connection.Opening with {Label="Replace the earlier wording"}};
                        Check.That(StudioStoryThreads.MergeConnection(prior,revised)==connection &&
                            StudioStoryThreads.MergeConnection(prior,revised with {Participant="Bea"})==prior &&
                            StudioStoryThreads.MergeConnection(prior,revised with {ToParagraphId="token-b"})==prior,
                            "Later windows can extend only the same endpoints and participant without rewriting the opening.");
                    }
                }
                var offline=await StudioStoryThreads.AnalyzeAsync(source,new ThreadProvider(count,enabled:false),cache);
                Check.That(offline.Count==count,"valid thread-analysis checkpoints work offline, including an empty result");
                if (threads.Count==0) continue;
                var early=StudioStoryThreads.At(threads,1,[new("dial-a","Ada pushed the peg along the tide board by hand.")]);
                Check.That(early.Length==1 && early[0].Contains("by hand") && !early[0].Contains("float") &&
                    !early[0].Contains("clockwork tide"),"a scene receives only its own evidenced stage, without an editorial title or hindsight");
                Check.That(StudioStoryThreads.At(threads,1,[new("dial-a","Ada")]).Length==0,
                    "sharing a paragraph alone does not disclose an event outside the focal excerpt");
                var t=threads[0];
                Check.That(t.Connection?.Participant=="Ada" && t.Connection.FromParagraphId=="dial-a" &&
                    t.Connection.ToParagraphId=="dial-b","the return to the tide mechanism has earned, cited endpoints");
                Check.That(StudioStoryThreads.Problems([t with {Beats=[t.Beats[0],t.Beats[0]]}],source).Count==1 &&
                    StudioStoryThreads.Problems([t with {Connection=t.Connection! with {FromParagraphId="missing"}}],source).Count==1,
                    "a repeated observation or unrelated connection cannot establish a thread");
                Check.That(draft.Threads.Count==count,"the complete edition retains its generated editorial threads");
            }
            var unsupported=await StudioStoryThreads.AnalyzeAsync(source,new ThreadProvider(1,unconfirmed:true),Path.Combine(root.FullName,"one-stage"));
            Check.That(unsupported.Count==0,"an unconfirmed single observation is dropped");
            var badCache=Path.Combine(root.FullName,"fabricated");
            Check.That((await StudioStoryThreads.AnalyzeAsync(source,new ThreadProvider(1,fabricated:true),badCache)).Count==0,
                "invented source quotations cannot qualify a development or prevent a book from being prepared");
            Check.That((await StudioStoryThreads.AnalyzeAsync(source,new ThreadProvider(1),badCache)).Count==1,
                "a later generation retries an unverified analysis");
            Check.That((await StudioStoryThreads.AnalyzeAsync(source,new ThreadProvider(2,enabled:false),Path.Combine(root.FullName,"offline"))).Count==0,
                "offline imports without cached analysis can have no threads");
        }
        finally {root.Delete(true);}
    }

    private static async Task CheckSingleParagraph(string cache)
    {
        const string early="Lio tapped the wheel by hand.";
        const string late="By dusk the stream turned it on its own.";
        var source=new ImportedBook("Wheel.pdf","one-paragraph",1,[new(1,"The wheel",
            [new("p1",1,1,early+" "+late)])],[]);
        ThreadBeat begin=new(1,"The wheel needs a hand.",new("p1",early));
        ThreadBeat end=new(1,"Running water takes over.",new("p1",late));
        var connection=new ThreadConnection("p1","p1",
            new("Trace the rim",["study the rim"],"Lio followed the rim with one finger."),
            new("Watch for the marked edge",["watch the wheel"],"The mark came round again in the water.")){FromQuote=early,ToQuote=late};
        var original=new ManuscriptThread("wheel","mechanical change","Running the wheel",[begin,end]){Connection=connection};
        var collision=original with {Connection=connection with {Alternative=new(connection.Opening,connection.Followup)}};
        var fallback=await StudioStoryThreads.AnalyzeAsync(source,new SingleParagraphProvider([collision]),Path.Combine(cache,"recover"));
        Check.That(fallback.Single().Connection is {Alternative:null,Opening.Label:"Trace the rim"},
            "An unusable generated alternative leaves the independently verified primary connection playable.");
        var one=await StudioStoryThreads.AnalyzeAsync(source,new SingleParagraphProvider([original]),Path.Combine(cache,"short"));
        Check.That(one.Count==1 && StudioStoryThreads.ConnectionBounds(one[0])==(0,1),
            "two evidenced clauses within one paragraph can carry a playable thread");
        var shortDraft=FullBookCompiler.CreateDraft(source,new("The wheel","Author","",[]){Threads=one});
        var output=Path.Combine(cache,"wheel-edition");
        EditionCompiler.Write(output,"wheel","1.0.0","The wheel","Author",shortDraft,source,[FullBookCompiler.BaselineId]);
        var package=StoryPackage.Load(output);
        var reading=package.StartReading("as-source-narrator");
        Check.That(StoryEngine.ResolveCustom(package.Book,reading,connection.Followup.Label)==null,
            "two stages in one paragraph keep the later interaction gated");
        var noticed=StoryEngine.Apply(package.Book,reading,StoryEngine.ResolveCustom(package.Book,reading,connection.Opening.Label)!);
        var recalled=StoryEngine.Apply(package.Book,noticed,StoryEngine.ResolveCustom(package.Book,noticed,connection.Followup.Label)!);
        Check.That(recalled.SceneId==reading.SceneId && recalled.Minute==reading.Minute &&
            StoryEngine.Available(package.Book,recalled).Any(a=>a.To!=null),
            "a one-paragraph thread can be followed or skipped without moving the canonical clock or route");
        Check.That(StudioStoryThreads.Problems([original with {Beats=[end,begin]}],source).Count>0 &&
            StudioStoryThreads.Problems([original with {Beats=[begin,end with {Evidence=begin.Evidence}]}],source).Count>0 &&
            StudioStoryThreads.Problems([original with {Connection=connection with {FromQuote=null}}],source).Count>0,
            "shared-paragraph stages reject reversed chronology, reused words and ambiguous connection endpoints");
        var quiet=source with {Sha256="one-still-paragraph",Chapters=[new(1,"A pause",[new("p1",1,1,"The wheel rested in the sun.")])]};
        Check.That((await StudioStoryThreads.AnalyzeAsync(quiet,new SingleParagraphProvider([]),Path.Combine(cache,"short"))).Count==0,
            "a one-paragraph story may also have no developments");
    }

    private sealed class SingleParagraphProvider(ManuscriptThread[] proposed) : IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{threads=proposed},JsonSerializerOptions.Web));
    }

    private sealed class ThreadProvider(int count,bool enabled=true,bool unconfirmed=false,bool fabricated=false) : IStoryProvider
    {
        public bool Enabled => enabled;
        public int Calls {get;private set;}
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Check.That(Enabled && task==StoryTask.Reasoning && instruction.Contains("STUDIO_STORY_THREADS"),"thread analysis uses the configured reasoning route");
            Calls++;
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var paragraphs=data.GetProperty("passages").EnumerateArray().ToArray();
            bool first=paragraphs[0].GetProperty("chapter").GetInt32()==1;
            List<ManuscriptThread> found=[];
            if (count>0 && (first || !unconfirmed))
            {
                var continuation=new ThreadConnection("dial-a","dial-b",
                    new("Inspect the peg",["look at the tide board"],"Ada checked the mark against the water."),
                    new("Compare the new reading",["compare the two dials"],"The float brought the peg to the mark she remembered."))
                {
                    Participant="Ada",
                    Alternative=count==2 ? new(
                        new("Feel the weight of the peg",["weigh the peg"],"Ada felt the peg pull against her thumb."),
                        new("Watch the float lift the peg",["watch the float"],"The float lifted the weight she remembered.")) : null
                };
                found.Add(new("tide-board","navigation technology","The clockwork tide",
                    [Beat(first?"dial-a":"dial-b",first?"The peg is shifted by hand.":"A float moves the peg at both landings.")])
                    {Connection=first?null:continuation});
            }
            if(count>1) found.Add(new("cords","custom","The fair inherits the ferrymen's tradition",
                [Beat(first?"token-a":"token-b",first?"The cord marks a ferryman's entry into his trade.":"Children adopt the old ferrymen's cord at the fair.")]));
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{threads=found},JsonSerializerOptions.Web));

            ThreadBeat Beat(string id,string description)
            {
                var p=paragraphs.Single(p=>p.GetProperty("id").GetString()==id);
                return new(p.GetProperty("chapter").GetInt32(), description,new(id,fabricated?"A satellite crossed the bay.":p.GetProperty("text").GetString()!));
            }
        }
    }
}
