namespace Numa.Core;

public sealed record TraitObservation(string Trait, int Chapter, int Minute, int Revision,
    int Expressed, int Perceived, int Confidence, string Evidence, string Source);
internal sealed record ObserverOutlook(string ObserverId, string ActorId, int Attention, int Goodwill);

public sealed record ExpressedTrait(string Trait, int Value, int Confidence, string Evidence, bool IsReply = true)
{
    // Missing in older saves. Only ordinary outward cues inform an observer.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SpeakerView { get; init; }
}
public sealed record ExchangeAssessment(string ActorId, string SubjectId, IReadOnlyList<ExpressedTrait> Observations)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unavailable { get; init; }
}

public sealed record ProfilePerception(string ObserverId, string ActorId, string Trait, int Expressed, int Perceived,
    int Confidence, int Familiarity, int LatestRevision, string Evidence)
{
    public int SampleCount { get; init; }
    public int? Expected { get; init; }
    public string? Interpretation { get; init; }
    public string Source { get; init; } = "dialogue";
    public int PriorCount { get; init; }
    // How far the latest signal departs from earlier evidence, discounted
    // by the confidence on both sides. A difference need not mean deceit.
    public int Change { get; init; }
}

public static partial class ProfileTimeline
{
    internal sealed record DeliveredLines(string ActorId, string SubjectId, string Opening, string Reply);
    private sealed record Expression(int Revision, int Chapter, long Time, string Scene, ExpressedTrait Cue,
        string Source = "dialogue");
    private sealed record Display(string Event, string? Kind = null, string Meaning = "", int Strength = 0);

    public static IReadOnlyList<string> ObservableTraits { get; } =
        Array.AsReadOnly(ProfileCharacteristic.Defaults.Select(t => t.Key).ToArray());

    public static bool ValidObservations(string opening, string reply, IReadOnlyList<ExpressedTrait> items)
    {
        if (items is not { Count: <= 4 } || opening.Length is < 1 or > 600 || reply.Length > 600)
            return false;
        var seen = new HashSet<(string, bool)>();
        return items.All(x => x is { Value: >= 0 and <= 100, Confidence: >= 1 and <= 100,
                Evidence.Length: >= 1 and <= 160 } && ObservableTraits.Contains(ProfileCharacteristic.CatalogKey(x.Trait)) &&
            seen.Add((ProfileCharacteristic.CatalogKey(x.Trait), x.IsReply)) && x.Evidence.Any(char.IsLetterOrDigit) &&
            !x.Evidence.Any(char.IsControl) && Supported(x, x.IsReply ? reply : opening));

        static bool Supported(ExpressedTrait item, string line) =>
            item.SpeakerView != null
                ? item.SpeakerView is "self" or "intended" or "expected" && item.Confidence >= 60 &&
                    line == item.Evidence && line.Length >= 6 && line.IndexOfAny(['?', '？', '؟', '“', '”', '"', '«', '»']) < 0
                : ProfileCharacteristic.Find(item.Trait) is { RequiresExplicitEvidence: true }
                ? line == item.Evidence : line.Contains(item.Evidence, StringComparison.Ordinal);
    }

    internal static DeliveredLines? Delivered(BookEdition book, Reading state) =>
        state.BookId == book.Id && state.Edition == book.Edition && book.FindScene(state.SceneId) is { } here
            ? Experiences(book, state, here).LastExchange : null;

    public static IReadOnlyList<string> ObservedTraits(BookEdition book, Reading state,
        string observerId, string actorId) =>
        state.BookId == book.Id && state.Edition == book.Edition && book.FindScene(state.SceneId) is { } here &&
        Experiences(book, state, here).Encounters.TryGetValue((observerId, actorId), out var pair)
            ? pair.Displays.OrderByDescending(s => s.Revision).Select(s => s.Cue.Trait).Distinct().ToArray() : [];

    // Save only the observer's aggregate outlook. Shifting a score in a
    // later chapter cannot rewrite what this listener made of a past cue.
    internal static Reading RecordImpressions(BookEdition book, Reading before, Reading after)
    {
        if (after.Turns.LastOrDefault() is not { ObserverOutlooks: null } turn ||
            turn.ObservedExchange?.Observations.Count is not > 0 && turn.ObservedConduct?.Cues?.Count is not > 0 ||
            before.Id != after.Id || before.Revision + 1 != after.Revision ||
            book.FindScene(after.SceneId) is not { } here) return after;
        var history = Experiences(book, after, here);
        var outlooks = history.Encounters.Where(p => p.Value.Displays.Any(d => d.Revision == turn.Revision))
            .Take(16).Select(p => Outlook(book, before, p.Key.Observer, p.Key.Actor)).ToArray();
        if (outlooks.Length == 0) return after;
        var updated = after with { Turns = new(after.Turns) };
        updated.Turns[^1] = turn with { ObserverOutlooks = outlooks };
        return updated;
    }

