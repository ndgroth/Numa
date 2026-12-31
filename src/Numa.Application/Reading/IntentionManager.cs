using Numa.Core;

namespace Numa.Web.Services;

// Private reading annotations. Neither the objective nor its constraint is
// part of an engine turn, a model request, an export or a shared session.
public sealed record ReaderObjective(Guid Id,string Goal,string? ConfidentialFrom,string Status,
    int StartedTurn,int? LastProgress,string? Advice)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LastSetback {get;init;}
}
public sealed record IntentionRevision(int Version,Guid Reading,string Origin,int Turn,ReaderObjective Objective);

internal static class IntentionManager
{
    internal static bool CanManage(BookEdition book,Scene scene,SavedRun save) =>
        scene.ViewpointId!="source-narrator" && save.State.Branch==null && save.Moments[^1].Detour==null &&
        !PovChoices.IsPicker(book,scene);
    internal sealed record Amend(Guid? Id,string Operation,string? Goal,string? ConfidentialFrom) : IAgentQuestion<SavedRun>;
    private static bool Open(ReaderObjective item)=>item.Status is "active" or "suspended";
    private static bool Valid(string? text,int max)=>text is { Length:>0 } && text.Length<=max &&
        text.Any(char.IsLetterOrDigit) && !text.Any(char.IsControl);
    private static IntentionRevision[] Current(SavedRun save)=>(save.Objectives ?? []).TakeLast(128)
        .Where(x=>x is {Version:1,Objective:{}} && x.Reading==save.State.Id && x.Objective.Id!=Guid.Empty &&
            x.Objective.StartedTurn>=0 && x.Turn>=x.Objective.StartedTurn && x.Turn<=save.State.Revision &&
            Valid(x.Objective.Goal,240) && (x.Objective.ConfidentialFrom==null || Valid(x.Objective.ConfidentialFrom,80)) &&
            (Open(x.Objective) || x.Objective.Status is "completed" or "abandoned"))
        .Reverse().DistinctBy(x=>x.Objective.Id).Take(32).ToArray();

    internal static IntentionRevision[]? Fork(SavedRun parent,int turn,Guid id) =>
        parent.Objectives?.Where(x=>x.Reading==parent.State.Id && x.Turn<=turn)
            .Select(x=>x with {Reading=id}).ToArray();

