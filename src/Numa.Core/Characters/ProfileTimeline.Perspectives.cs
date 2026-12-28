namespace Numa.Core;

public sealed record ProfileStatement(int Value, int Confidence, int Revision, int Chapter, string Evidence);
public sealed record ProfilePerspective(string Trait, int? Actual, ProfileStatement? Self,
    ProfileStatement? Intended, ProfileStatement? Expected, ProfilePerception? Impression)
{
    public ProfilePresentation? Presentation { get; init; }
}
public sealed record ProfileContextPattern(string Trait, string Context, int Typical, int Elsewhere,
    int Samples, int OtherSamples, int Revision);

public static partial class ProfileTimeline
{
    private sealed partial class PairHistory
    {
        internal readonly List<Expression> Accounts = [];
    }

    private static Inclination? RestrainedReply(BookEdition book, Reading state, string actor, string other,
        Signal distant)
    {
        if (!CanRecall(book, state, actor, other, out var here) ||
            !Experiences(book, state, here).Encounters.TryGetValue((other, actor), out var prior)) return null;
        var trait = distant.First.Trait;
        var intention = prior.Accounts.LastOrDefault(a => a.Cue.SpeakerView == "intended" && a.Cue.Trait == trait &&
            a.Revision < state.Revision && state.Revision - a.Revision <= 24 && here.Chapter - a.Chapter <= 2);
        if (intention != null && intention.Cue.Value + 20 <= distant.First.Value)
            return new(SocialDecision.Decline, new("presentation", Elapsed(book, state), false,
                [distant.First]) { EpisodeRevision = intention.Revision });
        if (prior.Accounts.Count >= 2 && Direct(book, state, actor, other).Personal("selfControl") is >= 65 and int restraint)
        {
            Expression? Claim(string view) => prior.Accounts.LastOrDefault(a => a.Cue.SpeakerView == view &&
                a.Cue.Trait == trait && a.Revision < state.Revision && state.Revision - a.Revision <= 24 &&
                here.Chapter - a.Chapter <= 2);
            if (Claim("self") is { } self && Claim("expected") is { } expected &&
                expected.Cue.Value - self.Cue.Value >= 25)
                return new(SocialDecision.Decline, new("misunderstanding", Elapsed(book, state), false,
                    [distant.First, new("selfControl", restraint, false)])
                    { Causes = [self.Revision, expected.Revision] });
        }
        if (prior.Displays.Count < 4) return null;
        var pattern = ContextPatterns(book, state, actor, other)
            .FirstOrDefault(p => p.Trait == trait && p.Typical < p.Elsewhere);
        return pattern == null ? null : new(SocialDecision.Decline, new("modulate", Elapsed(book, state), false,
            [distant.First with { Usual = pattern.Typical }]) { EpisodeRevision = pattern.Revision });
    }

    // Private author inspection. Statements about another mind are
    // attributed to the speaker. Never use them as the listener's outlook.
    public static IReadOnlyList<ProfilePerspective> Perspectives(BookEdition book, Reading state,
        string actor, string other)
    {
        if (!CanRecall(book, state, actor, other, out var here) || !RecallAllowed(here, state, actor, other))
            return [];
        var active = Active(book, state, actor, other);
        Experiences(book, state, here).Encounters.TryGetValue((other, actor), out var pair);
        var accounts = pair?.Accounts.OrderByDescending(c => c.Revision).Take(128).ToArray() ?? [];
        var keys = accounts.Select(c => c.Cue.Trait).Concat(ObservedTraits(book, state, other, actor))
            .Concat(["contempt", "dismissiveness"]).Distinct(StringComparer.Ordinal);
        var result = new List<ProfilePerspective>();
        var context = Situation(book, state, actor, other, false);
        var setting = context.Present ? PresentationSetting(book, state, here.At(state), active, actor, other, context.InCompany) : null;
        var patterns = ContextPatterns(book, state, actor, other);
        foreach (var key in keys)
        {
            if (ProfileCharacteristic.Find(key) is not { } descriptor ||
                !descriptor.Directed && !UsesBaseline(state, actor, null)) continue;
            ProfileStatement? Latest(string view)
            {
                var claim = accounts.FirstOrDefault(e => e.Cue.Trait == key && e.Cue.SpeakerView == view);
                return claim == null ? null : new(claim.Cue.Value, claim.Cue.Confidence, claim.Revision,
                    claim.Chapter, claim.Cue.Evidence);
            }
            var row = new ProfilePerspective(key, descriptor.Directed ? active.Directed(key) : active.Personal(key),
                Latest("self"), Latest("intended"), Latest("expected"), Perception(book, state, other, actor, key));
            result.Add(row with { Presentation = Presentation(row, patterns.FirstOrDefault(p => p.Trait == key),
                setting, state.Revision) });
        }
        return result;
    }

