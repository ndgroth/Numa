using Numa.Intelligence;

namespace Numa.Checks;

internal static class AgentDirectoryChecks
{
    private sealed record Probe : IAgentQuestion<AgentRole>;
    private sealed record Update : IAgentNotice;

    // Exercise dispatch, separately from the real domain handlers exercised
    // by the import, dialogue, media, chapter and prose rehearsals.
    internal static async Task RunAsync()
    {
        var roles=Enum.GetValues<AgentRole>();
        var graph=AgentDirectory.All;
        var seen=new HashSet<AgentRole> {AgentRole.Orchestrator};
        int count;
        do
        {
            count=seen.Count;
            foreach (var route in graph.Where(r=>r.Senders.Any(seen.Contains))) seen.Add(route.Recipient);
        } while (count!=seen.Count);
        Check.That(roles.Length==seen.Count && roles.Select(AgentNames.Display).Distinct().Count()==roles.Length,
            "The directory contains ambiguous names or an agent with no path from the orchestrator.");
        int paths=0;
        foreach (var rule in graph)
        {
            var job=new ReadingJob("routing",Guid.NewGuid(),1,"fixture",Guid.NewGuid());
            var activity=new AgentActivity();
            using var bus=new AgentBus(job,activity);
            if (rule.Kind==AgentExchangeKind.Question)
                bus.Handle<Probe,AgentRole>(rule,(ctx,_,_)=>ValueTask.FromResult(ctx.Role));
            else
                bus.Subscribe<Update>(rule,(ctx,_,_)=>
                {
                    Check.That(ctx.Role==rule.Recipient && rule.Senders.Contains(ctx.Sender),"A notification reached the wrong agent.");
                    return ValueTask.CompletedTask;
                });
            async Task Deliver(AgentRole sender)
            {
                if (rule.Kind==AgentExchangeKind.Question)
                    Check.That(await bus.AskAsync(sender,new Probe())==rule.Recipient,"The wrong agent answered.");
                else await bus.PublishAsync(sender,new Update());
            }
            foreach (var sender in rule.Senders)
            {
                await Deliver(sender);
                paths++;
            }
            var invalid=roles.First(r=>!rule.Senders.Contains(r) && r!=rule.Recipient);
            await Check.ThrowsAsync<AgentDeclinedException>(()=>Deliver(invalid),"An unlisted sender reached a specialist.");
            var events=activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
            var observed=AgentDirectory.Describe(events).Where(c=>c.Observed>0).ToArray();
            var expected=rule.Kind==AgentExchangeKind.Question ? AgentExchangeStatus.Answered : AgentExchangeStatus.Delivered;
            Check.That(events.Count==rule.Senders.Count && observed.Length==events.Count &&
                observed.All(c=>c.Observed==1 && c.LastStatus==expected && c.When==rule.When && c.Purpose==rule.Topic &&
                    c.Recipient==AgentNames.Display(rule.Recipient) && rule.Senders.Any(r=>AgentNames.Display(r)==c.Sender)),
                "Activity was attributed to an unrelated connection.");
        }
        Check.That(AgentDirectory.Describe([]).All(r=>r.LastStatus==null && r.Observed==0),
            "An unobserved route was reported as active.");
        Console.WriteLine($"Agent directory · {roles.Length} roles · {graph.Count} tasks · {paths} allowed sender routes · unauthorized sender rejected on every task.");
    }
}
