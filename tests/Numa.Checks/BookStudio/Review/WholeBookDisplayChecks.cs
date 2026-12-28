using System.Net;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class WholeBookDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-whole-review-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var workspace = host.Workspace;
            var project = new StudioProject(Guid.NewGuid(),"The signal","Author","signal","1.0","1901","Lena",
                "signal.md",4,4,4,DateTimeOffset.UtcNow,Draft:"v1",Build:"v1");
            var directory = workspace.BuildPath(project);
            var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            StudioEvidence[] passages = [
                new("wind","Lena raised a yellow pennant above the mill."),
                new("order","Lena was required to fly the pennant in a gale."),
                new("calm","Lena watched the still water."),
                new("home","Lena raised the yellow pennant in the calm.")
            ];
            var source = new ImportedBook(project.Pdf,new string('d',64),4,passages.Select((p,i) =>
                new ImportedChapter(i+1,$"Day {i+1}",[new(p.ParagraphId,i+1,i+1,p.Quote)])).ToArray(),[]);
            var original = FullBookCompiler.CreateDraft(source,new(project.Title,project.Author,project.Period,["Lena"]));
            var reading = new LiteraryReading(1,source.Sha256,4,4,passages.Sum(p => (long)p.Quote.Length),
                passages.Select((p,i) => new LiteraryObservation(i+1,p,"event","source",p.Quote,["Lena"],"Lena",2)).ToArray());
            const string privateNote = "An invitation <signal> replaces a warning.";
            var review = new WholeBookReview(2,source.Sha256,4,4,4,3,0,0,[
                new("motif",privateNote,"The pennant might just mark duty.","supported",
                    "The second hoist occurs in calm weather.",passages[0],passages[3],passages[1],true)
                    { Verification=new("above the mill","in the calm","Invitation or obligation.",
                        true,true,true,true,true,true,true,"The pennant is raised twice.") },
                new("intent","The author may question the rule.","The contrast might be incidental.","ambiguous",
                    "The purpose is uncertain.",passages[1],passages[3],null,false)
                    { Verification=new("in a gale","in the calm","Deliberate or incidental.",
                        true,true,true,true,true,true,true,"The rule leaves the calm unexplained.") },
                new("subtext","Lena expects a visitor.","She might be on watch.","withheld",
                    "No visitor is mentioned.",passages[2],passages[3],null,false)
            ]) { Evidence=passages };
            var draft = original with { Literary = reading with { WholeBook=review } };
            static Task Save<T>(string path,T value) =>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            var url = $"/manuscripts/{project.Id}/review?tab=";
            var draftFile = workspace.DraftPath(project);
            var projectFile = Path.Combine(folder,"project.json");
            await Save(projectFile,project with { Build=null });
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(draftFile,original with { Literary=reading });
            Check.That(!(await host.GetAsync(url+"analysis")).Contains("Whole book"),
                "Older drafts without literary interpretations do not imply a completed review.");
            await Save(draftFile,draft with { Literary=reading with { WholeBook=review with
                { Findings=[],Proposals=0,Unverified=1 } } });
            var incomplete = WebUtility.HtmlDecode(await host.GetAsync(url+"analysis&q=Whole%20book"));
            Check.That(incomplete.Contains("No interpretation completed independent review.") &&
                incomplete.Contains("Selected passage · Section 4 · home") && !incomplete.Contains("second hoist"),
                "An incomplete review retains the sampled source for inspection and offers no invented interpretation.");

            await Save(draftFile,draft);
            var all = WebUtility.HtmlDecode(await host.GetAsync(url+"analysis&q=Whole%20book"));
            Check.That(all.Contains("4 of 4") && all.Contains("Whole book · Supported · Revised") &&
                all.Contains("Whole book · Ambiguous") && all.Contains("Possible authorial intent") &&
                all.Contains("Whole book · Withheld") && all.Contains("No visitor is mentioned."),
                "Private analysis distinguishes revisions, uncertainty and withheld reasoning.");
            foreach (var section in new[] { 1,2,4 })
            {
                var html = await host.GetAsync($"{url}analysis&q=motif&chapter={section}");
                var text = WebUtility.HtmlDecode(html);
                Check.That(text.Contains(privateNote) && !html.Contains("<signal>") &&
                    text.Contains("Alternative reading") && text.Contains("might just mark duty") &&
                    text.Contains("Earlier wording") && text.Contains("Where the readings differ") &&
                    text.Contains("Invitation or obligation.") && text.Contains("The pennant is raised twice.") &&
                    text.Contains("Independent review") && text.Contains("second hoist") &&
                    text.Contains("Earlier evidence · Section 1 · wind") && text.Contains("Later evidence · Section 4 · home") &&
                    text.Contains("Counterevidence · Section 2 · order") &&
                    new[] { "wind","home","order" }.All(id => text.Split($"#{id}\"").Length == 2),
                    "Every cited section finds the same interpretation with encoded text and independent source links.");
            }
            Check.That(!(await host.GetAsync(url+"analysis&q=motif&chapter=3")).Contains("second hoist"),
                "A section outside the cited passages has no claim on the interpretation.");
            await Save(draftFile,draft with { Literary=reading with { WholeBook=review with { SourceHash="stale" } } });
            var stale = await host.GetAsync(url+"analysis");
            Check.That(stale.Contains("could not verify the whole book review") && !stale.Contains("second hoist"),
                "A stale interpretation cannot be attributed to the current source.");
            await Save(draftFile,draft);

            EditionCompiler.Write(directory,project.BookId,project.Edition,project.Title,project.Author,draft,source,
                [draft.Cast.Single(p => p.Name == "Lena").Id]);
            var report = await EditionPlaytest.RunAsync(StoryPackage.Load(directory),draft,source:source);
            var editorial = report.Editorial ?? throw new InvalidOperationException("Editorial checks were not measured.");
            var reportFile = Path.Combine(directory,"authoring",EditionPlaytest.FileName);
            await Save(reportFile,report);
            await Save(projectFile,project);
            var quality = WebUtility.HtmlDecode(await host.GetAsync(url+"quality"));
            Check.That(quality.Contains("Editorial priorities") && quality.Contains("Whole book interpretations") &&
                editorial.Checks.Count > 0 && editorial.Checks.All(check => quality.Contains(check.Area) &&
                    quality.Contains(check.Status) && quality.Contains(check.Evidence) && quality.Contains(check.NextCheck)) &&
                !quality.Contains("second hoist") && !File.ReadAllText(reportFile).Contains("second hoist") &&
                !File.ReadAllText(Path.Combine(directory,"book.json")).Contains("second hoist"),
                "Import quality presents the measured areas and follow-up checks separately from private reasoning.");
            await Save(reportFile,report with { Editorial=editorial with { SourceHash="other" } });
            var mismatch = await host.GetAsync(url+"quality");
            Check.That(!mismatch.Contains("Editorial priorities") && mismatch.Contains("could not be verified for this draft"),
                "A mismatched playtest cannot supply editorial conclusions.");
            await Save(reportFile,report with { CheckedWorldDigest="stale" });
            Check.That(!(await host.GetAsync(url+"quality")).Contains("Editorial priorities"),
                "A world change after playtesting invalidates the editorial checks.");
            Console.WriteLine("Passed Studio whole book interpretations, independent reviews, citations and editorial priorities.");
        }
        finally { root.Delete(true); }
    }
}
