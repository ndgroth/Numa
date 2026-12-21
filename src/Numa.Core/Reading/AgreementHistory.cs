namespace Numa.Core;

public sealed record AgreementStep(int Minute, string Description)
{
    // Only receipts have an originating turn. A deadline inferred by the reader has none.
    internal int? Revision { get; init; }
}

public sealed record AgreementTimeline(int Origin, string? Person, string Status, IReadOnlyList<AgreementStep> Steps)
{
    public bool Open => Status is "offered" or "countered" or "accepted" or "claimed" or "disputed" or "unverified";
    public bool Matches(string? query, string? filter)
    {
        bool include = filter switch
        {
            null or "" or "all" => true,
            "open" => Open,
            "fulfilled" => Status == "fulfilled",
            "overdue" => Status is "overdue" or "expired" or "unverified",
            "closed" => !Open,
            _ => false
        };
        if (!include || string.IsNullOrWhiteSpace(query)) return include;
        var term = query.Trim();
        return Person?.Contains(term, StringComparison.OrdinalIgnoreCase) == true ||
            Steps.Any(s => s.Description.Contains(term, StringComparison.OrdinalIgnoreCase));
    }
}

internal static partial class ReadingReview
{
    // Build timelines from the receipts available to this viewpoint. Looking
    // up the final state first would disclose privately performed work.
    internal static IReadOnlyList<AgreementTimeline> History(BookEdition book, Scene scene, Reading state)
    {
        if (!Available(book,scene,state)) return [];
        var viewer = scene.ViewpointId;
        var groups = new Dictionary<int,List<SocialChange>>();
        for (int i = state.SocialHistory.Count - 1; i >= 0; i--)
        {
            var change = state.SocialHistory[i];
            if (change.Revision > state.Revision || change.Minute > state.Minute || change.Promise is not { } duty ||
                !duty.Audience.Contains(viewer) || !VisibleTerms(book,scene,state,duty)) continue;
            // Treat a remote timeout just like a receipt that never arrived.
            // Derive the date from the known deadline below, never the hidden event.
            if (duty.Status == "overdue" && PublicStatus(state,viewer,duty) == "unverified") continue;
            if (!groups.TryGetValue(duty.Origin, out var changes))
            {
                if (groups.Count >= 64) continue;
                groups.Add(duty.Origin,changes = []);
            }
            if (changes.Count < 16) changes.Add(change);
        }
        var result = new List<AgreementTimeline>(groups.Count);
        foreach (var changes in groups.Values)
        {
            var current = changes[0].Promise!;
            var other = current.Debtor == viewer ? current.Creditor : current.Debtor;
            var name = Person(book,scene,state,other);
            var steps = new List<AgreementStep>();
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                var change = changes[i];
                var duty = change.Promise!;
                if (duty.Debtor != current.Debtor || duty.Creditor != current.Creditor) continue;
                var description = Describe(duty,viewer,name);
                if (steps.LastOrDefault()?.Description != description && PassageSafety.Allows(book,scene,state,description))
                    steps.Add(new(change.Minute,description) { Revision = change.Revision });
            }
            if (steps.Count == 0) continue;
            var status = PublicStatus(state,viewer,current);
            if (status == "unverified" && current.Status == "accepted" && current.Deadline is int due)
                steps.Add(new(Math.Max(due+1,steps[^1].Minute),"The deadline passed. The outcome is unconfirmed."));
            result.Add(new(current.Origin,name,status,steps));
        }
        return result;
    }

    private static string Describe(Agreement duty, string viewer, string? name)
    {
        var other = name ?? "The other person";
        var who = duty.Debtor == viewer ? "You" : other;
        var proposer = duty.Proposer == viewer ? "You" : duty.Proposer == null ? null : other;
        var outcome = duty.Status switch
        {
            "offered" => proposer == null ? "Offer made" : $"{proposer} made an offer",
            "countered" => proposer == null ? "Counteroffer made" : $"{proposer} proposed new terms",
            "accepted" => "Agreed",
            "fulfilled" => "Fulfilled",
            "claimed" => "Completion reported",
            "disputed" => "Completion disputed",
            "false-claim" or "contradicted" => "Claim contradicted",
            "expired" => "Expired",
            "overdue" => "Deadline missed",
            "unverified" => "Outcome unconfirmed",
            "broken" => "Promise broken",
            "released" => "Released from the promise",
            "withdrawn" => "Withdrawn",
            "declined" => "Declined",
            "superseded" => "Replaced by new terms",
            "forgotten" => "Forgotten",
            "refused" => "Refused",
            "prevented" => "Prevented",
            _ => "Agreement updated"
        };
        var deadline = duty.Deadline is int due ? $" · due minute {due}" : "";
        var partner = duty.Debtor == viewer ? $" for {name ?? "the other person"}" : " for you";
        return $"{outcome} · {who} to {duty.Terms}{partner}{deadline}";
    }
}
