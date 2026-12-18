using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

// The local playtest journal records structured observations only. Ordinary
// framework log messages and exception messages can contain reader input.
internal sealed class ReadingJournalLog : ILoggerProvider
{
    private const long MaximumFileBytes = 24 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private static readonly HashSet<string> ContextTags = ["reading", "revision", "submission"];
    private readonly string path;
    private readonly string previous;
    private readonly object sync = new();
    private readonly ActivityListener traces;
    private readonly MeterListener meters = new();
    private Timer? runtime;
    private StreamWriter? output;
    private bool writeFailed, disposed;

    internal ReadingJournalLog(string directory)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "reader.jsonl");
        previous = Path.Combine(directory, "reader.previous.jsonl");
        output = Open();
        traces = new()
        {
            ShouldListenTo = source => source.Name == "Numa.Story",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "http" && activity.GetTagItem("status") is null &&
                    activity.GetTagItem("error") is null && activity.GetTagItem("outcome") is null) return;
                Write(activity.OperationName, new
                {
                    ms = Math.Round(activity.Duration.TotalMilliseconds, 2),
                    tags = activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value)
                }, activity);
            }
        };
        ActivitySource.AddActivityListener(traces);
        meters.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Numa.Story") listener.EnableMeasurementEvents(instrument);
        };
        meters.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Metric(instrument, value, tags));
        meters.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Metric(instrument, value, tags));
        meters.Start();
    }

    private void Metric(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        // Per-model spans retain exact decimal billing amounts and token counts.
        // Keep the remaining metrics, including attempts that outlive a turn.
        if (instrument == StoryMetrics.ProviderCost || instrument == StoryMetrics.ProviderTokens) return;
        var fields = new Dictionary<string, object?>(tags.Length);
        foreach (var tag in tags)
            if (tag.Value is not null) fields[tag.Key] = tag.Value;
        Write("metric", new { name = instrument.Name, value = Math.Round(value, 3), tags = fields });
    }

    internal void Write<T>(string kind, T data, Activity? activity = null) =>
        WriteBatch(kind, [data], activity);

    internal bool WriteBatch<T>(string kind, IReadOnlyList<T> rows, Activity? activity = null)
    {
        activity ??= Activity.Current;
        var context = new Dictionary<string, object?>();
        for (var item = activity; item is not null; item = item.Parent)
            if (item.Source.Name == "Numa.Story")
                foreach (var tag in item.TagObjects)
                    if (ContextTags.Contains(tag.Key)) context.TryAdd(tag.Key, tag.Value);

        lock (sync)
        {
            if (disposed) return false;
            try
            {
                var journal = output ??= Open();
                if (journal.BaseStream.Length >= MaximumFileBytes)
                {
                    journal.Dispose();
                    output = null;
                    File.Move(path, previous, overwrite: true);
                    journal = output = Open();
                }
                foreach (var data in rows)
                {
                    journal.WriteLine(JsonSerializer.Serialize(new
                    {
                        schema = 1, utc = DateTimeOffset.UtcNow, pid = Environment.ProcessId, kind,
                        trace = activity?.TraceId.ToHexString(), span = activity?.SpanId.ToHexString(),
                        parent = activity?.ParentSpanId.ToHexString(), context, data
                    }, Json));
                }
                journal.Flush();
                writeFailed = false;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!writeFailed) Console.Error.WriteLine($"Numa reading diagnostics could not write to the local journal ({ex.GetType().Name}).");
                writeFailed = true;
                return false;
            }
        }
    }

    private StreamWriter Open() => new(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read));

    internal void HostReady()
    {
        Write("host-ready", new { });
        var interval = TimeSpan.FromMinutes(1);
        runtime = new Timer(_ =>
        {
            using var process = Process.GetCurrentProcess();
            Write("runtime", new
            {
                cpuMs = process.TotalProcessorTime.TotalMilliseconds,
                workingBytes = process.WorkingSet64,
                managedBytes = GC.GetTotalMemory(forceFullCollection: false),
                gcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds,
                queuedWork = ThreadPool.PendingWorkItemCount,
                workerThreads = ThreadPool.ThreadCount
            });
        }, null, interval, interval);
    }

    internal static object? Describe(Exception? exception) => exception is null ? null : new
    {
        type = exception.GetType().Name,
        cause = exception.InnerException?.GetType().Name,
        frames = new StackTrace(exception, fNeedFileInfo: false).GetFrames().Take(8).Select(frame =>
        {
            var method = frame.GetMethod();
            return method is null ? null : $"{method.DeclaringType?.FullName}.{method.Name}";
        }).ToArray()
    };

    public ILogger CreateLogger(string categoryName) => new Warnings(this, categoryName);

    private sealed class Warnings(ReadingJournalLog journal, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level is >= LogLevel.Warning and < LogLevel.None;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level)) journal.Write("server-log", new
            {
                category, level = level.ToString(), eventId = eventId.Id, eventName = eventId.Name, error = Describe(exception)
            });
        }
    }

    public void Dispose()
    {
        runtime?.Dispose();
        traces.Dispose();
        meters.Dispose();
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            output?.Dispose();
        }
    }
}
