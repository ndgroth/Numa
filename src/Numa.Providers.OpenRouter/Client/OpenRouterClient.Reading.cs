using System.Data.Common;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

public sealed partial class OpenRouterClient
{
    // Both discovery and dispatch use the current server catalogue. The saved ID
    // is a preference, never an instruction to dispatch an arbitrary model.
    private async Task<IReadOnlyList<ModelTaskSettings>> ReadingRoutesAsync(CancellationToken token)
    {
        if (!configured || apiKey == null || creditAccess == null || creditStore == null || ReportPaymentFailure ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return [];
        var routes = new List<ModelTaskSettings>();
        void Add(ModelTaskSettings row)
        {
            if (row.Model is { Length: > 0 and <= 200 } && AdaptiveRouting.ValidModel(row.Model) &&
                FixedTextModel(row) && row.ImageQuality == null &&
                row.ReasoningEffort is null or "none" or "minimal" or "low" or "medium" or "high" or "xhigh" &&
                !routes.Any(route => route.Model == row.Model))
                routes.Add(row);
        }
        foreach (var task in new[] { StoryTask.Prose, StoryTask.Reasoning, StoryTask.ActionSelection })
            Add(await models.GetAsync(task, token));
        // Let operators offer another reading model without changing the defaults
        // for imports, other readers, or any of the specialist authoring tasks.
        foreach (var entry in config.GetSection("Numa:Ai:ReadingModels").GetChildren().Take(16))
            if (Value(entry["Model"]) is { } model) Add(new(model,Value(entry["ReasoningEffort"]),null));
        return routes;
    }

    public async Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var routes = await ReadingRoutesAsync(limit.Token);
            return routes.Select(route => new ReadingModelOption(route.Model, route.Model, false)).ToArray();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return []; }
        catch (Exception ex) when (ex is DbException or IOException or InvalidOperationException or
            KeyNotFoundException or TimeoutException or FormatException)
        {
            logger.LogWarning("The hosted reading model catalogue is unavailable.");
            return [];
        }
    }
}
