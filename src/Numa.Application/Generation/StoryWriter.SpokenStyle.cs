using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    // Keep an actor's syntax separate from the vocabulary of the request.
    // These are closed instructions. No template, quotation, score, actor
    // identifier or example of an earlier line is available to the model.
    internal static string SpokenStyleDirections(ProfileWritingView view, bool singleClause = false,
        bool question = false)
    {
        if (view.Speech is not { Samples: >= 3 } speech) return "";
        bool compressed = singleClause || view.ChangedSituation;
        var shape = speech.Shape switch
        {
            LineShape.Fragment when compressed => "Keep to the shortest grammatical form allowed here. ",
            LineShape.Fragment => "Cut straight to the indispensable words. A short elliptical phrase is natural. ",
            LineShape.Compact => "Use one compact clause with the main verb early. ",
            LineShape.Broken when !compressed => "Place one audible pause inside a thought, then finish it. ",
            LineShape.Paired when !compressed => "Set two short, parallel groups of words against each other in one sentence. ",
            LineShape.OpeningBeat when !compressed => "Use a short opening beat, then let the main phrase run on. ",
            LineShape.FinalBeat when !compressed => "Carry the thought in the opening phrase and finish on a short, stressed tail. ",
            LineShape.Flowing when !compressed => "Use a complete, flowing sentence with its key detail near the end. ",
            LineShape.Flowing or LineShape.FinalBeat => "Keep a measured phrase with the last strong word at the end. ",
            LineShape.Single when singleClause => "Keep the permitted clause even and unbroken. ",
            LineShape.Single => "Keep one even, complete sentence with a clean finish. ",
            _ => ""
        };
        var diction = speech.Register switch
        {
            SpokenRegister.Courteous => "Prefer courteous full forms without honorifics. ",
            SpokenRegister.Contracted => "Use familiar contractions where the language allows them. ",
            SpokenRegister.Plain => "Choose short, everyday verbs and plain nouns. ",
            SpokenRegister.Elaborate => "Use precise, fully formed wording without adding detail. ",
            _ => ""
        };
        var habit = speech.Habit switch
        {
            SpokenHabit.Qualifies when !singleClause => "Keep a tentative turn only where the meaning is already uncertain. ",
            SpokenHabit.Explains when !singleClause => "Make an existing logical link audible. Invent no reason. ",
            SpokenHabit.Instructs => "Put the key verb upfront. Add no command. ",
            SpokenHabit.Delays when !compressed => "In a question, put the known detail first and the missing detail last. ",
            SpokenHabit.Asks when question => "Lead with the missing detail in a direct question. ",
            SpokenHabit.Asks when !singleClause => "If asking a question, open on the missing detail. ",
            SpokenHabit.Emphasizes when !view.RestrainedDisplay => "Let the final content word carry the emphasis. ",
            _ => ""
        };
        if (shape.Length + diction.Length + habit.Length == 0) return "";
        return "\nKeep this speaker's own rhythm even when using the other person's terms. " +
            shape + diction + habit +
            "Fit that rhythm to the required form. Keep any boundary explicit. Omit names and stock quotations.\n";
    }

    private static ProfileCadence DeliveryCadence(BookEdition book, Scene scene, Reading state,
        string actor, ProfileWritingView view)
    {
        // If speech could carry to an unseen bystander, do not mix a
        // private one-to-one cadence back into the restricted projection.
        if (view.Speech.Company && !KnowledgeHistory.InCompany(scene.At(state), state, actor, scene.ViewpointId))
            return view.Speech.Delivery;
        return ProfileTimeline.ReplyCadence(book, scene, state, actor);
    }

    private static string DeliveryGuidance(ProfileWritingView view, ProfileCadence cadence)
    {
        if (view.Speech is { Samples: >= 3 } speech)
        {
            // The audience-specific sample is stronger evidence of this
            // line's structure than a pooled estimate. Keep the situational
            // emphasis and any verified tone, including a change under strain.
            cadence &= ~ProfileCadence.Learned;
            cadence |= speech.Delivery & (ProfileCadence.Tone | ProfileCadence.FormalVoice);
            if (!view.ChangedSituation && speech.Shape is not LineShape.None)
                cadence &= ~ProfileCadence.Pace;
            if (speech.Register != SpokenRegister.None) view = view with { Diction = ViewpointDiction.Default };
            if (speech.Register == SpokenRegister.Courteous)
                view = view with { Speech = speech with { Register = SpokenRegister.None } };
        }
        return Phrasing(cadence, dialogue: true) + ViewpointPhrasing(view, dialogue: true) +
            SpokenStyleDirections(view);
    }
}
