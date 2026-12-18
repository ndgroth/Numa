using Numa.Core;

namespace Numa.Checks;

internal static partial class ReplyConsequenceChecks
{
    private static void Terms()
    {
        var book = SocialDynamicsChecks.Edition(23);
        var start = StoryEngine.Apply(book, StoryEngine.Start(book), "study") with { Minute = 17 };
        Agreement? Say(string text) => Negotiations.Known(Reload(CharacterDialogue.Speak(book, start, "vela", text, null).State), "ori")
            .SingleOrDefault();
        foreach (var (words, deadline) in new (string, int?)[]
        {
            ("I’ll return in an hour.", 77), ("I will return in a day.", 1457),
            ("I promise to return within fifteen minutes.", 32), ("I will return in twenty-five minutes,", 42),
            ("I agree to return by minute 55.", 55), ("I offer to return tomorrow.", 1457),
            ("I will return by the end of today.", 1439), ("I will return by the end of tomorrow.", 2879),
            ("I will return.", null)
        })
            Check.That(Negotiations.IsReplyOffer(words, book.Calendar) && Say(words) is { Terms: "return" } duty &&
                duty.Deadline == deadline, "interpret the same single undertaking in review and play. " + words);
        foreach (var words in new[] { "I will call by dawn.", "I will leave within -5 minutes.",
            "I will leave within 1000000 minutes.", "I will leave by minute 55 tomorrow.",
            "I will leave in two hours in one day.", "I will leave when the door opens.",
            "I will leave provided you stay.", "I will take the key and leave.",
            "I will help. Stay there.", "I will help...", "I will try to help.", "I will not leave." })
            Check.That(!Negotiations.IsReplyOffer(words, book.Calendar) && Say(words) == null,
                "a conditional, compound task or invalid time creates no offer. " + words);
        Check.That(Negotiations.IsReplyOffer("I will return by minute 12.", book.Calendar) &&
            Say("I will return by minute 12.") == null, "reject a deadline that has passed in the current reading");
        var shortDay = new BookEdition { Calendar = new() { MinutesPerDay = 10 } };
        Agreement? OnShortDay(string words) => Negotiations.Known(Negotiations.Hear(shortDay,
            book.FindScene(start.SceneId)!.At(start), start, "ori", "vela", words), "ori").SingleOrDefault();
        Check.That(OnShortDay("I will return by the end of today.")?.Deadline == 19 &&
            OnShortDay("I will return by the end of tomorrow.")?.Deadline == 29 &&
            OnShortDay("I will return tomorrow.")?.Deadline == 27, "use the edition’s day boundaries and keep relative tomorrow");
        Console.WriteLine("Passed English promise terms, word durations, invalid dates and calendar boundaries.");
    }
}
