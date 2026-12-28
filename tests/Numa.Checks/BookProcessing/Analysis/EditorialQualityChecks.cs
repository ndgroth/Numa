using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class EditorialQualityChecks
{
    internal static async Task RunAsync()
    {
        const string first = "Lidia tied a blue ribbon around the damaged chair.";
        const string last = "Lidia found the blue ribbon around a repaired chair.";
        const string note = "PRIVATE possible reconciliation";
        var source = new ImportedBook("Ribbon.md",new string('b',64),2,
            [new(1,"The attic",[new("birch",1,1,first)]),new(2,"The workshop",[new("ash",2,2,last)])],[]);
        var a = new StudioEvidence("birch",first);
        var b = new StudioEvidence("ash",last);
        var assessment = new ReadingAssessment(1,[new("theme","inference",note,"gesture",2,b,a)],2,0,null);
        var finding = new WholeBookFinding("motif",note,"The ribbon identifies a repair.","supported",
            "The same material appears in both chapters.",a,b,null,false);
        var whole = new WholeBookReview(1,source.Sha256,2,2,2,1,0,0,[finding]) { Evidence=[a,b] };
        var reading = new LiteraryReading(1,source.Sha256,2,2,first.Length + last.Length,
            [new(1,a,"clue","source","The damaged chair.",["Lidia"],"Lidia",2),
             new(2,b,"revelation","source","The repaired chair.",["Lidia"],"Lidia",2)])
            { Assessment=assessment, WholeBook=whole };
        var draft = FullBookCompiler.CreateDraft(source,new("The ribbon","Writer","",["Lidia"])) with { Literary=reading };
        var actor = draft.Cast.Single(p => p.Name == "Lidia").Id;
        var folder = Directory.CreateTempSubdirectory("numa-editorial-");
        try
        {
            EditionCompiler.Write(folder.FullName,"ribbon","1.0","The ribbon","Writer",draft,source,[actor]);
            var report = await EditionPlaytest.RunAsync(StoryPackage.Load(folder.FullName),draft,source:source);
            var quality = report.Editorial!;
            static string Status(EditorialQuality work,string area) => work.Checks.Single(c => c.Area == area).Status;
            Check.That(quality is { Version:1 } && quality.SourceHash == source.Sha256 &&
                Status(quality,"Manuscript coverage") == "Checked" && Status(quality,"Close reading") == "Checked" &&
                Status(quality,"Whole-book interpretation") == "Checked" &&
                Status(quality,"Dialogue voice") == "Unmeasured" && Status(quality,"Reviewed consequences") == "Unmeasured" &&
                quality.Checks.All(c => !string.IsNullOrWhiteSpace(c.NextCheck)),
                "The compiler and playtest report reviewed evidence without certifying absent dialogue or callbacks.");
            var json = JsonSerializer.Serialize(quality,StudioWorkspace.Json);
            Check.That(!json.Contains(note) && !json.Contains("Lidia") && !json.Contains(first) &&
                !File.ReadAllText(Path.Combine(folder.FullName,"book.json")).Contains(note) &&
                JsonSerializer.Deserialize<EditorialQuality>(json,StudioWorkspace.Json)!.Checks.SequenceEqual(quality.Checks),
                "Only aggregate editorial evidence survives serialization and the reading keeps private judgments out.");
            var legacy = JsonSerializer.Serialize(report with { Editorial=null },StudioWorkspace.Json);
            Check.That(!legacy.Contains("\"editorial\":") &&
                JsonSerializer.Deserialize<EditionPlaytestReport>(legacy,StudioWorkspace.Json)?.Editorial == null,
                "Reports written before editorial assessment remain readable.");

            EditorialQuality Evaluate(LiteraryReading changed,EditionPlaytestReport? result = null) =>
                EditorialQuality.Measure(source,draft with { Literary=changed },result ?? report);
            var missing = Evaluate(reading with { Assessment=null,WholeBook=null },report with
                { VirtualReaders=null,ChoiceComparisons=[],Intelligence=report.Intelligence! with { CosmeticPairs=0,InconclusivePairs=0 } });
            Check.That(Status(missing,"Close reading") == "Unmeasured" && Status(missing,"Whole-book interpretation") == "Unmeasured" &&
                Status(missing,"Reader agency") == "Unmeasured" && Status(missing,"Continuity and disclosure") == "Unmeasured",
                "No assessment, choices or replay evidence means the corresponding checks remain unmeasured.");
            var mixed = Evaluate(reading with
            {
                Assessment=assessment with { PartialPasses=1,RejectedFindings=1 },
                WholeBook=whole with { Findings=[finding with { Decision="ambiguous" }] }
            },report with { Quality=report.Quality! with { PriorityCount=1, Issues=new Dictionary<string,int> { ["Knowledge leaks"]=1 } } });
            Check.That(mixed.Checks[0].Status == "Incomplete" && Status(mixed,"Close reading") == "Incomplete" &&
                Status(mixed,"Whole-book interpretation") == "Review" && Status(mixed,"Continuity and disclosure") == "Review" &&
                Status(mixed,"Import priorities") == "Review",
                "Rejected findings, ambiguity, import priorities and a disclosure warning retain independent judgments.");
            var unsupported = reading with { Assessment=assessment with { Findings=[assessment.Findings[0] with
                { Evidence=new StudioEvidence("ash","An invented conclusion.") }] } };
            Check.That(Evaluate(unsupported).Checks is [{ Status:"Incomplete" }] &&
                Evaluate(reading with { WholeBook=whole with { SourceHash="old" } }).Checks is [{ Status:"Incomplete" }] &&
                Evaluate(reading,report with { Quality=report.Quality! with { SourceSha256="old" } }).Checks is [{ Status:"Incomplete" }],
                "A fabricated passage or stale manuscript invalidates the assessment.");

            var linked = reading with { Reviews=[new("visit","accept","The item returns.",a,b,"change",note)] };
            var trial = new ThreadTrial(1,2,actor,"visit","a","b",false,2,true,true,false,"verified");
            EditorialCheck Review(params ThreadTrial[] trials) => Evaluate(linked,report with
                { ThreadDecisions=new(1,1,0,trials.Length,trials) }).Checks.Single(c => c.Area == "Reviewed consequences");
            Check.That(Review(trial with { ThreadId="other" }).Status == "Review" &&
                Review(trial,trial with { Alternative=true }) is { Status:"Checked" } completed &&
                completed.Evidence.StartsWith("1 of 1",StringComparison.Ordinal) &&
                Review(trial,trial with { Alternative=true,Result="not-reached" }).Status == "Review",
                "Multiple branches of one thread cannot inflate verified links or hide an unreached branch.");
            Check.Throws<OperationCanceledException>(() => EditorialQuality.Measure(source,draft,report,new(true)),
                "Cancellation stops editorial checks before revalidating the source.");
        }
        finally { folder.Delete(true); }
        Console.WriteLine("Passed source-bound editorial checks, missing measurements, sampled follow-ups and private findings.");
    }
}
