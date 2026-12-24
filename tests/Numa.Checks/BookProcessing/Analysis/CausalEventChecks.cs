using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CausalEventChecks
{
    private static readonly HistoryStory Story = new("The open valve floods the channel.","Keep the channel dry",
        new("Read the stop marks",["Study the dial marks"],"Two lines marked the stop."),
        new("Set the plan aside",["Forget the plan"],"He released the handle."),
        new("Close the valve",["Shut the valve"],"The handle reached the stop."),
        "The pipe rattled in its bracket.",
        new("Steady the pipe",["Brace the pipe"],"The vibration eased."),
        new("Step away",["Stand clear"],"He stood clear of the pipe."),
        "The handle stayed in place.",
        new("Finish the inspection","He turned away.","The shift","The clock struck noon."),
        new("Listen for a leak","The pipe was quiet.","No leak","He heard the gulls again."),
        new("Compare both stop marks","The second line held.","The reading","The dial stood still."),
        PursueMinutes:10,RelentMinutes:8);

    internal static async Task RunAsync()
    {
        string[] lines = ["Ivo looked at the valve.","Ivo watched the sluice open.",
            "Ivo saw the channel fill.","Ivo saw the footbridge close.",
            "Ivo heard the warning bell.","Ivo looked at the weather report."];
        var source = new ImportedBook("Channel.md","channel",lines.Length,
            lines.Select((line,i)=>new ImportedChapter(i+1,$"Round {i+1}",[new($"leaf-{i}",i+1,i+1,line)])).ToArray(),[]);
        var evidence = lines.Select((line,i)=>new StudioEvidence($"leaf-{i}",line)).ToArray();
        ManuscriptThread Link(int a,int b) => new($"step-{a}-{b}","water","The channel",
            [new(a+1,lines[a],evidence[a]),new(b+1,lines[b],evidence[b])]);
        List<ManuscriptThread> threads = [Link(0,1),Link(1,2),Link(2,3),Link(1,4),Link(4,5)];
        var reviews = threads.Select((t,i)=>new DevelopmentReview(t.Id,"arc","Reviewed.",
            t.Beats[0].Evidence,t.Beats[1].Evidence,i==3 ? "disclosure" : "consequence","Private.")).ToArray();
        var observations = evidence.Select((e,i)=>new LiteraryObservation(i+1,e,"event","source",
            lines[i],["Ivo"],"Ivo",2)).ToArray();
        var reading = new LiteraryReading(1,source.Sha256,lines.Length,lines.Length,lines.Sum(l=>l.Length),observations)
            { Reviews=reviews };
        var draft = FullBookCompiler.CreateDraft(source,new("Channel","Author","1911",["Ivo"]){Threads=threads})
            with { Literary=reading };
        var actor = draft.Cast.Single(p=>p.Name=="Ivo").Id;
        var opening = EditionCompiler.RouteSceneId(actor,0);
        const string wait = "Watch the dial for ten minutes";
        draft = draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint!=actor ? s : s with
        {
            PlaceId="lock", Location="The chamber", Evidence=[evidence[s.Chapter-1]],
            Choices=s.Chapter!=1 ? s.Choices : [..s.Choices,new(wait,"The hands advanced.","",null,null,"","")
                { Local=true,Minutes=10 }]
        }).ToList() };
        StoryEventRule Timer(string id,int index,int minutes,string? quote=null) =>
            new(id,null,actor,EditionCompiler.RouteSceneId(actor,index),"Read the dial.")
                { OnEntry=[opening], Delay=minutes, Evidence=quote ?? lines[index], Add=["outcome-"+id] };
        var rules = new[] { Timer("sluice",1,3), Timer("fill",2,4), Timer("bridge",3,6),
            Timer("bell",4,7), Timer("forecast",5,8), Timer("unrelated",2,4,"The locksmith took a break.") };

        var folder = Directory.CreateTempSubdirectory("causal-events-");
        try
        {
            var prepared = await AlternativeHistories.PrepareAsync(draft,source,new Writer(),folder.FullName,null,default);
            var path = prepared.Histories!.Paths.Single();
            Check.That(AlternativeHistories.CausalDescendants(prepared,path).SequenceEqual([evidence[2],evidence[3]]),
                "Only a continuous chain of confirmed consequences passes through the affected events.");
            void Blocked(StudioDraft copy,string reason) =>
                Check.That(AlternativeHistories.CausalDescendants(copy,path).Count==0,reason);
            Blocked(prepared with { Literary=reading with { Reviews=reviews.Select((r,i)=>
                i==1 ? r with { Relation="change" } : r).ToArray() } },"A change alone cannot cancel a later event.");
            Blocked(prepared with { Literary=reading with { Observations=observations.Select((o,i)=>
                i==2 ? o with { Basis="hypothesis" } : o).ToArray() } },"Speculation cannot bypass the causal chain.");
            Blocked(prepared with { Literary=reading with { Reviews=reviews.Select((r,i)=>
                i==1 ? r with { Decision="withhold",ThreadId=null } : r).ToArray() } },
                "A withheld interpretation cannot revive an editorial dependency.");
            Blocked(prepared with { Literary=reading with { Observations=observations.Select((o,i)=>
                i==2 ? o with { Chapter=1 } : o).ToArray() } },"A mistaken earlier date cannot create a consequence.");
            var competing = Link(0,2);
            Blocked(prepared with { Threads=[..threads,competing], Literary=reading with
            {
                Reviews=[..reviews,new(competing.Id,"arc","Reviewed.",evidence[0],evidence[2],"consequence","Private.")]
            } },"A second independent cause prevents automatic invalidation.");

            StoryPackage Compile(string name, params StoryEventRule[] timers)
            {
                var location=Path.Combine(folder.FullName,name);
                var ready=prepared with { EventRules=[..timers], Facts=timers.Select(t=>new FactDefinition
                    { Id=t.Add.Single(),Kind="event",Label="A reading changed." }).ToList() };
                EditionCompiler.Write(location,"channel","1.0","Channel","Author",ready,source,[actor]);
                return StoryPackage.Load(location);
            }
            Reading Start(StoryPackage edition) => edition.StartReading("as-"+actor);
            Reading Choose(StoryPackage edition, Reading state,string label) => StoryEngine.Apply(edition.Book,state,
                StoryEngine.Available(edition.Book,state).Single(a=>a.Label==label).Id);
            Reading Branch(StoryPackage edition) => Choose(edition,
                EditionPlaytest.Restore(Choose(edition,Start(edition),Story.Commit.Label)),Story.Pursue.Label);
            var normal = Compile("normal",rules);
            var baseline = Choose(normal,Start(normal),wait);
            var alternate = Branch(normal);
            Check.That(rules.All(r=>baseline.Facts.Contains(r.Add.Single())) &&
                rules.Take(3).All(r=>!alternate.Facts.Contains(r.Add.Single()) &&
                    alternate.Events.Any(e=>e.RuleId==r.Id && e.Outcome==EventOutcome.Cancelled)) &&
                rules.Skip(3).All(r=>alternate.Facts.Contains(r.Add.Single())),
                "Commit and reload cancel the direct and two dependent events while preserving disclosure, other timers and the skipped route.");
            var already = Compile("late",Timer("fill",2,3),Timer("sluice",1,14));
            var delayed = EditionPlaytest.Restore(Choose(already,Choose(already,Start(already),Story.Prepare.Label),wait));
            Check.That(delayed.Facts.Contains("outcome-fill") && !delayed.Facts.Contains("outcome-sluice") &&
                !StoryEngine.Available(already.Book,delayed).Any(a=>a.Label==Story.Commit.Label) &&
                StoryEngine.Available(already.Book,delayed).Any(a=>a.Label==Story.Withdraw.Label),
                "An already applied descendant closes commitment even while the direct event is still pending.");
            var ambiguous = Compile("ambiguous",Timer("sluice",1,3),Timer("first",2,4),Timer("second",2,6));
            var conflict = Branch(ambiguous);
            Check.That(!conflict.Facts.Contains("outcome-sluice") &&
                conflict.Facts.Contains("outcome-first") && conflict.Facts.Contains("outcome-second"),
                "Two timers with the same actor, exact quotation and site cannot be disambiguated.");
            Console.WriteLine("Passed causal event chains, competing triggers, late intervention and independent timers.");
        }
        finally { folder.Delete(true); }
    }

    private sealed class Writer : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            object answer=task==StoryTask.Prose
                ? new { story=data.TryGetProperty("from",out var from) && from.GetInt32()==1 ? Story : null }
                : new { causal=true,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
        }
    }
}
