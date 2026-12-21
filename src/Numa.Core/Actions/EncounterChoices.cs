namespace Numa.Core;

// Legacy runtime beats for published cast routes. New source-specific encounters
// are compiled into ordinary story actions by Studio before publication.
// A beat can only establish the original, attributed observation. It cannot
// invent an answer, move an object or decide for a different character.
internal static class EncounterChoices
{
    private sealed record Cue(string Phrase, string Label, string Outcome,
        string? FollowUp = null, string? Result = null, Alternative? Alternative = null);
    private sealed record Alternative(string Label, string Outcome, string? RequiresPhrase = null);

    private static readonly Cue[] Cues =
    [
        new("another drink", "Let the offer hang for a moment", "A pause, just long enough for the invitation to sound like a question again.",
            "Let the silence stand as a refusal", "There was no need to give a reason. The offer could die of its own accord.",
            new("Decline the drink and stick to coffee", "Coffee. A small word, but it got the two of them out of the room.", "for coffee")),
        new("asked whether", "Listen for a direct answer", "The first thing to listen for was a yes or a no. An explanation could wait.",
            Alternative: new("Give the question time to sink in", "The temptation was to make the question easier. A moment passed. The wording stood.")),
        new("looking for himself", "Leave the double meaning alone", "It was out before there was time to hear how it sounded. Better to let it stand.",
            Alternative: new("Try to put it more plainly", "He tried the sentence again under his breath. The difficulty was the word himself.")),
        new("’s number.", "Check the number a second time", "One digit at a time, this time from the end back to the beginning."),
        new("coming through the paper", "Check the other side of the paper", "The stain gave away how far it had soaked through."),
        new("restaurant", "Try to place the restaurant", "The argument came back more readily than the name of the place."),
        new("put down that", "Insist on the exact wording", "The words mattered. A summary would make it too easy to leave something out."),
        new("stopped and turned", "Look back along the route", "The distance looked different facing the other way."),
        new("wrapped in", "Check the wrapping", "A little pressure at the edges would tell whether anything had worked loose."),
        new("those shoes", "Judge how far the shoes would allow", "Distance was one consideration. The surface underfoot was another."),
        new("recognised it as", "Test the identification against a second detail", "One familiar feature could be a coincidence. A second would be harder to explain away."),
        new("sideboard was clean", "Check the sideboard in the light", "A low angle would show any streaks left on the surface."),
        new("how much it weighed", "Make a private estimate of the weight", "It was worth settling on a figure before anyone else supplied one."),
        new("left a party", "Go back to the moment of leaving", "Of the whole evening, it was the few seconds at the door that came back first."),
        new("thought at first", "Try the other meaning", "Taken the other way, the same words called for a different answer."),
        new("heard the title", "Try saying it without the title", "In silence first. Even there the omission sounded deliberate."),
        new("what he wanted", "Form an answer before the question comes", "It was easier to know what to say before someone was waiting for it."),
        new("closed the screen", "Go over the last line before moving on", "The last line was the one most likely to slip away."),
        new("anywhere i could stay", "Work out how long a room would be needed", "One night was a smaller favour to ask. It would leave the same question for tomorrow."),
        new("first sentence", "Read the opening line on its own", "For a moment the rest could wait. What, exactly, did that first sentence commit anyone to?",
            "Compare the opening with what follows", "It was the small qualifications that needed watching. A promise could disappear in one of them.",
            new("Read straight through before deciding", "This time the eye went all the way to the end. Only then was it worth going back to the first line.")),
        new("truck go", "Listen until the engine fades", "For a little while the engine could still be heard. It was easier to tell when it slowed than how far away it was.",
            Alternative: new("Watch for the truck to turn back", "At each bend there was a second when the truck might have swung round. Then the drive was empty again.", "down the drive")),
        new("panel slid", "Trace the seam of the panel", "Once it moved, the join was easy to pick out. How had it passed for a solid surface?",
            "Check how the panel opens from this side", "The catch was easier to understand with the edges in sight."),
        new("put the question", "Consider what a yes would mean", "There was the question, and then there was what a yes might be taken to mean."),
        new("line of rain", "Judge how fast the rain is moving", "The edge of the rain made a better measure of its speed than the sound did."),
        new("what it would cost", "Work out who would pay", "The price was only half the question. Whose money would it be?"),
        new("heels on", "Listen for a change of pace", "For a few steps there was nothing to go on but the interval between heel strikes."),
        new("clinic card", "Go over the wording on the card", "There was a difference between what had been said and what would fit on a card."),
        new("the phone lie", "Give the call another few seconds", "Each second made it a little harder to pretend the delay was accidental."),
        new("photograph", "Look past the centre of the photograph", "The eye kept returning to the same spot. At the edges there was more to take in."),
        new("estimate", "Separate the estimate from a firm price", "An estimate left room for a different figure when the bill came."),
        new("heard something fall", "Listen for a second impact", "The first sound had been too brief to place with any certainty."),
        new("headphones", "Pick out the sound beyond the headphones", "It took concentration to separate the two sounds."),
        new("saw the message", "Check when the message arrived", "There was a gap between the message arriving and being read. That time counted too."),
        new("latch", "Consider how the latch might give way", "What mattered was which side would take the strain."),
        new("folder", "Decide what belongs in the folder", "Once it went in with the other papers it would look like part of the same business."),
        new("heard somebody", "Listen for the direction of the sound", "There was the sound itself and the faint echo that followed. Only the first could be trusted."),
        new("before lunch", "Count the time left before lunch", "It sounded like plenty of time until the work was broken down into separate jobs."),
        new("note from", "Check whose instructions the note carries", "The name behind the instruction mattered as much as the wording."),
        new("looked at the tray", "Check the balance of the tray", "The safest place to take the weight was not necessarily the middle."),
        new("down the stairs", "Listen for the last stair", "There was a small change in the rhythm at the foot of the stairs."),
        new("both sheets", "Compare the two sheets", "Side by side the differences were easier to pick out."),
        new("subject line", "Read the subject line for clues", "A subject line could tell you what the sender thought important enough to put first."),
        new("guest list", "Check the order of the names", "The order might mean something. It was worth checking before assuming it did."),
        new("spoke quietly", "Listen for the words spoken under the breath", "The effort of keeping the voice down gave the words an intimacy of their own."),
        new("edge of the drawer", "Study the gap above the drawer", "The thin line above the drawer was just visible from here."),
        new("purchases", "Check which purchases belong together", "Grouped by occasion, the purchases told a different story."),
        new("the hours", "Add up the hours independently", "The running total was the part most easily taken on trust."),
        new("following evening", "Count back from tomorrow evening", "Working back from the appointed time left rather less of the day free."),
        new("may i see", "Wait for an answer before saying more", "The question was clear enough. Repeating it would only make it easier to dodge."),
        new("may i ", "Leave the request unanswered for a moment", "A little silence gave the other person room to answer."),
        new("breakfast", "Think through the morning schedule", "Breakfast fixed one point in the morning. Everything else had to fit around it."),
        new("on the tray", "Count the places the tray must serve", "There was a place to account for every item on the tray."),
        new("told her the truth", "Try out the first honest sentence in silence", "Getting started was the difficulty. After the first sentence there would be questions.")
    ];

