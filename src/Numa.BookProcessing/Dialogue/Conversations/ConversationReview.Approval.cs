using Numa.Core;

namespace Numa.BookStudio;

public sealed record ReviewedLine(string SpeakerId, string Text, string Delivery = "say", string? Intent = null);
public sealed record ApprovedConversation(string Id, string EvidenceHash, string Topic, int Minutes,
    ReviewedLine Opening, ReviewedLine Reply, bool SourceWording);

internal sealed partial class ConversationReview
{
    internal static readonly IReadOnlyList<string> Intentions =
        ["support", "betray", "inform", "correct", "deceive", "persuade", "manipulate"];
    internal static readonly IReadOnlyList<string> Deliveries = ["say", "whisper", "shout"];

    // This is a separate, explicit scene edit. It grants no hearing, sight or knowledge.
    internal static StudioDraft ConfirmSpeaker(StudioDraft draft, ConversationGap gap, string actor, string quote)
    {
        if (gap.Unconfirmed?.Contains(actor) != true || gap.Context == null ||
            !StudioSource.Short(quote, 500) || quote.Trim().Length < 3)
            throw new InvalidDataException("Choose a present character and copy 3 to 500 characters of local evidence.");
        var matches = gap.Context.Where(e => e.Quote.Contains(quote, StringComparison.Ordinal)).ToArray();
        var person = draft.Cast.Single(p => p.Id == actor);
        var suggested = gap.Suggestion?.Actor == actor && gap.Suggestion.Evidence.Quote == quote;
        if (matches.Length != 1 || !suggested && !person.Aliases.Append(person.Name).Any(name =>
            CastEvidence.Mention(quote, name) && !draft.Cast.Any(p => p.Id != actor &&
                p.Aliases.Append(p.Name).Contains(name, StringComparer.OrdinalIgnoreCase))))
            throw new InvalidDataException("Use an exact excerpt from one displayed paragraph that names the speaker unambiguously.");
        var evidence = new StudioEvidence(matches[0].ParagraphId, quote);
        var scene = draft.Scenes.Single(s => s.Viewpoint == gap.Scene.Viewpoint && s.Order == gap.Scene.Order);
        var prior = scene.Participants.SingleOrDefault(p => p.PersonId == actor) ?? new(actor, false, null, []);
        var confirmed = prior with { CanConverse = true, ImportedRole = null,
            Evidence = [evidence, .. prior.Evidence.Where(e => e != evidence)] };
        var revised = scene with { Participants = [.. scene.Participants.Where(p => p.PersonId != actor), confirmed] };
        return draft with { Scenes = draft.Scenes.Select(s => s == scene ? revised : s).ToList() };
    }

    internal static StudioDraft Approve(StudioDraft draft, ConversationSite site, string topic, int minutes,
        ReviewedLine opening, ReviewedLine reply)
    {
        var approval = new ApprovedConversation(site.Id, site.Fingerprint, topic.Trim(), minutes,
            opening with { Text = opening.Text.Trim() }, reply with { Text = reply.Text.Trim() }, false);
        approval = approval with { SourceWording = Unchanged(site, approval) };
        _ = ToRule(site, approval);
        return draft with { ApprovedConversations = [.. (draft.ApprovedConversations ?? [])
            .Where(a => a.Id != site.Id), approval] };
    }

    internal static StudioDraft Withdraw(StudioDraft draft, string id)
    {
        var approvals = draft.ApprovedConversations ?? [];
        if (!approvals.Any(a => a.Id == id)) throw new InvalidDataException("This conversation is no longer approved.");
        var remaining = approvals.Where(a => a.Id != id).ToArray();
        return draft with { ApprovedConversations = remaining.Length > 0 ? remaining : null };
    }

    private static bool Unchanged(ConversationSite site, ApprovedConversation approval) =>
        site.Lines is { } lines && approval.Opening.SpeakerId == site.First.Id &&
        approval.Opening.Text == lines.Opening && approval.Reply.Text == lines.Reply;

    internal static IReadOnlyList<StoryEventRule> Compile(StudioDraft draft, ImportedBook source)
    {
        if (draft.ApprovedConversations is not { Count: > 0 } approvals) return [];
        var sites = new ConversationReview(source).Scan(draft, includeGaps: false).Sites.ToDictionary(s => s.Id);
        var rules = new List<StoryEventRule>();
        var ids = draft.EventRules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var approval in approvals)
        {
            if (approval is not { Id.Length: > 0, Opening: not null, Reply: not null } ||
                !ids.Add(approval.Id) || !sites.TryGetValue(approval.Id, out var site) ||
                site.Fingerprint != approval.EvidenceHash || Unchanged(site, approval) != approval.SourceWording)
                throw new InvalidDataException("An approved conversation is duplicated or its evidence changed. Review it again.");
            var rule = ToRule(site, approval);
            if (draft.EventRules.Concat(rules).Any(r => r.SiteSceneId == site.SceneId && r.Exchange != null &&
                r.Exchange.Any(beat => rule.Exchange!.Any(line => beat.SpeakerId == line.SpeakerId &&
                    StudioSource.Key(beat.Text) == StudioSource.Key(line.Text)))))
                throw new InvalidDataException($"A scheduled line is already in use at {site.Scene.Title}.");
            rules.Add(rule);
        }
        return rules;
    }

    private static StoryEventRule ToRule(ConversationSite site, ApprovedConversation approval)
    {
        var (a, b) = (approval.Opening, approval.Reply);
        var pair = new HashSet<string>([site.First.Id, site.Second.Id], StringComparer.Ordinal);
        if (a.SpeakerId == b.SpeakerId || !pair.SetEquals([a.SpeakerId, b.SpeakerId]))
            throw new InvalidDataException("Choose the two cited speakers.");
        if (approval.Minutes is < 1 or > 1440)
            throw new InvalidDataException("Set a delay of 1 to 1,440 story minutes after entering the scene.");
        var passage = StudioSource.Key(site.Scene.Passage);
        ConversationBeat Beat(ReviewedLine line, string listener)
        {
            if (string.IsNullOrWhiteSpace(line.Text) || !Deliveries.Contains(line.Delivery) ||
                line.Intent != null && !Intentions.Contains(line.Intent))
                throw new InvalidDataException("Supply both lines and select a listed delivery and intention.");
            if (Repeated(passage, line.Text))
                throw new InvalidDataException("A line is already on the page. Write a new line to avoid repeating it.");
            return new(line.SpeakerId, listener, line.Delivery, line.Text) { Intent = line.Intent };
        }
        const string goal = "Discuss the situation together.";
        ConversationBeat[] lines = [Beat(a, b.SpeakerId), Beat(b, a.SpeakerId)];
        var conversation = new ConversationRule(approval.Id, approval.Topic, lines) { Goal = goal };
        if (SocialDynamics.Problem(new() { Conversations = [conversation] }, site.Scene.Viewpoint,
            pair, new HashSet<string>(), []) is { } problem)
            throw new InvalidDataException($"Use a topic of up to 80 characters and plain spoken lines of up to 300 characters without quotation marks. {problem}");
        return new(approval.Id, null, a.SpeakerId, site.SceneId, goal)
        {
            OnEntry = [site.SceneId], Delay = approval.Minutes, Permanent = true,
            Topic = approval.Topic, Evidence = site.Anchor.Quote, Exchange = lines
        };
    }
}
