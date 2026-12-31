namespace Numa.Web.Services;

public sealed partial class ReaderLibrary
{
    private const string OriginalKept="The explicit version was unavailable or did not pass review. The original passage is shown.";

    // Opening a book, toggling a preference and loading a page are free.
    // The first passage can be requested explicitly without taking a turn.
    public async Task<ReadingView> ExpandAsync(Guid id,int revision,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner=await OwnerAsync();
        await RequireGenerationAccountAsync(owner);
        revision=await BeforeMutationAsync(owner,id,revision);
        await using var lease=await creditAccess!.TryLockAsync(owner,id)
            ?? throw new InvalidOperationException("Another choice is being saved for this reading. Try again shortly.");
        // Read the latest row under the same lock as turn and settings changes.
        var row=await store.GetAsync(owner,id);
        var save=row.Save;
        var published=await ForReadingAsync(catalog.For(save), cancellationToken);
        if (save.Moments[^1].Expansion is {} prior && revision>=0 && row.Revision-revision is 0 or 1)
        {
            var replay=View(published,row);
            return prior.Paragraph==null && save.Generation?.Explicit==true
                ? replay with {GenerationNotice=OriginalKept} : replay;
        }
        CheckRevision(row,revision);
        if (ExpansionPresentation.Request(published,save) is not {} passage ||
            save.Generation is not { Model: not ReadingModelOption.LocalId } settings)
            throw new InvalidOperationException("This passage is unavailable for explicit expansion.");
        var operation=Guid.NewGuid();
        using var work=new ReadingWork(new(owner,id,revision,published.Digest,operation),executor:creditAccess.Executor);
        using var approval=creditAccess.AuthorizeReading(owner,operation,settings.TurnLimitCents,
            id,settings.ReadingLimitCents,settings.Model);
        var (updated,notice)=await ExpandPassageAsync(published,save,passage,cancellationToken);
        var result=await SaveAsync(owner,published,updated,revision);
        return notice==null ? result : result with { GenerationNotice=notice };
    }

    private async Task<(SavedRun Save,string? Notice)> ExpandPassageAsync(PublishedBook book,SavedRun save,
        ExpansionTarget target,CancellationToken cancellationToken=default)
    {
        string? paragraph=null;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            paragraph=await writer.ExpandAsync(book,save.State,target,timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) when (ex is AiCreditsException or HttpRequestException or TimeoutException or
            System.Text.Json.JsonException or InvalidDataException or IOException)
        {
            // The original turn is already resolved. Never rerun that turn
            // because the optional paragraph could not be funded or reviewed.
        }
        var moments=new List<Moment>(save.Moments);
        moments[^1]=moments[^1] with { Expansion=new(1,save.State.Id,save.State.Revision,target.ActionId,target.InsertAt,paragraph) };
        return (save with { Moments=moments },paragraph==null ? OriginalKept : null);
    }
}
