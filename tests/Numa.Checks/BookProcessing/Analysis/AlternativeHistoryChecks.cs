using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class AlternativeHistoryChecks
{
    private const string Early = "Ada looked at Liv across the quay.";
    private const string Later = "Ada watched the ferry leave without Liv.";
    private const string Tail = "Liv said she had missed her appointment.";
    private const string Private = "PRIVATE dependency";
    private const string Frozen = "The engine stopped.";
    private static readonly HistoryStory Story = new(Private,"Keep the crossing open",
        new("Study the mooring rings",["Count the rings"],"Two rings were still bare."),
        new("Let the plan go",["Set the thought aside"],"She let her hand fall."),
        new("Signal the ferry to wait",["Hold the ferry"],"Ada gave the stop signal."),
        "The mooring line went slack. A man at the ramp wanted a decision.",
        new("Stand by Liv",["Insist on waiting"],"Ada kept her hand up."),
        new("Let the crew decide",["Yield to the crew"],"She left the signal to the crew."),
        "The ramp creaked against the jetty. The last stragglers had reached the quay.",
        new("Leave the crossing unsettled","She lowered her hand.","The long wait","Ada sat on the bench and listened to the ropes."),
        new("Ask for another minute","The crew waited.","A minute more","Liv put her foot on the ramp."),
        new("Signal the two free rings","A rope caught the second ring.","A second berth","The second ferry lay alongside while Liv crossed."),
        "I am ready to back Liv.","I leave Liv to her own devices.",6,5);

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-alternatives-");
        try
        {
            var source = new ImportedBook("Crossing.md","test",3,[
                new(1,"The quay",[new("opening",1,1,Early)]),
                new(2,"The ferry",[new("effect",2,2,Later)]),
                new(3,"Afterwards",[new("tail",3,3,Tail)])],[]);
            StudioEvidence start = new("opening",Early), end = new("effect",Later), tail = new("tail",Tail);
            var first = new ManuscriptThread("timetable","transport","Crossing",
                [new(1,"Ada saw Liv.",start),new(2,"The ferry sailed.",end)]);
            var second = new ManuscriptThread("work","work","Appointment",
                [new(2,"The ferry left.",end),new(3,"The appointment was missed.",tail)]);
            var reading = new LiteraryReading(1,source.Sha256,3,3,Early.Length+Later.Length+Tail.Length,
                [new(1,start,"choice","source","Ada saw Liv.",["Ada","Liv"],"Ada",3),
                 new(2,end,"event","source","Ada saw the ferry leave.",["Ada","Liv"],"Ada",3),
                 new(3,tail,"event","source","Liv missed the meeting.",["Liv"],"Liv",3)])
            {
                Reviews=[new(first.Id,"arc","Private comparison.",start,end,"consequence",Private),
                    new(second.Id,"arc","Private comparison.",end,tail,"consequence",Private)]
            };
            var draft = FullBookCompiler.CreateDraft(source,new("Crossing","Author","1911",["Ada","Liv"])
                { Threads=[first,second] }) with { Literary=reading };
            var actor = draft.Cast.Single(p => p.Name=="Ada").Id;
            var other = draft.Cast.Single(p => p.Name=="Liv").Id;
            draft = draft with { Scenes=draft.Scenes.Select(s => s.Viewpoint == actor ?
                s with { PlaceId="quay", Location="The quay" } : s).ToList() };
            var origin = draft.Scenes.FindIndex(s => s.Viewpoint == actor && s.Chapter==1);
            draft.Scenes[origin]=draft.Scenes[origin] with { Present=[other], Evidence=[start],
                Choices=[.. draft.Scenes[origin].Choices,new("Wait six minutes","The hands advanced.","",null,null,"","")
                    { Local=true,Minutes=6 }] };
            var originId = EditionCompiler.RouteSceneId(actor,0);
            var laterId = EditionCompiler.RouteSceneId(actor,1);
            draft = draft with
            {
                Facts=[new() { Id="sailed",Kind="event",Label="The ferry departed." },
                    new() { Id="closed",Kind="event",Label="The booking office closed." }],
                EventRules=[
                    new("departure",null,actor,laterId,"The scheduled departure.")
                    { OnEntry=[originId], Delay=5, Evidence=Later, Add=["sailed"] },
                    new("office",null,actor,laterId,"Close the office.")
                    { OnEntry=[originId], Delay=5, Evidence="The office closed.", Add=["closed"] }
                ]
            };
            var model = new Writer();
            var prepared = await AlternativeHistories.PrepareAsync(draft,source,model,temp.FullName,null,default);
            var path = prepared.Histories!.Paths.Single();
            Check.That(path.Dependencies.SequenceEqual([tail]) && path.Counterpart==other && model.Calls==2,
                "the editor maps exact downstream evidence and reviews the proposed route independently");
            var cached = await AlternativeHistories.PrepareAsync(draft,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            Check.That(cached.Histories!.Paths.Single().Fingerprint==path.Fingerprint,"reviewed histories can be recovered offline");
            var secret = draft with { Literary=reading with { Observations=reading.Observations.Select(o=>o.Chapter==2
                ? o with { Observer="Una" } : o).ToArray() } };
            Check.That((await AlternativeHistories.PrepareAsync(secret,source,model,temp.FullName,null,default)).Histories==null &&
                model.Calls==2,"an unrelated witness cannot become a dependency for the player");
            var invalid = prepared with { Histories=prepared.Histories with
                { Paths=[path with { Story=Story with { Reckoning=Frozen } }] } };
            Check.That(AlternativeHistories.Problems(invalid,source).Count>0,"editing a reviewed outcome invalidates its history");
            var rejected = await AlternativeHistories.PrepareAsync(draft,source,new Writer(reject:true),
                Path.Combine(temp.FullName,"reject"),null,default);
            Check.That(rejected.Histories is { Paths.Count:0 },"a rejected dependency grants no route");
            var bad = await AlternativeHistories.PrepareAsync(draft,source,new Writer(invalid:true),
                Path.Combine(temp.FullName,"invalid"),null,default);
            Check.That(bad.Histories is { InvalidReplies:1, Paths.Count:0 },"a broken alternative cannot remove the original route");
            using var stop=new CancellationTokenSource();
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(() => AlternativeHistories.PrepareAsync(
                draft,source,model,temp.FullName,null,stop.Token),"history preparation supports cancellation");

            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"crossing","1.0","Crossing","Author",prepared,source,[actor,other]);
            var package=StoryPackage.Load(directory);
            var book=package.Book;
            Check.That(!File.ReadAllText(Path.Combine(directory,"book.json")).Contains(Private) &&
                File.ReadAllText(Path.Combine(directory,"authoring","adaptation.json")).Contains(Private),
                "causal notes remain private");
            var opened=package.StartReading($"as-{actor}");
            var original=StoryEngine.Apply(book,opened,StoryEngine.Available(book,opened)
                .First(a=>a.To!=null && book.FindScene(a.To)?.ViewpointId==actor && a.Topic==null).Id);
            Check.That(book.FindScene(original.SceneId)!.Passage.Contains(Later),"skipping preserves the canonical event");
            var planned = Choose(opened,Story.Prepare.Aliases[0]);
            var tooLate = Choose(planned,"Wait six minutes");
            Check.That(tooLate.Facts.Contains("sailed") && !StoryEngine.Available(book,tooLate).Any(a=>a.Label==Story.Commit.Label),
                "an already realized consequence cannot be prevented retroactively");
            var committed = Choose(planned,Story.Commit.Label);
            Check.That(!StoryEngine.Available(book,committed).Any(a => a.To==original.SceneId) &&
                book.FindScene(committed.SceneId)!.Passage==Story.Dilemma,"a committed branch bypasses the prevented event");
            var pursued = EditionPlaytest.Restore(Choose(committed,Story.Pursue.Label));
            var yielded = Choose(committed,Story.Relent.Label);
            Check.That(!pursued.Facts.Contains("sailed") && pursued.Facts.Contains("closed") &&
                pursued.Events.Any(e=>e.RuleId=="departure" && e.Outcome==EventOutcome.Cancelled) &&
                pursued.Minute == opened.Minute+6, "only the evidenced pending event is invalidated as independent time advances");
            Check.That(Attitude(pursued)==Story.PursueStance && Attitude(yielded)==Story.RelentStance &&
                StoryEngine.CurrentBeats(book,pursued).Any(p=>p.ReaderVisible && p.ArcTitle==Story.Goal),
                "the same later moment reflects distinct durable stances and the ongoing objective");
            var combined = Choose(pursued,Story.Combine.Label);
            Check.That(book.FindScene(combined.SceneId)!.Passage==Story.Combine.Passage &&
                combined.Progress.Last().Change.Status=="resolved","two earned actions combine into an ending");
            var locked=combined.Turns[^1].ActionId;
            Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,yielded,locked),
                "a reader who abandoned the effort cannot invoke the combined outcome by ID");
            var test = await EditionPlaytest.RunAsync(package,prepared,source:source);
            Check.That(test.Histories is { Proposed:1,Reached:1,Verified:1,DistinctEndings:3 },
                "ordinary import testing compares all earnings and the no-intervention control");
            string? Attitude(Reading state) => book.Facts.Single(f=>state.Facts.Contains(f.Id) &&
                f.Relationship is { } relation && relation.From==actor && relation.To==other).Label;
            Reading Choose(Reading state,string words) => StoryEngine.Apply(book,state,
                StoryEngine.MatchAction(StoryEngine.Available(book,state),words)!);
            Console.WriteLine("Passed causal reconstruction, source route, commitments, social divergence and combined endings.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Writer(bool reject=false,bool invalid=false) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!json.Contains(Tail) && maxTokens<=4096,"only the two cited moments and local decision context reach the reviewers");
            if (task==StoryTask.Prose)
            {
                Check.That(instruction.Contains("NUMA_ALTERNATIVE_HISTORY_V1") && !json.Contains(Private) &&
                    json.Contains(Early) && json.Contains(Later),"private notes are excluded from the fiction prompt");
                return Reply(new {story=invalid ? Story with { Combine=Story.Fulfil } : Story});
            }
            Check.That(instruction.Contains("NUMA_ALTERNATIVE_HISTORY_REVIEW_V1") && task==StoryTask.Reasoning,"independent review");
            return Reply(new {causal=!reject,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true});
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
