using Microsoft.AspNetCore.Components.Authorization;

namespace Numa.Web.Services;

public sealed record ReaderPoint(int Turn,int Segment,int Word,bool Listening,string Scope);
public sealed record SavedPlace(Guid Version,DateTimeOffset EngagedAt,ReaderPoint? Point);
public sealed record ReadingReminder(int Word,bool Listening,string? Context,DateTimeOffset EngagedAt);

public interface IReadingPositionStore
{
    Task<SavedPlace?> ReadPlaceAsync(string owner,Guid reading,CancellationToken token);
    Task<SavedPlace> WritePlaceAsync(string owner,Guid reading,int revision,Guid expected,ReaderPoint point,
        CancellationToken token);
    Task ClearPlaceAsync(string owner,Guid reading,Guid expected,CancellationToken token);
}

public sealed partial class ReaderLibrary
{
    public bool CanSyncPlace=>store is IReadingPositionStore;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage","BL0013",Justification="Verify the active account at each private operation.")]
    private async Task<string> EngagedAccountAsync(ReadingView view,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var user=(await identity.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated!=true || !user.HasClaim("numa.account","true") ||
            await ReaderSession.ActiveAccountIdAsync(user,store) is not {} owner ||
            view.Snapshot is not {} row || row.Save.State.Id!=view.Id || row.Revision!=view.Revision ||
            view.ReadingEdition?.Digest!=row.Save.EditionDigest ||
            await store.ReadEditionAsync(owner,view.Id,token)!=ReadingEdition.From(row.Save))
            throw new InvalidOperationException("Reopen this reading with the original account.");
        return owner;
    }

    private static ReaderPoint? PointAt(ReadingView view,int segment,int word,bool listening)
    {
        int turn=view.History.Count-1;
        if (word<0 || word==int.MaxValue || (uint)segment>=Math.Max(1,view.SourceSegments.Count) ||
            ReaderAnchor.Scope(view,turn) is not {} key ||
            ReaderAnchor.Read(view,turn,segment,word+1,word,word+1) is not {} part) return null;
        var last=view.Snapshot!.Save.Moments[^1];
        return new(turn,segment,word,listening,
            ReaderAnchor.Hash(new {key,segment,word,part.Fingerprint,last.Text,last.SourceOffset,last.ReadThrough}));
    }

    public static ReadingReminder? Reminder(ReadingView view,SavedPlace? place)
    {
        if (place?.Point is not {} point || point!=PointAt(view,point.Segment,point.Word,point.Listening)) return null;
        var earlier=AnnotationText.Read(view,point.Turn,point.Segment,point.Word,
            Math.Max(0,point.Word-24),point.Word).LastOrDefault()?.Text;
        if (earlier is {Length:>320}) earlier=null;
        return new(point.Word,point.Listening,earlier,place.EngagedAt);
    }

    public async Task<SavedPlace?> PlaceAsync(ReadingView view,CancellationToken token=default)
    {
        if (store is not IReadingPositionStore positions) return null;
        var owner=await EngagedAccountAsync(view,token);
        var place=await positions.ReadPlaceAsync(owner,view.Id,token);
        if (place?.Point is not {} point) return place;
        return point==PointAt(view,point.Segment,point.Word,point.Listening) ? place :
            place with {Point=null,EngagedAt=default};
    }

    // Only the explicit enable action can create a place. A passive tab
    // cannot recreate a withdrawn setting or advance another tab's version.
    public async Task<SavedPlace> SavePlaceAsync(ReadingView view,int segment,int word,bool listening,
        Guid expected,bool enable=false,CancellationToken token=default)
    {
        if (store is not IReadingPositionStore positions || enable!=(expected==Guid.Empty) ||
            PointAt(view,segment,word,listening) is not {} point)
            throw new InvalidOperationException("This place is no longer available.");
        var owner=await EngagedAccountAsync(view,token);
        return await positions.WritePlaceAsync(owner,view.Id,view.Revision,expected,point,token);
    }

    public async Task ClearPlaceAsync(ReadingView view,Guid expected,CancellationToken token=default)
    {
        if (store is not IReadingPositionStore positions || expected==Guid.Empty)
            throw new InvalidOperationException("There is no active place to remove.");
        await positions.ClearPlaceAsync(await EngagedAccountAsync(view,token),view.Id,expected,token);
    }
}
