namespace Numa.Core;

// The probabilities belong to the investigator. No possible finding is
// supplied to the reader or committed by the forecast.
public sealed record PossibleFinding(string Text, int Likelihood);

public sealed record InquiryDecision(string PlanId, IReadOnlyList<PossibleFinding> Findings)
{
    internal void Validate(BookEdition book, StoryEventRule rule, Scene site, Inquiry inquiry)
    {
        if (book.FormatVersion < 19 || string.IsNullOrWhiteSpace(PlanId) || PlanId == rule.PlanId ||
            Findings is not { Count: >= 2 and <= 8 } ||
            Findings.Any(f => f == null || string.IsNullOrWhiteSpace(f.Text) || f.Text.Length > 500 ||
                f.Text.Trim() != f.Text || f.Text.Any(char.IsControl) || f.Text.EndsWith('?') || f.Likelihood is < 1 or > 99) ||
            Findings.Sum(f => f.Likelihood) != 100 ||
            Findings.Where((f,i) => Findings.Take(i).Any(earlier =>
                StatementMeaning.Equivalent(f.Text,earlier.Text))).Any())
            throw new BookValidationException($"'{rule.Id}' needs two to eight distinct possible findings totalling 100% in format 19.");

        if (inquiry.Observation is { } known && !Findings.Any(f => f.Text == known) ||
            inquiry.Observation == null && inquiry.SourceId == null &&
            !site.Arrivals.Select(a => a.Passage).Prepend(site.Passage).Any(p => Observe(p) != null))
            throw new BookValidationException($"'{rule.Id}' needs a possible finding supported by a local passage.");

        var options = book.EventRules.Where(r => r.PlanId == PlanId).ToArray();
        if (options.Length is < 2 or > 8 || options.Any(option =>
            option.ActorId != rule.ActorId || option.SiteSceneId != rule.SiteSceneId ||
            option.Delay <= rule.Delay || option.Trigger != rule.Trigger || option.OnEntry == null ||
            !option.OnEntry.SequenceEqual(rule.OnEntry) || option.Initiative != null ||
            option.Forecast == null || option.Forecast.WaitMinutes != null))
            throw new BookValidationException($"'{rule.Id}' needs a later forecast plan for the same actor, site and trigger.");
    }

    // Match only the actual, resolved scene after the investigator has
    // committed. Overlapping descriptions cannot identify one result.
    internal string? Observe(string passage)
    {
        bool Cited(string text)
        {
            int i = -1;
            while ((i = passage.IndexOf(text,i+1,StringComparison.Ordinal)) >= 0)
            {
                var end = i+text.Length;
                if ((i==0 || !char.IsLetterOrDigit(text[0]) || !char.IsLetterOrDigit(passage[i-1])) &&
                    (end==passage.Length || !char.IsLetterOrDigit(text[^1]) || !char.IsLetterOrDigit(passage[end])))
                    return true;
            }
            return false;
        }
        var visible = Findings.Where(f => Cited(f.Text)).Take(2).ToArray();
        return visible is [var one] ? one.Text : null;
    }

    // Compare the expected value of a single response chosen now with the
    // expected value of choosing after observing. A universally best response
    // makes the information worthless, even when the approach is very cheap.
    internal decimal Gain(BookEdition book, StoryEventRule rule, Inquiry inquiry, Reading state)
    {
        var decision = state.Events.FindLast(e => e.Outcome == EventOutcome.Pending &&
            book.EventsById[e.RuleId].PlanId == PlanId && e.DueMinute > state.Minute);
        if (decision == null || decision.DueMinute - state.Minute >= inquiry.MaxAge) return 0;
        var actor = rule.ActorId;
        // Feasibility is estimated from personal commitments and observations.
        // World guards and the source's actual account are resolved only later.
        var options = book.Plans[PlanId].Where(option =>
            (option.Strategy == null || option.Strategy.Available(state,actor)) &&
            (option.RelationshipRequires == null || SocialDynamics.Meets(state,actor,option.RelationshipRequires)) &&
            option.ActorKnows.All(state.Facts.Contains)).ToArray();
        if (options.Length < 2) return 0;

        var fixedScores = new decimal[options.Length];
        decimal informed = 0;
        foreach (var finding in Findings)
        {
            var sample = new CharacterMemory(actor,inquiry.SourceId ?? actor,
                inquiry.SourceId == null ? "account-observed" : "account-heard",
                finding.Text,rule.SiteSceneId,state.Revision)
            {
                Topic = inquiry.Topic, ReportedBy = inquiry.SourceId, ObservedAt = state.Minute,
                EvidenceSource = inquiry.SourceId == null ? "observation/" + rule.SiteSceneId + "/" + inquiry.Topic :
                    "speaker/" + inquiry.SourceId
            };
            var imagined = state with
            {
                Minute = decision.DueMinute,
                CharacterMemories = [..state.CharacterMemories,sample]
            };
            decimal? best = null;
            for (int i = 0; i < options.Length; i++)
            {
                var response = options[i];
                if (!CharacterAccounts.Matches(imagined,response.ActorBelieves)) continue;
                decimal score = response.Forecast!.Evaluate(imagined,actor).Score * finding.Likelihood / 100m;
                fixedScores[i] += score;
                if (best == null || score > best) best = score;
            }
            informed += best ?? 0;
        }
        return Math.Max(0,informed - fixedScores.Max());
    }
}
