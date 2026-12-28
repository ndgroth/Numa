namespace Numa.Core;

public sealed record ProfilePresentation(int? LikelyDisplay, string Reason, string? Discrepancy, bool NeedsReview);

public static partial class ProfileTimeline
{
    private sealed record Setting(int Discretion, int Guard, string[] Reasons);

    // Check whose presence the speaker can actually recognise. A listener's
    // own authority over the speaker and a witness's are distinct signals.
    private static Setting PresentationSetting(BookEdition book, Reading state, Scene scene, ActiveProfile profile,
        string actor, string other, bool company)
    {
        int restraint = 0, guard = 0;
        var reasons = new List<string>();
        void Caution(string reason, int amount)
        {
            restraint = Math.Min(35, restraint + amount);
            reasons.Add(reason);
        }
        if (company && (profile.Personal("selfControl") >= 65 || profile.Personal("secrecy") >= 65))
            Caution("Restraint in company", 10);
        if (company)
        {
            foreach (var witness in scene.People.Where(p => p.Id != actor && p.Id != other && !p.Masked &&
                !p.LocalAddress && CharacterReality.ActorPresent(scene, state, p.Id) &&
                Attention.Sightline(scene, p.Id, actor) && Attention.Sightline(scene, p.Id, other) &&
                SocialInteractions.Recognized(scene, state, p)).Take(8))
            {
                var tie = Active(book, state, actor, witness.Id);
                if (tie.Directed("perceivedAuthority") >= 70 || tie.Directed("intimidation") >= 70)
                {
                    Caution("A recognised authority is present", 18);
                    break;
                }
                if (tie.Directed("rivalry") >= 70)
                {
                    Caution("A rival can observe the exchange", 10);
                    break;
                }
                if (tie.Directed("loyalty") >= 75 && profile.Personal("pride") >= 65)
                {
                    Caution("A valued witness and concern for standing", 8);
                    break;
                }
            }
        }
        var social = SocialInfluence(book, state, actor, other);
        if (social.Reliance >= 60 || profile.Directed("dependence") >= 75)
            Caution("Practical reliance on this person", 12);
        if (profile.Directed("vulnerability") >= 75 || profile.Personal("pain") >= 70)
            Caution("Current vulnerability", 8);
        var strain = Strain(book, state, actor);
        if (strain.Stress >= 60 || strain.Fatigue >= 70)
        {
            guard += 10;
            reasons.Add("Accumulated strain");
        }
        var recent = Episodes(book, state, actor, other).FirstOrDefault(e => !e.Resolved &&
            e.Kind is "pressure" or "breach" && state.Revision - e.Revision <= 3 &&
            (long)state.Minute - state.Turns[e.Revision - 1].Minute <= 60);
        if (recent != null)
        {
            guard += 8;
            reasons.Add("Recent confrontation");
        }
        if (social.Leverage >= 65 && profile.Directed("authority") >= 65)
        {
            guard += 6;
            reasons.Add("Authority backed by a resource");
        }
        return new(restraint, guard, reasons.ToArray());
    }

    private static ProfilePresentation Presentation(ProfilePerspective row, ProfileContextPattern? pattern,
        Setting? setting, int revision)
    {
        int? projection = null;
        string why = "No comparable display in this setting.";
        if (pattern != null)
        {
            projection = pattern.Typical;
            why = $"{pattern.Context} · {pattern.Samples} earlier examples";
        }
        else if (row.Intended is { } aim && revision - aim.Revision <= 8)
        {
            projection = aim.Value;
            why = "Recently stated intention";
        }
        else if (row.Actual is int value && setting != null && setting.Reasons.Length != 0 &&
            row.Trait is "contempt" or "dismissiveness" or "anger" or "resentment" or "haughtiness" or "hostility")
        {
            projection = Math.Clamp(value + setting.Guard - setting.Discretion, 0, 100);
            why = string.Join(" · ", setting.Reasons);
        }
        if (row.Impression is not { } signal || row.Actual is not int actual ||
            Math.Abs(signal.Expressed - actual) < 25) return new(projection, why, null, false);
        bool stated = row.Intended is { } intention && intention.Revision <= signal.LatestRevision &&
            signal.LatestRevision - intention.Revision < 8 && Math.Abs(intention.Value - signal.Expressed) <= 15;
        if (stated) return new(projection, why, "The delivery fits a previously stated intention.", false);
        if (pattern != null && Math.Abs(pattern.Typical - signal.Expressed) <= 12)
            return new(projection, why, "This display is consistent with a recurring pattern in this setting.", false);
        return new(projection, why, signal.LatestRevision < revision
            ? "The cue predates the current score. Check the earlier turn before inferring concealment."
            : "No recorded intention or repeated pattern explains this gap. Review the cited words.", true);
    }
}
