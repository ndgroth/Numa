using System.Text.Json;
using static Numa.Web.Services.ServiceReadiness;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Evaluate operator-supplied measurements, never manufacture production
// evidence from in-process fixtures. No credentials or reader data belong here.
internal static class ProductionAssessment
{

    internal static async Task<int> ReportAsync(string[] args)
    {
        if (args is not ([] or [_,_]))
        {
            Console.Error.WriteLine("Use --production-assessment [build-id evidence.json].");
            return 2;
        }
        Evidence? evidence=null;
        if (args.Length==2)
        {
            try
            {
                await using var stream=File.OpenRead(args[1]);
                if (stream.Length is 0 or >16384) throw new InvalidDataException();
                evidence=await JsonSerializer.DeserializeAsync<Evidence>(stream,Strict);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
            {
                Console.Error.WriteLine("BLOCKED · The release evidence is missing, malformed or too large.");
                return 2;
            }
        }
        var pending=Blockers(evidence,args.FirstOrDefault() ?? "",DateTimeOffset.UtcNow);
        Console.WriteLine(pending.Count==0 ? "Evidence thresholds met. Operator verification and release approval remain separate." :
            $"BLOCKED · {pending.Count} required measurements or approvals are missing or outside target.");
        foreach (var issue in pending) Console.WriteLine("  - "+issue);
        return pending.Count==0 ? 0 : 3;
    }

    internal static void Verify()
    {
        var now=DateTimeOffset.UtcNow;
        var sample=new Evidence(1,"fixture",now,true,true,true,true,2,2,500,60,10000,10,2000,30000,180,0,0,0,0,
            true,true,true,true,true,true,true,true);
        Check.That(Blockers(sample,"fixture",now).Count==0 && Blockers(null,"fixture",now).Count==11 &&
            Blockers(sample with {RealProvider=false},"fixture",now).Count==1 &&
            Blockers(sample with {ObservedAt=now.AddDays(-8)},"fixture",now).Count==1 &&
            Blockers(sample with {Failures=11,LostConfirmedTurns=1,CrossReaderDisclosures=1,DuplicateCharges=1},
                "stale",now).Count==5,"The readiness gate certified missing, synthetic or stale measurements.");
        Check.Throws<JsonException>(()=>JsonSerializer.Deserialize<Evidence>("{}",Strict),
            "Missing fields became successful zero counts.");
        Check.That(Assess("fixture",JsonSerializer.Serialize(sample,Strict),now).Count==0 &&
            Assess("fixture","{}",now).Count==11 && Assess("fixture",null,now).Count==11,
            "The administrator report and command line disagreed on release evidence.");
    }

    internal static async Task AuditAsync(BookCatalog catalog)
    {
        ArchitectureChecks.Run();
        Verify();
        await AgentDirectoryChecks.RunAsync();
        var edition=catalog.Latest.Single();
        Console.WriteLine($"Edition · {edition.Book.Title} {edition.Book.Edition} · format {edition.Book.FormatVersion}");
        foreach (var s in EditionCoverage.Analyze(edition.Book))
            Console.WriteLine($"  {s.Name} · {s.Covered}/{s.Total} · {s.Detail}");
        Console.WriteLine($"  Shared v3 routes · {edition.SharedStories.Count(r=>r.Version==3)}");
        Console.WriteLine($"  Reviewable passage links · {EditionCoverage.Suggestions(edition.Book).Count}");
        var state=edition.StartReading(null);
        var run=ReaderTurn.Open(edition,state,MenuComposer.Local(edition,state));
        var health=IntegrationAudit.Inspect(edition,run,new([],null),false,false,false,null,null);
        Check.That(health.Count>=Enum.GetValues<AgentRole>().Length && health.All(g=>g.Dependencies.All(d=>
            health.Any(a=>a.Name==d))),"The capability audit missed an integration.");
        Console.WriteLine($"  {health.Count} integration definitions checked. This offline inventory does not probe a live deployment.");
        await ReadingInspectionChecks.RunAsync();
    }
}
