using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Core;

// Only the engine can place, transfer or consume an object. Include objects that
// exist only in the published prose when checking a generated continuation.
public sealed partial class ItemContinuity
{
    public required string[] Carried { get; init; }
    public required string[] VisiblePlacements { get; init; }
    public required string[] SourceHoldings { get; init; }
    // Keep identities, counterparties and engine receipts off the wire. The serialized
    // frame above contains only what the current viewpoint can already observe.
    private sealed record Item(string Name, string? Surface = null, string? Container = null, string? Recipient = null);
    private sealed record Claim(string Name, string Relation, string Target);
    private readonly List<Item> items = [];
    private readonly List<(string Pattern, string Relation)> templates = [];

    public static ItemContinuity For(Scene scene, Reading state, string passage, bool inScene,
        Reading? after = null, NarrativeStyle? style = null)
    {
        var carried = state.PersonalItems.Where(p => p.HolderId == scene.ViewpointId && !p.Consumed).Take(60).ToArray();
        var visible = inScene ? IncidentalActions.SurfaceObjects(scene,state).Take(60).ToArray() : [];
        var narrative = string.Join(" ",PassageSafety.Assertions(passage));
        var holds = HeldPhrase().Matches(narrative).Where(h => !PhysicalChange().Matches(narrative, h.Index+h.Length)
            .Any(move => RefersTo(Key(h.Groups["object"].Value),move))).Take(12).ToArray();
        var frame = new ItemContinuity { Carried = carried.Select(p => p.Name).Distinct().ToArray(),
            VisiblePlacements = visible.Select(p => $"{p.Name} — {p.Surface}").ToArray(),
            SourceHoldings = holds.Select(m => m.Value.Trim()).ToArray() };
        var resolved = after?.PersonalItems.ToDictionary(p => p.Id);
        var present = inScene ? state.PersonalItems.Where(item => item.HolderId != scene.ViewpointId &&
            item.Container is null && item.SourceId is not null && scene.Possessions.Any(p => p.Id == item.SourceId) &&
            scene.People.Any(p => p.Id == item.HolderId)) : [];
        foreach (var item in carried.Concat(present))
        {
            var result = resolved?.GetValueOrDefault(item.Id);
            string? recipient = null;
            if (result?.HolderId is { } holder && holder != item.HolderId)
                recipient = holder == scene.ViewpointId ? scene.ViewpointName : scene.People.Find(p => p.Id == holder)?.Name;
            frame.items.Add(new(Key(item.Name),Container:item.Container is null ? null : Key(item.Container),
                Recipient:recipient is null ? null : Key(recipient)));
        }
        foreach (var (name,surface) in visible) frame.items.Add(new(Key(name),Key(surface)));
        foreach (var hold in holds)
        {
            var name = Key(hold.Groups["object"].Value);
            if (frame.items.All(item => item.Name != name)) frame.items.Add(new(name));
        }
        if (style is not null && frame.items.Count > 0) frame.BindTemplates(style);
        return frame;
    }

    internal bool Contradicts(string text,string? approvedOutcome = null)
    {
        if (items.Count == 0) return false;
        var allowed = approvedOutcome is null ? [] : Claims(approvedOutcome).ToList();
        foreach (var item in items.Where(i => i.Recipient is not null))
        {
            var handover = new Claim(item.Name,"to",item.Recipient!);
            if (!allowed.Contains(handover)) allowed.Add(handover);
        }
        foreach (var claim in Claims(text))
        {
            // A transfer can only justify that item and that recipient. An approved
            // placement never grants permission to move another object or move it twice.
            if (!allowed.Remove(claim)) return true;
        }
        return false;
    }

