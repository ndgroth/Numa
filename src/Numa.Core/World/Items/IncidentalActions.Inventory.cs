using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class IncidentalActions
{
    [GeneratedRegex(@"^(?:please\s+)?(?:i\s+)?move\s+(?<item>.+?)\s+from\s+(?<worn>my)\s+(?<source>" +
        Subject + @")\s+(?:to|into)\s+(?<personal>my)\s+(?<container>" + Subject + @")[.!]?$", PhysicalCommand)]
    private static partial Regex MoveStoredItem();

    [GeneratedRegex(FrenchActor + @"d[ée]place(?:r|z)?\s+(?<item>.+?)\s+de\s+(?<worn>mon|ma|mes)\s+(?<source>" +
        Subject + @")\s+(?:à|dans|vers)\s+(?<personal>mon|ma|mes)\s+(?<container>" + Subject + @")[.!]?$", PhysicalCommand)]
    private static partial Regex FrenchMoveStoredItem();

    // The quoted names are the exact labels shown by the inventory. No
    // gender or article needs to be inferred from an arbitrary edition.
    [GeneratedRegex(@"^Ranger « (?<item>" + Subject + @") » dans « (?<container>" + Subject + @") »$", PhysicalCommand)]
    private static partial Regex FrenchStorageChoice();

    [GeneratedRegex(@"^Store “(?<item>" + Subject + @")” in my (?<container>" + Subject + @")$", PhysicalCommand)]
    private static partial Regex EnglishStorageChoice();

    [GeneratedRegex(FrenchActor + @"(?:lui\s+(?:donne|donner|remets|remettre)|(?:donne|donnez|remets|remettez)-lui)\s+(?<item>.+?)[.!]?$", PhysicalCommand)]
    private static partial Regex MissingRecipient();

    [GeneratedRegex(FrenchActor + @"(?:(?:le|la)\s+(?:donne|donner|remets|remettre)|(?:donne|donnez|remets|remettez)-(?:le|la))\s+à\s+(?<person>" +
        Subject + @")[.!]?$", PhysicalCommand)]
    private static partial Regex MissingGift();

    [GeneratedRegex(FrenchActor + @"(?:(?:le|la)\s+" + FrenchPlaceVerbs + "|" + FrenchPlaceVerbs +
        @"-(?:le|la))\s+dans\s+" + FrenchDestination + "(?<target>" + Subject + @")[.!]?$", PhysicalCommand)]
    private static partial Regex MissingStoredItem();

    [GeneratedRegex(FrenchActor + @"range(?:r|z)?\s+(?<item>.+?)[.!]?$", PhysicalCommand)]
    private static partial Regex MissingStorage();

    [GeneratedRegex(@"^(?:please\s+)?(?:i\s+)?(?:(?:give|hand)\s+it\s+to\s+(?<person>" + Subject +
        @")|(?:put|store|stow)\s+it\s+in\s+(?:my|the)\s+(?<target>" + Subject +
        @")|put\s+the\s+(?<item>.+?)\s+away)[.!]?$", PhysicalCommand)]
    private static partial Regex EnglishInventory();

    // Imported objects can already include the determiner used in the story.
    // Keep the stored name intact for identity, matching and custody.
    internal static string HandoffObject(string name)
    {
        var space = name.IndexOf(' ');
        return space > 0 && name[..space].ToLowerInvariant() is
            "a" or "an" or "the" or "her" or "his" or "its" or "my" or "our" or "your" or "their" or
            "this" or "that" or "these" or "those" or "some"
            ? name : $"the {name}";
    }

    // The label must work as a fresh action, even in a bilingual reading.
    // Keep an offer distinct from a gift regardless of the character's reply.
    internal static string HandoffLabel(PersonalItem item, ScenePerson person, bool french)
    {
        if (!french)
        {
            var command = item.LentBy == person.Id ? "Return" : person.Agency != null ? "Offer" : "Give";
            return $"{command} {HandoffObject(item.Name)} to {person.Name}";
        }
        var verb = item.LentBy == person.Id ? "Rendre" : person.Agency != null ? "Proposer" : "Donner";
        return $"{verb} « {item.Name} » à {person.Name}";
    }

    internal static void ClarifyInventory(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<StoryAction> choices, string input)
    {
        if (input.Length is 0 or > 200 || input.Any(char.IsControl) || Compound().IsMatch(input)) return;
        var text = input.Trim();
        var match = EnglishInventory().Match(text);
        bool french = !match.Success;
        if (french) match = MissingRecipient().Match(text);
        bool recipient = french && match.Success;
        if (!match.Success) match = MissingGift().Match(text);
        if (!match.Success) match = MissingStoredItem().Match(text);
        if (!match.Success) match = MissingStorage().Match(text);
        if (!match.Success || StoryEngine.NamesPreparedAction(book, state, input)) return;

        var held = state.PersonalItems.Where(i => !i.Consumed && i.HolderId == scene.ViewpointId && i.Placement == null &&
            (i.Container == null || scene.Capabilities?.CanUseStorage != false)).Take(MaximumItems).ToArray();
        bool unspecifiedItem = !match.Groups["item"].Success;
        if (!unspecifiedItem)
        {
            var name = WithoutArticle(match.Groups["item"].Value, french);
            held = held.Where(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (held.Length != 1) return;
        }
        // A pickup records focus automatically. It does not establish which
        // of several items the reader now wants to give away or store.
        else if (held.Length < 2) return;

        var options = new List<string>();
        if (recipient || match.Groups["person"].Success)
        {
            var name = StoryEngine.NormalizeWords(match.Groups["person"].Value);
            var people = scene.People.Where(p => p.Id != scene.ViewpointId && !CharacterReality.Masked(scene, state, p.Id) &&
                (recipient || StoryEngine.NormalizeWords(p.Name) == name)).Take(32).ToArray();
            if (!recipient && people.Length != 1) throw Unavailable();
            // Use public identities and the actions the engine already allowed.
            // A declined offer has no Transfer, but it is still a valid choice.
            foreach (var action in choices.Take(128))
            {
                var gift = action.Transfer;
                if (gift == null && action.SocialResponse is { Kind: "declined-offer", ItemId: { } id } reply)
                    gift = new(id, reply.Person.Id);
                if (gift == null || held.FirstOrDefault(i => i.Id == gift.ItemId) is not { } item ||
                    people.FirstOrDefault(p => p.Id == gift.RecipientId) is not { } person) continue;
                var label = HandoffLabel(item, person, french);
                if (StoryEngine.MatchAction(choices, label) != action.Id || StoryEngine.NamesPreparedAction(book, state, label) ||
                    !PassageSafety.Allows(book, scene, state, label)) continue;
                options.Add(label);
                if (options.Count == StoryEngine.MaximumSuggestions) break;
            }
        }
        else
        {
            var target = match.Groups["target"];
            var destination = target.Success ? LocalContainer(scene, target.Value) : null;
            if (target.Success && destination == null) return;
            foreach (var item in held)
            {
                if (item.Container != null) continue;
                foreach (var container in scene.Containers)
                {
                    if (target.Success && destination != container) continue;
                    var label = french ? $"Ranger « {item.Name} » dans « {container} »" : $"Store “{item.Name}” in my {container}";
                    if (StoryEngine.NamesPreparedAction(book, state, label) || StoryEngine.MatchAction(choices, label) != null ||
                        ParsePickup(label) is not { Container: not null } intent ||
                        CarriedMatches(scene, state, intent) is not [var selected] || selected.Id != item.Id ||
                        !CanAttempt(book, scene, state, intent) || !PassageSafety.Allows(book, scene, state, label)) continue;
                    options.Add(label);
                    if (options.Count == StoryEngine.MaximumSuggestions) break;
                }
                if (options.Count == StoryEngine.MaximumSuggestions) break;
            }
        }
        if (options.Count == 0) throw Unavailable();
        var prompt = unspecifiedItem ? (french ? "De quel objet s’agit-il ?" : "Which item do you mean?") :
            recipient ? "À qui voulez-vous donner cet objet ?" :
            french ? "Où voulez-vous ranger cet objet ?" : "Where do you want to put it?";
        throw new ClarificationNeeded(options, prompt);

        InvalidOperationException Unavailable() => new(french ? "Précisez un objet et une destination accessibles." :
            "Name an accessible item and destination.");
    }
}
