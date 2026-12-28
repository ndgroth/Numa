using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EditorialAccuracyChecks
{
    internal static async Task RunAsync()
    {
        const string first = "Mal borrowed the boat from Elin for 12 days.";
        const string last = "After 12 days Mal gave the boat back to Elin.";
        var source = new ImportedBook("Lake.md","source-test",2,[
            new(1,"On the water",[new("left",1,1,first)]),
            new(2,"The shore",[new("right",2,2,last)])],[]);
        var a = new StudioEvidence("left",first);
        var b = new StudioEvidence("right",last);
        var reading = new LiteraryReading(1,source.Sha256,2,2,first.Length+last.Length,[
            new(1,a,"event","source","The loan.",["Mal"],"Mal",1),
            new(2,b,"event","source","The return.",["Mal"],"Mal",2)]);
        var supported = new EditorialEvidence("borrowed the boat","gave the boat back",
            "The loan can signify trust or a practical agreement.",true,true,true,true,true,true,true,"The boat was returned.");
        var temp = Directory.CreateTempSubdirectory("numa-accuracy-");
        try
        {
            async Task<LiteraryReading> Read(string folder,EditorialEvidence proof,bool invalidQuantity=false)
            {
                var writer = new Reader(invalidQuantity);
                var critic = new Critic(proof);
                var models = new EditorialModels(writer,critic);
                var result = await WholeBookAnalysis.AssessAsync(source,reading,models,temp.CreateSubdirectory(folder).FullName,null,default);
                Check.That(writer.Calls is 2 or 3 && critic.Calls == 2 && WholeBookAnalysis.Valid(result.WholeBook!,source),
                    "The review and factual checks use the independent critic, not the proposing model.");
                return result;
            }
            var accepted = await Read("accepted",supported);
            Check.That(accepted.WholeBook is { Version:2, Findings:[{ Decision:"supported", Verification:not null }] } &&
                accepted.Observations.All(o => o.Importance == 3),"Both endpoints are grounded before retrieval changes.");
            var invalid = new[]
            {
                supported with { Ownership=false },supported with { Chronology=false },supported with { Participants=false },
                supported with { Quantities=false },supported with { Causality=false },supported with { Distinct=false },
                supported with { Grounded=false },supported with { EarlierWords="gave the boat back" },
                supported with { LaterWords="never returned" },supported with { Difference="" }
            };
            foreach (var (index,proof) in invalid.Index())
            {
                var check = await Read($"failure-{index}",proof);
                Check.That(check.WholeBook!.Findings is [{ Decision:"withheld" }] &&
                    check.Observations.SequenceEqual(reading.Observations),
                    "Any failed factual test, missing alternative or mismatched excerpt blocks promotion.");
            }
            var fictitious = await Read("number",supported,invalidQuantity:true);
            Check.That(fictitious.WholeBook!.Findings is [{ Decision:"withheld" }] &&
                !EditorialEvidenceChecks.HasSourceFigures("2 days",first,last) &&
                !EditorialEvidenceChecks.HasSourceFigures("12 days","12.5 days",""),
                "A number absent from both excerpts cannot be approved by a model.");
            var repairing = new Reader(true,true);
            var rechecking = new Critic(supported);
            var fixedReading = await WholeBookAnalysis.AssessAsync(source,reading,new EditorialModels(repairing,rechecking),
                temp.CreateSubdirectory("narrow").FullName,null,default);
            Check.That(repairing.Calls == 3 && rechecking.Calls == 4 &&
                fixedReading.WholeBook is { Findings:[{ Revised:true,Decision:"supported",Interpretation:"The loan lasted 12 days." }] },
                "Only a corrected claim passing both the new judgment and the new evidence check may replace a failed reading.");
            var book = accepted.WholeBook!;
            var finding = book.Findings.Single();
            Check.That(!WholeBookAnalysis.Valid(book with { Findings=[finding with { Verification=null }] },source) &&
                !WholeBookAnalysis.Valid(book with { Findings=[finding with { Verification=supported with { Ownership=false } }] },source) &&
                !WholeBookAnalysis.Valid(book with { Version=1,Findings=[finding with { Verification=null }] },source) &&
                WholeBookAnalysis.Valid(book with { Version=1,Hierarchy=null,Findings=[finding with { Verification=null }] },source),
                "Current findings require verified wording. Existing private reports can still be read.");

            var insight = new ReadingInsight("theme","inference","A loan of 12 days.","gesture",3,b,a);
            var prior = CloseReading.Apply(reading,new(1,[insight],2,0,null));
            var checkedReading = await EditorialEvidenceChecks.CheckCloseAsync(reading,prior,
                new Critic(supported with { Difference="",Ownership=false }),temp.FullName,default);
            Check.That(checkedReading.Assessment is { Findings.Count:0,RejectedFindings:1 } &&
                checkedReading.Observations.SequenceEqual(reading.Observations),
                "A failed close reading loses its original priority and cannot guide adaptation.");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed independent editorial roles, exact evidence, chronology, quantities, ownership, participants, competing readings and causality.");
    }

    private sealed class Reader(bool invalidQuantity,bool correct=false) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            if (correct && instruction.StartsWith("NUMA_WHOLE_REVISION"))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { revisions=new[]
                    { new { id=1,interpretation="The loan lasted 12 days.",alternative="The loan reflects practical need." } } }));
            if (instruction.StartsWith("NUMA_WHOLE_REVISION"))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { revisions=Array.Empty<object>() }));
            Check.That(instruction.StartsWith("NUMA_WHOLE_BOOK"),"Only interpretation requests reach the reader.");
            var item = new WholeBookAnalysis.Proposal("theme",1,2,invalidQuantity ? "A loan for 2 days." : "A loan for 12 days.",
                "The loan reflects practical need.");
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                { findings=Calls == 1 ? new[] { item } : [] },JsonSerializerOptions.Web));
        }
    }

    private sealed class Critic(EditorialEvidence proof) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            object response = instruction.StartsWith("NUMA_WHOLE_CRITIC")
                ? new { verdicts=new[] { new WholeBookAnalysis.Verdict(1,"supported","The item came back.") } }
                : instruction.StartsWith("NUMA_TEXTUAL_EVIDENCE")
                    ? new { checks=new[] { new { id=1,check=proof } } }
                    : throw new InvalidOperationException("The critic cannot propose an interpretation.");
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(response,JsonSerializerOptions.Web));
        }
    }
}
