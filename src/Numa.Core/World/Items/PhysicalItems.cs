using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed record PhysicalItemDefinition(string Name)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Capacity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fragile { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ItemFunction>? Functions { get; init; }
    public int? FreshFor { get; init; }
    public int? Stock { get; init; }
    public int Size { get; init; } = 1;
    public int? Value { get; init; }
    public bool Portable { get; init; } = true;
    public string? UseVerb { get; init; }
    public string? UsePassage { get; init; }
    public string? StalePassage { get; init; }
    public bool ConsumedOnUse { get; init; } = true;
}

public static partial class PhysicalItems
{
    public static string? Condition(BookEdition book, Reading state, PersonalItem item)
    {
        if (item.Consumed) return "used up";
        return Type(book,item.Name)?.FreshFor is int span && item.AcquiredMinute is int start
            ? ((long)state.Minute - start >= span ? "stale" : "fresh") : null;
    }

    internal static PhysicalItemDefinition? Type(BookEdition book, string name) => book.ItemTypes.GetValueOrDefault(name);

    internal static bool CanIntroduce(BookEdition book, Scene scene, Reading state, string name)
    {
        var type = Type(book,name);
        return type?.Portable != false && (type?.Stock is not int limit ||
            state.PersonalItems.Count(i => i.Name.Equals(name,StringComparison.OrdinalIgnoreCase) &&
                book.ScenesById.TryGetValue(i.OriginSceneId,out var origin) &&
                (origin.Id == scene.Id || scene.PlaceId is not null && origin.PlaceId == scene.PlaceId)) < limit);
    }

    internal static bool Fits(BookEdition book, Scene scene, Reading state, string location, bool worn, string itemName, Guid? itemId = null)
    {
        var limit = scene.StorageLimits.FirstOrDefault(e => e.Key.Equals(location,StringComparison.OrdinalIgnoreCase));
        if (limit.Key is null) return true;
        var used = state.PersonalItems.Where(i => !i.Consumed && i.Id != itemId && (worn
            ? i.HolderId == scene.ViewpointId && location.Equals(i.Container,StringComparison.OrdinalIgnoreCase)
            : i.Placement is { Preposition: "in" } p && p.PlaceId == IncidentalActions.Place(scene) &&
                location.Equals(p.Surface,StringComparison.OrdinalIgnoreCase))).Sum(i => Type(book,i.Name)?.Size ?? 1);
        return used + (Type(book,itemName)?.Size ?? 1) <= limit.Value;
    }

    internal static IEnumerable<StoryAction> Uses(BookEdition book, Scene scene, Reading state)
    {
        if (scene.ItemUses is { Count: > 0 })
            foreach (var action in LocalUses(scene,state))
            {
                // A prepared operation owns its command even when its tool,
                // skill or starting condition currently makes it unavailable.
                if (action.SourceUse?.InferenceEvidence != null && WorldLaws.NamesOperation(scene, action.Label)) continue;
                if (ReadingConcepts.CurrentUse(book, scene, state, action) is { } current) yield return current;
            }
        // A constrained viewpoint gets only the operations evidenced for it.
        // Keep the edition-wide use verb for older, unrestricted viewpoints.
        if (scene.Capabilities is not null || book.ItemTypes.Count == 0) yield break;
        foreach (var item in state.PersonalItems.Where(i => !i.Consumed && i.LentBy is null && i.HolderId == scene.ViewpointId))
        {
            if (scene.ItemUses?.Any(u => u.ItemId == item.SourceId) == true) continue;
            if (Type(book,item.Name) is not { UseVerb: { } verb, UsePassage: { } passage } type) continue;
            yield return new StoryAction
            {
                Id = $"use-{item.Id:N}", Label = $"{char.ToUpperInvariant(verb[0]) + verb[1..]} the {item.Name}",
                Aliases = [$"{verb} {item.Name}"],
                Passage = Condition(book,state,item) == "stale" ? type.StalePassage ?? passage : passage,
                ItemUpdate = AfterUse(item,type.ConsumedOnUse),
                Minutes = 1
            };
        }
    }

    private static PersonalItem AfterUse(PersonalItem item,bool consumed) => consumed
        ? item with { Consumed=true, HolderId=null, Placement=null, Container=null, LentBy=null }
        : item;

