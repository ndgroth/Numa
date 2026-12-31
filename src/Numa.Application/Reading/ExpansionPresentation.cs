using Numa.Core;

namespace Numa.Web.Services;

// A null paragraph records a declined attempt. Persist no provider transcript,
// profile, reader prompt, private notes or rejected wording.
public sealed record ExpansionReceipt(int Version,Guid ReadingId,int Turn,string? ActionId,int InsertAt,string? Paragraph);

internal sealed record ExpansionTarget(Scene Scene,ExplicitExpansion Approval,string? ActionId,
    string Passage,int InsertAt);

internal static class ExpansionPresentation
{
    internal static ContentNotice Notice { get; }=new("This passage has a sexually explicit version for adults.",3,0,3)
        {AdultsOnly=true,SexualContent=3};

    internal static bool Available(PublishedBook book) => book.AudienceAge>=18 && book.Book.HasExpansions;

    private static bool Intact(PublishedBook book,SavedRun save) =>
        Available(book) && save.Generation is {Mode:GenerationMode.FullyDynamic,Explicit:true} settings &&
        settings.Valid() && OriginalVisit(book,save);

    internal static bool OriginalVisit(PublishedBook book,SavedRun save) =>
        save.EditionDigest==book.Digest && save.State.BookId==book.Book.Id &&
        save.State.Edition==book.Book.Edition && save.State.Branch==null && ReadingWorld.Position(save.State)<0 &&
        ReaderIntentions.Freedom(save.State)!=NarrativeFreedom.Faithful &&
        save.State.Turns.Count==save.State.Revision && save.Moments.Count==save.State.Revision+1 &&
        save.Moments[^1] is { Detour:null, Narration:null, SourceOffset:null, ReturnCut:null, ReadThrough:null,
            ArrivalIndex:null, ChangedClaims:not {Count:>0}, Source:"authored" or "ai" } moment &&
        moment.SceneId==save.State.SceneId && book.Scene(moment.SceneId).Interventions.Count==0 &&
        (book.Book.AuthorPolicy==null || AuthorialIntegrity.CanRewrite(book.Book,book.Scene(moment.SceneId))) &&
        book.Metadata.ChoiceWindows?.ContainsKey(moment.SceneId)!=true;

    private static ExpansionTarget? Locate(Scene scene,ExplicitExpansion approval,string? actionId,string text,
        string passage,int start)
    {
        if (start<0 || start>text.Length || !text.AsSpan(start).StartsWith(passage,StringComparison.Ordinal)) return null;
        if (LiteraryTreatment.Insertion(passage,approval.Cue) is not int end) return null;
        var offset=start+end;
        if (offset<text.Length && !text.AsSpan(offset).StartsWith("\n\n",StringComparison.Ordinal)) return null;
        return new(scene,approval,actionId,passage,offset);
    }

    private static ExpansionTarget? Arrival(PublishedBook book,SavedRun save)
    {
        var scene=book.Scene(save.State.SceneId);
        if (scene.Expansion==null || ExpansionRules.ForScene(book.Book,scene,save.State) is not {} approval) return null;
        var parts=PassageLayout.Parts(book.Book,save,save.Moments.Count-1);
        if (parts.ArrivalStart is not int at || at<parts.VisibleStart ||
            parts.Scene.Id!=scene.Id || parts.Opening.Passage!=scene.Passage) return null;
        return Locate(scene,approval,null,save.Moments[^1].Text,scene.Passage,at);
    }

    private static ExpansionTarget? Outcome(PublishedBook book,SavedRun save,Reading? before)
    {
        var current=save.Moments[^1];
        if (current.Source!="authored" ||
            save.State.Turns.LastOrDefault() is not { Participation.Kind:"voluntary" } receipt ||
            receipt.Revision!=save.State.Revision || receipt.SceneId!=save.State.SceneId ||
            book.Book.FindScene(receipt.FromSceneId) is not {} origin ||
            book.Metadata.ChoiceWindows?.ContainsKey(origin.Id)==true ||
            origin.ViewpointId!=book.Scene(current.SceneId).ViewpointId ||
            origin.Actions.FirstOrDefault(a=>a.Id==receipt.ActionId) is not { Expansion:{} approved } action ||
            action.Participation?.Scope!=receipt.Participation.Scope || receipt.Passage!=action.Passage ||
            before!=null && ExpansionRules.ForAction(book.Book,origin,before,action,save.State)!=approved)
            return null;
        return Locate(origin,approved,action.Id,current.Text,receipt.Passage,0);
    }

    internal static ExpansionTarget? OnTurn(PublishedBook book,SavedRun prior,SavedRun result)
    {
        if (!Intact(book,result) || result.Moments[^1].Expansion!=null ||
            prior.State.Revision+1!=result.State.Revision || prior.State.Id!=result.State.Id ||
            prior.Moments[^1].Detour!=null || SourceReading.CurrentCut(prior)!=null ||
            book.Scene(prior.State.SceneId).ViewpointId!=book.Scene(result.State.SceneId).ViewpointId) return null;
        if (result.State.Turns[^1].Participation!=null) return Outcome(book,result,prior.State);
        return prior.State.SceneId!=result.State.SceneId ? Arrival(book,result) : null;
    }

    internal static ExpansionTarget? Request(PublishedBook book,SavedRun save) =>
        Intact(book,save) && save.Moments[^1].Expansion==null ? Arrival(book,save) : null;

    internal static (bool CanRequest,string? Text) Present(PublishedBook book,SavedRun save)
    {
        if (!Intact(book,save)) return default;
        var moment=save.Moments[^1];
        if (moment.Expansion is not {} receipt) return (Arrival(book,save)!=null,null);
        if (receipt.Version!=1 || receipt.ReadingId!=save.State.Id || receipt.Turn!=save.State.Revision ||
            receipt.Paragraph is not {} paragraph) return default;
        var target=receipt.ActionId==null ? Arrival(book,save) : Outcome(book,save,null);
        if (target==null || target.ActionId!=receipt.ActionId || target.InsertAt!=receipt.InsertAt ||
            !StoryWriter.ValidExpansion(book,save.State,target,paragraph)) return default;
        return (false,moment.Text.Insert(target.InsertAt,"\n\n"+paragraph));
    }
}
