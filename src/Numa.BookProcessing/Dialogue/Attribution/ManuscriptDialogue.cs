using Numa.Core;

namespace Numa.BookStudio;

internal sealed record DialoguePlacement(int Index, AdaptedScene Scene, DialoguePair Local, string SourceHash)
{
    internal string Key => ManuscriptCast.Hash(new { SourceHash, Scene.Viewpoint, Scene.Order, Scene.Chapter,
        Scene.Present, Scene.Participants, Anchor = Scene.Evidence[0], Local });
}
internal sealed record DialogueEntry(DialoguePair Pair, IReadOnlyList<DialoguePlacement> Placements, ReplyAssessment Reply)
{
    internal string? BlockedBy { get; init; }
}

// The manuscript can contain a conversation with no matching playable scene. Keep discovery
// independent of scheduling. A placement must also survive a separate scan ending at the cue.
internal sealed class ManuscriptDialogue
{
    private readonly StudioDraft draft;
    private readonly ImportedBook source;
    private readonly SceneEvidenceIndex evidence;
    private readonly ParticipationImport people;

    internal ManuscriptDialogue(StudioDraft draft, ImportedBook source)
    {
        this.draft = draft;
        this.source = source;
        evidence = new(source);
        people = new(draft, source);
    }

    // Both positions matter when a paragraph has more than one exchange.
    private static (string, int, string, int) Position(DialoguePair pair) =>
        (pair.Opening.Evidence.ParagraphId, pair.Opening.Start, pair.Reply.Evidence.ParagraphId, pair.Reply.Start);

    internal IEnumerable<DialogueEntry> Scan(int? chapter = null, CancellationToken token = default)
    {
        var reviewed = draft.SpeakerReviews is { Count: > 0 }
            ? new SpeakerReview(draft, source, people).Resolve(token).ToLookup(p => p.Chapter) : null;
        var locked = (draft.ApprovedConversations ?? []).Select(c => c.Id).ToHashSet();
        var approvals = (draft.ApprovedReplies ?? []).Select(r => r.Id).ToHashSet();
        var byChapter = draft.Scenes.Index().Where(row => row.Item.Viewpoint != FullBookCompiler.BaselineId &&
            row.Item.ReviewFindings.Count == 0).ToLookup(row => row.Item.Chapter);
        foreach (var section in source.Chapters.Where(c => chapter == null || c.Number == chapter))
        {
            token.ThrowIfCancellationRequested();
            var dialogue = new DialogueAttribution(people.Speakers.At(section.Number));
            ReplyPassages? passages = null;
            var placements = byChapter[section.Number].SelectMany(row => LocalPairs(row.Index, row.Item, locked, dialogue, token))
                .ToLookup(p => Position(p.Local));
            IEnumerable<DialoguePair> pairs = dialogue.Pairs(section, token);
            if (reviewed?.Contains(section.Number) == true)
            {
                var confirmed = reviewed[section.Number].ToDictionary(Position);
                var order = section.Paragraphs.Index().ToDictionary(p => p.Item.Id, p => p.Index);
                pairs = pairs.Where(p => !confirmed.ContainsKey(Position(p))).Concat(confirmed.Values)
                    .OrderBy(p => order[p.Reply.Evidence.ParagraphId]).ThenBy(p => p.Reply.Start);
            }
            List<DialogueEntry>? rows = approvals.Count == 0 ? null : [];
            foreach (var pair in pairs)
            {
                if (!people.DistinctPeople(pair.Chapter, pair.Opening.Actor!, pair.Reply.Actor!)) continue;
                var targets = pair.Opening.Cue == SpeakerCue.Reviewed ? [] : placements[Position(pair)].Where(p =>
                    p.Local.Opening.Actor == pair.Opening.Actor && p.Local.Reply.Actor == pair.Reply.Actor &&
                    p.Local.Opening.Words == pair.Opening.Words && p.Local.Reply.Words == pair.Reply.Words).ToArray();
                passages ??= new(section, source.Sha256, draft);
                var entry = new DialogueEntry(pair, targets, passages.Assess(pair));
                if (rows == null) yield return entry;
                else rows.Add(entry);
            }
            if (rows == null) continue;
            // An answer already used by an approved branch cannot also be the
            // opening of the next branch. The package validator remains authoritative.
            var approved = rows.Select(r => r.Reply.Opportunity).OfType<ReplyOpportunity>()
                .Where(p => approvals.Contains(p.Id)).ToList();
            foreach (var row in rows)
            {
                if (row.Reply.Opportunity is { } place && !approvals.Contains(place.Id) &&
                    approved.Find(p => p.End > place.OpeningStart && p.OpeningStart < place.End) is { } conflict)
                    yield return row with { BlockedBy = conflict.Id };
                else yield return row;
            }
        }
    }

