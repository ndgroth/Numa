using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class AgencyPlaytestChecks
{
    internal static async Task RunAsync()
    {
        var book = Orchard();
        var probe = new AgencyPlaytest(book);
        AgencyTrial Pair(string first,string other,string? target="jade",string? site="porch") =>
            probe.Probe("gate",first,other,default,target,site);
        Check.That(Pair("blue","grey") is { Verified:true,Steps:2,FirstEarned:true,Suggested:true,
            LaterActionId:"jade",LaterSceneId:"porch" } &&
            Pair("blue","grey",null,null) is { Verified:true,Steps:1,LaterActionId:"call" },
            "A specific earned action must still be checked after an earlier exclusive response.");
        Check.That(Pair("grey","blue",null,null) is { Verified:true,FirstEarned:false } &&
            !Pair("grey","blue").Verified && !Pair("blue","grey","jade","farm").Verified,
            "The bypass branch and the wrong destination cannot earn credit for the requested link.");
        Check.That(Pair("etch","grey").Verified && Pair("etch","rest").Verified,
            "A local action can be followed by the same departure or compared with another local action.");
        void Expect(AgencyTrial result,string status,string situation) =>
            Check.That(result.Status == status,$"Expected {status} for {situation}, got {result.Status} after {result.Steps} steps.");
        Expect(Pair("chalk","grey"),"cosmetic","a private non-gating fact");
        Expect(Pair("barred","grey"),"unavailable","a blocked opening choice");
        Expect(Pair("chalk","grey",null,"missing"),"unreached","a missing target scene");
        Expect(Pair("grey","grey"),"rejected","identical choices");
        Expect(Pair("exit","grey"),"separated","divergent routes");
        Expect(probe.Probe("absent","blue","grey"),"rejected","an absent opening scene");
        Check.That(AgencyPlaytest.Probe(Orchard(ambiguous:true),"gate","blue","grey",default,"jade","porch").Status == "rejected" &&
            AgencyPlaytest.Probe(Orchard(erase:true),"gate","blue","grey",default,"jade","porch").Verified == false,
            "A different action with the same wording and an intervening loss of evidence both invalidate the claim.");
        Check.That(AgencyPlaytest.Probe(Orchard(distance:17),"gate","blue","grey",default,"jade","porch").Status == "limited",
            "A planned outcome outside the matched-step budget is not called cosmetic or verified.");
        Check.Throws<OperationCanceledException>(() => probe.Probe("gate","blue","grey",new(true)),
            "A cancelled trial cannot dispatch even a cached comparison.");
        CheckObservedEffects();
        CheckEditorialReplays();
        CheckOpeningReadiness();
        await CompiledAsync();
        Console.WriteLine("Passed reachable matched decisions, local actions, delayed exclusivity, rejection, reload and agency reporting.");
    }

    private static void CheckOpeningReadiness()
    {
        var book=Orchard();
        var visit=StoryEngine.Apply(book,StoryEngine.Start(book),"go");
        var scene=book.Scenes.Single(s=>s.Id==visit.SceneId);
        var pool=StoryEngine.Available(book,visit);
        Check.That(scene.Actions.Any(a=>a.Id=="barred") && !pool.Any(a=>a.Id=="barred"),
            "The independent opening fixture needs one decision with an unmet prerequisite.");
        var survey=new ImportReadiness.Survey();
        survey.Observe(scene,pool);
        var report=survey.Report(book,default);
        Check.That(report is { CharacterOpenings:1,OpeningsWithChoices:1,OpeningsWithAlternatives:1,SourceOpenings:0 } &&
            report.AuthoredDecisions==scene.Actions.Count && report.EligibleOpeningDecisions==scene.Actions.Count-1 &&
            report.PrincipalRoles+report.SupportingRoles+report.CameoRoles==1,
            "An unavailable decision must stay out of the eligible opening count.");
        var quiet=new ImportReadiness.Survey();
        var manuscript=new Scene { Id="folio",ViewpointId=FullBookCompiler.BaselineId,Ambience=StorySound.Silence,
            Image="private.png",Insets=[new("detail.png",new string('a',64),"a phrase","Hidden label","right")] };
        quiet.Observe(manuscript,[]);
        var inventory=quiet.Report(new() {Scenes=[manuscript,new() {Id="next",Ambience="rain"}]},default);
        Check.That(inventory is { SourceOpenings:1,CharacterOpenings:0,EligibleOpeningDecisions:0,
            ScenesWithPlates:1,InsetAnchors:1,ScenesWithSoundCues:1,SoundRecordings:0 } &&
            !inventory.Summary().Any(line=>line.Contains("private.png") || line.Contains("Hidden label")),
            "A manuscript-only import must distinguish media anchors from files without exposing editorial text.");
        Check.Throws<OperationCanceledException>(()=>quiet.Report(book,new(true)),"Cancelled readiness inventory.");
    }

    internal static void CheckEditorialReplays()
    {
        var book=Orchard();
        var probe=new AgencyPlaytest(book);
        var index=ThematicSite.Index(book,default);
        var walk=probe.WalkThemes(index,2,default);
        var detailed=probe.WalkThemes(index,null,default,true);
        Check.That(detailed.Pairs.Any(p=>p.After=="Trace the notch" &&
            (p.Choice=="Consult the sketch" || p.Control=="Consult the sketch")) &&
            !detailed.ParallelReadings().Any(),"the same-visit prerequisite must be played before a conditional action is compared");
        Check.That(walk.Visits==1 && walk.Pairs.Count is >0 and <=8 &&
            walk.Pairs.All(p=>p.Scene.Chapter==2 && p.Choice!="Consult the sketch" && p.Control!="Consult the sketch") &&
            walk.Pairs.Any(p=>p.Outcome.Verified && p.Earned=="Ask a farmer"),
            "a chapter walk uses eligible actions only and proves an earned choice");
        var gate=new InterpretationSite("gate","waits under the trees","blue");
        var later=new InterpretationSite("porch","Tovi waits","jade");
        var pair=new PairedInterpretation("The sketch",gate,later,"A practical precaution.","A private memento.","Where is the page used?");
        Check.That(pair.Valid(book) && !(pair with { First=gate with {Quote="A hidden thought"} }).Valid(book) &&
            !(pair with {Second=gate}).Valid(book) && probe.Inspect(gate,default).Played=="Tovi sketches." &&
            probe.Inspect(later,default).Played=="Tovi compares it.",
            "two independent openings require actual observed words and replayed actions");
        Check.That(new AgencyPlaytest(Orchard(erase:true)).Inspect(later,default).Played==null,
            "a later loss of the page cannot be repaired by carrying state between the comparisons");
    }

    private static void CheckObservedEffects()
    {
        var book=Orchard();
        var gate=book.Scenes.Single(s=>s.Id=="gate");
        book.Characters.AddRange([new() { Id="protagonist",Name="Tovi" },new() { Id="kir",Name="Kir" }]);
        gate.People.Add(new() { Id="kir",Name="Kir" });
        book.Facts.AddRange([
            new() { Id="hint",Kind="knowledge",Label="The cut is fresh.",ReaderVisible=true },
            new() { Id="trust",Kind="relationship",Label="Tovi trusts Kir.",ReaderVisible=true,
                Relationship=new("protagonist","kir","trust") },
            new() { Id="other",Kind="relationship",Label="Kir trusts Tovi.",ReaderVisible=true,
                Relationship=new("kir","protagonist","trust") }
        ]);
        book.Scenes.Add(new() { Id="meadow",Title="Windfall",Location="The orchard",ViewpointName="Tovi",
            Chapter=5,Ending=true,Passage="Tovi stays to gather the fruit." });
        gate.Actions.AddRange([
            new() { Id="heed",Label="Trust the warning",Passage="Tovi listens.",Add=["hint","trust"] },
            new() { Id="hidden",Label="Wait in place",Passage="The day passes.",Add=["other"] },
            new() { Id="harvest",Label="Begin picking",Passage="Tovi sets to work.",To="meadow" }
        ]);
        var before=StoryEngine.Apply(book,StoryEngine.Start(book),"go");
        Reading Try(string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,before,id));
        Check.That(AgencyPlaytest.ObserveEffects(book,gate,Try("heed"),Try("rest")) is
            { Personal:true,Interpersonal:true,Structural:false } &&
            AgencyPlaytest.ObserveEffects(book,gate,Try("hidden"),Try("rest"))==default &&
            AgencyPlaytest.ObserveEffects(book,gate,Try("harvest"),Try("exit")).Structural,
            "intervention levels compare real visible effects and distinct endings, leaving the other character's private stance out");
    }

    private static BookEdition Orchard(bool ambiguous=false,bool erase=false,int distance=2)
    {
        static Scene At(string id,int chapter,List<StoryAction> actions,bool ending=false) => new()
        {
            Id=id,Chapter=chapter,Title="The orchard",Location="The orchard",ViewpointName="Tovi",
            Passage="Tovi waits under the trees.",Actions=actions,Ending=ending
        };
        var book = new BookEdition
        {
            Id="orchard",Title="Windfall",Author="Writer",Edition="1.0",FormatVersion=12,Cover="cover.png",
            Description="An orchard at dusk.",StartScene="dawn",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },
            Facts=[
                new() { Id="page",Kind="event",Label="The page." },
                new() { Id="signal",Kind="event",Label="A signal." },
                new() { Id="dust",Kind="event",Label="Private observation." }
            ],
            Scenes=[
                At("dawn",1,[new() { Id="go",Label="Follow the path",Passage="Tovi walks.",To="gate" }]),
                At("gate",2,[
                    new() { Id="grey",Label="Look away",Passage="Tovi looks away.",To="farm" },
                    new() { Id="blue",Label="Sketch the notch",Passage="Tovi sketches.",Add=["signal","page"],To="farm" },
                    new() { Id="chalk",Label="Walk slowly",Passage="Tovi walks on.",Add=["dust"],To="farm" },
                    new() { Id="etch",Label="Trace the notch",Passage="Tovi traces a line.",Add=["page"] },
                    new() { Id="rest",Label="Rest under a tree",Passage="Tovi sits down." },
                    new() { Id="barred",Label="Consult the sketch",Passage="Tovi consults it.",Requires=["page"],To="farm" },
                    new() { Id="exit",Label="Leave the gate",Passage="Tovi leaves.",To="home" }
                ])
            ]
        };
        for (int i=1;i<distance;i++)
        {
            var next=i+1==distance ? "porch" : $"tree-{i+1}";
            var scene = At(i==1 ? "farm" : $"tree-{i}",i+2,[
                new() { Id="step",Label="Walk onward",Passage="Tovi walks on.",To=next,Remove=erase ? ["page"] : [] }
            ]);
            if (i==1) scene.Actions.Add(new() { Id="call",Label="Ask a farmer",Passage="Tovi asks.",Requires=["signal"] });
            book.Scenes.Add(scene);
        }
        var porch = At("porch",distance+2,[
            new() { Id="jade",Label="Compare the notch",Passage="Tovi compares it.",Requires=["page"],Remove=["page"] },
            new() { Id="end",Label="Go inside",Passage="Tovi goes inside.",To="home" }
        ]);
        if (ambiguous) porch.Actions.Add(new() { Id="other",Label="Compare the notch",Passage="A different notch.",Forbids=["page"] });
        book.Scenes.Add(porch);
        book.Scenes.Add(At("home",distance+3,[],true));
        return book;
    }

    private static async Task CompiledAsync()
    {
        const string opening = "Vera saw a coil of twine on the window ledge.";
        const string closing = "Vera checked the new parcel at the door.";
        var source = new ImportedBook("Twine.md",new string('f',64),2,[
            new(1,"The window",[new("ledge",1,1,opening)]),new(2,"The parcel",[new("door",2,2,closing)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("Twine","Author","",["Vera"])) with
        {
            Literary=new(1,source.Sha256,2,2,opening.Length+closing.Length,[]) { EmptyWindows=2 }
        };
        var actor = draft.Cast.Single(p => p.Name=="Vera").Id;
        var route = draft.Scenes.Where(s => s.Viewpoint == actor).OrderBy(s => s.Order).ToArray();
        const string first="Trace the twine", second="Inspect the ledge", later="Compare the parcel string";
        route[0].Choices.Add(new(first,"Vera traces the twist of the twine.","",null,null,later,
            "Vera compares the twist with the parcel string.")
            { ChoiceEvidence=route[0].Evidence[0],CallbackTarget=new(route[1].Order,route[1].Evidence[0]) });
        route[0].Choices.Add(new(second,"Vera looks along the ledge.","",null,null,"","")
            { ChoiceEvidence=route[0].Evidence[0] });
        var temp = Directory.CreateTempSubdirectory("numa-agency-probes-");
        try
        {
            EditionCompiler.Write(temp.FullName,"twine","1.0","Twine","Author",draft,source,[actor]);
            var package = StoryPackage.Load(temp.FullName);
            var scene = package.Book.Scenes.Single(s => s.Actions.Any(a => a.Label == first));
            string Id(string label) => scene.Actions.Single(a => a.Label == label).Id;
            var target = package.Book.Scenes.Single(s => s.Actions.Any(a => a.Label == later));
            var follow = target.Actions.Single(a => a.Label == later);
            Check.That(AgencyPlaytest.Probe(package,scene.Id,Id(first),Id(second),default,follow.Id,target.Id).Verified,
                "The package probe reaches the real opening and plays the requested follow-up after reload.");
            var report = await EditionPlaytest.RunAsync(package,draft,source:source);
            Check.That(report.Readiness is { Version:1,CharacterOpenings:1,OpeningsWithAlternatives:1,
                    SourceOpenings:1,EligibleOpeningDecisions:>=2,AuthoredDecisions:>=2 },
                "The compiled opening report must use both actual entry routes and the live character action pool.");
            var oldReport=JsonSerializer.Serialize(report with {Readiness=null},StudioWorkspace.Json);
            Check.That(!oldReport.Contains("\"readiness\":") &&
                JsonSerializer.Deserialize<EditionPlaytestReport>(oldReport,StudioWorkspace.Json)?.Readiness==null &&
                JsonSerializer.Deserialize<EditionPlaytestReport>(JsonSerializer.Serialize(report,StudioWorkspace.Json),
                    StudioWorkspace.Json)?.Readiness==report.Readiness &&
                !JsonSerializer.Serialize(report.Readiness,StudioWorkspace.Json).Contains("Vera"),
                "Readiness must remain aggregate, round-trip and remain optional on earlier reports.");
            Check.That(report.Agency is { Verified:>0,VerifiedViewpoints:1,ComparedViewpoints:1,
                    Interventions.Narrative:>0 } sample &&
                sample.Compared+sample.Unavailable+sample.Rejected+sample.Unreached == sample.Selected &&
                report.Intelligence!.Measures.Single(m => m.Dimension=="Earned decisions").Passed == sample.Verified &&
                report.Editorial!.Checks.Single(c => c.Area=="Reader agency").Evidence.Contains("exclusive action"),
                "Published-route sampling, intelligence and editorial quality share the same verified count.");
            var aggregate = JsonSerializer.Serialize(report.Agency,StudioWorkspace.Json);
            var legacy = JsonSerializer.Serialize(report with { Agency=null },StudioWorkspace.Json);
            Check.That(!aggregate.Contains(actor) && !aggregate.Contains(first) && !aggregate.Contains(follow.Id) &&
                !legacy.Contains("\"agency\":") && JsonSerializer.Deserialize<EditionPlaytestReport>(legacy,StudioWorkspace.Json)?.Agency==null,
                "Agency reporting is aggregate-only and older playtests still load.");
        }
        finally { temp.Delete(true); }
    }
}
