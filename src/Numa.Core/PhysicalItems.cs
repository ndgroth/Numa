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
            foreach (var action in LocalUses(scene,state)) yield return action;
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
        if (request.Length > 56) return null;
        if (EnglishCompoundWait().Match(request.Trim()) is { Success: true } span)
        {
            if (!span.Groups["hours"].Success)
                return span.Groups["quarter"].Success ? 15 : span.Groups["three"].Success ? 45 : 30;
            var hours = EnglishCount(span.Groups["hours"].Value);
            var remainder = span.Groups["half"].Success ? 30 : EnglishCount(span.Groups["minutes"].Value);
            return hours is >= 1 and <= 23 && remainder is >= 1 and <= 59 ? hours * 60 + remainder : null;
        }
        var match=WaitRequest().Match(request.Trim());
        if (!match.Success) return null;
        french=match.Groups["fr"].Success;
        var unit=match.Groups["unit"].Value.ToLowerInvariant();
        if (french && unit.StartsWith("hour",StringComparison.Ordinal) ||
            !french && unit.StartsWith("heure",StringComparison.Ordinal)) return null;
        var count=match.Groups["count"].Value.ToLowerInvariant();
        if (!int.TryParse(count,out var minutes))
        {
            if (french)
            {
                minutes = count switch
                {
                    "un" or "une" => 1, "deux" => 2, "trois" => 3, "quatre" => 4, "cinq" => 5,
                    "six" => 6, "sept" => 7, "huit" => 8, "neuf" => 9, "dix" => 10, "onze" => 11,
                    "douze" => 12, "treize" => 13, "quatorze" => 14, "quinze" => 15, "seize" => 16,
                    "dix-sept" => 17, "dix-huit" => 18, "dix-neuf" => 19, "vingt" => 20,
                    "trente" => 30, "quarante" => 40, "cinquante" => 50, "soixante" => 60, _ => 0
                };
            }
            else minutes = EnglishCount(count);
        }
        if (unit.StartsWith('h')) minutes*=60;
        return minutes is >= 1 and <= 1440 ? minutes : null;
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
    private const string Quantity = @"(?:[0-9]{1,2}|[a-z]+(?:[ -][a-z]+)?)";
    [GeneratedRegex(@"^(?:i )?wait (?:for )?(?:half an hour|a half hour|(?<quarter>a quarter of an hour)|(?<three>three quarters of an hour)|" +
        @"(?<hours>" + Quantity + @") (?:(?<half>hours? and a half|and a half hours)|hours? (?:and )?(?<minutes>" + Quantity + @") (?:minutes?|min)))[.!]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex EnglishCompoundWait();

    internal static StoryAction Idle(int minutes, bool french) =>
        new() { Id = "wait-in-place", Label = $"{(french ? "Attendre" : "Wait")} {minutes} minutes", Minutes = minutes,
            Passage = french ? minutes==1 ? "Une minute passe." : $"{minutes} minutes passent." :
                minutes == 1 ? "A minute passes." : $"{minutes} minutes pass." };

    [GeneratedRegex(@"^(?:(?:i )?wait (?:for )?|(?<fr>(?:j['’])?attends |attendre |attendez )(?:pendant )?)(?<count>[0-9]{1,4}|[a-z]+(?:[ -][a-z]+)?) (?<unit>minutes?|min|hours?|heures?)[.!]?$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WaitRequest();
}
