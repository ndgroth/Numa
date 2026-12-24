using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ContinuationChecks
{
    private static readonly string[] Lines =
    [
        "Tavi looked at the switch for the eastern beacon.",
        "Tavi saw a narrow green stripe in the glass.",
        "Tavi watched the dispatch boat turn east at the signal.",
        "Tavi wrote the eastern arrival in the station log.",
        "Tavi heard the evening bell in the tower."
    ];
    private const string Private = "PRIVATE editorial cause";
    private const string Rewritten = "The space for the eastern arrival was still blank.";
    private static PreparedTurn Turn(string label,string alias,string result) => new(label,[alias],result);
    private static readonly HistoryStory Story = new(Private,"Keep the channel clear",
        Turn("Study the indicator","Read the dial","A black notch marked the centre."),
        Turn("Set aside the plan","Stop planning","The indicator swung back."),
        Turn("Hold the light","Leave the switch down","Tavi covered the switch with one palm."),
        "A warning light blinked against the brass rim.",
        Turn("Cover the lens","Shade the lens","The rim went dark."),
        Turn("Trust the switch","Leave the glass alone","The glass stayed uncovered."),
        "Nothing moved in the eastern channel.",
        new("End the watch","The shutters closed.","Night watch","The keeper turned from the window."),
        new("Keep the lens covered","No light escaped.","The cover","The canvas lay still."),
        new("Align the notch","The rim came level.","Safe bearing","The notch lined up with the edge of the canvas."),
        PursueMinutes:8,RelentMinutes:6);
    private static readonly PreparedTurn Examine = Turn("Examine the stripe","Inspect the green stripe","A hairline crack ran along it.");
    private static readonly PreparedTurn More = Turn("Stay until the bell","Finish the shift","Tavi turned toward the desk.");
    private static readonly CitedEnding Recall = new("Report the crack","The report specified the green stripe.","Fine line",
        "In the last light the crack was barely visible.");

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-continuation-");
        try
        {
            var source=new ImportedBook("Lamp.md","lamp",5,Lines.Select((line,i)=>
                new ImportedChapter(i+1,$"Watch {i+1}",[new($"folio-{i}",i+1,i+1,line)])).ToArray(),[]);
            var proof=Lines.Select((line,i)=>new StudioEvidence($"folio-{i}",line)).ToArray();
            ManuscriptThread Link(string id,int a,int b) => new(id,"service","A watch",
                [new(a+1,$"Mark {a}",proof[a]),new(b+1,$"Mark {b}",proof[b])]);
            var first=Link("lamp",0,2);
            var second=Link("arrival",2,3);
            var reading=new LiteraryReading(1,source.Sha256,5,5,Lines.Sum(s=>s.Length),
                proof.Select((e,i)=>new LiteraryObservation(i+1,e,i==0?"choice":"event","source",
                    "An observation.",["Tavi"],"Tavi",3)).ToArray())
            {
                Reviews=[new(first.Id,"arc","Checked",proof[0],proof[2],"consequence",Private),
                         new(second.Id,"arc","Checked",proof[2],proof[3],"consequence",Private)]
            };
            var draft=FullBookCompiler.CreateDraft(source,new("The lamp","Author","1911",["Tavi"])
                { Threads=[first,second] }) with { Literary=reading };
            var role=draft.Cast.Single(p=>p.Name=="Tavi").Id;
            draft=draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint!=role ? s : s with
            {
                Location="Tower",PlaceId="torch",Title=$"Tower watch {s.Chapter}",
                Passage=Lines[s.Chapter-1],Evidence=[proof[s.Chapter-1]], Present=[], Participants=[],
                InterventionAfter=null,InterventionQuote=null,Speech=[],Possessions=[],SituationChanges=null
            }).ToList() };
            var provider=new Writer();
            var initial=await AlternativeHistories.PrepareAsync(draft,source,provider,temp.FullName,null,default);
            Check.That(initial.Histories is {Version:1,Paths.Count:1},"the original shorter route remains readable");
            var prepared=await AlternativeHistories.ContinueAsync(initial,source,provider,temp.FullName,null,default);
            var trail=prepared.Histories!.Paths.Single().Continuation;
            Check.That(trail is { Encounters.Count:3 } && trail.Encounters.Select(e=>e.Treatment)
                .SequenceEqual(["preserve","replace","preserve"]) && trail.Encounters[0].Passage==Lines[1] &&
                trail.Encounters[1].Passage==Rewritten && trail.Encounters[^1].Passage==Lines[4] &&
                prepared.Histories is { Version:2, InvalidContinuations:0 } && provider.Continuations==2,
                "review distinguishes independent evidence from a consequence requiring new prose");
            var cached=await AlternativeHistories.ContinueAsync(initial,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            Check.That(cached.Histories!.Paths.Single().Continuation!.Fingerprint==trail!.Fingerprint,
                "continuation and independent review survive an offline resume");
            var moved=prepared with { Scenes=prepared.Scenes.Select(s=>s.Chapter==2 && s.Viewpoint==role ?
                s with { PlaceId="harbour" } : s).ToList() };
            Check.That(AlternativeHistories.Problems(moved,source).Count!=0,
                "an edited physical site cannot inherit approval from the original");
            var changed=prepared with { Histories=prepared.Histories with
            {
                Paths=[prepared.Histories.Paths[0] with { Continuation=trail with { Closing="A substituted ending." } }]
            }};
            Check.That(AlternativeHistories.Problems(changed,source).Count!=0,"unreviewed edits invalidate a continuation");
            foreach(var kind in new[]{"reject","late","rewrite","clock"})
            {
                var refused=await AlternativeHistories.ContinueAsync(initial,source,new Writer(kind),
                    Path.Combine(temp.FullName,kind),null,default);
                Check.That(refused.Histories!.Paths.Single().Continuation==null &&
                    refused.Histories.InvalidContinuations==(kind=="reject"?0:1),
                    "unsafe, out of order or overlong continuation retains the approved short route");
            }
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"watch","1.0","The lamp","Author",prepared,source,[role]);
            var package=StoryPackage.Load(directory);
            var book=package.Book;
            var opened=package.StartReading($"as-{role}");
            Reading Choose(Reading state,string text) => EditionPlaytest.Restore(StoryEngine.Apply(book,state,
                StoryEngine.MatchAction(StoryEngine.Available(book,state),text)!));
            var topic=EditionCompiler.HistoryKey(prepared.Histories.Paths.Single());
            var original=opened;
            foreach (var line in Lines.Skip(1))
            {
                var next=StoryEngine.Available(book,original).First(a=>a.Topic!=topic && a.To!=null &&
                    book.FindScene(a.To)?.ViewpointId==role);
                original=StoryEngine.Apply(book,original,next.Id);
                Check.That(book.FindScene(original.SceneId)!.Passage==line,"the untouched route still visits every original passage");
            }
            var firstScene=Choose(Choose(opened,Story.Commit.Label),Story.Pursue.Label);
            Check.That(book.FindScene(firstScene.SceneId)!.Passage==Lines[1],"an independent encounter retains its wording");
            string? earnedId=null;
            foreach (var inspect in new[]{true,false})
            {
                var stage=inspect ? Choose(firstScene,Examine.Aliases[0]) : firstScene;
                if (inspect) Check.That(StoryEngine.Available(book,stage).All(a=>a.Label!=Examine.Label),"one observation per route");
                var hinge=Choose(stage,trail.Encounters[0].Forward.Label);
                Check.That(hinge.Minute==opened.Minute+8,"intervening time is allocated, not charged twice");
                var replaced=Choose(hinge,More.Label);
                Check.That(book.FindScene(replaced.SceneId)!.Passage==Rewritten,"the impossible arrival is absent");
                var last=Choose(Choose(replaced,trail.Encounters[1].Forward.Label),trail.Encounters[2].Forward.Label);
                var recall=StoryEngine.Available(book,last).SingleOrDefault(a=>a.Label==Recall.Label);
                Check.That((recall!=null)==inspect && last.Minute==hinge.Minute+7,"only a saved observation unlocks the extra ending");
                if (inspect)
                {
                    earnedId=recall!.Id;
                    Check.That(book.FindScene(Choose(last,recall.Label).SceneId)!.Passage==Recall.Passage,"the earned ending is playable");
                }
                else Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,last,earnedId!),
                    "a skipped observation cannot be supplied by another reading");
            }
            var report=await EditionPlaytest.RunAsync(package,prepared,source:source);
            await HistoryComparisonChecks.RunAsync(prepared,source,directory,report);
            Check.That(report.Histories is { Continued:1,Verified:1,Preserved:2,Replaced:1,DistinctEndings:5,EarnedRecalls:1 } &&
                !File.ReadAllText(Path.Combine(directory,"book.json")).Contains(Private),
                "the verification separates real play from proposed encounters");
            Console.WriteLine("Passed retained encounters, invalidation, review fallback, extended objectives and five reachable endings.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Writer(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        internal int Continuations;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if(prompt.Contains("NUMA_ALTERNATIVE_HISTORY_V1"))
                return Reply(new {story=json.GetProperty("from").GetInt32()==1 ? Story : null});
            if(prompt.Contains("NUMA_ALTERNATIVE_HISTORY_REVIEW_V1"))
                return Reply(new {causal=true,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true});
            Continuations++;
            Check.That(!json.ToString().Contains(Private) && maxTokens<=4096,"private interpretations stay out of continuation prompts");
            if(prompt.Contains("NUMA_HISTORY_CONTINUATION_REVIEW"))
                return Reply(new {independence=true,continuity=mode!="reject",chronology=true,viewpoint=true,choices=true,voice=true});
            Check.That(prompt.Contains("NUMA_HISTORY_CONTINUATION") && json.GetProperty("opportunities").GetArrayLength()==3,
                "three candidate passages are supplied in order");
            return Reply(new {trail=new
            {
                stages=new object[]{
                    new {position=1,forward=Turn("Face the water","Watch the bay","The tide was turning."),investigate=Examine,
                        minutes=mode=="clock"?12:2},
                    new {position=2,title="The ledger",passage=mode=="rewrite"?Lines[3]:Rewritten,
                        forward=Turn("Leave the entry empty","Keep the line blank","Tavi drew a line through the box."),minutes=3},
                    new {position=mode=="late"?1:3,forward=Turn("Listen to the bell","Hear the chime","The last stroke faded."),minutes=4}},
                carryOn=More,closing="The log lay open at the foot of the stairs.",
                settle=new CitedEnding("Finish the entry","Tavi signed at the bottom.","The handover","The tower door clicked shut."),
                recall=Recall
            }});
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
