using System.Text.RegularExpressions;

namespace Numa.Core;

// Re-evaluate the eligible link and the current viewpoint's evidence each turn.
// A pause or a refusal must never grant the consequences of an authored choice.
internal static partial class EncounterChoices
{
    internal static bool IsResponse(StoryAction action) => action.IsEncounterDecision;

    internal static void Append(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        if (!ReaderIntentions.Available(scene, state)) return;
        EncounterMemory.Recall(book, scene, state, available);
        for (var i = 0; i < available.Count; i++)
        {
            var action = available[i];
            if (book.Encounters.Observation(scene, action) is not { } link ||
                !EncounterMemory.Visible(book, scene, state, action, link)) continue;
            if (link.Detail == SceneContinuity.Passage(scene, state) &&
                TryOffer(book, scene, link.Detail, out var item, out var alternative))
            {
                OfferResponses(book, scene, state, action, available, item, alternative, link.Paired);
                return;
            }
            if (EncounterMemory.Consider(book, scene, state, action, available, link)) return;
        }
        EncounterMemory.LastMoment(book, scene, state, available);
    }

    private static void OfferResponses(BookEdition book, Scene scene, Reading state, StoryAction link,
        List<StoryAction> available, string item, string alternative, bool paired)
    {
        var pause = "focus-" + link.Id;
        var decline = "resolve-" + link.Id;
        var follow = "follow-" + pause;
        if (state.Turns.LastOrDefault() is { } recent && recent.FromSceneId == scene.Id && recent.ActionId == pause)
        {
            Offer(follow, $"Let the offer of {item} pass", $"The offer of {item} went unanswered.");
            // The pause is free. Only choosing the paired memory earns its later recall.
            var keep = EncounterMemory.KeepLabel(StoryEnvironment.French(book));
            if (paired && ReadingControls.Memory(link) && !available.Any(a => a.Label == keep))
                available[available.IndexOf(link)] = link.ForEncounter(keep);
            return;
        }
        if (state.Turns.Exists(t => t.FromSceneId == scene.Id &&
            (t.ActionId == pause || t.ActionId == decline || t.ActionId == follow))) return;
        Offer(pause, "Let the offer hang for a moment", $"A moment to consider the offer of {item}.");
        Offer(decline, $"Decline the {item} and stick to {alternative}", $"{scene.ViewpointName} declined the {item}.");

        void Offer(string id, string label, string passage) =>
            EncounterMemory.Offer(book, scene, state, available, id, label, passage);
    }

    // Only an explicit offer and a stated preference by the current character
    // can supply alternatives. Mere mentions of objects are not offers.
    private const string Term = @"[\p{L}\p{N}][\p{L}\p{M}\p{N}'’-]*";
    private const string Phrase = Term + "(?: " + Term + "){0,3}";

    [GeneratedRegex(@"\A(?:When |After )?(?<speaker>" + Phrase +
        @") (?:offered|offers|suggested|suggests|proposed|proposes) (?:another|an?|the|some) (?<item>" + Phrase +
        @")(?:, |\. )(?<reply>[^.!?;,“”""]+)[.!]?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 100)]
    private static partial Regex OfferAndReply();

    [GeneratedRegex(@"^(?:(?:said|says) (?:he|she|they) (?:was|is|were|are) )?" +
        @"(?:preferred|prefers|chose|chooses|wanted|wants|asked for|asks for|opted for|opts for|stuck to|sticks to|(?:going|heading|leaving) for|(?:taking|inviting) " +
        Phrase + @" for) (?<alternative>" + Phrase + @")$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 100)]
    private static partial Regex Preference();

    [GeneratedRegex(@"\b(?:not|no|nobody|never|neither|if|unless|without|might|would|could|imagine|imagined|or|and|but|instead|then)\b|n['’]t\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Uncertain();

    private static bool TryOffer(BookEdition book, Scene scene, string words, out string item, out string alternative)
    {
        item = alternative = "";
        var offer = OfferAndReply().Match(words);
        if (!offer.Success || string.IsNullOrWhiteSpace(scene.ViewpointName) || Uncertain().IsMatch(words)) return false;

        var actor = book.CastById?.GetValueOrDefault(scene.ViewpointId) ??
            book.Characters.Find(c => c.Id == scene.ViewpointId);
        var names = (actor?.Aliases ?? []).Prepend(scene.ViewpointName);
        if (names.Contains(offer.Groups["speaker"].Value, StringComparer.OrdinalIgnoreCase)) return false;
        var reply = offer.Groups["reply"].Value;
        var name = names.Where(n => !string.IsNullOrWhiteSpace(n) &&
            reply.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase)).MaxBy(n => n.Length);
        if (name == null || book.Characters.Any(c => c.Id != scene.ViewpointId &&
            (c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase))))
            return false;
        var preference = Preference().Match(reply[(name.Length + 1)..]);
        if (!preference.Success) return false;
        item = offer.Groups["item"].Value;
        alternative = preference.Groups["alternative"].Value;
        return item.Length <= 45 && alternative.Length <= 45 && !item.Equals(alternative, StringComparison.OrdinalIgnoreCase);
    }
}