    public static bool NamesUse(BookEdition book, Scene scene, string request)
    {
        var desired = StoryEngine.MatchText(request);
        if (desired.Length == 0) return false;
        if (scene.ItemUses is { } uses)
            for (var index=0; index<uses.Count; index++)
                if (Names(scene,index,uses[index]).Contains(desired) ||
                    uses[index].Aliases.Prepend(uses[index].Label).Any(label=>ReaderIntentions.EquivalentCommands(request,label)))
                    return true;
        if (scene.DiscoveredUses.Any(use => use.Aliases.Prepend(use.Label)
            .Any(name => ReaderIntentions.EquivalentCommands(request, name)))) return true;
        return NamesUse(book,request) || desired != request && NamesUse(book,desired);
    }

    public static bool NamesUse(BookEdition book, string request)
    {
        if (book.ItemTypes.Count == 0) return false;
        var words = request.Trim().TrimEnd('.','!','?').Split(' ',2,StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length != 2) return false;
        var name = words[1].StartsWith("the ",StringComparison.OrdinalIgnoreCase) ? words[1][4..] : words[1];
        if (Type(book,name)?.UseVerb?.Equals(words[0],StringComparison.OrdinalIgnoreCase)==true) return true;
        return CommandPhrasing.Parse(request,true) is { } phrase && Type(book,phrase.Object)?.UseVerb is { } operation &&
            ReaderIntentions.EquivalentCommands(request,operation+" "+phrase.Object);
    }

    public static (StoryAction Action, Reading State)? Wait(BookEdition book, Reading state, string request)
    {
        if (!book.ScenesById.TryGetValue(state.SceneId,out var scene) || scene.Ending ||
            WaitMinutes(request, out var french) is not int minutes) return null;
        return ReaderIntentions.WaitUntil(book,scene.At(state),state,minutes,french);
    }

    internal static int? WaitMinutes(string request, out bool french)
    {
        french = false;
        if (request.Length > 80 || request.Any(char.IsControl) ||
            WaitRequest().Match(request.Trim().Replace('\u00a0', ' ').Replace('\u202f', ' ')) is not { Success: true } match) return null;
        french = match.Groups["fr"].Success;
        return DurationMinutes(match.Groups["duration"].Value, french);
    }

    // Shared by explicit waits and durations already completed in narration.
    // The caller supplies only the interval, without the surrounding command.
    internal static int? DurationMinutes(string duration, bool french)
    {
        if (duration.Length > 80) return null;
        if (CompactWait().Match(duration) is { Success: true } compact)
        {
            int hours = int.Parse(compact.Groups["hours"].Value);
            int minutes = compact.Groups["minutes"].Success ? int.Parse(compact.Groups["minutes"].Value) : 0;
            int total = hours * 60 + minutes;
            return minutes < 60 && total is >= 1 and <= 1440 ? total : null;
        }

        var span = (french ? FrenchCompoundWait() : EnglishCompoundWait()).Match(duration);
        if (span.Success)
        {
            int remainder = span.Groups["quarter"].Success ? 15 : span.Groups["three"].Success ? 45 :
                span.Groups["minutes"].Success ? TimeCount(span.Groups["minutes"].Value, french) : 30;
            if (!span.Groups["hours"].Success) return remainder;
            int hours = TimeCount(span.Groups["hours"].Value, french);
            return hours is >= 1 and <= 23 && remainder is >= 1 and <= 59 ? hours * 60 + remainder : null;
        }

        var simple = SimpleWait().Match(duration);
        if (!simple.Success) return null;
        var unit = simple.Groups["unit"].Value.ToLowerInvariant();
        if (french && unit.StartsWith("hour",StringComparison.Ordinal) ||
            !french && unit.StartsWith("heure",StringComparison.Ordinal)) return null;
        int amount = TimeCount(simple.Groups["count"].Value, french);
        if (unit.StartsWith('h')) amount *= 60;
        return amount is >= 1 and <= 1440 ? amount : null;
    }

    internal static int TimeCount(string text, bool french) => int.TryParse(text, out int number) ? number :
        french ? FrenchCount(text) : EnglishCount(text);