    private static ObserverOutlook Outlook(BookEdition book, Reading state, string observerId, string actorId)
    {
        var observer = Direct(book, state, observerId, actorId);
        int attention = ((observer.Personal("intelligence") ?? 50) +
            (observer.Personal("attention") ?? 50)) / 2;
        // Explicit familiarity helps a listener attend to an ambiguous
        // signal. Never reuse the number of displays as a second vote.
        attention = Math.Min(100, attention + Math.Max(0, (observer.Directed("familiarity") ?? 50) - 50) / 3);
        double trust = (observer.Directed("trust") ?? 50) - 50;
        int Strength(string key) => Math.Max(0, (observer.Directed(key) ?? 50) - 50);
        double bond = Strength("affection") + Strength("loyalty") * .5;
        double reliance = Strength("dependence") / 50d;
        double caution = Strength("suspicion") + Strength("resentment") * .5;
        double fear = Math.Max(0, (observer.Personal("fear") ?? 50) - 50);
        // Reliance can amplify an attachment, but it does not establish one.
        double goodwill = trust + bond * (.6 + .4 * reliance) - caution - fear * .4 +
            Strength("idealization") * .6;
        return new(observerId, actorId, attention, (int)Math.Clamp(Math.Round(goodwill), -100, 100));
    }

    private static ObserverOutlook AtDelivery(BookEdition book, Reading state, string observerId, string actorId,
        int revision)
    {
        if (revision > 0 && revision <= state.Turns.Count &&
            AssessedTurn(book, state, revision - 1).ObserverOutlooks?.FirstOrDefault(o =>
                o is { Attention: >= 0 and <= 100, Goodwill: >= -100 and <= 100 } &&
                o.ObserverId == observerId && o.ActorId == actorId) is { } saved) return saved;
        // Legacy histories did not record the listener's outlook. Do not
        // project today's relationship back onto an earlier exchange.
        return revision == state.Revision ? Outlook(book, state, observerId, actorId) :
            new(observerId, actorId, 50, 0);
    }

