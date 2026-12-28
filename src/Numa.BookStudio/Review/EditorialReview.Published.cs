using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed partial class EditorialReview
{
    internal IReadOnlyList<RouteComparison> Samples { get; private init; } = [];

    internal static async Task<EditorialReview?> PublishedAsync(AuthoredReview authored,
        PublishedBook edition,CancellationToken token)
    {
        if (await authored.PublishedNetworkAsync(edition.Book.Edition,token) is not {} network) return null;
        var routes=RouteReview.Profiles(edition.Book,token).ToArray();
        // Keep a small deterministic sample. An authored pair only nominates
        // a role for testing. Both choices must really appear together.
        var candidates=routes.Where(r=>r.PairedScenes>0).OrderByDescending(r=>r.PairedScenes)
            .ThenByDescending(r=>r.DistinctChoices).ThenBy(r=>r.Id,StringComparer.Ordinal).Take(3).ToArray();
        var samples=new List<RouteComparison>();
        foreach (var route in candidates)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (await MatchedHistory.TryRouteAsync(edition,route.Id,null,null,token) is {} comparison)
                    samples.Add(comparison);
            }
            catch (InvalidOperationException) { /* An unreachable pair cannot earn a result. */ }
        }
        var notes=(authored.NotesEdition==edition.Book.Edition ? authored.Chapters : []).ToDictionary(n=>n.Chapter);
        var chaptersByRoute=routes.SelectMany(r=>r.Scenes.Select((s,i)=>
            (s.Chapter,r.Id,Count:r.ChoiceCounts[i]))).ToLookup(r=>r.Chapter);
        var review=new EditorialReview
        {
            Samples=samples,
            Views=[("choices","Sampled choices"),("notes","Chapter coverage"),("people","Character timelines"),
                ("relationships","Profile relationships")],
            Metrics=[("Chapters scanned",network.Chapters),("Chapters with character routes",
                    authored.VerifiedHeadings.Count(h=>chaptersByRoute.Contains(h.Number))),
                ("Supplied cast profiles",authored.Profiles.Count),("Characters matched",network.Roles),
                ("Pairs with profile evidence",network.DirectedPairCount),("Routes with authored alternatives",routes.Count(r=>r.PairedScenes>0)),
                ("Openings sampled",candidates.Length),("Choice pairs played",samples.Count),
                ("Pairs with a verified exclusive action",samples.Count(s=>s.Result.VerifiedChoices.Count>0))]
        };

        foreach (var sample in samples)
        {
            var result=sample.Result;
            var exclusive=result.VerifiedChoices;
            var summary=exclusive.Count>0
                ? "The playtest verified a choice available in only one reading. Its outcome survived a reload."
                : result.FirstLaterDifference!=null
                    ? "The readings differed after a shared action. The test did not establish an exclusive choice."
                    : "The sample did not establish a difference after a shared action.";
            var chapters=result.Steps.Select(s=>s.Chapter).Prepend(sample.Chapter).Distinct().ToArray();
            review.records.Add(("choices",new(sample.Name,"Played comparison",Summary:summary)
            {
                Chapters=chapters,
                Fields=[new("First choice",sample.First.Label),new("Alternative",sample.Second.Label),
                    new("Shared steps",result.Steps.Count(s=>s.Step>0).ToString()),
                    ..exclusive.Select(option=>new ReviewField(option.Branch=="control" ?
                        "Only in the first reading" : "Only in the second reading",option.Label))],
                Evidence=chapters.Select(n=>new ReviewCitation("Read manuscript",Chapter:n))
            }));
        }
        foreach (var (number,title) in authored.VerifiedHeadings)
        {
            token.ThrowIfCancellationRequested();
            var note=notes.GetValueOrDefault(number);
            var scenes=chaptersByRoute[number];
            review.records.Add(("notes",new($"Chapter {note?.Label ?? number.ToString()} · {title}",
                note==null ? "Chapter coverage" : "Published chapter notes",Summary:note?.Baseline ??
                    "These counts describe the authored routes. Available choices depend on the reading.")
            {
                Chapters=[number],
                Fields=[new("Character routes",scenes.DistinctBy(s=>s.Id).Count().ToString()),
                    new("Scenes with authored alternatives",scenes.Count(s=>s.Count>=2).ToString()),
                    new("Time",note?.Time),new("Viewpoint limits",note?.MaxCanKnow),
                    new("Possible variation",note?.AuthorableVariation),new("Status",note?.Status)],
                Evidence=[new("Read manuscript",Chapter:number)]
            }));
        }
        foreach (var view in new[]{"relationships","people"})
            foreach (var entry in BookReviewRecords.NetworkEntries(network,view,null,published:true))
                review.records.Add((view,entry));
        return review;
    }
}