    // Only the speaker's own delivered cues teach habits. Contrast two
    // comparable sets of distinct lines. Neither the listener's impression
    // nor an inferred private motive is an input.
    public static IReadOnlyList<ProfileContextPattern> ContextPatterns(BookEdition book, Reading state,
        string actor, string other)
    {
        if (!CanRecall(book, state, actor, other, out var here) || !RecallAllowed(here, state, actor, other) ||
            !Situation(book, state, actor, other, false).Present) return [];
        var history = Experiences(book, state, here);
        if (!history.Encounters.TryGetValue((other, actor), out var pair) || pair.Displays.Count < 4) return [];
        var current = here.At(state);
        bool company = KnowledgeHistory.InCompany(current, state, actor, other);
        var candidates = pair.Displays.Where(d => d.Source == "dialogue" && d.Cue.Confidence >= 60 &&
                d.Chapter <= here.Chapter && here.Chapter - d.Chapter <= 16 && state.Revision - d.Revision is >= 0 and <= 128)
            .TakeLast(96).ToArray();
        if (candidates.Length < 4) return [];
        var words = history.BehaviorLines.Where(l => l.Actor == actor && l.Target == other &&
            state.Revision - l.Revision is >= 0 and <= 128).ToDictionary(l => l.Revision);
        var results = new List<ProfileContextPattern>();
        foreach (var group in candidates.Where(d => words.ContainsKey(d.Revision))
            .GroupBy(d => (d.Cue.Trait, d.Cue.IsReply)))
        {
            if (ProfileCharacteristic.Find(group.Key.Trait) is not { RequiresExplicitEvidence: false } trait ||
                !trait.Directed && !UsesBaseline(state, actor, null)) continue;
            var samples = group.OrderByDescending(d => d.Revision)
                .DistinctBy(d => StoryEngine.NormalizeWords(words[d.Revision].Words)).ToArray();
            if (samples.Length < 4) continue;
            Compare(company ? "In company" : "In private", d => words[d.Revision].InCompany == company);
            if (current.PlaceId != null)
                Compare("At this place", d => book.FindScene(d.Scene)?.PlaceId == current.PlaceId);
            void Compare(string label, Func<Expression, bool> match)
            {
                var same = samples.Where(match).Take(8).ToArray();
                var otherCases = samples.Where(d => !match(d)).Take(8).ToArray();
                if (same.Length < 2 || otherCases.Length < 2) return;
                int Median(Expression[] set) => Numa.Core.BehaviorBaseline.Median(set.Select(d => d.Cue.Value));
                int typical = Median(same), different = Median(otherCases);
                if (Math.Abs(typical - different) >= 15)
                    results.Add(new(group.Key.Trait, label, typical, different, same.Length,
                        otherCases.Length, same[0].Revision));
            }
        }
        return results.OrderByDescending(s => Math.Abs(s.Typical - s.Elsewhere)).Take(8).ToArray();
    }
}
