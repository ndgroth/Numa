using System.Net;
using System.Text.Json;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class ConsequencePlanDisplayChecks
{
    internal static async Task RunAsync()
    {
        const string opening = "Mina examined the parcel. The wax stamp and the brass clasp were still there. Roan held the lamp.";
        const string later = "Mina opened the register. A yellow seal and a drawing of the buckle appeared side by side. Roan waited.";
        const string privateReason = "Mina suspects a <forged> seal.";
        const string privateMemory = "I thought Mina distrusted me.";
        var root = Directory.CreateTempSubdirectory("numa-plan-display-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var project = new StudioProject(Guid.NewGuid(),"The parcel","Author","parcel","1.0","","Mina",
                "Parcel.md",2,2,2,DateTimeOffset.UtcNow,Draft:"v1",Build:null);
            var workspace = host.Workspace;
            var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            var source = new ImportedBook(project.Pdf,new string('d',64),2,[
                new(1,"The lamp",[new("box",1,1,opening)]),new(2,"The register",[new("book",2,2,later)])],[]);
            var original = FullBookCompiler.CreateDraft(source,new(project.Title,project.Author,project.Period,["Mina"]));
            var actor = original.Cast.Single(c => c.Name == "Mina").Id;
            var earlier = original.Scenes.Single(s => s.Viewpoint == actor && s.Chapter == 1);
            var next = original.Scenes.Single(s => s.Viewpoint == actor && s.Chapter == 2);
            var witness = new CastProfile("lamp-holder","Roan",[],"Roan holds the lamp.","","",[new("box","Roan held the lamp.")]);
            var first = new PlannedPath("Trace the stamp",privateReason,"There is no time to inspect the clasp.",
                "Mina showed Roan the doubled edge of the stamp.",new("box","wax stamp"),"Compare the stamp with the seal",
                "Mina compared the doubled edge with the yellow seal.",new("book","yellow seal"),witness.Id,
                "Roan brought the lamp closer.",true);
            var second = new PlannedPath("Inspect the clasp","Mina needs to identify the fastening.",
                "The edge of the stamp goes unchecked.","Mina noted a crooked tooth in the clasp.",new("box","brass clasp"),
                "Check the buckle drawing","Mina searched the drawing for the crooked tooth.",new("book","drawing of the buckle"),
                null,null,false);
            SceneChoice Choice(PlannedPath path) => new(path.Label,path.Outcome,"",null,null,path.LaterLabel,path.LaterOutcome)
            {
                ChoiceEvidence=path.Earlier, CallbackTarget=new(next.Order,path.Later), RecoveredFromReview=true,
                EmotionalReaction=path.WitnessId == null ? null : new(new(witness.Id,"concern",privateMemory,path.Reaction!),
                    witness.Evidence[0],path.Outcome)
            };
            var origin = earlier with { Passage=opening,Present=[witness.Id],Evidence=[new("box",opening),first.Earlier,second.Earlier],
                Choices=[..earlier.Choices,Choice(first),Choice(second)] };
            var destination = next with { Passage=later,Present=[witness.Id],Evidence=[new("book",later),first.Later,second.Later] };
            var review = new WholeBookReview(2,source.Sha256,2,2,2,0,0,0,[])
                { Evidence=[new("box","Mina examined the parcel."),new("book","Mina opened the register.")] };
            var reading = new LiteraryReading(1,source.Sha256,2,2,opening.Length+later.Length,[])
                { EmptyWindows=2,WholeBook=review };
            var draft = original with { Literary=reading,Cast=[..original.Cast.Where(c => c.Name!="Roan"),witness],
                Scenes=original.Scenes.Select(s => s == earlier ? origin : s == next ? destination : s).ToList() };
            var plan = new ConsequencePlan(actor,origin.Order,destination.Order,"The parcel stays sealed.",first,second,1)
                { EvidenceHash=ConsequencePlan.Fingerprint(origin,destination) };
            var plans = new ConsequencePlanReview(1,source.Sha256,1,1,1,[plan]);
            var planned = draft with { ConsequencePlans=plans };
            Check.That(plans.Matches(planned),"The comparison fixture belongs to the reviewed choices.");

            static Task Save<T>(string path,T value) =>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            var manuscript = Path.Combine(folder,"source.json");
            var url = $"/manuscripts/{project.Id}/review?tab=analysis&q=";
            const string filter = "Consequence%20plans";
            var file = workspace.DraftPath(project);
            await Save(Path.Combine(folder,"project.json"),project);
            await Save(manuscript,source);
            await Save(file,draft);
            Check.That(!(await host.GetAsync(url)).Contains("Consequence plans"),"Older drafts have no invented comparison.");
            await Save(file,planned with { ConsequencePlans=plans with { Plans=[] } });
            var declined = await host.GetAsync(url+filter);
            Check.That(declined.Contains("No pair passed every check.") && !declined.Contains(first.LaterLabel),
                "A proposal that did not pass replay cannot appear as a verified path.");
            await Save(file,planned);
            var html = await host.GetAsync(url+filter);
            var text = WebUtility.HtmlDecode(html);
            Check.That(text.Contains("Consequence plans · Verified pair") && !html.Contains("<forged>") &&
                text.Contains("Skipping the decision") && text.Contains("After reload") && text.Contains(plan.Compatibility) &&
                !text.Contains(privateMemory) && !text.Contains(witness.Id),
                "Only the reviewed trade-offs, observable reaction and verified replay are shown.");
            foreach (var path in new[] { first,second })
                Check.That(new[] { path.Label,path.Outcome,path.Cost,path.Motivation,path.LaterLabel,path.LaterOutcome }
                    .All(word => text.Contains(word,StringComparison.Ordinal)), "The paired review preserves both complete paths.");
            Check.That(text.Contains("Shown as a suggestion") && text.Contains("Available beyond the suggestions") &&
                text.Contains(first.Reaction!) && text.Contains("Choice 1 · Opening · Section 1 · box") &&
                text.Contains("Choice 2 · Later encounter · Section 2 · book"), "The review distinguishes eligibility from suggestions.");
            Check.That((await host.GetAsync(url+"crooked&chapter=1")).Contains(first.Reaction!) &&
                (await host.GetAsync(url+"closer&chapter=2")).Contains(second.LaterLabel) &&
                !(await host.GetAsync(url+"crooked&chapter=3")).Contains(second.LaterLabel),
                "Either path can find the complete comparison from either cited section.");
            await Save(file,planned with { ConsequencePlans=plans with { SourceHash="wrong" } });
            var stale = await host.GetAsync(url+filter);
            Check.That(stale.Contains("could not verify the consequence plans") && !stale.Contains(first.LaterLabel),
                "A mismatched review cannot expose a stale pair.");
            var different = plan with { First=first with { WitnessId=actor } };
            await Save(file,planned with { ConsequencePlans=plans with { Plans=[different] } });
            Check.That(!(await host.GetAsync(url+filter)).Contains(first.Reaction!),
                "The reaction cannot be reassigned to another person.");
            await Save(file,planned);
            await Save(manuscript,source with { Chapters=[source.Chapters[0],new(2,"The register",[
                new("book",2,2,later.Replace("yellow seal","red mark",StringComparison.Ordinal))])] });
            var changed = await host.GetAsync(url+filter);
            Check.That(changed.Contains("could not verify the consequence plans") && !changed.Contains(first.LaterLabel),
                "A missing quote blocks a pair even if the general literary review still matches.");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed private Studio consequence plans, paired outcomes, witness privacy, search and stale evidence.");
    }
}
