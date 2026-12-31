using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Web.Services;

// An offer belongs to the exception that produced it and the one displayed
// set of alternatives. No lookup by text, reader or action survives dismissal.
public sealed class InterpretationConfirmation
{
    private static readonly ConditionalWeakTable<ClarificationNeeded,InterpretationConfirmation> Pending=new();
    private readonly Guid reading,operation;
    private readonly int revision;
    private readonly string edition,action;
    private Action<bool>? report;

    private InterpretationConfirmation(ReadingJob job,string action,Action<bool> report)
    {
        reading=job.ReadingId;
        revision=job.Revision;
        operation=job.Operation;
        edition=job.EditionDigest;
        this.action=action;
        this.report=report;
    }

    internal static void Attach(ClarificationNeeded offer,ReadingJob job,string action,Action<bool> report) =>
        Pending.Add(offer,new(job,action,report));

    public static InterpretationConfirmation? From(ClarificationNeeded offer) =>
        Pending.TryGetValue(offer,out var confirmation) && Pending.Remove(offer) ? confirmation : null;

    public void Confirm(ReadingView before,ReadingView after,string label)
    {
        if (before.Id!=reading || before.Revision!=revision || before.SubmissionId!=operation ||
            before.Snapshot?.Save is not {} prior || prior.EditionDigest!=edition || after.Id!=reading ||
            after.Delivery!=TurnDelivery.Custom || after.Revision<=revision ||
            after.Snapshot?.Save is not {} save || save.EditionDigest!=edition ||
            save.LastSubmission?.Id!=operation || save.LastSubmission.Revision!=revision ||
            save.State.Revision!=prior.State.Revision+1 || save.State.Turns.LastOrDefault() is not {} turn ||
            turn.FromSceneId!=prior.State.SceneId || turn.ActionId!=action || ActionTiming.WasInterrupted(turn) ||
            save.Moments[^1].Request!=label.Trim() || turn.Label!=label) return;
        Interlocked.Exchange(ref report,null)?.Invoke(true);
    }
}
