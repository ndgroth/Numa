using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class ReaderLibrary
{
    public async Task<ReadingView> SetReadingPreferenceAsync(Guid id,int revision,ReaderPreference preference)
    {
        if (!Enum.IsDefined(preference)) throw new ArgumentOutOfRangeException(nameof(preference));
        var owner=await OwnerAsync();
        revision=await BeforeMutationAsync(owner,id,revision);
        var row=await store.GetAsync(owner,id,KnownRun);
        var book=await ForReadingAsync(catalog.For(row.Save));
        if (row.Save.State.Preference==preference && revision>=0 && row.Revision-revision is 0 or 1)
            return View(book,row);
        CheckRevision(row,revision);
        var state=row.Save.State with { Preference=preference };
        return await SaveAsync(owner,book,row.Save with { State=state },revision);
    }
}
