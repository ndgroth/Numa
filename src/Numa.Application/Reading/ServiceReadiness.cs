using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

// Both the command line and authorized service report use the same release policy.
// An assessment reads the operator's measurements and has no deployment authority.
internal static class ServiceReadiness
{
    internal sealed record Evidence(int Version,string Build,DateTimeOffset ObservedAt,bool ReleaseChecks,
        bool DeploymentChecks,bool RealProvider,bool BrowserClients,int ReaderHosts,int WorkerHosts,
        int PeakReaders,int Minutes,long Turns,long Failures,int P95ReadyMs,int P95ModelMs,int RecoverySeconds,
        int LostConfirmedTurns,int StaleWrites,int CrossReaderDisclosures,int DuplicateCharges,
        bool PostgresFailover,bool RestoreVerified,bool QueueDrained,bool StorageClean,bool BillingReconciled,
        bool PaymentRehearsal,bool AlertDelivery,bool EditorialSignoff);

    internal static readonly JsonSerializerOptions Strict=new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties=false,MaxDepth=4,RespectRequiredConstructorParameters=true,
        RespectNullableAnnotations=true,PropertyNameCaseInsensitive=false,
        NumberHandling=JsonNumberHandling.Strict,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };

    internal static IReadOnlyList<string> Blockers(Evidence? e,string build,DateTimeOffset now)
    {
        var findings=new List<string>();
        void Require(bool pass,string name) { if (!pass) findings.Add(name); }
        Require(e is {Version:1} && build.Length is >0 and <=128 && build.All(c=>char.IsAsciiLetterOrDigit(c) ||
            c is '-' or '_' or '.') && e.Build==build && e.ObservedAt<=now && e.ObservedAt>=now.AddDays(-7),
            "Use measurements for this exact build from the last seven days.");
        Require(e is {ReleaseChecks:true,DeploymentChecks:true},"Release suite and replicated deployment configuration");
        Require(e is {RealProvider:true,BrowserClients:true,ReaderHosts:>=2,WorkerHosts:>=2},
            "Real provider, browser traffic, two reader hosts and two workers");
        Require(e is {PeakReaders:>=500,Minutes:>=60,Turns:>=10000},"500 concurrent readers, 60 minutes and 10,000 turns");
        Require(e is {Turns:>0,Failures:>=0} && (decimal)e.Failures/e.Turns<=0.001m,
            "At most one failed turn per thousand attempts");
        Require(e is {P95ReadyMs:>0 and <=2000,P95ModelMs:>0 and <=30000},
            "Click-to-readable p95 within 2 s prepared and 30 s on demand");
        Require(e is {PostgresFailover:true,RestoreVerified:true,RecoverySeconds:>=0 and <=180,LostConfirmedTurns:0},
            "Restore and PostgreSQL failover within three minutes with zero lost confirmed turns");
        Require(e is {StaleWrites:0,CrossReaderDisclosures:0},"Zero stale writes and cross-reader disclosures");
        Require(e is {DuplicateCharges:0,BillingReconciled:true,PaymentRehearsal:true},
            "Payment rehearsal, reconciled settlement and zero duplicate charges");
        Require(e is {QueueDrained:true,StorageClean:true,AlertDelivery:true},
            "Queue drain, retention and alert delivery");
        Require(e is {EditorialSignoff:true},"Editorial approval on the intended editions");
        return findings;
    }

    internal static IReadOnlyList<string> Assess(string? build,string? raw,DateTimeOffset now)
    {
        Evidence? evidence=null;
        if (raw is {Length:>0 and <=16384} && System.Text.Encoding.UTF8.GetByteCount(raw)<=16384)
        {
            try { evidence=JsonSerializer.Deserialize<Evidence>(raw,Strict); }
            catch (JsonException) { }
        }
        return Blockers(evidence,build ?? "",now);
    }
}
