using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Numa.Core;

// An affordance belongs to this viewpoint and this particular object. The
// edition supplies the wording even when the object has no global use verb.
public sealed record SceneItemUse(string ItemId, string Label, string Passage, bool ConsumedOnUse = true)
{
    public IReadOnlyList<string> Aliases { get; init; } = [];

    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(ItemId) && ValidLabel(Label) &&
        !string.IsNullOrWhiteSpace(Passage) && Passage.Length <= 600 &&
        !Passage.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) &&
        Aliases is { Count: <= 8 } && Aliases.All(ValidLabel);

    private static bool ValidLabel(string? text) => text is { Length: > 0 and <= 120 } &&
        !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);
}

public static partial class PhysicalItems
{
    private static string UseId(Scene scene,int index) => $"{scene.Id}.use.{index+1}";

    private static IEnumerable<string> Names(Scene scene,int index,SceneItemUse use) =>
        use.Aliases.Prepend(use.Label).Prepend(UseId(scene,index)).Select(StoryEngine.MatchText);

    internal static void ValidateUses(BookEdition book, Scene scene)
    {
        if (scene.ItemUses is not { } uses) return;
        if (book.FormatVersion < 7 || uses.Count > 16 || uses.Count != 0 && (scene.Ending || scene.ViewpointId == "source-narrator"))
            throw new BookValidationException($"'{scene.Id}' needs at most sixteen item uses in a playable format 7 scene.");
        if (uses.Count == 0) return;

        var commands = scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action))
            .SelectMany(a => a.Aliases.Prepend(a.Label).Prepend(a.Id)).Select(StoryEngine.MatchText)
            .ToHashSet(StringComparer.Ordinal);
        for (var index=0; index<uses.Count; index++)
        {
            var use = uses[index];
            if (use is not { IsValid:true } ||
                !scene.InitialPlacements.Any(p => p.Id == use.ItemId) && !scene.Possessions.Any(p => p.Id == use.ItemId))
                throw new BookValidationException($"'{scene.Id}' needs a complete use for an object in this scene.");
            if (Names(scene,index,use).Distinct().Any(name => !commands.Add(name)))
                throw new BookValidationException($"'{scene.Id}' has ambiguous commands for item use.");
        }
    }

    private static IEnumerable<StoryAction> LocalUses(Scene scene, Reading state)
    {
        var uses = scene.ItemUses!;
        // A loose prop can be used where it is described, without assuming
        // this actor can pick it up. A prior move supersedes its source location.
        var accessible = state.PersonalItems.Where(i => i.HolderId == scene.ViewpointId && i.Placement is null &&
                (i.Container is null || scene.Capabilities?.CanUseStorage != false))
            .Concat(IncidentalActions.PlacedHere(scene,state).Where(i =>
                i is { HolderId:null, Placement.Preposition:"on" } && scene.InitialPlacements.Any(p =>
                    p.Id == i.SourceId && p.Surface.Equals(i.Placement.Surface,StringComparison.OrdinalIgnoreCase))))
            .Where(i => i.SourceId != null && WorldRules.CanReach(scene,state,i.SourceId) && !i.Consumed && i.LentBy is null &&
                (i.Id != Guid.Empty || state.PersonalItems.Count < IncidentalActions.MaximumItems))
            .ToLookup(i => i.SourceId, StringComparer.Ordinal);
        for (var index=0; index<uses.Count; index++)
        {
            var use = uses[index];
            var matches = accessible[use.ItemId];
            if (matches.Count() != 1) continue;
            var item = matches.First();
            if (item.Id == Guid.Empty)
            {
                // Menu preparation and resolution may enumerate this action
                // independently. Only the committed turn materializes the item.
                var identity = SHA256.HashData(Encoding.UTF8.GetBytes($"{state.Id:N}\0{use.ItemId}"));
                item = item with { Id=new Guid(identity.AsSpan(0,16)), AcquiredMinute=state.Minute };
            }
            yield return new StoryAction
            {
                Id=UseId(scene,index), Label=use.Label, Aliases=[..use.Aliases], Passage=use.Passage,
                ItemUpdate=AfterUse(item,use.ConsumedOnUse), Minutes=1
            };
        }
    }
}
