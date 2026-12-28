namespace Numa.Core;

// A transient expectation in the current encounter. No score, memory,
// impression or commitment is written back as a result of a prediction.
public sealed record ProfileAnticipation(string ObserverId, string ActorId, string Emotion, int Intensity,
    string Expected, int Confidence, int Samples, string Context, string Reason, int Revision);

public static partial class ProfileTimeline
{
    private static (EncounterSample Sample, ProfileForecast Forecast)? CurrentForecast(BookEdition book,
        Reading state, string observerId, string actorId)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, observerId, actorId, out var site) ||
            !UsesBaseline(state, observerId, actorId) || state.Turns.Count != state.Revision ||
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful ||
            site.ViewpointId != observerId && site.ViewpointId != actorId ||
            !Experiences(book, state, site).Encounters.TryGetValue((observerId, actorId), out var pair) ||
            pair.Contacts.LastOrDefault() is not { Context: { } context, ResolvedAt: null } last ||
            last.Revision < 1 || state.Revision - last.Revision is < 0 or > 2 ||
            last.Chapter != site.Chapter || context.Place != EncounterPlace(site) ||
            state.Minute - state.Turns[last.Revision - 1].Minute is < 0 or >= FeelingMinutes ||
            !pair.Forecasts.TryGetValue(context, out var forecast) || forecast.Confidence < 55 ||
            // A change of course must be processed before relying on the
            // earlier pattern. An uncertain forecast cannot erase a refusal.
            last.Outcome != forecast.Expected) return null;
        var situation = Situation(book, state, observerId, actorId, false);
        if (!situation.Present || situation.Interrupted || situation.InCompany != context.InCompany) return null;
        var here = site.At(state);
        if (context.Channel == "conduct")
        {
            if (context.Audible ? !Attention.SoundReaches(here, state, actorId, observerId) :
                !Attention.Sees(here, actorId, observerId)) return null;
        }
        else
        {
            bool Heard(string speaker, string listener) => CharacterDialogue.CanConvey(here, speaker, listener) &&
                Attention.SoundReaches(here, state, speaker, listener);
            if (!Heard(actorId, observerId) || context.Channel == "reply" && !Heard(observerId, actorId)) return null;
        }
        return (last, forecast);
    }

    public static ProfileAnticipation? Anticipation(BookEdition book, Reading state, string observerId, string actorId)
    {
        if (CurrentForecast(book, state, observerId, actorId) is not { } current) return null;
        var (sample, forecast) = current;
        var (emotion, reason) = forecast.Expected switch
        {
            "Pressure" when sample.Context?.Occasion == "threat" =>
                ("fear", "Earlier threats make another threat seem possible."),
            "Pressure" => ("anxiety", "Earlier demands make renewed pressure seem possible."),
            "Breach" or "Concern" => ("anxiety", "Earlier conduct gives this person reason to be wary."),
            "Support" => ("hope", "Similar exchanges offered a chance to be heard."),
            "Repair" or "Withdrawal" => ("relief", "The earlier tension eased on similar occasions."),
            _ => ("", "")
        };
        if (emotion.Length == 0) return null;
        int age = state.Minute - state.Turns[sample.Revision - 1].Minute;
        int strength = (int)Math.Round(forecast.Confidence * (.5 + sample.Strength / 200d) *
            (1 - age / (double)FeelingMinutes));
        if (strength < 1) return null;
        return new(observerId, actorId, emotion, Math.Min(100, strength), forecast.Expected,
            forecast.Confidence, forecast.Samples, forecast.Context, reason, sample.Revision);
    }

    // Accuracy can strengthen a direction supplied by an observed reply.
    // It never supplies the direction or predicts an unobserved outcome.
    internal static int ConfidingDirection(BookEdition book, Reading state, string actorId, StoryAction action)
    {
        if (book.FindScene(state.SceneId) is not { } scene ||
            CurrentForecast(book, state, scene.ViewpointId, actorId) is not { } current ||
            current.Sample.Context is not { Channel: "reply", Occasion: "confession" } context ||
            current.Forecast.Confidence < 60 || context.Prompt is not { Topic: "general", Stage: "opening", Framing: null }) return 0;
        // A named new subject needs a match in words witnessed by the
        // viewpoint. A generic invitation to confide can continue this topic.
        string label = StoryEngine.NormalizeWords(action.Label);
        var target = scene.At(state).People.Find(p => p.Id == actorId);
        if (target == null) return 0;
        if (action.Topic is { Length: > 0 } topic)
        {
            if (!DiscreetAddress.Includes(label, topic) || !DiscreetAddress.Includes(context.Topic, topic)) return 0;
        }
        else if (!label.EndsWith(" " + StoryEngine.NormalizeWords(target.Name), StringComparison.Ordinal)) return 0;
        return current.Forecast.Expected switch
        {
            "Support" => 1,
            "Pressure" or "Breach" => -1,
            _ => 0
        };
    }
}
