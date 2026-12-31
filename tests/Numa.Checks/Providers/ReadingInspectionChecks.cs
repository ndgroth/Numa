using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingInspectionChecks
{
    private sealed class Developer(string owner) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier,owner),new Claim("numa.account","true"),
                new Claim(ReaderLibrary.LocalDeveloperClaim,"true")
            },"local-test"))));
    }

    private sealed class Measured : MemoryStore,IReadingStorageMetrics
    {
        internal int Calls;
        public Task<ReadingStorage?> MeasureAsync(string owner,Guid readingId,string digest,int revision,CancellationToken token)
        {
            Calls++;
            return Task.FromResult<ReadingStorage?>(new(300,700,1,125,false,0));
        }
    }

    internal static async Task RunAsync()
    {
        const string owner="inspection";
        var catalog=ProviderAccountingChecks.CreateCatalog();
        var store=new Measured();
        var book=catalog.Latest.Single();
        var user=await store.BookOwnerAsync(owner,book.Book.Id);
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,menus)=ProviderStub.Services(http,false);
        ReaderLibrary Library(AuthenticationStateProvider account)=>new(catalog,store,account,writer,menus,credits);
        var ordinary=Library(user);
        var opening=await ordinary.StartAsync(book.Book.Id);
        var developer=Library(new Developer(owner));
        await Check.ThrowsAsync<UnauthorizedAccessException>(()=>ordinary.InspectAiAsync(opening),
            "An ordinary session could read development diagnostics.");
        await Check.ThrowsAsync<KeyNotFoundException>(()=>Library(new Developer("another")).InspectAiAsync(opening),
            "A supervisor crossed an ownership boundary.");
        var executor=credits.Executor;
        var identity=new ReadingJob(owner,opening.Id,opening.Revision,book.Digest,Guid.NewGuid());
        using (var work=new ReadingWork(identity,executor:executor))
        {
            await ReadingWork.InferAsync("Prose writer","Draft prose",true,"fixture",ReadingPriority.Foreground,
                _=>{ AiExecutionUsage.Record(42,4,0); return Task.FromResult("private words"); },default);
            work.RecordDraft(true,null);
        }
        var activity=await ordinary.AiActivityAsync(opening);
        Check.That(store.Calls==0 && activity.Models is [{ Tokens:46,ApprovedDrafts:1,CostCents:0 }],
            "A poll consulted private storage or miscounted model usage.");
        var result=await developer.InspectAiAsync(opening);
        Check.That(result.EditionSignals.Count>0 && result.EditionSignals.All(s=>s.Score is >=0 and <=100) &&
            OperationalHealth.Alerts(result.IntegrationHealth,"Deferred",activity,new(0,0,1,0),null,
                DateTimeOffset.UtcNow).Count(a=>a.Area is "Chapter preparation" or "Provider settlement")==2,
            "The live inspection omitted dependency coverage or actionable recovery alerts.");
        Check.That(result.Contacts.Count==AgentDirectory.All.Sum(r=>r.Senders.Count) &&
            result.Contacts.All(c=>result.IntegrationHealth.Any(g=>g.Name==c.Sender) &&
                result.IntegrationHealth.Any(g=>g.Name==c.Recipient)) &&
            result.IntegrationHealth.Count>=Enum.GetValues<AgentRole>().Length &&
            Enum.GetValues<AgentRole>().All(r=>result.IntegrationHealth.Count(s=>s.Name==AgentNames.Display(r))==1) &&
            result.IntegrationHealth.Any(s=>s.Name=="Prose writer" && s.Observed==1 && s.Status=="Disabled") &&
            result.IntegrationHealth.Any(s=>s.Name=="Durable local reviews" && !s.Available),
            "The live capability matrix lost an agent, an off switch or host availability.");
        Check.Throws<InvalidOperationException>(()=>IntegrationAudit.Evaluate([new("A",Needs:["B"])],activity),
            "A missing integration dependency was accepted.");
        Check.Throws<InvalidOperationException>(()=>IntegrationAudit.Evaluate(
            [new("A",Needs:["B"]),new("B",Needs:["A"])],activity),"A circular prerequisite was accepted.");
        Check.That(store.Calls==1 && result.Isolated && result.ReadingId==opening.Id &&
            result.Storage?.TotalBytes==1125 && result.Edits.Count==0,"Developer diagnostics had the wrong head or metrics.");
        var next=await ordinary.BookmarkAsync(opening.Id,opening.Revision);
        await Check.ThrowsAsync<InvalidOperationException>(()=>developer.InspectAiAsync(opening),
            "A stale inspection was accepted.");
        await ordinary.DeleteAsync(next.Id);
        Check.That(executor.Snapshot(owner,next.Id,book.Digest).Count==0 && store.Calls==1,
            "Deletion kept activity or a stale view reached the metrics query.");
        Console.WriteLine("Passed development-only inspection, storage on demand, owner verification and model statistics.");
    }
}
