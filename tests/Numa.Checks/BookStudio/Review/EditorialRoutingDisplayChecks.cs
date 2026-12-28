using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class EditorialRoutingDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-specialist-display-");
        try
        {
            var (source, draft, actor) = await EditorialOrchestrationChecks.PrepareAsync(
                Directory.CreateDirectory(Path.Combine(root.FullName, "case")).FullName);
            var report = draft.Routing!;
            var decision = report.Interventions.First(r => r.Viewpoint == actor && r.Confirmed > 0);
            var perspective = draft.Causality!.Perspectives.Single(p => p.Viewpoint == actor);
            var claim = perspective.Findings.First(f => f.Decision == "supported" && f.Specialist != null);
            var name = draft.Cast.Single(c => c.Id == actor).Name;
            await using var host = new StudioReviewHost(root);
            var project = new StudioProject(Guid.NewGuid(), "The second reading", "Author", "specialist-review",
                "1.0", "", name, source.FileName, source.PageCount, source.Chapters.Count,
                source.Chapters.Sum(c => c.Paragraphs.Count), DateTimeOffset.UtcNow, Draft: "v1");
            var folder = Directory.CreateDirectory(host.Workspace.Folder(project.Id)).FullName;
            var file = host.Workspace.DraftPath(project);
            static Task Save<T>(string path, T value) =>
                File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
            await Save(Path.Combine(folder, "project.json"), project);
            await Save(Path.Combine(folder, "source.json"), source);
            var url = $"/manuscripts/{project.Id}/review?tab=";
            async Task<string> View(string tab) => WebUtility.HtmlDecode(await host.GetAsync(url + tab));
            const string filter = "analysis&q=Specialist%20review";
            const string causes = "analysis&q=Causal%20readings";

            await Save(file, draft with { Routing = null });
            Check.That(!(await View("analysis")).Contains("Specialist spending limit") &&
                !(await View(causes)).Contains(claim.Specialist!), "A missing report cannot authorize specialist detail.");
            await Save(file, draft);
            var review = await View(filter);
            var amounts = Regex.Matches(review, @"USD ([0-9]+\.[0-9]+)")
                .Select(m => decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
            Check.That(new[] { "Specialist spending limit", report.Complexity,
                    $"{report.Calls} of {report.CallLimit} requests", "reserved", "Standard import costs are excluded",
                    name, decision.Stage, decision.Reason, decision.Outcome, "Confirmed findings" }
                    .All(word => review.Contains(word, StringComparison.Ordinal)) &&
                amounts.Contains(report.ReservedUsd) && amounts.Contains(report.MaximumUsd),
                "The private review distinguishes the additional limit, reservation and review result.");
            Check.That((await View("quality")).Contains(">Specialist review</a>") &&
                (await View(causes)).Contains(claim.Specialist!) &&
                (await View(filter + "&chapter=" + decision.Chapter)).Contains(decision.Reason) &&
                !(await View(filter + "&chapter=9999")).Contains(decision.Reason),
                "The analysis and quality views lead to the relevant specialist evidence and section.");
            await Save(file, draft with { Routing = report with { SourceHash = "outdated" } });
            var stale = await View("analysis");
            Check.That(stale.Contains("could not verify the specialist review") &&
                !stale.Contains("Specialist spending limit") && !(await View(causes)).Contains(claim.Specialist!),
                "An invalid specialist report cannot expose a stale assessment.");
            await Save(file, draft with { Causality = draft.Causality! with { Fingerprint = "outdated" } });
            Check.That(!(await View(filter)).Contains("Reason for review"),
                "An invalid causal study cannot authorize private intervention detail.");
            Console.WriteLine("Passed Studio specialist review, supplemental allowance, evidence filters and stale reports.");
        }
        finally { root.Delete(true); }
    }
}
