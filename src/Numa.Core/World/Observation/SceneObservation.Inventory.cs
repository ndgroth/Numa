using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class SceneObservation
{
    private enum InventoryScope { All, Container, Held, Stored, Containers, Carrying, Location }
    private readonly record struct InventoryQuestion(InventoryScope Scope, bool French, string Subject = "");

    [GeneratedRegex(@"^(?:(?:(?:what['’]s|what is|what do i have) in|(?:i )?(?:look|check|inspect) (?:in|inside)) my |(?<fr>(?:qu['’]y a-t-il|qu['’]est-ce que j['’]ai|qu['’]ai-je|(?:je )?regard(?:er|e|ez)) dans (?:ma|mon|mes) ))(?<container>[\p{L}\p{N}'’ -]{1,60})$",RegexOptions.CultureInvariant)]
    private static partial Regex StorageQuery();

    private const string ItemPhrase = @"(?<item>[\p{L}\p{N}'’ -]{1,68})";
    [GeneratedRegex(@"^(?:(?:(?<where>where )?am i carrying " + ItemPhrase + "|do i have " + ItemPhrase + @" on me)|" +
        @"(?<fr>(?<where>où ai-je rangé|où est-ce que je transporte) " + ItemPhrase +
        @"|(?:ai-je|est-ce que j['’]ai) " + ItemPhrase + @" sur moi|est-ce que je transporte " + ItemPhrase + "))$",
        RegexOptions.CultureInvariant)]
    private static partial Regex CarriedItemQuery();

    private static InventoryQuestion? ParseInventory(string text)
    {
        switch (text.Replace('’', '\''))
        {
            case "what am i carrying" or "what do i have on me" or "check my inventory" or "i check my inventory" or
                "inspect my belongings" or "what's in my inventory":
                return new(InventoryScope.All, false);
            case "qu'est-ce que je transporte" or "qu'ai-je sur moi" or "faire l'inventaire" or "vérifier mon inventaire":
                return new(InventoryScope.All, true);
            case "what am i holding" or "what am i carrying outside storage":
                return new(InventoryScope.Held, false);
            case "qu'ai-je en main" or "qu'est-ce que je tiens en main" or "que tiens-je en main":
                return new(InventoryScope.Held, true);
            case "what have i stored" or "what am i carrying in storage" or "what have i packed":
                return new(InventoryScope.Stored, false);
            case "qu'ai-je rangé" or "qu'est-ce que j'ai rangé":
                return new(InventoryScope.Stored, true);
            case "which containers am i using" or "where am i storing my things":
                return new(InventoryScope.Containers, false);
            case "quels rangements est-ce que j'utilise" or "où ai-je rangé mes affaires":
                return new(InventoryScope.Containers, true);
        }
        var storage = StorageQuery().Match(text);
        if (storage.Success)
            return new(InventoryScope.Container, storage.Groups["fr"].Success, storage.Groups["container"].Value);
        var item = CarriedItemQuery().Match(text);
        return item.Success ? new(item.Groups["where"].Success ? InventoryScope.Location : InventoryScope.Carrying,
            item.Groups["fr"].Success, item.Groups["item"].Value) : null;
    }

    public static IEnumerable<string> VisibleInventory(Scene scene, Reading state) =>
        scene.Id == state.SceneId && ReaderIntentions.Available(scene,state) &&
        ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful
            ? InventoryItems(scene.At(state),state).Select(InventoryLine) : [];

    // Both the notebook and explicit checks use the current character's access.
    internal static IEnumerable<PersonalItem> AccessibleInventory(Scene scene, Reading state) =>
        state.PersonalItems.Where(i => !i.Consumed && i.HolderId == scene.ViewpointId && i.Placement == null &&
            (i.Container == null || scene.Capabilities?.CanUseStorage != false));

    private static IEnumerable<PersonalItem> InventoryItems(Scene scene, Reading state) =>
        AccessibleInventory(scene, state)
            .OrderBy(i => i.Container,StringComparer.Ordinal).ThenBy(i => i.Name,StringComparer.Ordinal)
            .Take(IncidentalActions.MaximumItems);

    private static string InventoryLine(PersonalItem item) =>
        item.Container != null ? $"{item.Container} · {item.Name}" : item.Name;

    private static (StoryAction Action, Reading State)? PersonalInventory(BookEdition book, Scene scene, Reading state, string text)
    {
        if (ParseInventory(text) is not { } query) return null;
        var (scope, french, subject) = query;
        string L(string english, string frenchText) => french ? frenchText : english;
        if (scope is InventoryScope.Container or InventoryScope.Containers or InventoryScope.Stored &&
            scene.Capabilities?.CanUseStorage == false)
            throw new InvalidOperationException(L("This character cannot use personal storage here.",
                "Ce personnage ne peut pas accéder à ses rangements ici."));

        var items = InventoryItems(scene, state);
        string label = L("Check my inventory", "Vérifier mon inventaire");
        string[] lines;
        switch (scope)
        {
            case InventoryScope.Container:
                lines = items.Where(i => string.Equals(i.Container, subject, StringComparison.OrdinalIgnoreCase))
                    .Select(InventoryLine).ToArray();
                if (lines.Length == 0 && !scene.Containers.Contains(subject, StringComparer.OrdinalIgnoreCase)) return null;
                label += " · " + subject;
                break;
            case InventoryScope.Held:
                label = L("Check what I’m holding", "Vérifier ce que je tiens en main");
                lines = items.Where(i => i.Container == null).Select(i => i.Name).ToArray();
                break;
            case InventoryScope.Stored:
                label = L("Check my stored items", "Vérifier mes affaires rangées");
                lines = items.Where(i => i.Container != null).Select(InventoryLine).ToArray();
                break;
            case InventoryScope.Containers:
                label = L("Check which containers I’m using", "Vérifier mes rangements utilisés");
                lines = items.Select(i => i.Container).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                break;
            case InventoryScope.Carrying:
            case InventoryScope.Location:
                // Answer only from accessible labels. Never echo an unverified
                // request into the saved passage or infer an absent item's fate.
                var matches = IncidentalActions.InventoryMatches(items, subject, french);
                if (matches == null) return null;
                var locate = scope == InventoryScope.Location;
                label = locate ? L("Locate a carried item", "Localiser un objet sur moi")
                    : L("Check for a carried item", "Vérifier si j’ai un objet sur moi");
                lines = matches switch
                {
                    [] => [L("No match in my accessible inventory.", "Aucune correspondance dans mon inventaire accessible.")],
                    [var item] when !locate => [L("Yes", "Oui") + " · " + item.Name],
                    [var item] => [(item.Container ?? L("Outside storage", "Hors des rangements")) + " · " + item.Name],
                    _ => [L("Several items match.", "Plusieurs objets correspondent."),
                        .. matches.Take(StoryEngine.MaximumSuggestions).Select(InventoryLine)]
                };
                break;
            default:
                lines = items.Select(InventoryLine).ToArray();
                break;
        }
        var action = new StoryAction
        {
            Id = "observe-surroundings", Label = label, IsReaderControl = true,
            Passage = lines.Length == 0 ? L("No recorded items.", "Aucun objet répertorié.") : string.Join("\n", lines)
        };
        return (action, StoryEngine.ApplyResolved(book, state, action));
    }
}
