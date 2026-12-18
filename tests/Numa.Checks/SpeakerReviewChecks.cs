using System.Text.Json;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class SpeakerReviewChecks
{
    internal static async Task PlaybackAsync(string root)
    {
        var (draft, source) = Clock();
        var queue = new SpeakerReview(draft, source);
        var rows = queue.Scan().ToArray();
        var morgan = rows[0].Pair.Opening.Actor!;
        var kit = rows[2].Pair.Reply.Actor!;
        var first = queue.Edit(rows[0], morgan, kit);
        var both = new SpeakerReview(first, source).Edit(rows[1], kit, morgan);
        var pairs = new ManuscriptDialogue(both, source).Scan().ToArray();
        var opportunity = pairs[0].Reply.Opportunity!;
        var approved = ReplyScenes.Approve(both, opportunity, "Wait", "We should stay.");
        var review = new SpeakerReview(approved, source);
        Check.Throws<InvalidDataException>(() => review.Edit(review.Scan().First(), null, null, withdraw: true),
            "protect an approved reply against speaker withdrawal");
        var guarded = new ManuscriptDialogue(approved, source).Scan().ToArray();
        Check.That(guarded[0].BlockedBy == null && guarded[1].BlockedBy == opportunity.Id &&
            new ManuscriptDialogue(ReplyScenes.Withdraw(approved, opportunity.Id), source).Scan().All(r => r.BlockedBy == null),
            "identify the exact overlapping choice before approval and clear the warning on withdrawal");
        var ready = new SpeakerReview(first, source).Edit(rows[2], morgan, kit);
        var book = await ReplySceneChecks.RehearseAsync(ready, source, draft.Scenes.Select(s => s.Viewpoint).Distinct().ToArray(),
            Path.Combine(root, "reviewed"));
        var chapter = book.Scenes.Single(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending);
        Check.That(chapter.Speech.Select(s => s.CharacterId).SequenceEqual([morgan, kit, morgan, kit]) &&
            chapter.Passage == string.Join("\n\n", source.Chapters.Single().Paragraphs.Select(p => p.Text)) &&
            chapter.Speech.All(s => Numa.Core.SpeechAttribution.IsQuotedLine(chapter.Passage.Substring(s.Start, s.Length))) &&
            chapter.Passage[opportunity.OpeningStart..opportunity.Cut].EndsWith("Kit glanced at the clock."),
            "retain original prose and identify only the approved lines in the complete book");
        Console.WriteLine("Passed confirmed voices, action beats, alternative answers, reloads and overlapping choices.");
    }

    internal static (StudioDraft Draft, ImportedBook Source) Clock()
    {
        string[] lines = ["The ferry waited at the pier. Morgan took the rope. Kit checked the tide. Jay waited.",
            "“Can we leave?” Morgan asked.", "Kit glanced at the clock.", "  “Only at noon.”", "“Why?”",
            "The wind picked up.", "“Ready?”", "“Almost,” Kit said. The ferry left."];
        var source = new ImportedBook("clock.md", "hash", 1, [new(1, "The pier", lines.Select((line, i) =>
            new SourceParagraph($"p{i}", 1, 1, line)).ToList())], []);
        return (FullBookCompiler.CreateDraft(source, new("The pier", "Author", "", ["Morgan", "Kit", "Jay"])), source);
    }

    internal static void Run()
    {
        var (draft, source) = Clock();
        string Id(string name) => draft.Cast.Single(c => c.Name == name).Id;
        var (first, second, third) = (Id("Morgan"), Id("Kit"), Id("Jay"));
        var queue = new SpeakerReview(draft, source);
        var choices = queue.Scan().ToArray();
        Check.That(choices.Length == 3 && choices[0].HasBeat && choices[0].Between.Contains("glanced at the clock") &&
            choices[2].Pair.Reply.Explicit && new ManuscriptDialogue(draft, source).Scan().Count() == 0,
            "isolated, editable candidates with the source preserved");
        var item = choices[0];
        foreach (var (a, b) in new[] { (first, first), (second, first), (third, second), (first, "unknown"),
            (first, FullBookCompiler.BaselineId) })
            Check.Throws<InvalidDataException>(() => queue.Edit(item, a, b), "keep named speakers and distinct cast members");
        Check.Throws<InvalidDataException>(() => queue.Edit(choices[2], first, third), "protect explicit respondent");
        var revised = queue.Edit(item, first, second);
        var saved = JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(revised, StudioWorkspace.Json),
            StudioWorkspace.Json)!;
        var review = new SpeakerReview(saved, source);
        var confirmed = review.Scan(reviewedOnly: true).Single();
        Check.That(confirmed.Saved?.Respondent == second && review.Resolve().Single().Opening.Actor == first &&
            new ManuscriptDialogue(saved, source).Scan().Single().Reply.Opportunity?.Respondent == second &&
            review.Edit(confirmed, null, null, withdraw: true).SpeakerReviews == null &&
            draft.SpeakerReviews == null, "round trip, promote and withdraw a speaker assignment independently");
        var conflict = review.Edit(choices[1], third, first);
        Check.Throws<InvalidDataException>(() => new SpeakerReview(conflict, source).Resolve(), "one identity per line");
        var consistent = review.Edit(choices[1], second, first);
        Check.That(new SpeakerReview(consistent, source).Resolve().Count == 2, "same shared line in two reviews");
        Check.Throws<InvalidDataException>(() => new SpeakerReview(saved, source with { Sha256 = "stale" }).Resolve(),
            "recheck the manuscript revision");
        var renamed = saved with { Cast = saved.Cast.Select(p => p.Id == second ? p with { Name = "Renamed" } : p).ToList() };
        Check.Throws<InvalidDataException>(() => new SpeakerReview(renamed, source).Resolve(), "recheck the selected cast");
        var duplicate = saved with { SpeakerReviews = [confirmed.Saved!, confirmed.Saved!] };
        Check.Throws<InvalidDataException>(() => new SpeakerReview(duplicate, source), "reject duplicate speaker assignments");
        var scoped = draft with { CastIdentities = new(1, [], [new(first, "Morgan", "actor", "bound"),
            new(second, "Kit", null, "scoped", new Dictionary<int, string> { [1] = "actor" }),
            new(third, "Jay", null, "quarantined")], [], []) };
        var roles = new SpeakerReview(scoped, source);
        Check.That(!roles.Eligible(2, second) && !roles.Eligible(1, third), "filter unresolved and quarantined identities");
        Check.Throws<InvalidDataException>(() => roles.Edit(item, first, second), "reject two names for one person");
        Console.WriteLine("Passed speaker review, overlapping assignments, identity protection, revision and withdrawal.");
    }
}