    private static int FrenchCount(string text)
    {
        static int Small(string value) => value switch
        {
            "un" or "une" => 1, "deux" => 2, "trois" => 3, "quatre" => 4, "cinq" => 5,
            "six" => 6, "sept" => 7, "huit" => 8, "neuf" => 9, "dix" => 10, "onze" => 11,
            "douze" => 12, "treize" => 13, "quatorze" => 14, "quinze" => 15, "seize" => 16,
            "dix sept" => 17, "dix huit" => 18, "dix neuf" => 19, _ => 0
        };
        var value = text.ToLowerInvariant().Replace('-', ' ');
        int small = Small(value);
        if (small > 0) return small;
        if (value is "quatre vingts" or "quatre vingt") return 80;
        if (value.StartsWith("quatre vingt ", StringComparison.Ordinal))
        {
            int part = Small(value["quatre vingt ".Length..]);
            return part > 0 ? 80 + part : 0;
        }
        var split = value.IndexOf(' ');
        int tens = (split < 0 ? value : value[..split]) switch
        {
            "vingt" => 20, "trente" => 30, "quarante" => 40, "cinquante" => 50, "soixante" => 60, _ => 0
        };
        if (split < 0 || tens == 0) return tens;
        var suffix = value[(split + 1)..];
        bool joined = suffix.StartsWith("et ", StringComparison.Ordinal);
        int units = Small(joined ? suffix[3..] : suffix);
        // Only 21, 31, 41, 51, 61 and 71 use “et”. The seventies build on sixty.
        if (units == 0 || joined != (units is 1 or 11) || units >= 10 && tens != 60) return 0;
        return tens + units;
    }

    private static int EnglishCount(string count)
    {
        count = count.ToLowerInvariant();
        if (count is "a" or "an") return 1;
        return StatementMeaning.Numbers(count.Split(' ', '-')).ToArray() is [var number] &&
            int.TryParse(number, out var value) ? value : 0;
    }

    // Parse the entire duration. An extra condition or action must never
    // disappear into a prefix match. WaitUntil still handles interruptions.
    private const RegexOptions WaitOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private const string Quantity = @"(?:[0-9]{1,2}|[a-z]+(?:[ -][a-z]+)?)";
    private const string FrenchQuantity = @"(?:[0-9]{1,2}|[a-z]+(?:[ -][a-z]+){0,3})";
    [GeneratedRegex(@"^(?:(?:i )?wait (?:for )?|(?<fr>(?:j['’])?attends |attendre |attendez )(?:pendant )?)(?<duration>.+?)(?: ?[.!])?$", WaitOptions)]
    private static partial Regex WaitRequest();

    [GeneratedRegex(@"^(?<hours>[0-9]{1,2}) ?h(?: ?(?<minutes>[0-9]{2})(?: ?min)?| ?(?<minutes>[0-9]) ?min)?$", WaitOptions)]
    private static partial Regex CompactWait();

    [GeneratedRegex(@"^(?:(?<count>[0-9]{1,4}|[a-z]+(?:[ -][a-z]+){0,3}) (?<unit>minutes?|min|hours?|heures?)|(?<count>[0-9]{1,4})min)$", WaitOptions)]
    private static partial Regex SimpleWait();

    [GeneratedRegex(@"^(?:half an hour|a half hour|(?<quarter>a quarter of an hour)|(?<three>three quarters of an hour)|" +
        @"(?<hours>" + Quantity + @") (?:hours? and a half|and a half hours|hours? (?:and )?(?<minutes>" + Quantity + @") (?:minutes?|min)))$", WaitOptions)]
    private static partial Regex EnglishCompoundWait();

    [GeneratedRegex(@"^(?:une demi[ -]heure|(?<quarter>un quart d['’]heure)|(?<three>trois quarts d['’]heure)|" +
        @"(?<hours>" + FrenchQuantity + @") heures? (?:et (?:demie|(?<quarter>(?:un )?quart)|(?<three>trois quarts))|" +
        @"(?:et )?(?<minutes>" + FrenchQuantity + @") (?:minutes?|min)|(?<minutes>" + FrenchQuantity + @")))$", WaitOptions)]
    private static partial Regex FrenchCompoundWait();

    internal static StoryAction Idle(int minutes, bool french) =>
        new() { Id = "wait-in-place", Label = $"{(french ? "Attendre" : "Wait")} {minutes} minutes", Minutes = minutes,
            Passage = french ? minutes==1 ? "Une minute passe." : $"{minutes} minutes passent." :
                minutes == 1 ? "A minute passes." : $"{minutes} minutes pass." };
}
