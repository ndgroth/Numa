namespace Numa.Core;

public sealed record ProfileIdentityNote(string Aspect, string Reading, IReadOnlyList<ProfileFactor> Factors);
public sealed record ProfileBond(string Quality, int Value, int? Earlier, string Basis);
public sealed record ProfileRelationshipCourse(string Description, string Direction, string? Approach,
    int Confidence, IReadOnlyList<ProfileBond> Measures, int Unresolved);
public sealed record ProfileInterior(IReadOnlyList<ProfileIdentityNote> Identity, IReadOnlyList<ProfileStability> Stability,
    IReadOnlyList<ProfileAppraisal> Appraisals, IReadOnlyList<ProfileInfluenceLayer> Layers,
    ProfileRelationshipCourse? Relationship, IReadOnlyList<ProfileHabit> Habits,
    IReadOnlyList<ProfileTestedExpectation> Tested);

public static partial class ProfileTimeline
{
    // Private author snapshot. A contrary experience remains visible beside
    // the profile, even when it does not yet support a lasting revision.
    public static ProfileInterior InnerLife(BookEdition book, Reading state, string actor, string? other = null)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actor, other, out var scene) ||
            !RecallAllowed(scene, state, actor, other)) return new([], [], [], [], null, [], []);
        var profile = Active(book, state, actor, other);
        var notes = new List<ProfileIdentityNote>();
        void Note(string aspect, string reading, params ReadOnlySpan<string> keys)
        {
            if (Strongest(profile, keys) is not { } signal) return;
            notes.Add(new(aspect, reading, signal.Second == null ? [signal.First] : [signal.First, signal.Second]));
        }
        Note("Convictions", "Keeping faith with a commitment matters.", "honour", "duty", "honesty");
        Note("Ambition", "Personal gain or advancement carries weight.", "greed", "ambition");
        Note("Standing", "Recognition and how others see them matter.", "pride", "vanity");
        Note("Vulnerability", "Perceived danger or rejection can influence decisions.", "fear", "anxiety", "intimidation");
        Note("Attachment", "Protecting this bond can take priority.", "loyalty", "protectiveness", "emotionalDependence");
        Note("Control", "May try to set the terms of this interaction.", "domination", "authority", "coerciveness");
        Note("Empathy", "Another person's distress may carry little weight in this decision.", "lackOfCompassion", "cruelty");
        Note("Care", "May look for ways to ease the other person's burden.", "kindness", "compassion", "forgiveness");
        Note("Discretion", "May prefer to keep plans or information private.", "secrecy", "deception");
        Note("Distance", "May see a request for attention as beneath them.", "contempt", "haughtiness", "dismissiveness");
        Note("Coping", "Likely to look for another way through a setback.", "resilience", "resourcefulness", "determination");
        Note("Reasoning", "Likely to examine details before accepting a claim.", "deduction", "attention", "skepticism");
        foreach (var principle in Principles(book, state, actor, other).Where(p => p.Active && !p.Boundary).Take(3))
            notes.Add(new("Observed principle", $"{principle.Principle} · {principle.Examples} distinct examples.", []));
        if (profile.Personal("confidence") is <= 30 and int confidence && profile.Personal("pride") is >= 65 and int pride)
            notes.Add(new("Insecurity", "A wish for recognition may coexist with self-doubt.",
                [new("confidence", confidence, false), new("pride", pride, false)]));
        if (profile.Directed("authority") is >= 65 and int power && profile.Directed("cruelty") is >= 65 and int severity &&
            profile.Personal("selfControl") is int control)
            notes.Insert(0, new("Exercise of power", control >= 65 ? "May exercise authority deliberately even when harsh." :
                control <= 35 ? "May respond sharply to challenges to authority." : "Control may depend on the immediate situation.",
                [new("authority", power, true), new("cruelty", severity, true), new("selfControl", control, false)]));
        foreach (var conflict in Conflicts(profile).Take(3))
            notes.Add(new("Competing motives", conflict.Reason, [conflict.First, conflict.Second]));
        if (other != null)
            foreach (var view in Perspectives(book, state, actor, other).Where(p => p.Self != null).Take(3))
                notes.Add(new("Self-image", $"Self-assessment on turn {view.Self!.Revision}.",
                    [new(view.Trait, view.Self.Value, ProfileCharacteristic.Find(view.Trait)?.Directed == true)]));
        var cues = Appraisals(book, state, actor, other);
        var stability = ProfileCharacteristic.Defaults.Where(d => (!d.Directed || other != null) &&
                d.Layer is ProfileLayer.Personality or ProfileLayer.Relationship && !d.DynamicRelationship)
            .Select(d => Persistence(book, state, actor, d.Directed ? other : null, d.Key))
            .OfType<ProfileStability>().Where(s => s.Experiences > 0 || s.Resistance != null)
            .OrderByDescending(s => Math.Abs(s.Retained)).ThenByDescending(s => s.Experiences)
            .ThenByDescending(s => s.Anchors).Take(16).ToArray();
        int day = Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440);
        var layers = new List<ProfileInfluenceLayer>();
        foreach (var (layer, hours, min) in new[] { ("Immediate reaction", 1, 1), ("Mood", 12, 1),
            ("Emotional condition", 72, 2), ("Attitude", 24 * 21, 3) })
        {
            var set = cues.Where(a => Echo(state, a, day, hours) > 0)
                .GroupBy(a => (a.Other, a.Impulse)).Where(g => g.Count() >= min)
                .MaxBy(g => g.Sum(a => Echo(state, a, day, hours)));
            if (set == null) continue;
            var latest = set.First();
            int effect = Math.Min(100, set.Max(a => Echo(state, a, day, hours)) + 4 * (set.Count() - 1));
            layers.Add(new(layer, latest.Meaning, latest.Revision, effect,
                (long)state.Minute - state.Turns[latest.Revision - 1].Minute));
        }
        var relationship = other == null ? null : Course(book, state, actor, other, profile, scene);
        return new(notes, stability, cues, layers, relationship, other == null ? [] : Habits(book, state, actor, other),
            other == null ? [] : TestedExpectations(book, state, actor, other));
    }

    private static ProfileRelationshipCourse? Course(BookEdition book, Reading state, string actor, string other,
        ActiveProfile active, Scene scene)
    {
        var dimensions = new List<ProfileBond>();
        var history = Experiences(book, state, scene);
        var now = Position(scene.Chapter, history.Elapsed);
        foreach (var descriptor in ProfileCharacteristic.Defaults.Where(d => d.Directed))
        {
            if (active.Directed(descriptor.Key) is not int level) continue;
            var track = Resolve(book, state, actor, other, descriptor.Key);
            var source = SourcePoint(track, scene.Chapter, history.Elapsed);
            bool Estimated(ProfilePoint? point) =>
                point?.Evidence?.StartsWith("Relationship estimate · ", StringComparison.Ordinal) == true;
            bool estimated = Estimated(source);
            var prior = track.LastOrDefault(p => Position(p) < now && history.Chapters.Contains(p.Chapter) &&
                Estimated(p) == estimated && book.ProfileIdentities.At(actor, other, p.Chapter) ==
                    book.ProfileIdentities.At(actor, other, scene.Chapter));
            dimensions.Add(new(descriptor.Label, level, prior?.Value, prior == null ?
                estimated ? "Current estimate" : "Current rating" : $"Compared with Ch. {prior.Chapter}, minute {prior.Minute}"));
        }
        int? Mean(params ReadOnlySpan<string> keys)
        {
            int sum = 0, count = 0;
            foreach (var key in keys)
                if (active.Directed(key) is int value) { sum += value; count++; }
            return count < 2 ? null : (int)Math.Round((double)sum / count);
        }
        int? near = Mean("affection", "emotionalInvestment", "emotionalDependence", "loyalty");
        int? far = Mean("contempt", "dismissiveness", "disregard", "resentment");
        void Estimate(string name, int? value, string why)
        {
            if (value is int n) dimensions.Add(new(name, n, null, why));
        }
        Estimate("Desire for proximity", near, "Estimate from attachment and investment");
        Estimate("Desire for distance", far, "Estimate from distancing signals");
        Estimate("Willingness to cooperate", Mean("trust", "respect", "loyalty", "kindness"), "Estimate from regard for this person");
        int? reliance = SocialInfluence(book, state, actor, other).Reliance;
        Estimate("Practical reliance", reliance, "Recorded access to a resource, commitment or information");
        if (near != null && (reliance ?? active.Directed("dependence")) is int need)
            Estimate("Perceived replaceability", 100 - Math.Max(need, near.Value), "Estimate limited by attachment and reliance");
        if (dimensions.Count == 0) return null;
        string description = (near, far) switch
        {
            (>= 65, >= 65) => "Attachment alongside a desire for distance",
            (_, >= 65) when active.Directed("domination") >= 65 => "Distant and controlling",
            (_, >= 65) => "Strong distancing signals",
            (>= 65, _) when active.Directed("trust") <= 35 => "Attached but wary",
            (>= 65, _) => "Strong attachment",
            _ when reliance >= 60 => "Practical dependence",
            _ => "No single tendency dominates"
        };
        var changed = dimensions.Where(m => m.Earlier != null && Math.Abs(m.Value - m.Earlier.Value) >= 5)
            .OrderByDescending(m => Math.Abs(m.Value - m.Earlier!.Value)).Take(3).ToArray();
        string direction = changed.Length == 0 ? "No substantial change measured across comparable moments." :
            string.Join(" · ", changed.Select(m => $"{m.Quality} {m.Earlier}% → {m.Value}%"));
        var priorities = Objectives(book, state, actor, other);
        int gaps = Episodes(book, state, actor, other).Count(e => !e.Resolved && e.Kind is "concern" or "pressure" or "breach");
        var receipts = LearnedPair(book, state, actor, other)?.Contacts.Count ?? 0;
        return new(description, direction, priorities.FirstOrDefault()?.Tactic,
            Math.Min(90, 15 + Math.Min(10, dimensions.Count) * 3 + Math.Min(15, receipts) * 3), dimensions, gaps);
    }
}