    internal static bool IsResponse(StoryAction action) =>
        EncounterMemory.IsReflection(action) ||
        action.Id.StartsWith("focus-role.", StringComparison.Ordinal) ||
        action.Id.StartsWith("resolve-role.", StringComparison.Ordinal) ||
        action.Id.StartsWith("follow-focus-role.", StringComparison.Ordinal);

    internal static void Append(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        if (state.Environment != null || scene.Interventions.Count != 0 || scene.Arrivals.Count != 0 ||
            scene.LocationClaims.Count != 0 || scene.SituationClaims.Count != 0 ||
            !scene.Id.StartsWith("role.cast-", StringComparison.Ordinal)) return;
        EncounterMemory.Recall(book, scene, state, available);
        var link = available.FirstOrDefault(a => a.To != null &&
            a.Id.StartsWith(scene.Id + ".choice.", StringComparison.Ordinal) && a.Add.Contains(a.Id + ".knowledge"));
        if (link is null) return;
        var knowledge = link.Id + ".knowledge";
        var cue = Cues.FirstOrDefault(c => scene.Passage.Contains(c.Phrase, StringComparison.OrdinalIgnoreCase));
        if (cue is null)
        {
            EncounterMemory.Consider(book, scene, state, link, available);
            return;
        }
        var first = "focus-" + link.Id;
        var direct = "resolve-" + link.Id;
        var consequence = link.Id + ".consequence";
        // A named story choice can carry a promise or callback. Only that
        // choice earns its facts. An optional response records its own turn.
        bool observation = ReadingControls.Memory(link);
        bool answered = state.Facts.Contains(knowledge) || !observation &&
            state.Turns.Exists(t => t.FromSceneId == scene.Id && (t.ActionId == first || t.ActionId == direct));
        if (!answered)
        {
            Offer(first, cue.Label, cue.Outcome, observation ? [knowledge] : []);
            // A decisive response resolves this encounter immediately. The
            // more tentative choice can still lead to its own follow-up.
            if (cue.Alternative is { } alternative && link.Add.Contains(consequence) &&
                (alternative.RequiresPhrase is null ||
                 scene.Passage.Contains(alternative.RequiresPhrase, StringComparison.OrdinalIgnoreCase)))
                Offer(direct, alternative.Label, alternative.Outcome, observation ? [knowledge, consequence] : []);
        }
        else if (cue.FollowUp != null && cue.Result != null && state.Turns.LastOrDefault()?.ActionId == first &&
            link.Add.Contains(consequence))
            Offer("follow-" + first, cue.FollowUp, cue.Result, observation ? [consequence] : []);

        void Offer(string id, string label, string passage, string[] facts)
        {
            if (facts.Any(state.Facts.Contains) || available.Any(a => a.Label == label || a.Id == id)) return;
            available.Add(new StoryAction { Id = id, Label = label, Passage = passage, Add = [..facts], Quiet = true });
        }
    }
}
