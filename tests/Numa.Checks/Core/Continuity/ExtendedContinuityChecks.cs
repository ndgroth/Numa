using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ExtendedContinuityChecks
{
    private const string Trust="I trust Lin to check the lamp before nightfall.";
    private const string Doubt="I cannot rely on Lin to check the lamp.";
    private const string Private="The silence left me wishing I had stayed outside.";
    private const string Opening="I wait for the lamp to come on at the edge of the pier. A boat leaves the quay and turns to follow the lights along the coast.";
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);

    internal static async Task RunAsync()
    {
        await CheckBranchesAsync();
        await CheckProbesAsync();
        await ExtendedMediaChecks.RunAsync();
        Console.WriteLine("Passed distant relationship changes, memory and confidence checks over 220 turns per fork, voice drift and replayable coverage probes.");
    }

    private static StoryPackage Crossing(bool opportunities)
    {
        const string first="A lamp shines.";
        var relation=new RelationshipAspect("protagonist","lin","dependability");
        var book=new BookEdition
        {
            Id="coast",Edition="1.0",FormatVersion=12,Title="The crossing",Description="A ferry ride.",
            Author="Writer",Cover="cover.png",StartScene="quay",NarrativeStyle=new()
            { Perspective="First person",Tense="Present",Tone="Quiet" },IncidentalPolicy=new(),
            Characters=[new(){Id="protagonist",Name="Vera"},new(){Id="lin",Name="Lin"}],
            Scenarios=[new(){Id="watch",Title="The watch",Scene="quay",InitialFacts=["trust"]}],
            Facts=[
                new(){Id="trust",Kind="relationship",Label=Trust,ReaderVisible=true,Relationship=relation},
                new(){Id="doubt",Kind="relationship",Label=Doubt,ReaderVisible=true,Relationship=relation}
            ],
            EventRules=opportunities ? [new("fog",null,"lin","quay","Close the hatch.")
                { OnEntry=["quay"],Delay=3,Discoveries=[new("quay","The hatch is closed.")] }] : [],
            Scenes=[
                new()
                {
                    Id="quay",Chapter=1,Title="The quay",Location="Harbour",ViewpointName="Vera",Passage=Opening,
                    People=[new(){ Id="lin",Name="Lin",SubjectName="Vera",ObservesActions=true,CanConverse=true,HearsSpeech=true }],
                    AllowIncidentalItems=true,
                    InitialPlacements=opportunities ? [new("map","chart","bench")] : [],
                    Surfaces=opportunities ? ["bench"] : [],
                    Actions=[
                        new(){ Id="interrupt",Label="Interrupt Lin",Passage="I interrupt Lin.",Add=["doubt"],
                            EmotionalEffect=new("lin","Embarrassed",Private,"Lin is silent.") },
                        new(){ Id="drill",Label="Practice the signal",Passage="I trace the signal in the air.",Minutes=1 },
                        new(){ Id="cross",Label="Cross the bay",Passage="I go aboard.",To="sea" }
                    ],
                    World=new()
                    {
                        Development=[new("practice","confidence","I need help.","I can manage.")
                            { Threshold=3,Experiences=[new("drill",1)] }],
                        Reality=new()
                        {
                            Impressions=[new("flag","protagonist","clue","The flag is green."){ ActionId="drill",Sense="sight" },
                                new("boat","lin","clue","The boat is leaking.") { Shareable=true }],
                            Reports=[new("boat","lin","protagonist",150,"Lin reports a leaking boat.")],
                            Dispositions=[new("worry","protagonist","fear","I breathe easily.","My breathing is shallow.")
                                { Experiences=[new("interrupt",2)],DecayMinutes=12 }]
                        }
                    }
                },
                new()
                {
                    Id="sea",Chapter=10,Title="Offshore",Location="Sea",ViewpointName="Vera",Passage=Trust,
                    Actions=[
                        new(){ Id="rely",Label="Rely on Lin",Passage="I leave the watch to Lin.",Requires=["trust"],To="port" },
                        new(){ Id="stay",Label="Keep watch",Passage="I finish my watch.",To="port" }
                    ]
                },
                new(){ Id="port",Chapter=11,Title="Arrival",Location="Port",Passage="I step ashore.",Ending=true }
            ]
        };
        if (opportunities)
        {
            book.Scenarios.Add(new() { Id="read",Title="Read the passage",Scene="page" });
            book.Scenes.Add(new()
            {
                Id="page",Title="A page",Location="Harbour",Chapter=1,ViewpointId="source-narrator",ViewpointName="Narrator",
                Passage=first+"\n\nA boat pulls out.",Interventions=[new("first",first.Length,"pause")],
                Actions=[new(){Id="pause",Label="Examine the light",Passage="Its light is steady."},
                    new(){Id="continue",Label="Continue",Passage="The shore draws away.",To="port"}]
            });
        }
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,Json),"""{"entries":[]}"""u8.ToArray());
    }

    private static async Task CheckBranchesAsync()
    {
        var package=Crossing(false);
        var book=package.Book;
        var edition=new PublishedBook(book,package.Guide,"test",new Dictionary<string,string>());
        var parent=PreviewNavigation.Open(edition,package.StartReading());
        var bytes=JsonSerializer.SerializeToUtf8Bytes(parent,Json);
        var sides=new List<SavedRun>();
        foreach (var changed in new[]{true,false})
        {
            var run=JsonSerializer.Deserialize<SavedRun>(bytes,Json)!;
            var probe=new LongRunEvaluation(book);
            var modified=new LongRunEvaluation(book);
            var style=new LongRunEvaluation(book);
            var brokenGrowth=new LongRunEvaluation(book);
            var brokenReport=new LongRunEvaluation(book);
            foreach (var evaluator in new[]{probe,modified,style,brokenGrowth,brokenReport}) evaluator.Observe(run);
            for (int i=0;i<220;i++)
            {
                var action=changed && i==0 ? "interrupt" : "drill";
                run=await PreviewNavigation.AdvanceAsync(edition,run,action,null,()=>null);
                if (i%64==0)
                    run=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run,Json),Json)!;
                probe.Observe(run);
                modified.Observe(run);
                if (i==6)
                {
                    var history=run.State.DevelopmentHistory.ToList();
                    history[^1]=history[^1] with { Previous=9 };
                    brokenGrowth.Observe(run with { State=run.State with { DevelopmentHistory=history } });
                    Check.That(brokenGrowth.Conflict is { Kind:"development-gap",Revision:7 },"detect a changed development baseline");
                }
                else if (i<6) brokenGrowth.Observe(run);
                if (brokenReport.Conflict==null)
                {
                    var entries=run.State.ExperienceHistory;
                    var reportIndex=entries.FindIndex(e=>e.Kind=="report");
                    if (reportIndex<0) brokenReport.Observe(run);
                    else
                    {
                        entries=entries.ToList();
                        entries[reportIndex]=entries[reportIndex] with { SubjectId="absent" };
                        brokenReport.Observe(run with { State=run.State with { ExperienceHistory=entries } });
                    }
                }

                // Recreate a mixed journal through the real framing function.
                // The observer must ignore all unchanged prepared moments.
                if (i is >=2 and <10 or 190)
                {
                    var wording=$"Dark. Still water, no lamp, my coat, two ropes. A bell. No boat. Another bell. My watch. Tick {i%188}.";
                    var scene=book.FindScene(run.State.SceneId)!;
                    var text=ReaderActions.ComposePassage(book,scene,scene,run.State,wording);
                    style.Observe(run with { Moments=[run.Moments[^1] with { Source="ai",Text=text }] });
                }
                else style.Observe(run);
            }
            var voice=style.Report().Voice;
            Check.That(voice is { GeneratedMoments:9,ComparedPassages:9,Windows:2,SustainedShifts:1,DistantRepetitions:1 } &&
                style.Report().Review.Any(s=>s.Kind=="sustained-rhythm-shift") &&
                style.Report().Review.Any(s=>s.Kind=="sustained-clause-shift"),
                "isolate synthetic generated wording from prepared turns and detect a distant repetition");
            run=await PreviewNavigation.AdvanceAsync(edition,run,"cross",null,()=>null);
            probe.Observe(run);
            var report=probe.Report();
            Check.That(report is { Turns:221,Chapters:2,Conflict:null,Voice.ComparedPassages:0,
                Characters.Developments:10,Characters.CrossChapterRevisits:>0,Characters.Reports:1 } &&
                brokenReport.Conflict is { Kind:"report-source",Revision:>=150 } &&
                report.Characters.DispositionChanges==(changed ? 3 : 0) &&
                report.Characters.EmotionalEncounters==(changed ? 1 : 0) &&
                report.Characters.ChangedJudgments==(changed ? 1 : 0) &&
                report.Review.Any(x=>x is { Kind:"prior-relationship",Revision:221,EarlierRevision:1 })==changed &&
                run.Moments[^1].Menu!.Any(c=>c.Id=="rely")!=changed,
                "only the branch that broke trust carries the changed response and stale opening");
            Check.That(!new[]{Trust,Doubt,Private}.Any(t=>JsonSerializer.Serialize(report,Json).Contains(t,StringComparison.Ordinal)),
                "long-run diagnostics contain no private wording");
            var inconsistent=run with { State=run.State with { Facts=[changed ? "trust" : "doubt"] } };
            modified.Observe(inconsistent);
            Check.That(modified.Conflict is { Kind:"fact-history",Revision:221 },"detect a fact silently copied from the other branch");
            sides.Add(run);
        }
        Check.That(bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(parent,Json)) &&
            sides[0].State.CharacterMemories.Any(m=>m.Item==Private) && sides[1].State.CharacterMemories.All(m=>m.Item!=Private),
            "the parent and sibling retain their own memory histories after repeated reloads");
    }

    private static async Task CheckProbesAsync()
    {
        foreach (var enabled in new[]{true,false})
        {
            var package=Crossing(enabled);
            var report=await VirtualReaders.RunAsync(package);
            var paths=report.Paths.ToDictionary(p=>p.Id);
            Check.That(report.Paths.Count<=20,"report stays replayable");
            var ids=enabled ? new[]{"intervention","objects","events"} : ["unmarked-passage","missing-object","idle-clock"];
            foreach (var id in ids)
            {
                var path=paths[id];
                Check.That(path.Status=="passed" && path.Steps.Count>0 &&
                    path.Steps.SequenceEqual((await VirtualReaders.ReplayAsync(Crossing(enabled),report,id)).Steps),
                    "exercise and replay real or unavailable opportunity "+id);
            }
            if (!enabled)
                Check.That(new[]{"intervention","objects","events"}.All(id=>paths[id].Status=="skipped"),
                    "an absence check cannot be reported as a successful positive probe");
            var source=paths["source"];
            var stale=source with { Evaluation=source.Evaluation! with { Turns=900 } };
            Check.That((await VirtualReaders.ReplayAsync(package,report with { Paths=[stale] },source.Id)).Failure?.Code=="contradiction",
                "a modified long-run report is detected at replay");
        }
    }
}
