using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.BookStudio;

public static partial class WorldPreparation
{
    // Review indices refer to the exact arrays submitted for independent review.
    // Never infer an approval from the wording of a rejection.
    private static JsonObject? RemoveRejected(Plan plan, List<ProblemPart>? issues, string reason, List<Correction> corrections)
    {
        if (issues is not { Count: > 0 and <= 32 } || issues.Any(issue => issue is null)) return null;
        var retained = JsonSerializer.SerializeToNode(plan, StudioModelCalls.Options)!.AsObject();
        var removed = new List<Correction>();
        foreach (var issue in issues.Distinct().OrderByDescending(i => i.Index))
        {
            JsonNode? part;
            if (issue.Field is "elements" or "situations" or "itemUses" or "methods" or "phrasings" &&
                retained[issue.Field] is JsonArray array && issue.Index is int index && index >= 0 && index < array.Count)
            {
                part = array[index];
                array.RemoveAt(index);
            }
            else if (issue.Index is null && issue.Field == "world.social" && retained["world"] is JsonObject world)
            {
                if (!world.Remove("social", out part)) return null;
                if (EmptyWorld(world)) retained.Remove("world");
            }
            else if (issue.Index is null && issue.Field is "world" or "capabilities")
            {
                if (!retained.Remove(issue.Field, out part)) return null;
            }
            else return null;
            removed.Add(new(issue.Field, part, reason));
        }
        corrections.AddRange(removed);
        return retained;
    }

    private static bool EmptyWorld(JsonObject world) => world.All(pair =>
        pair.Value is null or JsonArray { Count: 0 } or JsonObject { Count: 0 });

    private static void ResolveReferences(JsonNode? value, StudioCitations citations)
    {
        if (value is JsonArray array)
        {
            foreach (var child in array) ResolveReferences(child, citations);
        }
        else if (value is JsonObject obj)
        {
            if (obj["paragraphId"] is JsonValue paragraph && paragraph.TryGetValue<string>(out var id) &&
                obj["quote"] is JsonValue quote && quote.TryGetValue<string>(out var reference) &&
                reference.TrimStart('@') is ['q' or 'Q', .. var digits] && digits.Length > 0 && digits.All(char.IsAsciiDigit))
                obj["quote"] = citations.Resolve(new(id, reference)).Quote;
            foreach (var child in obj) ResolveReferences(child.Value, citations);
        }
    }

    // Add prerequisites first. Revalidate the combined plan after each addition so that
    // removing a surface, item, situation or capability cannot leave a dangling rule.
    private static Plan? SelectParts(JsonObject raw, Work item, Action<Plan> validate, bool situationsOnly,
        List<Correction> failures, Plan? retained = null, List<Correction>? requested = null)
    {
        var scene = retained is null ? new JsonObject { ["scene"] = item.Index, ["elements"] = new JsonArray() }
            : JsonSerializer.SerializeToNode(retained, StudioModelCalls.Options)!.AsObject();
        var current = retained;
        var whole = requested is null || requested.Any(c => c.Field == "scene");
        bool Allowed(string field) => whole || requested!.Any(c => c.Field == field);

        void TryPart(string field, JsonNode? value, bool list = false)
        {
            if (!Allowed(field) || situationsOnly && field is not ("situations" or "reason")) return;
            var candidate = scene.DeepClone().AsObject();
            try
            {
                var copy = value?.DeepClone();
                ResolveReferences(copy, item.Source);
                if (list)
                {
                    candidate[field] ??= new JsonArray();
                    candidate[field]!.AsArray().Add(copy);
                }
                else if (field == "world.social")
                {
                    candidate["world"] ??= new JsonObject();
                    candidate["world"]!["social"] = copy;
                }
                else candidate[field] = copy;
                var proposed = candidate.Deserialize<Plan>(StudioModelCalls.Options)!;
                Require(!proposed.Elements.Any(e => e is { Basis: "invented", Kind: "held" or "place" or "container" }),
                    "Ownership, the current place and personal storage need source evidence or a supported inference.");
                validate(proposed);
                current = proposed;
                scene = JsonSerializer.SerializeToNode(proposed, StudioModelCalls.Options)!.AsObject();
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                failures.Add(new(field, value, Clip(ex.Message, 300)));
            }
        }

        void AddList(string field, int maximum)
        {
            if (!Allowed(field) || raw[field] is null) return;
            if (raw[field] is not JsonArray list || list.Count > maximum)
            {
                failures.Add(new(field, null, $"Supply up to {maximum} entries in {field}."));
                return;
            }
            IEnumerable<JsonNode?> entries = list;
            if (field == "elements")
                entries = list.OrderByDescending(e => e is JsonObject element && element["kind"]?.ToString() == "surface");
            foreach (var element in entries) TryPart(field, element, true);
        }

        AddList("elements", 8);
        AddList("situations", 3);
        if (raw["capabilities"] is { } profile) TryPart("capabilities", profile);
        AddList("itemUses", 16);
        if (raw["world"] is JsonObject world)
        {
            var physical = world.DeepClone().AsObject();
            physical.Remove("social", out var social);
            if (!EmptyWorld(physical)) TryPart("world", physical);
            if (social != null) TryPart("world.social", social);
        }
        else if (raw["world"] is not null) failures.Add(new("world", null, "Supply a world object."));
        AddList("phrasings", 8);
        AddList("methods", MaximumMethods);
        if (current is null && failures.Count == 0 && whole && raw["reason"] != null)
            TryPart("reason", raw["reason"]);
        if (current is null && failures.Count == 0)
            failures.Add(new("scene", null, "Explain why this scene has no supported additions."));
        return current;
    }
}
