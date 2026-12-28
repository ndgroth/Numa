using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Comparable counts from the playable material. The observations describe
// specific evidence, not the quality of the prose or the author's intention.
public sealed record BenchmarkMeasure(string Area,int Passed,int Total,string Evidence,string NextCheck,bool Sample=false);

public sealed partial record EditionBenchmark(int Version,string BookId,string Edition,string Digest,
    int Routes,int EligibleRoutes,int Sampled,int Played,IReadOnlyList<BenchmarkMeasure> Measures)
{
    // Temporary, private controls used only during the import. Replaying a
    // different opening would hide the loss of a previously available action.
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyList<RouteComparison> Controls {get;init;}=[];

    private const int CurrentVersion=2;
    private const int SampleLimit=8;

    private static readonly BenchmarkMeasure[] Checks=
    [
        new("Character depth",0,0,"Character routes with different authored choices across at least two chapters",
            "Inspect recurring roles whose later actions repeat the opening menu."),
        new("Psychological credibility",0,0,"Character routes with encoded perspective, motive, emotion, response or relationship evidence",
            "Check the character's reasons against their knowledge and the pressure in that scene."),
        new("World completeness",0,0,"Character scenes with an identified place and a prepared object, inspection or physical constraint",
            "Check the scene for an observable detail, a meaningful limit or a practical use."),
        new("Narrative understanding",0,0,"Multi-chapter character routes with an explicit cross-chapter link or dependency",
            "Trace an earlier detail or decision to its later consequence."),
        new("Reader agency",0,0,"Played pairs with an action verified on one path and rejected on the other after reload",
            "Take and skip the decision, then try the later action on both paths.",true),
        new("Continuity",0,0,"Pairs with a shared later step retaining a visible state or verified access difference after reload",
            "After the same onward action, check what the viewpoint remembers, has or can do.",true),
        new("Manuscript comprehension",0,0,"Complete-text chapters with a verbatim literary cue or personal perspective in a character scene",
            "Check the chapter map for interpretation and unresolved questions. A quotation measures coverage only."),
        new("Relationship intelligence",0,0,"Routes with another participant and a directed perspective, response policy, emotional effect or relationship change",
            "Check whether each person responds to events they experienced and can disagree with the other."),
        new("Causal understanding",0,0,"Pairs with an exclusive action verified after a shared onward step and reload",
            "Follow both paths beyond the decision and test the delayed requirement on the path that skipped it.",true),
        new("Literary fidelity",0,0,"Distinct character citations found verbatim in the same chapter of the complete text",
            "Read the surrounding passage for changes in speaker, tone and meaning. Exact wording alone cannot establish fidelity."),
        new("Character autonomy",0,0,"Social routes with an initiative or an independent participant policy",
            "Try a different choice and verify what the other character actually does.")
    ];

    internal static Task<EditionBenchmark> MeasureAsync(StoryPackage package,CancellationToken token=default) =>
        MeasureAsync(VirtualReaders.Edition(package),token);

    internal static async Task<EditionBenchmark> MeasureAsync(PublishedBook edition,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var book=edition.Book;
        var routes=RouteReview.Profiles(book,token).ToArray();
        var coverage=Coverage(edition,routes,token);
        // Space the sample across short and long roles. No replacement is
        // made when an opening has no pair that the reader could actually take.
        var candidates=routes.Where(r=>r.PairedScenes>0).OrderBy(r=>r.Scenes.Length)
            .ThenBy(r=>r.Scenes[0].Chapter).ThenBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        var sample=StudioSource.Sample(candidates,SampleLimit);
        var controls=new List<RouteComparison>();
        int played=0,exclusive=0,shared=0,persisted=0,delayed=0;
        foreach (var route in sample)
        {
            token.ThrowIfCancellationRequested();
            RouteComparison? result;
            try { result=await MatchedHistory.TryRouteAsync(edition,route.Id,null,null,token); }
            catch (InvalidOperationException) { continue; }
            if (result==null) continue;
            played++;
            controls.Add(result);
            var comparison=result.Result;
            if (comparison.Reloaded && comparison.VerifiedChoices.Count>0) exclusive++;
            var later=comparison.Steps.Where(s=>s.Step>0 && s.SharedAction!=null).ToArray();
            if (later.Length==0) continue;
            shared++;
            if (comparison.Reloaded && later.Any(s=>comparison.VerifiedChoices.Any(c=>c.Step==s.Step))) delayed++;
            // An untested access difference, changed menu order or a change
            // in wording alone cannot establish that the earlier choice stuck.
            if (comparison.Reloaded && later.Any(s=>
                s.Differences.Any(d=>d is "knowledge" or "social context" or "development" or "conditions"
                    or "possessions" or "character outlook") ||
                comparison.VerifiedChoices.Any(c=>c.Step==s.Step))) persisted++;
        }
        token.ThrowIfCancellationRequested();
        BenchmarkMeasure[] measures=
        [
            Checks[0] with {Passed=coverage.Depth,Total=routes.Length},
            Checks[1] with {Passed=coverage.Psychology,Total=routes.Length},
            Checks[2] with {Passed=coverage.World,Total=coverage.Scenes},
            Checks[3] with {Passed=coverage.Linked,Total=coverage.Recurring},
            Checks[4] with {Passed=exclusive,Total=played},
            Checks[5] with {Passed=persisted,Total=shared},
            Checks[6] with {Passed=coverage.CitedChapters,Total=coverage.SourceChapters},
            Checks[7] with {Passed=coverage.Directed,Total=coverage.Contacts},
            Checks[8] with {Passed=delayed,Total=shared},
            Checks[9] with {Passed=coverage.Exact,Total=coverage.Quotes},
            Checks[10] with {Passed=coverage.Autonomous,Total=coverage.Contacts}
        ];
        return new(CurrentVersion,book.Id,book.Edition,edition.Digest.ToLowerInvariant(),
            routes.Length,candidates.Length,sample.Length,played,Array.AsReadOnly(measures)) {Controls=controls};
    }

    public bool Matches(PublishedBook edition) => Matches(edition.Book,edition.Digest);

    public bool Matches(StoryPackage package) => Matches(package.Book,VirtualReaders.StoryDigest(package));

    private bool Matches(BookEdition book,string digest) =>
        BookId==book.Id && Edition==book.Edition && !string.IsNullOrWhiteSpace(digest) &&
        string.Equals(Digest,digest,StringComparison.OrdinalIgnoreCase) && Valid();

    internal bool Valid()
    {
        if (Version is not (1 or CurrentVersion) || string.IsNullOrWhiteSpace(BookId) || string.IsNullOrWhiteSpace(Edition) ||
            string.IsNullOrWhiteSpace(Digest) || Routes<0 || EligibleRoutes<0 || EligibleRoutes>Routes ||
            Sampled!=Math.Min(SampleLimit,EligibleRoutes) || Played<0 || Played>Sampled ||
            Measures==null || Measures.Count!=(Version==1 ? 6 : Checks.Length)) return false;
        foreach (var (index,row) in Measures.Index())
        {
            if (row==null || row.Passed<0 || row.Passed>row.Total ||
                (row with {Passed=0,Total=0})!=Checks[index]) return false;
        }
        return Measures[0].Total==Routes && Measures[1].Total==Routes &&
            Measures[2].Total>=Routes && (Routes>0 || Measures[2].Total==0) &&
            Measures[3].Total<=Routes && Measures[0].Passed<=Measures[3].Total &&
            Measures[4].Total==Played && Measures[5].Total<=Played &&
            (Version==1 || Measures[6].Passed<=Measures[9].Passed && Measures[7].Total<=Routes &&
                Measures[8].Total==Measures[5].Total && Measures[8].Passed<=Math.Min(Measures[4].Passed,Measures[5].Passed) &&
                Measures[10].Total==Measures[7].Total);
    }
}
