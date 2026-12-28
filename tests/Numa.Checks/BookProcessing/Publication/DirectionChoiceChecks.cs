using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class DirectionChoiceChecks
{
    private const string Private="A private interpretation of Nell's reasons.";
    private const string Ink="two violet lines";
    private const string Rubbing="a charcoal rubbing";
    private const string Compare="Compare the violet lines with the pier register";
    private const string Inspect="Hold the rubbing to the brass plate";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        string[] lines=[
            "Nell examined the chart beside the harbour.",
            "Nell opened the pier register at the booth.",
            "Nell recognized the brass plate by the gate."
        ];
        var chapters=lines.Select((text,i)=>new ImportedChapter(i+1,$"Day {i+1}",
            [new("slip-"+i,i+1,i+1,text)])).ToArray();
        var source=new ImportedBook("Landing.md",ManuscriptCast.Hash(chapters),3,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The landing","Writer","",["Nell"]));
        var actor=draft.Cast.Single(c=>c.Name=="Nell").Id;
        var evidence=lines.Select((text,i)=>new StudioEvidence("slip-"+i,text)).ToArray();
        SceneChoice Move(int i,string label,string outcome)=>
            new(label,outcome,"",null,null,"","") {ChoiceEvidence=evidence[i]};
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            List<SceneChoice> choices=i switch
            {
                0=>[Move(i,"Copy the route","Nell traced the route on paper with two violet lines."),
                    Move(i,"Wait","Nell waited."),Move(i,"Look back","Nell turned.")],
                1=>[Move(i,"Take an impression","Nell made a charcoal rubbing of the raised seal."),
                    Move(i,"Close the book","Nell paused.")],
                _=>[new("Continue as Nell","The moment passes.","",null,null,"","")]
            };
            scenes.Add(new(10*(i+1),i+1,actor,chapters[i].Title,"Port",text,[],[],[evidence[i]],[],choices)
                {RoleEnriched=i<2,SourceContext=text});
        }
        var windows=StudioSource.Windows(source).Count();
        var literary=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(l=>l.Length),[])
            {EmptyWindows=windows};
        DirectionTarget[] pairs=[
            new(actor,"Nell","narrative",2,20,evidence[1],1,10,evidence[0]),
            new(actor,"Nell","narrative",3,30,evidence[2],2,20,evidence[1])
        ];
        DirectionFinding[] findings=[
            new(1,"turning-point",Private,"The clerk's record might be routine.","examined the chart",
                "opened the pier register","supported","The record offers another point of comparison."),
            new(2,"turning-point","The plate may prompt a fresh comparison.","The plate might be familiar.",
                "pier register at the booth","recognized the brass plate","supported","Both locations bear official marks.")
        ];
        var direction=LiteraryDirection.Bind(source,pairs,findings,2);
        return (source,draft with { Scenes=scenes,Literary=literary,Direction=direction },actor);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var result=await ConsequenceEditing.ImproveAsync(draft,source,[actor],new Editor(),folder,null,default);
        return (source,result,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-direction-choices-");
        try
        {
            var (source,draft,actor)=Create();
            var issues=EditionCompiler.Check(draft,source,[actor]);
            Check.That(issues.Count==0 && LiteraryDirection.ApprovedTargets(draft,source).Count==2,
                "both independent readings bind to the original passages "+string.Join(", ",issues));
            Task<StudioDraft> Run(StudioDraft input,IStoryProvider editor,string slot)=>
                ConsequenceEditing.ImproveAsync(input,source,[actor],editor,Path.Combine(temp.FullName,slot),null,default);
            var editor=new Editor();
            var updated=await Run(draft,editor,"accepted");
            var report=updated.DecisionReview!;
            Check.That(report is {Version:2,Tested:4,Cosmetic:4,Proposed:2,Verified.Count:2,Probes.Count:4} &&
                report.Probes.Count(p=>p.After=="repaired")==2 &&
                report.Probes.Count(p=>p.Order==10 && (p.Choice=="Look back" || p.Alternative=="Look back"))==2 &&
                report.Verified.Select(v=>v.Order).Order().SequenceEqual([10,20]) &&
                report.Matches(updated) && editor.Calls==4,
                $"two targeted decisions on one route include all three alternatives and two proofs ({editor.Calls} calls, {report?.Tested} tested, {report?.Verified.Count} verified)");
            var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(updated,StudioWorkspace.Json),
                StudioWorkspace.Json)!;
            var recovered=await Run(draft,StudioModelCalls.CacheOnly,"accepted");
            Check.That(restored.DecisionReview!.Matches(restored) && recovered.DecisionReview?.Fingerprint==report!.Fingerprint &&
                !report.Matches(draft),"offline reuse and stored evidence remain bound to the retained scenes");
            var probes=report!.Probes!;
            var counterfeit=report with {Probes=[probes[0] with {After="observed"},..probes.Skip(1)]};
            var legacy=report with {Version=1,Probes=null,Fingerprint=null};
            Check.That(!counterfeit.Matches(updated) && !report.Matches(updated with {Direction=null}) &&
                !(report with {Probes=null}).Matches(updated) &&
                !(report with {Version=1}).Matches(updated) && legacy.Matches(updated),
                "forged or missing probe receipts fail while existing version one reports still open");

            var package=EditionCompiler.Rehearse(updated,source,[actor]);
            var finished=await EditionPlaytest.RunAsync(package,updated,source:source);
            var original=EditionCompiler.Rehearse(draft,source,[actor]);
            Check.That(finished.DecisionReplay is {Tested:2,Verified:2} review && review.Matches(report!) &&
                DecisionRepairCoverage.Measure(original,updated,source,default) is {Tested:2,Verified:0} &&
                !JsonSerializer.Serialize(review).Contains(Private),
                "finished-edition replay must recover each actual exclusive action, independent of the rehearsal");
            var book=package.Book;
            var entry=package.StartReading($"as-{actor}");
            Reading Take(Reading state,string label)=>EditionPlaytest.Restore(StoryEngine.Apply(book,state,
                StoryEngine.Available(book,state).Single(m=>m.Label==label).Id));
            var copied=Take(entry,"Copy the route");
            var passed=Take(entry,"Look back");
            var compared=Take(copied,Compare);
            var held=Take(compared,"Take an impression");
            var closed=Take(passed,"Close the book");
            Check.That(StoryEngine.Available(book,passed).All(m=>m.Label!=Compare) &&
                StoryEngine.Available(book,compared).All(m=>m.Label!=Compare) &&
                StoryEngine.Available(book,closed).All(m=>m.Label!=Inspect) &&
                StoryEngine.Available(book,Take(held,Inspect)).All(m=>m.Label!=Inspect) &&
                !JsonSerializer.Serialize(book).Contains(Private),
                "both earned actions run in a single reading and neither leaks onto the skipped route");

            var partial=await Run(draft,new Editor(veto:true),"declined");
            Check.That(partial.DecisionReview is {Verified:[{Opportunity:Compare}]} accepted &&
                accepted.Matches(partial) && accepted.Probes!.Single(p=>p.Order==20) is {Before:"cosmetic",After:"cosmetic"},
                "one rejected follow-up leaves the earlier independently verified decision intact");
            var target=draft.Direction!.Targets;
            var findings=draft.Direction.Findings;
            var readings=target.Select((t,i)=>new SpecialistFinding(i==0 ? "structure" : "world",actor,null,
                t.EarlierOrder,t.Order,t.EarlierChapter,t.Chapter,t.Earlier,t.Evidence,findings[i].Interpretation,
                findings[i].Alternative,"supported",findings[i].Reason,null)).ToArray();
            var specialists=draft with {Direction=null,Specialists=LiterarySpecialists.Bind(source,readings,2,0,0)};
            var developed=await Run(specialists,new Editor(),"specialists");
            Check.That(developed.DecisionReview is {Tested:4,Verified.Count:2} selected &&
                selected.Matches(developed) && !selected.Matches(developed with {Specialists=null}),
                "structure and world readings can independently nominate earned decisions and bind the proof");
            StudioDraft Reviewed(params SpecialistFinding[] suggestions)
            {
                var assignments=suggestions.Select(f=>new SpecialistAssignment(f.Area,f.EarlierChapter,f.Chapter,
                    "reviewed",null,null)).ToArray();
                return draft with { Direction=null,Specialists=LiterarySpecialists.Bind(source,suggestions,
                    assignments.Length,0,suggestions.Count(f=>f.Disputed),assignments) };
            }
            var design=readings[0] with { Area="interactive" };
            var cause=readings[1] with { Area="causality" };
            var revision=await Run(Reviewed(design,cause),new Editor(),"design");
            Check.That(revision.DecisionReview is {Tested:4,Verified.Count:2} tested && tested.Matches(revision),
                "interactive and causal nominations reach the same independent rehearsal and gameplay gate");
            var contested=design with { Area="continuity",Decision="ambiguous",Disputed=true,Resolution="unresolved" };
            var hold=Reviewed(design,cause,contested);
            Check.That(LiterarySpecialists.Valid(hold,source) &&
                (await Run(hold,new Editor(),"continuity")).DecisionReview==null,
                "a disputed continuity assessment protects both encounters from automatic revision");
            var whole=new WholeBookReview(2,source.Sha256,3,3,3,0,0,0,[])
                {Evidence=[target[0].Earlier,target[0].Evidence,target[1].Evidence]};
            var baseline=draft with { Literary=draft.Literary! with { WholeBook=whole } };
            var disputed=LiteraryDirection.Bind(source,[target[0],target[1] with {Area="consistency"}],
                [findings[0],findings[1] with {Kind="contradiction"}],2);
            var blocked=baseline with { Direction=disputed,Specialists=specialists.Specialists };
            var idle=new Editor();
            Check.That(LiteraryDirection.ChallengedScenes(blocked,source).Count==2 &&
                (await Run(blocked,idle,"blocked")).DecisionReview==null && idle.Calls==0,
                "a challenge at either end stops even an otherwise eligible automatic repair");
            var unchanged=await Run(baseline with {Direction=null},new Editor(),"ordinary");
            Check.That(unchanged.DecisionReview?.Tested==1 &&
                (await Run(draft with { Direction=null },idle,"none")).DecisionReview==null && idle.Calls==0,
                "untargeted reviews preserve the original one-site selection and source requirements");
            Console.WriteLine("Passed directed choice comparison, three alternatives, multiple decisions, protected testimony, retained replay and stale evidence.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Editor(bool veto=false) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            string data=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!data.Contains(Private) && !data.Contains("turning-point") && maxTokens<=720,
                "the private interpretation can prioritize a test without becoming a writing prompt");
            bool first=data.Contains(Ink);
            if (prompt.StartsWith("NUMA_EARNED_REVIEW",StringComparison.Ordinal))
                return Reply(new { grounded=true,exclusive=first || !veto,inCharacter=true,realTradeoff=true,
                    viewpointSafe=true,compatible=true });
            Check.That(prompt.StartsWith("NUMA_EARNED_DECISION",StringComparison.Ordinal),"unexpected editing stage");
            return Reply(new {opportunity=new
            {
                detail=first ? Ink : Rubbing,quote=first ? "pier register" : "brass plate",
                label=first ? Compare : Inspect,
                outcome=first ? "Nell checked the two violet lines against the pier register." :
                    "Nell aligned a charcoal rubbing with the brass plate.",
                motivation="Nell could test the marks against a second record.",
                cost="Passing this by leaves no personal copy to compare."
            }});
        }

        private static Task<JsonElement?> Reply(object value)=>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
