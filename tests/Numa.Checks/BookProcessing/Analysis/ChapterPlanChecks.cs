using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ChapterPlanChecks
{
    internal static Task RunAsync()
    {
        const string role="apprentice";
        const string name="Yuna";
        const string other="Val";
        const int length=105;
        const string move="Reach the quay";
        string Line(int number) => number switch
        {
            1 => "Yuna reached for the winch.",
            3 => "Yuna heard the sluice open.",
            32 => "Yuna saw that the walk to the quay took six minutes.",
            33 => "Yuna watched the gulls at the quay.",
            _ => $"Yuna checked mark {number} on the dial."
        };
        StudioEvidence Cite(int number) => new($"leaf-{number}",Line(number));
        var numbers=Enumerable.Range(1,length).ToArray();
        var manuscript=new ImportedBook("Tide.md","tide",length,numbers.Select(i=>
            new ImportedChapter(i,$"Watch {i}",[new(Cite(i).ParagraphId,i,i,Line(i))])).ToArray(),[]);
        var observations=numbers.Select(i=>new LiteraryObservation(i,Cite(i),"event","source",
            "PRIVATE interpretation",[name,other],i==23?other:name,2)).ToArray();
        var links=new List<DevelopmentReview>();
        var threads=new List<ManuscriptThread>();
        void Link(int earlier,int later,string relation="consequence",bool withheld=false)
        {
            var key=$"proof-{earlier}-{later}";
            threads.Add(new(key,"current","Water level",
                [new(earlier,"A mark.",Cite(earlier)),new(later,"The next mark.",Cite(later))]));
            links.Add(new(withheld ? null : key,withheld ? "withhold" : "arc","PRIVATE decision",Cite(earlier),Cite(later),relation,"PRIVATE reading"));
        }
        Link(1,3);
        for(int i=3;i<17;i++) Link(i,i+1);
        Link(17,104);
        Link(104,105);
        Link(82,105); // Another possible cause keeps this chapter disputed.
        Link(3,18,"disclosure");
        Link(18,19);
        Link(3,20,withheld:true);
        Link(3,23);
        Link(50,84);
        Link(84,101);
        var reading = new LiteraryReading(1,manuscript.Sha256,length,length,numbers.Sum(i=>Line(i).Length),observations) { Reviews=links };
        var panel=CausalReading.Panel(reading,numbers.Select(i=>new CausalPassage(i,i,i*10,Cite(i),name,false)).ToArray());
        Check.That(panel.Length==18 && panel.First().Chapter==1 && panel.Last().Chapter==length &&
            panel.Any(p=>p.Chapter==17) && panel.Any(p=>p.Chapter==104),
            "a bounded causal comparison keeps both ends of a distant reviewed pair");
        var route=numbers.Select(n=>new AdaptedScene(n*10,n,role,$"Reading {n}","The basin",Line(n),[],[],[Cite(n)],[],
            [new(move,"She walked on.","",null,null,"","")]) { PlaceId="basin" }).ToList();
        var draft=new StudioDraft(new("A year","Basin",["Water"],[],[Cite(1)]),
            [new(role,name,[],"Tide keeper.","","",[Cite(1)]),new("guide",other,[],"Guide.","","",[Cite(1)])],route)
            { IncludesCompleteSource=true, Literary=reading, Threads=threads };
        PreparedTurn action=new("Watch the water",["Study the level"],"The water stirred.");
        CitedEnding ending=new("Log it","She wrote in pencil.","The log","The book lay open.");
        var story=new HistoryStory("PRIVATE","Keep the basin dry",action,action,action,"The gate",action,action,
            "The tide",ending,ending,ending);
        var path=new AlternativeHistory(threads[0].Id,role,10,1,3,Cite(1),Cite(3),
            Enumerable.Range(4,12).Select(Cite).ToArray(),null,story,"fixture");
        var plan=AlternativeHistories.PlanChapters(draft,manuscript,path);
        Check.That(plan.Count==length-2 && plan.Select(p=>p.Chapter).SequenceEqual(numbers.Where(i=>i!=1 && i!=3)),
            "the plan covers every remaining source section except the existing reckoning");
        var byChapter=plan.ToDictionary(p=>p.Chapter);
        Check.That(byChapter[2] is { Treatment:"preserve",Order:20 } && byChapter[2].Passage==Line(2) &&
            byChapter[4] is { Treatment:"replace",Causes.Count:1 } && byChapter[4].Causes.Single()==Cite(3) &&
            byChapter[104] is { Treatment:"replace",Causes.Count:1 } && byChapter[104].Causes.Single()==Cite(17) &&
            AlternativeHistories.CausalDescendants(draft,path).Count==12,
            "a unique cause can outlive an old plan's twelve anchors without changing old timer semantics");
        Check.That(new[]{18,19,20,23,105}.All(i=>Unknown(byChapter[i])),
            "disclosure, unreviewed causality, hidden witnesses and competing causes reveal nothing to the writer");
        var recorded=path with
        {
            Continuation=new HistoryContinuation([],null,null,null,"fixture")
                { Reconstruction=new(1,plan,1,0) }
        };
        var consequences=AlternativeHistories.CausalDescendants(draft,recorded);
        Check.That(consequences.Contains(Cite(104)) && new[]{18,19,20,105}.All(n=>!consequences.Contains(Cite(n))),
            "a reconstructed timeline can invalidate late timers only on the unique causal chain");
        var withdrawn=draft with { Literary=reading with { Reviews=links.Where(l=>l.Later!=Cite(11)).ToArray() } };
        Check.That(!AlternativeHistories.CausalDescendants(withdrawn,recorded).Contains(Cite(104)),
            "recorded treatments cannot replace missing evidence when resolving timers");
        CausalFinding Conditional(int from,int to,int chapter,int result) =>
            new(from,to,"An earlier influence.","A possible factor.","A shared condition.","The result might still occur.",
                "conditional","A contributing factor alone cannot prove prevention.")
                { Context=new("contributor","before",Line(chapter),Line(result),[]) };
        var study=new CausalStudy(2,manuscript.Sha256,"",[new(role,
            new[]{3,4,8,50}.Select((n,i)=>new CausalPassage(i+1,n,n*10,Cite(n),name,true)).ToArray(),
            [Conditional(1,2,3,4),Conditional(2,4,4,50),Conditional(3,4,8,50)],0,0)]);
        var partial=draft with { Causality=study with { Fingerprint=ManuscriptCast.Hash(study) } };
        Check.That(CausalReading.Valid(partial,manuscript) &&
            AlternativeHistories.PlanChapters(partial,manuscript,path).Where(p=>p.Chapter is 4 or 50 or 84 or 101 or 104).All(Unknown) &&
            !AlternativeHistories.CausalDescendants(partial,recorded).Contains(Cite(104)),
            "a qualified prior cause blocks erasure through a broad thread and multiple contributors keep remote descendants uncertain");
        var changed=draft with { Scenes=route.Select(s=>s.Chapter switch
        {
            25 => s with { Present=["guide"] },
            26 => s with { Possessions=[new("token","Permit",role,Cite(26))] },
            27 => s with { Passage="An invented appearance." },
            28 => s with { Evidence=[Cite(29)] },
            29 => s with { InterventionAfter="another-activity" },
            _ => s
        }).Where(s=>s.Chapter!=30).ToList() };
        Check.That(AlternativeHistories.PlanChapters(changed,manuscript,path).Where(p=>p.Chapter is >=25 and <=30).All(Unknown),
            "missing or stateful scenes cannot provide unconditional preserved content");
        var shifted=manuscript with { Chapters=manuscript.Chapters.Select(c=>c.Number==8 ?
            c with {Paragraphs=[new(Cite(8).ParagraphId,8,8,"A different reading.")]} : c).ToArray() };
        Check.That(AlternativeHistories.PlanChapters(draft,shifted,path).Where(p=>p.Chapter is 8 or 9 or 104).All(Unknown) &&
            AlternativeHistories.PlanChapters(draft,manuscript with {Sha256="changed"},path).Count==0,
            "a stale anchor interrupts a chain and an outdated source cannot initiate a plan");

        var journey=new SpatialRoute(move,6);
        StudioDraft Walk(SpatialRoute leg,string basis="source",bool conditional=false) => draft with
        {
            Scenes=route.Select(s=>s.Chapter switch
            {
                32 => s with { World=new CitedSceneWorld {Routes=[new(leg,basis,Cite(32))]},
                    Choices=[s.Choices[0] with { Requires=conditional ? ["key"] : [] }] },
                2 or 33 or 34 => s with { PlaceId="quay", Location="The quay" },
                _ => s
            }).ToList()
        };
        var travelled=AlternativeHistories.PlanChapters(Walk(journey),manuscript,path).ToDictionary(p=>p.Chapter);
        Check.That(Unknown(travelled[2]) && travelled[33] is { Treatment:"preserve",Travel:{ FromOrder:320,Minutes:6 } } &&
            travelled[33].Travel!.Evidence==Cite(32) && travelled[34] is { Treatment:"preserve",Travel:null } &&
            Unknown(travelled[35]),"a cited journey changes the active site only from the last preserved scene");
        var plain=Walk(journey);
        plain=plain with {Scenes=plain.Scenes.Select(s=>s with {PlaceId=null}).ToList()};
        Check.That(AlternativeHistories.PlanChapters(plain,manuscript,path).Single(p=>p.Chapter==33)
                is { Treatment:"preserve",Travel:{ Minutes:6 } },
            "named locations on an unguarded source route do not need map identifiers");
        foreach(var invalid in new[]{Walk(journey with {BlockedBy=["fog"]}),Walk(journey,"inferred"),Walk(journey,conditional:true)})
            Check.That(Unknown(AlternativeHistories.PlanChapters(invalid,manuscript,path).Single(p=>p.Chapter==33)),
                "no contingent or inferred route grants travel in the changed history");
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        Check.Throws<OperationCanceledException>(()=>AlternativeHistories.PlanChapters(draft,manuscript,path,stop.Token),
            "chapter planning observes cancellation");
        Console.WriteLine("Passed 105-section chapter planning, transitive causes, hidden and missing evidence, and cited travel.");
        return Task.CompletedTask;
    }

    private static bool Unknown(ChapterPlan p) => p is { Treatment:"unknown",Evidence:null,Order:null,Title:null,
        Passage:null,Travel:null,Causes.Count:0 };
}