    private static bool SameRole(BookEdition book,Scene here,string originId) =>
        book.FindScene(originId) is {} origin && origin.ViewpointId==here.ViewpointId &&
        origin.HistoryScope==here.HistoryScope && book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter)==
            book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);

    internal static IReadOnlyList<ReaderObjective> Visible(PublishedBook book,SavedRun save)
    {
        if (save.Objectives is not {Count:>0} || save.EditionDigest!=book.Digest ||
            save.State.BookId!=book.Book.Id || save.State.Edition!=book.Book.Edition ||
            save.State.Branch!=null || book.Book.FindScene(save.State.SceneId) is not {} here ||
            save.Moments.LastOrDefault() is not {Detour:null} current || current.SceneId!=here.Id ||
            current.ViewpointId!=here.ViewpointId) return [];
        var mine=Current(save).Where(x=>SameRole(book.Book,here,x.Origin)).Take(12).ToArray();
        if (mine.Length==0) return [];
        var scene=here.At(save.State);
        var present=scene.People.Where(p=>SocialInteractions.Recognized(scene,save.State,p))
            .SelectMany(p=>p.Aliases.Append(p.Name)).Select(StoryEngine.MatchText).ToHashSet();
        var opportunities=ContinuityHistory.Words(current.JournalText).ToHashSet();
        var known=mine.Where(m=>m.Objective.Status=="active").Select(x=>x.Objective).ToArray();
        return mine.Select(entry=>
        {
            var item=entry.Objective;
            if (item.Status!="active") return item with {Advice=null};
            var words=ContinuityHistory.Words(item.Goal).Distinct().Take(32).ToArray();
            string? advice=null;
            if (item.ConfidentialFrom is {} person && present.Contains(StoryEngine.MatchText(person)))
                advice="Someone you wanted to keep this from is here. Consider who could hear you.";
            else if (known.Any(other=>other.Id!=item.Id && ObjectiveEvidence.Conflict(item.Goal,other.Goal)))
                advice="Two active intentions appear to conflict. Review them before acting.";
            else if (known.Any(other=>other.Id!=item.Id && other.ConfidentialFrom!=item.ConfidentialFrom &&
                words.Intersect(ContinuityHistory.Words(other.Goal)).Take(2).Count()==2))
                advice="Related intentions have different privacy instructions. Review both before acting.";
            else if (item.LastSetback>(item.LastProgress ?? -1))
                advice="A later decision appears to work against this intention. Check the recorded outcome.";
            else if (words.Count(opportunities.Contains)>=2)
                advice="This passage may be relevant to your intention.";
            else if (scene.Ending) advice="The story has ended. You can still mark this intention complete or leave it open.";
            return item with {Advice=advice};
        }).ToArray();
    }

    internal static SavedRun Update(PublishedBook book,SavedRun save,Amend edit)
    {
        var scene=book.Scene(save.State.SceneId);
        if (save.EditionDigest!=book.Digest || !CanManage(book.Book,scene,save))
            throw new InvalidOperationException("Choose a character in the book first.");
        int turn=save.State.Revision;
        var archive=(save.Objectives ?? []).ToList();
        var all=Current(save);
        var mine=all.Where(x=>SameRole(book.Book,scene,x.Origin)).ToArray();
        var prior=mine.FirstOrDefault(x=>x.Objective.Id==edit.Id);
        if (edit.Operation=="add" ? edit.Id!=null : prior==null || !Open(prior.Objective))
            throw new InvalidOperationException("Reopen the current intention before changing it.");
        if (edit.Operation=="add" && (mine.Length>=12 || all.Length>=32))
        {
            var resolved=(mine.Length>=12 ? mine : all).LastOrDefault(x=>!Open(x.Objective));
            if (resolved==null) throw new InvalidOperationException("Complete or abandon an existing intention first.");
            archive.RemoveAll(x=>x.Objective.Id==resolved.Objective.Id);
        }
        var item=prior?.Objective ?? new ReaderObjective(Guid.NewGuid(),"",null,"active",turn,null,null);
        var next=edit.Operation switch
        {
            "add" or "edit"=>item with {Goal=edit.Goal?.Trim() ?? "",
                ConfidentialFrom=string.IsNullOrWhiteSpace(edit.ConfidentialFrom) ? null : edit.ConfidentialFrom.Trim(),
                LastProgress=null,LastSetback=null},
            "suspend" when item.Status=="active"=>item with {Status="suspended"},
            "resume" when item.Status=="suspended"=>item with {Status="active"},
            "complete"=>item with {Status="completed"},
            "abandon"=>item with {Status="abandoned"},
            _=>throw new InvalidOperationException("That change is unavailable for this intention.")
        };
        if (!Valid(next.Goal,240) || next.ConfidentialFrom!=null && !Valid(next.ConfidentialFrom,80))
            throw new InvalidOperationException("Use one line of up to 240 characters for the intention and 80 for the name.");
        return Append(save,archive,new(1,save.State.Id,prior?.Origin ?? scene.Id,turn,next));
    }

    private static SavedRun Append(SavedRun save,List<IntentionRevision> records,IntentionRevision entry)
    {
        records.RemoveAll(x=>x.Turn==entry.Turn && x.Objective.Id==entry.Objective.Id);
        records.Add(entry);
        while (records.Count>128)
        {
            int old=records.FindIndex(x=>records.Last(y=>y.Objective.Id==x.Objective.Id)!=x);
            if (old<0) throw new InvalidOperationException("The private intention history is full.");
            records.RemoveAt(old);
        }
        return save with {Objectives=records};
    }

    internal static SavedRun Progress(PublishedBook book,SavedRun save)
    {
        if (save.Objectives is not {Count:>0} || save.Moments.Count<2 ||
            RecordedTurn.At(book.Book,save,save.Moments.Count-1) is not {SameViewpoint:true} step ||
            step.After.Detour!=null || step.After.ReadThrough!=null || ActionTiming.WasInterrupted(step.Turn) ||
            step.Turn.Attempt?.Result is "failure" or "partial" ||
            !ReadingContext.IsDecision(book.Book,step.Origin,step.Before,step.After,step.Turn) ||
            ContinuityHistory.DeliveredOutcome(book.Book,save,step,save.Moments.Count-1)==null) return save;
        foreach (var e in Current(save).Where(x=>x.Objective.Status=="active" &&
            SameRole(book.Book,step.Origin,x.Origin) && SameRole(book.Book,step.Destination,x.Origin)))
        {
            var change=ObjectiveEvidence.Classify(book.Book,save,step,e.Objective.Goal);
            if (change==ObjectiveEffect.Unknown) continue;
            var objective=change==ObjectiveEffect.Advanced ? e.Objective with {LastProgress=step.Number} :
                e.Objective with {LastSetback=step.Number};
            save=Append(save,save.Objectives!.ToList(),e with {Turn=step.Number,Objective=objective});
        }
        return save;
    }
}

public sealed partial class ReaderLibrary
{
    public async Task<ReadingView> ChangeIntentionAsync(Guid id,int revision,Guid? objectiveId,
        string operation,string? goal=null,string? confidentialFrom=null)
    {
        var owner=await OwnerAsync();
        revision=await BeforeMutationAsync(owner,id,revision);
        var row=await store.GetAsync(owner,id,KnownRun);
        CheckRevision(row,revision);
        var book=await ForReadingAsync(catalog.For(row.Save));
        using var bus=new AgentBus(new(owner,id,revision,book.Digest,Guid.NewGuid()),creditAccess?.Executor.Activity);
        bus.Handle<IntentionManager.Amend,SavedRun>(AgentDirectory.Amend,
            (_,change,_)=>ValueTask.FromResult(IntentionManager.Update(book,row.Save,change)));
        var amended=await bus.AskAsync(AgentRole.Orchestrator,new IntentionManager.Amend(objectiveId,
            operation,goal,confidentialFrom));
        return await SaveAsync(owner,book,amended,revision);
    }
}
