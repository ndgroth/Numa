using Numa.Core;

namespace Numa.Web.Services;

public static class SharedChronology
{
    private sealed record Resolve : IAgentQuestion<SharedReading>;
    private sealed record CheckTime(SharedReading Candidate) : IAgentQuestion<bool>;

    // Each compare-and-swap retry receives its own room, role and operation.
    // The world owns the transition. The clock cannot cast a vote or invent time.
    public static async ValueTask<SharedReading> ResolveAsync(Guid room,PairedStory story,SharedReading before,
        int seat,SharedCommand command,int[] vacancies,CancellationToken token,IReadOnlyCollection<int>? absent=null)
    {
        token.ThrowIfCancellationRequested();
        if (story.Version!=3) return before.Apply(story,seat,command,vacancies,absent);
        var owner=room.ToString("N")+"/"+before.ReaderAt(seat).ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var bus=new AgentBus(new(owner,room,before.Journal.Length,story.Fingerprint,Guid.NewGuid()),token:token);
        bus.Handle<CheckTime,bool>(AgentDirectory.CheckTime, (_,check,ct)=>
        {
            ct.ThrowIfCancellationRequested();
            var after=check.Candidate;
            if (after.Section==before.Section)
                return ValueTask.FromResult(after.Minute==before.Minute && after.Journal.Length==before.Journal.Length);
            var prior=story.Sections[before.Section];
            return ValueTask.FromResult(after.Journal.Length==before.Journal.Length+1 &&
                after.Journal[^1].Section==before.Section && after.Journal[^1].Outcome is {} outcome &&
                outcome.Minute==before.Minute+prior.DurationMinutes &&
                outcome.Participants.All(i=>!vacancies.Contains(i)) &&
                (uint)outcome.RuleIndex<prior.Rules!.Length && prior.Rules[outcome.RuleIndex].To==after.Section);
        });
        bus.Handle<Resolve,SharedReading>(AgentDirectory.Resolve,
            async (world,_,ct)=>
            {
                var next=before.Apply(story,seat,command,vacancies,absent);
                if (!await world.AskAsync(new CheckTime(next),ct))
                    throw new InvalidOperationException("The shared story clock has changed. Refresh the reading.");
                return next;
            });
        return await bus.AskAsync(AgentRole.Orchestrator,new Resolve(),token);
    }

    internal static bool Matches(SharedResolution? expected,SharedResolution? actual) =>
        expected==null ? actual==null : actual!=null && expected.Minute==actual.Minute &&
        expected.RuleIndex==actual.RuleIndex && expected.Participants.SequenceEqual(actual.Participants) &&
        expected.Added.SequenceEqual(actual.Added) && expected.Removed.SequenceEqual(actual.Removed);
}
