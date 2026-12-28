using System.Net;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class InitiativeDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-goals-display-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var workspace = host.Workspace;
            var project = new StudioProject(Guid.NewGuid(),"The pavilion","Writer","pavilion","1.0","1920","Flo",
                "pavilion.md",2,2,8,DateTimeOffset.UtcNow,Draft:"v1");
            var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            const string viewer = "private-viewer", actor = "private-organist", contact = "private-porter", other = "private-clerk";
            const string recipient = "private-director", rival = "private-manager", next = "private-tuner";
            var purpose = new StudioEvidence("intention","Ruth wanted to know who delivered the brass key before rehearsal.");
            var clue = new StudioEvidence("sighting","A brass key hung below the <desk>.");
            var second = new StudioEvidence("next","Ned had to check the tuning before noon.");
            var sign = new StudioEvidence("instrument","The tuning slip was pinned to the organ.");
            var promise = new StudioEvidence("promise","Ruth offered Viola the first news about the key.");
            var claim = new StudioEvidence("claim","Marcel pressed Ruth to tell him instead.");
            var initial = new StudioEvidence("arrangement","Ned would give Viola the tuning report.");
            var onward = new StudioEvidence("forward","Viola would then notify Giles at the <workshop>.");
            var source = new ImportedBook(project.Pdf,"source",2,[
                new(1,"Rehearsal",[new(purpose.ParagraphId,1,1,purpose.Quote),new(clue.ParagraphId,1,1,clue.Quote),
                    new(promise.ParagraphId,1,1,promise.Quote),new(claim.ParagraphId,1,1,claim.Quote)]),
                new(2,"The organ",[new(second.ParagraphId,2,2,second.Quote),new(sign.ParagraphId,2,2,sign.Quote),
                    new(initial.ParagraphId,2,2,initial.Quote),new(onward.ParagraphId,2,2,onward.Quote)])],[]);
            var draft = new StudioDraft(new("1920","The pavilion",[],[],[]),[
                new(viewer,"Flo",[],"","","",[]),new(actor,"Ruth",[],"","","",[]),
                new(contact,"Ned",[],"","","",[]),new(other,"Lila",[],"","","",[]),
                new(recipient,"Viola",[],"","","",[]),new(rival,"Marcel",[],"","","",[]),new(next,"Giles",[],"","","",[])
            ],[]);
            const string objective = "wanted to know who delivered the brass key", question = "Who delivered the brass key?";
            const string alternate = "Did the locksmith bring the brass key?";
            var study = new InitiativeStudy(1,4,1,[
                new(viewer,1,1,actor,contact,"brass key",objective,question,1,7,purpose,clue,other,alternate),
                new(viewer,2,2,contact,actor,"tuning","check the tuning before noon","Is the tuning complete?",5,1,second,sign)
            ]);
            static Task Save<T>(string path,T value) =>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(Path.Combine(folder,"project.json"),project);
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(workspace.DraftPath(project),draft);
            var url = $"/manuscripts/{project.Id}/review?tab=events";
            Check.That(!(await host.GetAsync(url)).Contains("Independent goals"),"earlier drafts show no invented goals");
            await Save(workspace.DraftPath(project),draft with { Initiatives=study });
            var all = WebUtility.HtmlDecode(await host.GetAsync(url));
            Check.That(all.Contains("Independent goals") && all.Contains("3 of 4") &&
                all.Contains("Ruth → Ned · brass key") && all.Contains("Ned → Ruth · tuning") &&
                all.Contains("Proposed question · "+question) && all.Contains("Private objective") && all.Contains(objective) &&
                all.Contains("1 story minute after entry") && all.Contains("after 7 story minutes") &&
                !all.Contains("private-"),"Studio separates proposed timing and private aims and identifies the participants");

            var html = await host.GetAsync(url+"&chapter=1&q=Lila");
            var text = WebUtility.HtmlDecode(html);
            Check.That(text.Contains("Ruth → Ned · brass key") && text.Contains("Proposed alternative question") &&
                text.Contains(alternate) && text.Contains("Alternative inspection") && text.Contains(clue.Quote) &&
                !html.Contains("<desk>") && !text.Contains("Ned → Ruth · tuning") &&
                text.Contains("Goal evidence · Section 1 · intention") && text.Contains("Inspection evidence · Section 1 · sighting") &&
                text.Contains("#intention\"") && text.Contains("#sighting\""),
                "search finds the alternative contact and both escaped manuscript citations in their section");
            var another = WebUtility.HtmlDecode(await host.GetAsync(url+"&chapter=2&q=tuning"));
            Check.That(another.Contains("Ned → Ruth · tuning") && !another.Contains("Other contact") &&
                !another.Contains("Proposed alternative question") && !another.Contains(objective) &&
                !(await host.GetAsync(url+"&chapter=2&q=Lila")).Contains(question),
                "a goal without a second contact has no invented contact or question");
            var coverage = IntelligenceReport.InitiativeCoverage(study);
            var summary = JsonSerializer.Serialize(coverage);
            Check.That(coverage is { Passed:3,Total:4,Sample:true } &&
                coverage.Evidence.Contains("Proposed goals · 2.") && coverage.Evidence.Contains("Decision makers · 2.") &&
                coverage.Evidence.Contains("Goals with another contact · 1.") &&
                new[] { "private-","Ruth","Ned","Lila","Flo","brass","locksmith","tuning","sighting","rehearsal","desk" }
                    .All(word => !summary.Contains(word,StringComparison.OrdinalIgnoreCase)),
                "initiative summaries measure checks and alternatives without exposing names, questions, motives or evidence");

            Check.That(!all.Contains("Proposed report") && !coverage.Evidence.Contains("Sharing plans"),
                "format 1 goal reviews keep their original wording and assume no report");
            var shared = study with { Version=2, Goals=[
                study.Goals[0] with { Sharing=new(recipient,3,promise) { RivalId=rival,RivalEvidence=claim } },
                study.Goals[1] with { Sharing=new(recipient,1,initial) { NextId=next,NextDelay=4,NextEvidence=onward } }
            ] };
            await Save(workspace.DraftPath(project),draft with { Initiatives=shared });
            var competition = WebUtility.HtmlDecode(await host.GetAsync(url+"&chapter=1&q=Marcel"));
            Check.That(competition.Contains("Competing loyalties") && competition.Contains("Viola or Marcel") &&
                competition.Contains("After 3 story minutes") && competition.Contains("A plan alone gives nobody knowledge.") &&
                competition.Contains("Sharing evidence · Section 1 · promise") && competition.Contains("#promise\"") &&
                competition.Contains("Rival claim · Section 1 · claim") && competition.Contains("#claim\"") &&
                !competition.Contains("Possible onward report") && !competition.Contains("private-"),
                "the rival's name leads to the prospective beneficiaries and both claims without asserting a decision");
            var chainHtml = await host.GetAsync(url+"&chapter=2&q=Giles");
            var chain = WebUtility.HtmlDecode(chainHtml);
            Check.That(chain.Contains("Ned may share the report with Viola.") &&
                chain.Contains("Only if Viola receives the report") && chain.Contains("Giles after 4 story minutes.") &&
                chain.Contains("Sharing evidence · Section 2 · arrangement") && chain.Contains("#arrangement\"") &&
                chain.Contains("Onward report evidence · Section 2 · forward") && chain.Contains("#forward\"") &&
                chain.Contains(onward.Quote) && !chainHtml.Contains("<workshop>") &&
                !chain.Contains("Competing loyalties") && !chain.Contains("private-"),
                "the next contact is searchable and requires actual receipt, linked to the safely rendered source passage");
            var counted = IntelligenceReport.InitiativeCoverage(shared);
            var metrics = JsonSerializer.Serialize(counted);
            Check.That(counted is { Passed:3,Total:4 } && counted.Evidence.Contains("Sharing plans · 2.") &&
                counted.Evidence.Contains("Competing loyalties · 1.") && counted.Evidence.Contains("Possible onward reports · 1.") &&
                new[] { "private-","Viola","Marcel","Giles","workshop","tuning","brass","promise" }
                    .All(word => !metrics.Contains(word,StringComparison.OrdinalIgnoreCase)),
                "sharing coverage counts optional pathways without exposing participants, source details or contacts");

            foreach (var outcome in new[] { "completed","answered","unanswered" })
            {
                var rule = new StoryEventRule("next-step",null,actor,"hall","Check the desk.")
                    { AfterEvent="earlier-step", Initiative=new(4) { AfterResult=outcome,
                        Inquiry=new("brass key",question) { SourceId=contact } }, Delay=7 };
                await Save(workspace.DraftPath(project),draft with { EventRules=[rule] });
                var followUp = WebUtility.HtmlDecode(await host.GetAsync(url+"&q=earlier-step"));
                Check.That(followUp.Contains("Character initiative") && followUp.Contains("After event") &&
                    followUp.Contains("Required outcome") && followUp.Contains(outcome) && followUp.Contains("Ruth") &&
                    followUp.Contains("Ned") && !followUp.Contains(contact),
                    "the event record explains which earlier outcome makes the initiative relevant");
            }
            var relay = new StoryEventRule("tell",null,recipient,"hall","Share the news.")
            {
                AfterEvent="first-report",Delay=4,Topic="tuning",Initiative=new(4)
                {
                    AfterResult="received", Relay=new(next) { Expected="A tuning at noon.",MisunderstoodAs="A tuning at dusk." }
                }
            };
            var support = new StoryEventRule("choose",null,actor,"hall","Choose whom to help.")
            {
                AfterEvent="first-inquiry",Delay=3,Topic="brass key",Initiative=new(4)
                {
                    AfterResult="answered", Relay=new(recipient) { Support=true },Alignment=new(recipient,rival)
                }
            };
            await Save(workspace.DraftPath(project),draft with { EventRules=[relay,support] });
            var delivery = WebUtility.HtmlDecode(await host.GetAsync(url+"&q=first-report"));
            Check.That(delivery.Contains("Intended recipient") && delivery.Contains("Giles") &&
                delivery.Contains("Viola must have received the earlier report.") && delivery.Contains("Required outcome") &&
                delivery.Contains("A tuning at noon.") && delivery.Contains("Possible misunderstanding") &&
                delivery.Contains("A tuning at dusk.") && !delivery.Contains("private-"),
                "a relay event distinguishes an expected report, receipt and possible misunderstanding");
            var choice = WebUtility.HtmlDecode(await host.GetAsync(url+"&q=first-inquiry"));
            Check.That(choice.Contains("Ruth may back Viola.") && choice.Contains("Competing beneficiary") &&
                choice.Contains("Marcel") && !choice.Contains("private-") && !choice.Contains("Possible misunderstanding"),
                "a supported alignment names the potential beneficiaries without disclosing unrelated events");
            Console.WriteLine("Passed Studio independent goal review, timing, outcome filters, sharing, source links and aggregate privacy.");
        }
        finally {root.Delete(true);}
    }
}
