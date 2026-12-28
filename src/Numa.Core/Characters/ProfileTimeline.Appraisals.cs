namespace Numa.Core;

// This is a listener's hypothesis, never an assertion about the speaker.
public sealed record ProfileAppraisal(int Revision, int Chapter, string Other, string Event, string Meaning,
    string Impulse, int Strength, int Confidence, ProfileFactor Basis, bool InCompany, int? ResolvedAt);

public sealed record ProfileInfluenceLayer(string Layer, string Evidence, int Revision, int Strength, long MinutesAgo);

public static partial class ProfileTimeline
{
    private sealed partial class PairHistory
    {
        internal readonly List<ProfileAppraisal> Appraisals = [];
    }

    private sealed partial class Evolution
    {
        // Only earlier evidence of the listener's own disposition. Never
        // feed the assessed outcome or a later private edit back into it.
        private void InterpretEncounters(BookEdition book, Reading state, Dictionary<int, Moment> actual)
        {
            var known = new Dictionary<Track, IReadOnlyList<ProfilePoint>>();
            var spoken = BehaviorLines.ToLookup(l => (l.Target, l.Actor, l.Revision));
            foreach (var ((actor, other), pair) in Encounters)
            {
                if (!UsesBaseline(state, actor, other)) continue;
                var expressions = pair.Displays.Where(e => e.Source == "dialogue" &&
                    e.Cue.Confidence >= 70 && e.Cue.Value >= 65).ToLookup(e => e.Revision);
                int unresolved = 0;
                foreach (var contact in pair.Contacts)
                {
                    if (!actual.TryGetValue(contact.Revision, out var at) ||
                        spoken[(actor, other, contact.Revision)].FirstOrDefault() is not { } line) continue;
                    bool company = contact.Context?.InCompany ?? line.InCompany;
                    // Exact, attributed observations from the existing local
                    // assessor can identify a signal in unfamiliar wording.
                    // Never treat a self-image or intention as a display.
                    var observed = expressions[contact.Revision].Where(e => e.Cue.IsReply == line.Reply)
                        .OrderByDescending(e => e.Cue.Confidence).FirstOrDefault(e => e.Cue.Trait is
                            "contempt" or "dismissiveness" or "coerciveness" or "anger" or "gratitude" or
                            "compassion" or "kindness" or "remorse");
                    string received = contact.Outcome != "Statement" ? contact.Outcome : observed?.Cue.Trait switch
                    {
                        "contempt" or "dismissiveness" => "Concern",
                        "coerciveness" or "anger" => "Pressure",
                        "gratitude" => "Thanks",
                        "compassion" or "kindness" => "Support",
                        "remorse" => "Apology",
                        _ => "Statement"
                    };
                    bool injury = received is "Pressure" or "Breach" or "Concern";
                    if (received == "Repair") unresolved = 0;
                    if (received is not ("Apology" or "Withdrawal" or "Repair" or "Refusal" or
                        "Thanks" or "Support" or "Request" or "Demand") && !injury) continue;

                    int? Score(string name)
                    {
                        var target = ProfileCharacteristic.Find(name)?.Directed == true ? other : null;
                        if (!UsesBaseline(state, actor, target)) return null;
                        var key = new Track(actor, target, name, owners.At(actor, target, at.Scene.Chapter));
                        if (!known.TryGetValue(key, out var curve))
                            known[key] = curve = OnRoute(book, book.FindScene(state.SceneId)!, this, key);
                        if (curve is ChapterOverlay windows)
                            curve = windows.At(at.Scene.Chapter, (int)(at.Time % MinutesPerChapter));
                        Edits.TryGetValue(key, out var changes);
                        if (curve.Count == 0 && changes == null) return null;
                        var before = curve.Where(p => Position(p) <= at.Time &&
                            (p.SceneId == null || FirstObserved.GetValueOrDefault(p.SceneId, int.MaxValue) <= contact.Revision))
                            .ToArray();
                        var edits = changes?.Where(e => Position(e) <= at.Time &&
                            (e.EditRevision ?? 0) < contact.Revision).ToArray();
                        IReadOnlyList<ProfilePoint> source = edits is { Length: > 0 }
                            ? ApplyEdits(before.ToDictionary(Position), edits) : before;
                        return Evaluate(source, at.Scene.Chapter, (int)(at.Time % MinutesPerChapter));
                    }

                    var candidates = new List<(string Meaning, string Impulse, ProfileFactor Basis, int Priority)>();
                    void Consider(string meaning, string impulse, int adjustment, params ReadOnlySpan<string> traits)
                    {
                        foreach (var trait in traits)
                        {
                            if (Score(trait) is not int value || value < 60) continue;
                            candidates.Add((meaning, impulse, new(trait, value,
                                ProfileCharacteristic.Find(trait)?.Directed == true), value + adjustment));
                        }
                    }
                    switch (received)
                    {
                        case "Apology" or "Withdrawal" or "Repair":
                            Consider("A possible opening to rebuild trust", "listen", contact.Outcome == "Repair" ? 12 : 0,
                                "compassion", "forgiveness", "kindness");
                            Consider("Possibly an attempt to escape consequences", "verify", Math.Min(12, 4 * unresolved),
                                "suspicion", "skepticism");
                            Consider("A concession over who sets the terms", "lead", 0, "domination", "authority");
                            Consider("A possible sign of weakness", "distance", 0, "contempt", "haughtiness");
                            Consider("Reassurance after a difficult exchange", "listen", 0, "anxiety", "emotionalDependence");
                            Consider("An opportunity to steer the exchange", "lead", 0, "manipulation");
                            break;
                        case "Breach" or "Pressure" or "Concern" or "Demand":
                            Consider("A challenge to standing", "lead", company ? 10 : 0, "pride", "authority");
                            Consider("A reason to protect personal space", "pause", 0, "fear", "anxiety", "intimidation");
                            Consider("A reason to question reliability", "verify", Math.Min(10, unresolved * 3),
                                "skepticism", "suspicion", "attention");
                            Consider("A provocation", "distance", 0, "quickTemper", "anger", "resentment");
                            break;
                        case "Refusal":
                            Consider("A limit to respect", "pause", 0, "respect", "compassion", "duty");
                            Consider("A possible rejection", "pause", 0, "anxiety", "emotionalDependence");
                            Consider("A setback to an important aim", "pause", 0, "determination", "pride");
                            break;
                        default:
                            Consider("An opportunity to help", "listen", 0, "kindness", "protectiveness", "compassion");
                            Consider("A possible shared interest", "listen", 0, "trust", "affection", "gratitude");
                            Consider("A reason to clarify the price of cooperation", "verify", 0, "greed", "suspicion");
                            Consider("An invitation to take the lead", "lead", 0, "authority", "domination");
                            break;
                    }
                    if (injury) unresolved++;
                    if (candidates.Count == 0) continue;
                    var winner = candidates.MaxBy(c => c.Priority);
                    int next = candidates.Where(c => c.Impulse != winner.Impulse).Select(c => c.Priority).DefaultIfEmpty(50).Max();
                    int confidence = Math.Clamp(48 + (winner.Priority - next) / 2 + (winner.Basis.Value - 60) / 3, 35, 85);
                    int strength = Math.Clamp((contact.Strength + winner.Priority) / 2, 0, 100);
                    pair.Appraisals.Add(new(contact.Revision, contact.Chapter, other, contact.Outcome == "Statement" ? ProfileCharacteristic.Find(observed!.Cue.Trait)!.Label : received, winner.Meaning,
                        winner.Impulse, strength, confidence, winner.Basis, company, contact.ResolvedAt));
                    // A tentative reaction can shift an established attitude
                    // slightly. It cannot provide a missing score, consent,
                    // forgiveness, a ledger entry or proof of another's motive.
                    if (confidence < 58 || contact.Outcome == "Statement" || !injury && contact.Outcome is not ("Apology" or "Repair" or "Support"))
                        continue;
                    string trait = winner.Impulse switch
                    {
                        "listen" => "kindness", "pause" => "intimidation",
                        "lead" => "authority", "distance" => "dismissiveness", _ => "secrecy"
                    };
                    string? toward = ProfileCharacteristic.Find(trait)?.Directed == true ? other : null;
                    if (Score(trait) is int prior && prior < 100)
                        Add(at, actor, toward, trait, 1, prior + 1, "Listener interpretation · " + winner.Meaning + ".");
                }
            }
        }
    }

    public static IReadOnlyList<ProfileAppraisal> Appraisals(BookEdition book, Reading state, string actor,
        string? other = null)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actor, other, out var scene)) return [];
        return Experiences(book, state, scene).Encounters.Where(p => p.Key.Observer == actor &&
            (other == null || p.Key.Actor == other) && RecallAllowed(scene, state, actor, p.Key.Actor))
            .SelectMany(p => p.Value.Appraisals.TakeLast(12)).OrderByDescending(a => a.Revision).Take(12).ToArray();
    }

    private static int Echo(Reading state, ProfileAppraisal cue, int day, int interval)
    {
        long age = Math.Max(0, (long)state.Minute - state.Turns[cue.Revision - 1].Minute);
        double window = (double)day * interval / 24;
        return (int)Math.Round(cue.Strength * Math.Max(0, 1 - age / window) * (cue.ResolvedAt == null ? 1 : .25));
    }
}
