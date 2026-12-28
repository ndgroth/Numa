using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// No author notes, source passages or saved readings cross between titles.
// All evidence comes from the two compiled editions selected for this page.
internal sealed record BenchmarkView(string Title,EditionBenchmark Subject,string? ReferenceTitle,
    EditionBenchmark? Reference,BenchmarkReview? History,bool Saved)
{
    internal IReadOnlyList<(string Id,string Title,string Edition)> Titles { get; init; }=[];
    internal ImportEffort? Effort { get; init; }
    internal WholeBookHierarchy? Hierarchy { get; init; }
    internal IReadOnlyList<BenchmarkRow> Rows => BenchmarkReview.Compare(Subject,Reference);

    internal static async Task<BenchmarkView?> PublishedAsync(PublishedBook current,string? compareBook,
        PlaytestEdition playtest,PostgresReadingStore? store,List<string> notices,CancellationToken token)
    {
        if (current.UploadStatus!=null || current.Metadata.Unlisted) return null;
        IReadOnlyList<(string Id,string Title,string Edition)> titles=[];
        PublishedBook subject=current;
        PublishedBook? reference=null;
        if (store!=null)
        {
            try
            {
                titles=await store.BenchmarkTitlesAsync(token);
                if (!string.IsNullOrEmpty(compareBook) && compareBook!=current.Book.Id)
                {
                    var match=titles.FirstOrDefault(b=>b.Id==compareBook);
                    if (match.Id==null ||
                        await LoadAsync(store,match.Id,match.Edition,token) is not {} selected)
                        notices.Add("This selection is unavailable. Showing the current playtest edition.");
                    else subject=selected;
                }
                if (playtest.BenchmarkBookId is {Length:>0} key && key!=subject.Book.Id)
                {
                    reference=key==current.Book.Id ? current : await LoadAsync(store,key,null,token);
                    if (reference==null) notices.Add("The configured reference edition is unavailable.");
                }
            }
            catch (Exception ex) when (Unavailable(ex))
            {
                notices.Add("Studio could not read the comparison catalogue. Showing only the loaded edition.");
            }
        }
        var measured=await EditionBenchmark.MeasureAsync(subject,token);
        var baseline=reference==null ? null : await EditionBenchmark.MeasureAsync(reference,token);
        return new(subject.Book.Title,measured,reference?.Book.Title,baseline,null,false) { Titles=titles };
    }

    internal static async Task<BenchmarkView> DraftAsync(StoryPackage package,StudioDraft draft,ImportedBook source,
        EditionPlaytestReport? report,bool currentReport,PlaytestEdition playtest,PostgresReadingStore? store,
        List<string> notices,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var saved=report?.Benchmark;
        if (saved!=null && (!currentReport || !saved.Matches(package)))
        {
            saved=null;
            notices.Add("The saved benchmark does not match this build. Studio reran the checks on the current edition.");
        }
        var subject=saved ?? await EditionBenchmark.MeasureAsync(package,token);
        var history=draft.BenchmarkReview;
        if (history!=null && !BenchmarkReview.Valid(draft,source))
        {
            history=null;
            notices.Add("The earlier import review no longer matches this draft. Studio has hidden those results.");
        }
        PublishedBook? reference=null;
        if (playtest.BenchmarkBookId is {Length:>0} key)
        {
            try
            {
                if (key==playtest.BookId)
                {
                    if (store!=null) await playtest.RefreshAsync(store,token);
                    if (playtest.Current is { UploadStatus:null,Metadata.Unlisted:false } loaded) reference=loaded;
                }
                else if (store!=null) reference=await LoadAsync(store,key,null,token);
            }
            catch (Exception ex) when (Unavailable(ex)) { }
            if (reference==null) notices.Add("The current reference edition could not be verified. Showing the build on its own.");
        }
        var baseline=reference==null ? null :
            history?.Reference is {} prior && prior.Matches(reference) ? prior : await EditionBenchmark.MeasureAsync(reference,token);
        return new(package.Book.Title,subject,reference?.Book.Title,baseline,history,saved!=null)
        {
            Effort=saved!=null ? report?.Effort : null,
            Hierarchy=draft.Literary?.WholeBook is {Hierarchy:{} map} && LiteraryAnalysis.Problems(draft.Literary,source).Count==0
                ? map : null
        };
    }

    private static Task<PublishedBook?> LoadAsync(PostgresReadingStore store,string id,string? edition,CancellationToken token) =>
        BenchmarkReview.LoadPublicAsync(store,id,edition,token);

    private static bool Unavailable(Exception ex) =>
        ex is System.Data.Common.DbException or TimeoutException || StudioEditionCache.IsPackageError(ex);
}