    private IEnumerable<Claim> Claims(string text)
    {
        foreach (var line in PassageSafety.Assertions(text))
        {
            var seen = new HashSet<Claim>();
            foreach (var match in PhysicalChange().Matches(line).Concat(RestingOn().Matches(line)))
            {
                var name = Key(match.Groups["object"].Value);
                var candidates = items.Where(i => i.Name == name).ToArray();
                if (candidates.Length == 0) candidates = items.Where(i => RefersTo(i.Name,match)).ToArray();
                if (candidates.Length == 0) continue;
                var relation = Key(match.Groups["relation"].Value) switch
                {
                    "à" or "a" => "to",
                    "onto" or "sur" or "sobre" => "on",
                    "into" or "dans" or "en" => "in",
                    var other => other
                };
                var target = Key(match.Groups["where"].Value);
                if (match.Groups["resting"].Success && candidates.Any(i =>
                    relation == "on" && i.Surface == target || relation == "in" && i.Container == target)) continue;
                var claim = new Claim(candidates.Length == 1 ? candidates[0].Name : name,relation,target);
                seen.Add(claim);
                yield return claim;
            }
            foreach (var (pattern,relation) in templates)
            foreach (Match match in Regex.Matches(line,pattern,RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var name = Key(match.Groups["object"].Value);
                var claim = new Claim(name,relation,Key(match.Groups["where"].Value));
                if (!seen.Contains(claim) && items.Any(i => i.Name == name)) yield return claim;
            }
        }
    }

    // Use the edition's own inventory language, including non-Latin scripts and
    // templates with the target before the item. Literal wording stays escaped.
    private void BindTemplates(NarrativeStyle style)
    {
        Bind(style.PickupTemplate ?? style.Voice?.PickupTemplate,"pickup");
        Bind(style.GiveTemplate ?? style.Voice?.GiveTemplate,"to","{recipient}");
        Bind(style.PlaceOnTemplate ?? style.Voice?.PlaceOnTemplate,"on","{surface}");
        Bind(style.PlaceInTemplate ?? style.Voice?.PlaceInTemplate,"in","{surface}");
        Bind(style.RetrieveTemplate ?? style.Voice?.RetrieveTemplate,"from","{surface}");
        Bind(style.StoreTemplate ?? style.Voice?.StoreTemplate,"store","{container}");

        void Bind(string? template,string relation,string? target = null)
        {
            if (string.IsNullOrWhiteSpace(template) || !template.Contains("{item}",StringComparison.Ordinal) ||
                target is not null && !template.Contains(target,StringComparison.Ordinal)) return;
            var literal = template.Replace("{item}","",StringComparison.Ordinal);
            if (target is not null) literal = literal.Replace(target,"",StringComparison.Ordinal);
            if (!literal.Any(char.IsLetter) || template.Length - literal.Length != "{item}".Length + (target?.Length ?? 0)) return;
            var pattern = Regex.Escape(template).Replace(Regex.Escape("{item}"),@"(?<object>[^.!?。！？\r\n]{1,60}?)",StringComparison.Ordinal);
            if (target is not null) pattern = pattern.Replace(Regex.Escape(target),@"(?<where>[^.!?。！？\r\n]{1,120}?)",StringComparison.Ordinal);
            templates.Add((pattern + @"(?=$|[\s\p{P}])",relation));
        }
    }

    private static string Key(string value) =>
        Regex.Replace(value.Normalize(NormalizationForm.FormKC).Replace('’','\''),@"\s+"," ").Trim().ToLowerInvariant();

    private static bool RefersTo(string full,Match mention)
    {
        var name = Key(mention.Groups["object"].Value);
        if (name == full) return true;
        if (name.Contains(' ')) return false;
        // Only a noun used alone can abbreviate a known name. A shared
        // adjective in two different noun phrases never identifies an item.
        return mention.Groups["headFirst"].Success
            ? full.StartsWith(name + " ",StringComparison.Ordinal)
            : full.EndsWith(" " + name,StringComparison.Ordinal);
    }

    // Declarative objectChanges in the proposal covers every source language. These
    // signatures additionally catch obvious unreported manipulation of grounded props.
    private const string Article = @"(?:(?:the|a|an|my|his|her|their|our|your)\s+|(?<headFirst>(?:le|la|les|un|une|son|sa|el|su|una)\s+|l['’]))";
    private const string Name = @"[\p{L}\p{M}\p{N}’'-]+(?:\s+[\p{L}\p{M}\p{N}’'-]+){0,5}?";
    private const string ObjectName = @"(?<object>" + Name + ")";
    private const string Destination = @"\s+(?<relation>on(?:to)?|in(?:to)?|under|beside|against|to|sur|dans|sous|contre|à|sobre|en|a)\s+" +
        @"(?:(?:the|my|a|an|his|her|le|la|el|un|une|una)\s+|l['’])?(?<where>" + Name + @")(?=\s+(?:and|but|then|as|while|before|et|puis|y)\b|[,.;:!?…]|$)";

    [GeneratedRegex(@"\b(?:held|holds|holding|carried|carrying|tenait|tient|portait|sostenía|sujeta|sostenendo)\s+" + Article + ObjectName +
        @"(?=\s+(?:by|in|with|against|under|to|close|and|as|par|dans|entre|contre|du|de|por|con|en)\b|[.,;:!?…]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeldPhrase();

    [GeneratedRegex(@"\b(?:sets?|put(?:s)?|lay|laid|lays|plac(?:e|es|ed)|slid|slides?|tuck(?:s|ed)?|drop(?:s|ped)?|leaves?|left|hand(?:s|ed)?|gave|gives?|passed|return(?:ed|s)?|pos(?:e|a|ait|é)|dépos(?:e|a|ait|é)|gliss(?:e|a|ait|é)|remit|dejó|puso|colocó|entregó)\s+" +
        Article + ObjectName + @"(?:\s+(?:down|back|away|over))?" + Destination, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PhysicalChange();

    [GeneratedRegex(@"\b" + Article + ObjectName +
        @"\s+(?:still\s+)?(?<resting>was|is|lay|lies|stood|sat|rested|rests|remained|remains|était|reste|reposait|estaba|quedó)(?:\s+still)?" +
        Destination, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RestingOn();
}
