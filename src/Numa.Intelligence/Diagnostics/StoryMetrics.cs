using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Numa.Web.Services;

public static class StoryMetrics
{
    private static readonly Meter Meter = new("Numa.Story");
    private static readonly ActivitySource Source = new(Meter.Name);

    public static Activity? Start(string operation) => Source.StartActivity(operation);

    public static void Fail(Activity? activity, Exception error) =>
        activity?.SetTag("error", error.GetType().Name);

    public static Activity? Provider(StoryTask task, string model, string provider = "OpenRouter") =>
        Start("provider")?.SetTag("task", task.ToString()).SetTag("model", model).SetTag("provider", provider);

    public static void Dispatch(StoryTask task, bool retry = false)
    {
        var tag = new KeyValuePair<string, object?>("task", task.ToString());
        ProviderRequests.Add(1, tag);
        if (retry) ProviderRetries.Add(1, tag);
    }
    public static readonly Histogram<double> TurnStages = Meter.CreateHistogram<double>("numa.turn.stage.duration","ms");
    public static readonly Histogram<double> ProviderDuration = Meter.CreateHistogram<double>("numa.provider.duration","ms");
    public static readonly Histogram<double> ProviderAttempt = Meter.CreateHistogram<double>("numa.provider.attempt.duration","ms");
    public static readonly Counter<int> ProviderRequests = Meter.CreateCounter<int>("numa.provider.requests");
    public static readonly Counter<int> ReviewEvents = Meter.CreateCounter<int>("numa.review.events");
    public static readonly Counter<int> InferenceEvents = Meter.CreateCounter<int>("numa.inference.jobs");
    public static readonly Histogram<double> InferenceWait = Meter.CreateHistogram<double>("numa.inference.wait","ms");
    internal static readonly Histogram<double> Prediction = Meter.CreateHistogram<double>("numa.prediction.score");
    internal static readonly Counter<int> DroppedSamples = Meter.CreateCounter<int>("numa.prediction.samples.dropped");
    internal static readonly Histogram<double> PredictionError = Meter.CreateHistogram<double>("numa.prediction.squared_error");
    public static readonly Counter<int> ReceiptEvents = Meter.CreateCounter<int>("numa.inference.receipts");
    public static readonly Counter<int> ExpiredRecords = Meter.CreateCounter<int>("numa.retention.expired");
    public static readonly Counter<int> ProviderRoutes = Meter.CreateCounter<int>("numa.provider.routes");
    public static readonly Counter<int> InputDecisions = Meter.CreateCounter<int>("numa.reader.intents");
    public static readonly Counter<int> WritingDecisions = Meter.CreateCounter<int>("numa.writing.decisions");
    public static readonly Counter<int> ProviderRetries = Meter.CreateCounter<int>("numa.provider.retries");
    public static readonly Counter<int> ProviderTokens = Meter.CreateCounter<int>("numa.provider.tokens");
    public static readonly Counter<double> ProviderCost = Meter.CreateCounter<double>("numa.provider.cost","USD");
    public static readonly Histogram<int> SaveBytes = Meter.CreateHistogram<int>("numa.reading.save.size","By");
    public static readonly Histogram<double> ReadingReadStage = Meter.CreateHistogram<double>("numa.reading.read.stage.duration", "ms");
    public static readonly Histogram<int> ReadingReadBytes = Meter.CreateHistogram<int>("numa.reading.read.payload.size", "By");
    public static readonly Histogram<int> JournalEntriesRead = Meter.CreateHistogram<int>("numa.reading.read.journal.entries");
    public static readonly Counter<int> CatalogRefreshes = Meter.CreateCounter<int>("numa.catalog.refreshes");
    public static readonly Histogram<double> CatalogRefreshDuration = Meter.CreateHistogram<double>("numa.catalog.refresh.duration", "ms");
}
