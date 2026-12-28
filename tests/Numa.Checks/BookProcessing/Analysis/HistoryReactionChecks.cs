using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class HistoryReactionChecks
{
    private const string Opening="Nora saw Ivo waiting for her cue by the stage. Ivo looked at Nora.";
    private const string Lost="Nora heard Ivo start the solo too soon.";
    private const string Tail="Nora watched Ivo bow to an empty hall.";
    private const string Private="The private review of the conductor.";
    private const string Trigger="Ivo watched her hands.";
    private const string Knowledge="Nora showed me the slower beat.";
    private const string Behavior="Ivo began counting the beats on his fingers.";
    private const string Objective="Ivo now wants to find his own tempo before starting.";
    private static readonly PreparedTurn Contact=new("Show Ivo the slower beat",["Mark time for Ivo"],
        "Nora marked a long beat for Ivo with her hand.");
    private static readonly PreparedTurn Pause=new("Keep still for a minute",["Pause beside the stage"],
        "The stage lights hummed above her.");
    private static readonly HistoryStory Story=new(Private,"Delay the solo",
        new("Check the score",["Check the notes"],"Nora read the tempo mark."),
        new("Abandon the plan",["Set the plan aside"],"Nora looked up."),
        new("Hold back the cue",["Delay the signal"],"Nora held her hands apart."),
        "A pause opened in the music. "+Trigger,
        new("Keep the silence",["Maintain the pause"],"She counted out the rest."),
        new("Give the cue",["Start the music"],"She brought her hands down."),
        "The last chord hung in the air.",
        new("Finish the rehearsal","She stepped back.","A quiet close","The hall fell silent."),
        new("Repeat the rest","She counted again.","In time","The pause was longer this time."),
        new("Count from the score","She followed the notes.","The last bar","Each beat rang clear."),
        "I can give Ivo time.","I will leave the tempo to Ivo.",2,1);

    internal static async Task<(StudioDraft Draft,ImportedBook Source,AlternativeHistory Path)> PrepareAsync(string folder)
    {
        var source=new ImportedBook("Concert.md","test",3,[
            new(1,"The cue",[new("opening",1,1,Opening)]),
            new(2,"The solo",[new("effect",2,2,Lost)]),
            new(3,"The empty hall",[new("tail",3,3,Tail)])],[]);
        var draft=FullBookCompiler.CreateDraft(source,new("Concert","Author","1920",["Nora","Ivo"]));
        var role=draft.Cast.Single(c=>c.Name=="Nora").Id;
        var other=draft.Cast.Single(c=>c.Name=="Ivo").Id;
        var origin=draft.Scenes.FindIndex(s=>s.Viewpoint==role && s.Chapter==1);
        var first=new StudioEvidence("opening",Opening);
        var last=new StudioEvidence("tail",Tail);
        draft.Scenes[origin]=draft.Scenes[origin] with { Present=[other],Evidence=[first] };
        var path=new AlternativeHistory("tempo",role,draft.Scenes[origin].Order,1,2,first,new("effect",Lost),
            [last],other,Story,ManuscriptCast.Hash(Story));
        var writer=new Writer();
        var response=await HistoryReactions.PrepareAsync(draft,path,writer,folder,default)
            ?? throw new InvalidDataException("A verified gesture needs a playable response.");
        Check.That(writer.Calls==2,"a response needs one proposal and an independent review");
        var third=draft.Scenes.First(s=>s.Viewpoint==role && s.Chapter==3);
        var future=new HistoryFuture(1,"reviewed",
            new("Listen for the echo",["Hear the room"],"Nora waited for the sound to fade."),
            [new(3,third.Order,"replace",last,"An encore","Nora heard the last note break.",null)
                { PursuedPassage="Nora heard the last note hold." }],
            new("Leave the stage","Nora turned away.","The unlit hall","The doors closed behind her."),null,response);
        path=path with { Future=future };
        return (draft with { Histories=new(1,1,0,[path]) },source,path);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-history-reaction-");
        try
        {
            var folder=temp.FullName;
            var (draft,source,path)=await PrepareAsync(folder);
            var response=path.Future!.Reaction!;
            var saved=JsonSerializer.Deserialize<HistoryReaction>(JsonSerializer.Serialize(response))!;
            Check.That(HistoryReactions.Valid(draft,path,saved) &&
                !HistoryReactions.Valid(draft,path,saved with { Objective=Private }) &&
                !HistoryReactions.Valid(draft,path,saved with { ActorId=path.Viewpoint }) &&
                !HistoryReactions.Valid(draft,path with { Story=Story with { Dilemma=Tail } },saved),
                "reviewed reactions retain their precise evidence and reject stale branches or edits");
            var cached=await HistoryReactions.PrepareAsync(draft,path,StudioModelCalls.CacheOnly,folder,default);
            Check.That(cached?.Fingerprint==response.Fingerprint,"offline rebuild preserves a reviewed response");

            foreach (var fault in new[] { "declined","collision","indirect","copied","private","spoiler","invented","rejected" })
            {
                var invalid=new Writer(fault);
                var result=await HistoryReactions.PrepareAsync(draft,path,invalid,Path.Combine(folder,fault),default);
                Check.That(result==null && invalid.Calls==(fault=="rejected" ? 2 : 1),
                    $"a {fault} response leaves the existing alternative alone");
            }
            var writer=new Writer();
            var unavailable=draft with { Scenes=draft.Scenes.Select(s=>s with { Present=[] }).ToList() };
            Check.That(await HistoryReactions.PrepareAsync(unavailable,path,writer,folder,default)==null &&
                await HistoryReactions.PrepareAsync(draft,path with { Counterpart=null },writer,folder,default)==null &&
                await HistoryReactions.PrepareAsync(draft,path with { Story=Story with { Dilemma="A pause." } },
                    writer,folder,default)==null && writer.Calls==0,
                "no requests or new appearances for missing, absent or unsupported participants");
            using var stop=new CancellationTokenSource();
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>
                HistoryReactions.PrepareAsync(draft,path,writer,folder,stop.Token),"cancel before consulting the cache");
            var package=EditionCompiler.Rehearse(draft,source,[path.Viewpoint,response.ActorId]);
            Exercise(package,path,saved);
            Console.WriteLine("Passed reviewed character initiative, private memory, optional observation and replay.");
        }
        finally { temp.Delete(true); }
    }

    private static void Exercise(StoryPackage package,AlternativeHistory path,HistoryReaction response)
    {
        var book=package.Book;
        var start=package.StartReading($"as-{path.Viewpoint}");
        var contact=HistoryReactions.ContactId(path);
        var wait=HistoryReactions.WaitId(path);
        var id=HistoryReactions.EventId(path);
        Reading Choose(Reading state,string command) => StoryEngine.Apply(book,state,
            StoryEngine.MatchAction(StoryEngine.Available(book,state),command)!);
        Check.That(!JsonSerializer.Serialize(book).Contains(Objective,StringComparison.Ordinal) &&
            !StoryEngine.Available(book,start).Any(a=>a.Id==contact || a.Id==wait),
            "the inferred objective stays in Studio and the source offers neither hypothetical exchange");
        var commit=Choose(start,Story.Commit.Label);
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,commit,wait),
            "waiting for a response is unavailable before the encounter");
        var skipped=Choose(commit,Story.Relent.Label);
        Check.That(!skipped.Events.Any(e=>e.RuleId==id) &&
            !skipped.CharacterMemories.Any(m=>m.TriggerActionId==contact),"commitment alone gives nobody a memory");
        var told=EditionPlaytest.Restore(Choose(commit,Contact.Aliases[0]));
        var seen=book.EventRules.Single(r=>r.Id==id).ActorKnows.Single();
        Check.That(told.Facts.Contains(seen) && book.Facts.Single(f=>f.Id==seen) is { ReaderVisible:false } fact &&
            fact.KnownTo.SequenceEqual([response.ActorId]) && told.CharacterMemories.Single(m=>m.Item==Knowledge)
                is { Kind:"emotional-encounter" } memory && memory.CharacterId==response.ActorId &&
            memory.SubjectId==path.Viewpoint && memory.Emotion==response.Emotion &&
            told.Events.Single(e=>e.RuleId==id).Outcome==EventOutcome.Pending,
            "only the recipient retains the contact, and no response is forced by it");
        var watched=EditionPlaytest.Restore(Choose(told,Pause.Label));
        Check.That(watched.Minute==told.Minute+1 && watched.Events.Single(e=>e.RuleId==id).Outcome==EventOutcome.Applied &&
            watched.CharacterMemories.Any(m=>m.EventId==id && m.CharacterId==path.Viewpoint && m.Item==Behavior) &&
            !StoryEngine.Available(book,watched).Any(a=>a.Id==contact || a.Id==wait) &&
            !watched.Turns.Any(t=>t.Passage.Contains(Knowledge) || t.Passage.Contains(Objective)),
            "a sighted witness can see the independent act exactly once without reading private motives");
        var away=Choose(told,Story.Pursue.Label);
        Check.That(away.Events.Single(e=>e.RuleId==id).Outcome==EventOutcome.Applied &&
            !away.CharacterMemories.Any(m=>m.EventId==id && m.CharacterId==path.Viewpoint),
            "the other person can act while the reader leaves without granting the absent reader a sighting");
        Check.That(Choose(watched,Story.Relent.Label).SceneId==skipped.SceneId &&
            Choose(watched,Story.Pursue.Label).SceneId==away.SceneId && HistoryPlaytest.VerifiedFuture(package,path),
            "the response preserves both paths, optional observation and the entire changed future");
    }

    private sealed class Writer(string? fault=null) : IStoryProvider
    {
        public bool Enabled=>true;
        internal int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(instruction.Contains("NUMA_HISTORY_REACTION") && json.Contains(Opening) && json.Contains(Trigger) &&
                !json.Contains(Private) && !json.Contains(Lost) && !json.Contains(Tail) &&
                !json.Contains(Story.Reckoning) && maxTokens<=1100,"the reviewers only receive bounded local evidence");
            object reaction=new
            {
                trigger=fault=="invented" ? "Ivo reached for a baton." : Trigger,
                contact=fault switch
                {
                    "collision"=>Contact with { Aliases=[Story.Pursue.Label] },
                    "indirect"=>Contact with { Passage="She hummed to herself." },
                    _=>Contact
                },
                wait=Pause,knowledge=fault=="spoiler" ? Lost.TrimEnd('.') : Knowledge,emotion="Cautious relief",objective=Objective,
                behavior=fault switch { "copied"=>"Ivo listened. "+Tail,"private"=>"Ivo paused. "+Knowledge,_=>Behavior },
                reunion="Ivo greeted her with two measured taps."
            };
            object reply=task==StoryTask.Prose ? new { reaction=fault=="declined" ? null : reaction } :
                new { present=true,direct=true,@private=true,reconsidered=true,independent=fault!="rejected",
                    observable=true,compatible=true,language=true };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply,JsonSerializerOptions.Web));
        }
    }
}