    public static IReadOnlyList<TraitObservation> ObservationHistory(BookEdition book, Reading state,
        string observerId, string actorId)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || observerId == actorId ||
            book.FindScene(state.SceneId) is not { } here ||
            !Experiences(book, state, here).Encounters.TryGetValue((observerId, actorId), out var pair)) return [];
        var result = new List<TraitObservation>();
        // Each point sees only its own prefix, including when several turns
        // share a minute. Keep the same bounded context as the live estimate.
        var all = pair.Displays.OrderByDescending(s => s.Revision).ToArray();
        int oldest = all.Length > 256 ? all[255].Revision : 0;
        foreach (var group in all.GroupBy(s => s.Cue.Trait))
        {
            var ordered = group.ToArray();
            foreach (var (index, item) in ordered.TakeWhile(s => s.Revision >= oldest).Index())
            {
                var outlook = AtDelivery(book, state, observerId, actorId, item.Revision);
                var view = Interpret(outlook, item.Cue.Trait, item.Time, ordered.Skip(index).Take(12));
                if (view == null) continue;
                result.Add(new(item.Cue.Trait, item.Chapter, (int)(item.Time % MinutesPerChapter), item.Revision,
                    view.Expressed, view.Perceived, view.Confidence, item.Cue.Evidence, item.Source));
            }
        }
        return result.OrderByDescending(s => s.Revision).Take(256).ToArray();
    }

    // Missing evidence contributes no vote. Never consult the speaker's private score.
    public static ProfilePerception? Perception(BookEdition book, Reading state, string observerId, string actorId,
        string trait = "contempt")
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || observerId == actorId ||
            book.FindScene(state.SceneId) is not { } here) return null;
        var history = Experiences(book, state, here);
        if (!history.Encounters.TryGetValue((observerId, actorId), out var pair)) return null;
        trait = ProfileCharacteristic.CatalogKey(trait);
        var ordered = pair.Displays.Where(s => s.Cue.Trait == trait).OrderByDescending(s => s.Revision).Take(12).ToArray();
        if (ordered.Length == 0) return null;
        return Interpret(AtDelivery(book, state, observerId, actorId, ordered[0].Revision),
            trait, Position(here.Chapter, history.Elapsed), ordered);
    }

    private static ProfilePerception? Interpret(ObserverOutlook outlook, string trait, long now,
        IEnumerable<Expression> ordered)
    {
        bool transient = ProfileCharacteristic.Find(trait)?.Layer == ProfileLayer.Emotion;
        var samples = ordered.Where(s => s.Time <= now && (!transient || now - s.Time < FeelingMinutes)).ToArray();
        if (samples.Length == 0) return null;
        var latest = samples[0];
        double attention = outlook.Attention / 100d;
        // Attentive listeners retain more earlier evidence. Repetitions
        // in one scene carry less weight than independent encounters.
        var visits = new HashSet<string>();
        double mass = 0, total = 0, squares = 0, uncertainty = 1;
        foreach (var sample in samples)
        {
            double distance = transient ? Math.Max(0, latest.Time - sample.Time) / (double)FeelingMinutes :
                Math.Max(0, latest.Chapter - sample.Chapter);
            double weight = sample == latest ? 1 : (visits.Contains(sample.Scene) ? .5 : 1) *
                (.5 + attention) / (1 + distance);
            visits.Add(sample.Scene);
            weight *= sample.Cue.Confidence / 100d;
            mass += weight;
            total += weight * sample.Cue.Value;
            squares += weight * sample.Cue.Value * sample.Cue.Value;
            uncertainty *= 1 - Math.Min(1, weight);
        }
        double mean = total / mass;
        double recent = latest.Cue.Confidence / 100d;
        double priorMass = mass - recent;
        double change = samples.Length < 2 ? 0 :
            Math.Abs(latest.Cue.Value - (total - latest.Cue.Value * recent) / priorMass) *
                Math.Sqrt(recent * Math.Min(1, priorMass));
        double deviation = Math.Sqrt(Math.Max(0, squares / mass - mean * mean));
        double retention = transient ? 1 - (now - latest.Time) / (double)FeelingMinutes :
            1 / (1 + Math.Max(0, (int)(now / MinutesPerChapter) - latest.Chapter) / 12d);
        static int Percent(double n) => Math.Clamp((int)Math.Round(n), 0, 100);
        int confidence = Percent(100 * (1 - uncertainty) * retention / (1 + deviation / 25));
        // Affection and suspicion can colour the reading of an ambiguous
        // social cue. Direct evidence, attention and repeated agreement
        // limit this effect. A physical measurement has no social valence.
        int valence = trait switch
        {
            "respect" or "affection" or "trust" or "loyalty" or "gratitude" or "kindness" or
                "compassion" or "protectiveness" or "forgiveness" => 1,
            "contempt" or "dismissiveness" or "haughtiness" or "resentment" or "suspicion" or
                "coerciveness" or "cruelty" or "disregard" or "humiliation" or "hostility" => -1,
            _ => 0
        };
        double ambiguity = (1 - recent) * (1 - .6 * attention) / Math.Sqrt(samples.Length);
        int perceived = Percent(mean + valence * outlook.Goodwill * ambiguity * .35);
        int? expected = samples.Length > 1 ? Percent((total - latest.Cue.Value * recent) / priorMass) : null;
        string? reason = perceived != Percent(mean)
            ? outlook.Goodwill > 0 ? "The listener gave the speaker the benefit of the doubt." :
                "The listener read the uncertain cue more warily."
            : expected != null && perceived != latest.Cue.Value ? "Earlier conduct influenced this impression." : null;
        return new(outlook.ObserverId, outlook.ActorId, trait, latest.Cue.Value, perceived, confidence,
            Percent(100d * samples.Length / (samples.Length + 1)), latest.Revision, latest.Cue.Evidence)
        {
            SampleCount = samples.Length, PriorCount = samples.Length - 1, Change = Percent(change * retention),
            Source = latest.Source, Expected = expected, Interpretation = reason
        };
    }

    // Remember events offline without turning a response category into a score.
    private static Display? ReadExpression(string words, bool reply, string? response)
    {
        var appraisal = SpeechAppraisal.Interpret(words);
        if (appraisal?.Framing == "leverage")
            return new("A request appealed to personal obligation.", "pressure",
                "The appeal could make a refusal harder.", 65);
        if (appraisal?.Framing == "disclaimer")
            return new("The speaker described an earlier statement as a bluff or joke.", "concern",
                "The earlier statement may have been misleading.", 50);
        if (appraisal?.Act == "threat")
            return new("The speaker made a direct threat.", "pressure",
                "A reason to be wary of renewed demands.", 85);
        if (appraisal?.Act == "pressure")
            return new("The speaker insisted on compliance.", "pressure",
                "The speaker might continue to press the issue.", 65);
        if (appraisal?.Act == "insult")
            return new("The speaker used a direct insult.", "breach",
                "The listener took it as a personal slight.", 75);
        if (appraisal?.Act == "apology")
            return new("The speaker offered an apology.", "apology",
                "A possible opening for repair. Acceptance remains open.", 45);
        if (appraisal?.Act == "withdrawal")
            return new("The speaker withdrew a request.", "withdrawal",
                "The pressure on this request has eased.", 50);
        if (StoryEngine.NormalizeWords(words) is "thank you" or "thanks" or "merci")
            return new("The speaker expressed thanks.", "gratitude",
                "The listener heard an acknowledgement.", 40);
        if (!reply) return null;
        if (response is "refused" or "decline" or "Guarded")
            return new("The speaker declined the request.", "rebuff",
                "This request was unwelcome. A refusal alone says little about motive.", 40);
        if (response is "inviting" or "Open")
            return new("The speaker invited the listener to continue.", "support",
                "There was room to say more.", 40);
        if (words.EndsWith('?') && response is "clarifying" or "clarify" or "challenge" or "Ask")
            return new("The speaker answered with a question.");
        return null;
    }
}
