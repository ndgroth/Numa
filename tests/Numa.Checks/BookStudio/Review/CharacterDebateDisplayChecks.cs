using System.Net;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class CharacterDebateDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-competing-readings-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var workspace = host.Workspace;
            var project = new StudioProject(Guid.NewGuid(),"The orchard","Writer","orchard","1.0","1912","Lio",
                "orchard.md",2,2,10,DateTimeOffset.UtcNow,Draft:"v1");
            var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            string[] outcomes = ["upheld","changed","withheld","uncertain","unresolved"];
            string[] names = ["Rae","Lio","Dee","Uri","Cal"];
            const string topic = "orchard gate";
            var first = names.Select((name,i) => new SourceParagraph($"a{i}",1,1,i switch
            {
                1 => "Lio saw the bolt in place and believed the orchard gate was locked.",
                2 => "Dee checked the dial marked <SHUT> and knew the orchard gate was locked.",
                3 => "Uri heard a visitor speak and believed the orchard gate was locked.",
                _ => $"{name} believed the orchard gate was locked."
            })).ToArray();
            var last = names.Select((name,i) => new SourceParagraph($"b{i}",2,2,
                $"{name} later found the orchard gate open." + (i switch
                {
                    1 => " The gardener had just unlocked it.",
                    2 => " The only lock had been missing for weeks.",
                    3 => " The visitor might have confused the gates.",
                    _ => ""
                }))).ToArray();
            var source = new ImportedBook(project.Pdf,"source",2,
                [new(1,"Arrival",[..first]),new(2,"Return",[..last])],[]);
            var cast = names.Select((name,i) =>
            {
                var finding = new CharacterFinding(1,i == 2 ? "knowledge" : "belief","source",$"{name} trusted the gardener.",
                    null,true,new(first[i].Id,first[i].Text),null)
                {
                    Perspective=i == 2 ? new("knows",topic,"knew") : new("believes",topic,"believed")
                };
                const string conclusion = "the orchard gate was locked";
                CausalAssessment? causal = i switch
                {
                    1 => new("saw the bolt in place",conclusion,"The gardener had just unlocked it",
                        "access","later","possible","independent"),
                    2 => new("the dial marked <SHUT>",conclusion,"The only lock had been missing for weeks",
                        "instrument","already","impossible","contradicts") { Actual="missing for weeks" },
                    3 => new("heard a visitor speak",conclusion,"The visitor might have confused the gates",
                        "testimony","unknown","unknown","undermines"),
                    _ => null
                };
                var challenge = new CharacterChallenge(0,new(last[i].Id,last[i].Text),2,
                    $"{name} may have doubted the <gardener>.",outcomes[i],i == 4 ?
                    "The challenge has no verified decision. Its interpretation remains private." :
                    $"{name} saw the gate only on returning.")
                {
                    Anchor="found the orchard gate open",
                    Support=i == 4 ? null : conclusion,
                    Counter=i == 4 ? null : "found the orchard gate open",
                    Causality=causal,FactTrueThen=i == 2 ? false : null,PriorDecision=i == 2 ? "upheld" : null
                };
                if (causal != null)
                    Check.That(causal.SupportedBy(first[i].Text,last[i].Text),
                        "the observation, conclusion and condition come from their cited passages");
                return new CastProfile($"person-{i}",name,[],"","","",[])
                {
                    Study=new(causal == null ? CharacterStudies.DebateVersion : CharacterStudies.CausalVersion,2,2,[finding])
                        { Debate=new(causal == null ? 1 : 2,1,i == 4 ? 1 : 0,[challenge]) }
                };
            }).ToList();
            var reading = new LiteraryReading(1,source.Sha256,2,2,first.Concat(last).Sum(p => p.Text.Length),
                first.Select((p,i) => new LiteraryObservation(1,new(p.Id,p.Text),"belief","source","A belief.",
                    [names[i]],names[i],3)).ToArray());
            var draft = new StudioDraft(new("1912","Orchard",[],[],[]),cast,[]) { Literary=reading };
            static Task Save<T>(string file,T value) =>
                File.WriteAllBytesAsync(file,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(Path.Combine(folder,"project.json"),project);
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(workspace.DraftPath(project),draft);
            var url = $"/manuscripts/{project.Id}/review?tab=analysis";
            var html = await host.GetAsync(url);
            var text = WebUtility.HtmlDecode(html);
            Check.That(text.Contains("Competing interpretations") && text.Contains("4 of 5") &&
                text.Contains("Incomplete checks · 1") && text.Contains("Review incomplete") &&
                text.Contains("The challenge has no verified decision.") && !html.Contains("<gardener>"),
                "Studio shows incomplete reviews separately from uncertainty and escapes editorial interpretations");
            foreach (var section in new[] { 1,2 })
            {
                var row = WebUtility.HtmlDecode(await host.GetAsync($"{url}&chapter={section}&q=Lio%20may"));
                Check.That(row.Contains("Valid at the time") && row.Contains("Original interpretation") &&
                    row.Contains("Alternative interpretation") && row.Contains("Lio trusted the gardener.") &&
                    row.Contains("Lio may have doubted the <gardener>.") && row.Contains("Lio saw the gate only on returning.") &&
                    row.Contains("Approved perspective") && row.Contains(first[1].Text) && row.Contains(last[1].Text) &&
                    row.Contains("Original evidence · Section 1 · a1") && row.Contains("#a1") &&
                    row.Contains("Opposing evidence · Section 2 · b1") && row.Contains("#b1") &&
                    row.Contains("Took effect after the original observation.") &&
                    row.Contains("Possible. This alone does not establish that it happened.") &&
                    row.Contains("The condition has no bearing on the original conclusion.") &&
                    !row.Contains("Rae trusted"),"both passages locate the same interpretation and source links");
            }
            foreach (var name in names.Skip(2))
            {
                var row = WebUtility.HtmlDecode(await host.GetAsync($"{url}&q={name}%20may"));
                Check.That(row.Contains("Withheld perspective") && !row.Contains("Approved perspective"),
                    "an uncertain, incomplete or withheld interpretation stays visible without an approval label");
            }

            var instrument = await host.GetAsync($"{url}&q=instrument%20reading");
            var detail = WebUtility.HtmlDecode(instrument);
            Check.That(detail.Contains("Observation · Section 1") && detail.Contains("the dial marked <SHUT>") &&
                detail.Contains("Actual state at the time") && detail.Contains("missing for weeks") &&
                detail.Contains("Decision before the evidence check") && detail.Contains("Earlier reasoning") &&
                detail.Contains("The conclusion was physically impossible at the time.") &&
                detail.Contains("Character’s conclusion") && detail.Contains("the orchard gate was locked") &&
                detail.Contains("Condition cited in Section 2") && detail.Contains("The only lock had been missing for weeks") &&
                detail.Contains("Already in effect at the original observation.") && detail.Contains("Information accurate at the time") &&
                detail.Contains("Impossible under the conditions at the time.") && detail.Contains("The condition contradicts the conclusion.") &&
                !instrument.Contains("<SHUT>") && !detail.Contains("Lio trusted"),
                "a later citation can establish an earlier obstruction, separate from the observed reading and conclusion");
            var uncertain = WebUtility.HtmlDecode(await host.GetAsync($"{url}&q=Uri%20may"));
            Check.That(uncertain.Contains("The timing is unclear.") && uncertain.Contains("The evidence leaves this open.") &&
                uncertain.Contains("The condition weakens the evidence for the conclusion."),
                "inconclusive testimony can weaken a conclusion without proving it impossible");
            var legacy = WebUtility.HtmlDecode(await host.GetAsync($"{url}&q=Rae%20may"));
            Check.That(legacy.Contains("Original interpretation") && !legacy.Contains("Character’s conclusion") &&
                !IntelligenceReport.DebateCoverage([cast[0]]).Evidence.Contains("Causal assessments"),
                "earlier decisions remain readable without inventing causal evidence");

            var checks = IntelligenceReport.DebateCoverage(cast);
            var summary = JsonSerializer.Serialize(checks);
            Check.That(checks is { Passed:4, Total:5 } &&
                checks.Evidence.Contains("Causal assessments · 3. Contradictions · 1.") &&
                checks.Evidence.Contains("Weakened conclusions · 1. Impossible at the time · 1.") &&
                IntelligenceReport.DebateCoverage([]).Percent == null &&
                IntelligenceReport.AttributedCoverage(reading,cast) is { Passed:2, Total:5 } &&
                IntelligenceReport.PerspectiveCoverage(new BookEdition(),cast) is { Passed:0, Total:2 } &&
                !summary.Contains("gardener") && !summary.Contains("orchard") && !summary.Contains("Lio") &&
                !summary.Contains("person-") && !summary.Contains("SHUT") && !summary.Contains("missing for weeks") &&
                !summary.Contains("instrument"),"the import score counts only usable evidence and exposes aggregate outcomes");
            var study = cast[1].Study!;
            var debate = study.Debate!;
            var original = debate.Challenges.Single();
            var altered = original with { Causality=original.Causality! with { Condition="Not in the cited passage" } };
            var edited = cast[1] with { Study=study with { Debate=debate with { Challenges=[altered] } } };
            Check.That(!IntelligenceReport.DebateCoverage([edited]).Evidence.Contains("Causal assessments") &&
                !CharacterStudies.Usable(edited.Study!,0),"a broken citation cannot support an approval or a causal count");
            Console.WriteLine("Passed Studio challenge outcomes, causal evidence, private competing readings, section links and aggregate counts.");
        }
        finally { root.Delete(true); }
    }
}
