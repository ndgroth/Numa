using System.Diagnostics;
using System.Text.Json;
using Numa.Intelligence;

namespace Numa.Web.Services;

internal static class ProviderUsage
{
    internal static decimal? Record(JsonElement response, StoryTask task, Activity? activity)
    {
        if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("usage", out var usage) ||
            usage.ValueKind != JsonValueKind.Object) return null;

        var taskTag = new KeyValuePair<string, object?>("task", task.ToString());
        int? Tokens(string field, string direction, string tag)
        {
            if (!usage.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.Number ||
                !value.TryGetInt32(out var count) || count < 0) return null;
            activity?.SetTag(tag, count);
            StoryMetrics.ProviderTokens.Add(count, taskTag, new("direction", direction));
            return count;
        }

        var input = Tokens("prompt_tokens", "input", "inputTokens");
        var output = Tokens("completion_tokens", "output", "outputTokens");
        AiExecutionUsage.Record(input, output, null);
        if (!usage.TryGetProperty("cost", out var cost) || cost.ValueKind != JsonValueKind.Number ||
            !cost.TryGetDecimal(out var amount) || amount < 0) return null;
        activity?.SetTag("usd", amount);
        StoryMetrics.ProviderCost.Add((double)amount, taskTag);
        return amount;
    }
}
