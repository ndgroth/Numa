namespace Numa.Core;

public sealed record ProfileConflict(string Kind, ProfileFactor First, ProfileFactor Second, string Reason,
    string Tactic);

public static partial class ProfileTimeline
{
    // One resolution per family. No missing value contributes a vote.
    private static IEnumerable<ProfileConflict> Conflicts(ActiveProfile profile)
    {
        foreach (var (kind, first, second, reason, tactic) in CompetingAims)
        {
            if (Strongest(profile, first)?.First is not { } left ||
                Strongest(profile, second)?.First is not { } right) continue;
            yield return new(kind, left, right, reason, tactic);
        }
    }

    private static readonly (string Kind, string[] First, string[] Second, string Reason, string Tactic)[] CompetingAims =
    [
        ("reliance", ["contempt", "dismissiveness"], ["dependence", "emotionalDependence"],
            "Reliance complicates the wish to brush someone off.", "Keep a boundary without closing the channel."),
        ("standing", ["authority"], ["anxiety", "fear"],
            "Taking charge competes with fear of the consequences.", "Check what is at stake before giving a direction."),
        ("attachment", ["affection", "loyalty"], ["resentment", "revenge"],
            "A continuing attachment conflicts with a grievance.", "Ask what changed before offering support."),
        ("risk", ["recklessness"], ["intelligence", "wisdom"],
            "An impulse to take a risk competes with the ability to foresee its cost.", "Pause over a concrete risk."),
        ("curiosity", ["curiosity"], ["fear", "anxiety"],
            "An interest in learning more competes with fear.", "Ask for clarification before getting involved."),
        ("restraint", ["anger", "quickTemper"], ["selfControl", "patience"],
            "An impulse to react meets a wish for restraint.", "Take time before answering."),
        ("obligation", ["greed", "ambition"], ["honour", "duty"],
            "Personal gain competes with a sense of obligation.", "Check the terms before pursuing a benefit."),
        ("disclosure", ["honesty"], ["secrecy", "protectiveness"],
            "Candour conflicts with protecting information.", "Defer a sensitive answer.")
    ];

    internal static string ConflictSummary(string? key)
    {
        var match = CompetingAims.FirstOrDefault(e => e.Kind == key);
        return match.Kind == null ? "The listener weighs competing priorities." : match.Reason + " " + match.Tactic;
    }

    private static Inclination? ResolveConflict(ActiveProfile profile, string words, int minute)
    {
        ProfileIntent? intent = null;
        foreach (var tension in Conflicts(profile))
        {
            intent ??= ProfileIntent.ReadLabel(words);
            SocialDecision? response = tension.Kind switch
            {
                "reliance" => SocialDecision.Decline,
                "standing" or "curiosity" => SocialDecision.WeighRisk,
                "risk" when intent.Caution || intent.Danger || intent.Reckless =>
                    SocialDecision.WeighRisk,
                "obligation" when intent.Gain => SocialDecision.AskForEvidence,
                "disclosure" when intent.Confide => SocialDecision.Defer,
                _ => null
            };
            if (response != null)
                return new(response, new("tension", minute, false, [tension.First, tension.Second]) { Conflict = tension.Kind });
        }
        return null;
    }

    private static Inclination? RememberedReply(BookEdition book, Reading state, string actor, string other,
        ActiveProfile profile, ProfileSituation situation)
    {
        if (!situation.Present || situation.Interrupted || situation.UnderPressure || situation.InCompany ||
            !UsesBaseline(state, actor, other)) return null;
        var episodes = Episodes(book, state, actor, other);
        var unsettled = episodes.Where(e => !e.Resolved && e.Revision < state.Revision &&
            e.Kind is "pressure" or "breach" or "concern").Select(e => e.Revision).ToHashSet();
        if (unsettled.Count == 0) return null;
        var losses = TurningPoints(book, state, actor, other)
            .Where(p => p.Change < 0 && unsettled.Contains(p.Revision)).DistinctBy(p => p.Revision).Take(3).ToArray();
        if (losses.Length == 0) return null;
        var later = episodes.Where(e => e.Revision > losses[0].Revision && e.Revision < state.Revision)
            .OrderByDescending(e => e.Revision).FirstOrDefault(e => e.Kind is "repair" or "support" or "pressure" or "breach");
        var cautious = Strongest(profile, "suspicion", "resentment", "skepticism");
        bool easing = later?.Kind is "repair" or "support";
        var causes = losses.Select(p => p.Revision).ToList();
        if (easing) causes.Insert(0, later!.Revision);
        return new(easing || cautious == null ? SocialDecision.Clarify : SocialDecision.AskForEvidence,
            new(easing ? "rebuilding" : "guarded", Elapsed(book, state), false,
                cautious == null ? [] : [cautious.First])
            {
                EpisodeRevision = losses[0].Revision, Causes = causes.ToArray()
            });
    }
}