    private IEnumerable<DialoguePlacement> LocalPairs(int index, AdaptedScene scene, HashSet<string> locked,
        DialogueAttribution dialogue, CancellationToken token)
    {
        if (scene.Evidence.FirstOrDefault() is not { Quote.Length: >= 3 and <= 500 } cue ||
            !scene.Passage.Contains(cue.Quote, StringComparison.Ordinal) ||
            locked.Count > 0 && scene.Participants.Any(a => scene.Participants.Any(b => a != b &&
                locked.Contains(ConversationSite.PairId(scene, a.PersonId, b.PersonId))))) yield break;
        var local = evidence.Through(scene);
        if (local.Count == 0 || local.Any(p => dialogue.Blocked(p.Narrative))) yield break;
        var chapter = new ImportedChapter(scene.Chapter, scene.Title,
            local.Select(p => new SourceParagraph(p.ParagraphId, 1, 1, p.Text)).ToList());
        foreach (var pair in dialogue.Pairs(chapter, token))
        {
            var actors = new[] { pair.Opening.Actor!, pair.Reply.Actor! };
            if (actors.Any(id => !people.DistinctPeople(scene.Chapter, scene.Viewpoint, id)) ||
                actors.All(id => scene.Participants.Any(p => p.PersonId == id && p.CanConverse)) ||
                scene.Participants.Any(p => actors.Contains(p.PersonId) && !p.CanConverse && p.ImportedRole == null) ||
                scene.Present.Union(actors).Count() > 20 || scene.Participants.Select(p => p.PersonId).Union(actors).Count() > 20)
                continue;
            // An unlabelled answer supplies no independent evidence of presence. It can only
            // be confirmed for someone already placed here by the draft.
            var adjacent = local.TakeLast(2).Any(p => p.ParagraphId == pair.Reply.Evidence.ParagraphId);
            if (new[] { pair.Opening, pair.Reply }.Any(turn => !scene.Present.Contains(turn.Actor!) &&
                (!turn.Explicit || !adjacent || people.AlreadyRepresented(scene, turn.Actor!)))) continue;
            yield return new(index, scene, pair, source.Sha256);
        }
    }

    internal StudioDraft Confirm(DialoguePlacement placement)
    {
        var scene = draft.Scenes[placement.Index];
        if (placement.SourceHash != source.Sha256 || scene != placement.Scene)
            throw new InvalidDataException("This scene changed. Review the source again.");
        var participants = scene.Participants.ToList();
        var present = scene.Present.ToList();
        foreach (var turn in new[] { placement.Local.Opening, placement.Local.Reply })
        {
            var actor = turn.Actor!;
            var prior = participants.SingleOrDefault(p => p.PersonId == actor);
            if (prior?.CanConverse == true) continue;
            if (!present.Contains(actor)) present.Add(actor);
            var updated = prior ?? new SceneParticipant(actor, false, null, []);
            if (prior != null) participants.Remove(prior);
            participants.Add(updated with { CanConverse = true, ImportedRole = null,
                Evidence = [turn.Evidence, .. updated.Evidence.Where(e => e != turn.Evidence)] });
        }
        var scenes = draft.Scenes.ToList();
        scenes[placement.Index] = scene with { Present = present, Participants = participants };
        var edited = draft with { Scenes = scenes };
        var id = ConversationSite.PairId(scene, placement.Local.Opening.Actor!, placement.Local.Reply.Actor!);
        if (!new ConversationReview(source).Scan(edited, includeGaps: false).Sites.Any(s => s.Id == id))
            throw new InvalidDataException("The selected exchange no longer has two supported speakers here.");
        return edited;
    }
}
