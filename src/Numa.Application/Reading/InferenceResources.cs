using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Numa.Web.Services;

public sealed record ResourceSample(DateTimeOffset MeasuredAt, double? CpuPercent, long? RamAvailableBytes,
    long? RamTotalBytes, int? VramFreeMiB, int? VramTotalMiB)
{
    public bool ProcessCpu { get; init; }
    public int? GpuPercent { get; init; }
}

// One host-wide observation regardless of the number of readers. No polling
// while idle, no foreground I/O, and no captured reading or credit authority.
public sealed class InferenceResources : IAsyncDisposable
{
    private readonly Lock gate = new();
    private readonly CancellationTokenSource stop = new();
    private readonly TimeProvider clock;
    private readonly Func<CancellationToken,Task<ResourceSample>> measure;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private ResourceSample latest = new(default,null,null,null,null,null);
    private Task worker = Task.CompletedTask;
    private long? started;
    private bool disposed;

    public InferenceResources(bool allowNvidia = false, TimeProvider? timeProvider = null)
    {
        clock = timeProvider ?? TimeProvider.System;
        measure = token => MeasureAsync(allowNvidia,token);
    }

    internal InferenceResources(TimeProvider clock, Func<CancellationToken,Task<ResourceSample>> measure)
    {
        this.clock = clock;
        this.measure = measure;
    }

    internal ResourceSample Current
    {
        get
        {
            lock (gate)
            {
                if (!disposed && worker.IsCompleted &&
                    (started == null || clock.GetElapsedTime(started.Value) >= Interval))
                {
                    started = clock.GetTimestamp();
                    using (ExecutionContext.SuppressFlow()) worker = Task.Run(RefreshAsync);
                }
                return latest;
            }
        }
    }

    internal Task WhenIdleAsync()
    {
        lock (gate) return worker;
    }

    private async Task RefreshAsync()
    {
        try
        {
            var sample = await measure(stop.Token).ConfigureAwait(false);
            lock (gate) if (!disposed) latest = sample;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Optional instrumentation is never a reason to block a reading.
            // Leave the timestamp untouched so stale data stays identifiable.
        }
    }

    private async Task<ResourceSample> MeasureAsync(bool allowNvidia, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.GetCurrentProcess();
        var first = CpuTimes();
        var processStart = process.TotalProcessorTime;
        var start = Stopwatch.GetTimestamp();
        await Task.Delay(TimeSpan.FromMilliseconds(250),token).ConfigureAwait(false);
        var elapsed = Stopwatch.GetElapsedTime(start);
        process.Refresh();
        double? machine = first is { } before && CpuTimes() is { } after
            ? MachinePercent(after.Idle-before.Idle,after.Kernel-before.Kernel,after.User-before.User) : null;
        double? cpu = machine;
        if (cpu == null && elapsed.Ticks > 0)
            cpu = Math.Clamp(100d*(process.TotalProcessorTime-processStart).Ticks /
                elapsed.Ticks / Environment.ProcessorCount,0,100);
        long? total = null, available = null;
        var memory = new MemoryStatus { Size=64 };
        if (OperatingSystem.IsWindows() && GlobalMemoryStatusEx(ref memory) && memory.Total > 0 &&
            memory.Available >= 0 && memory.Available <= memory.Total)
            (available,total) = (memory.Available,memory.Total);
        var gpu = allowNvidia && OperatingSystem.IsWindows() ? await VideoMemoryAsync(token).ConfigureAwait(false) : null;
        return new(clock.GetUtcNow(),cpu,available,total,gpu?.Free,gpu?.Total) { ProcessCpu=machine == null,GpuPercent=gpu?.Utilization };
    }

    // Kernel time on Windows already includes idle time.
    internal static double? MachinePercent(long idle,long kernel,long user)
    {
        double total = (double)kernel+user;
        return idle >= 0 && kernel >= idle && user >= 0 && total > 0 ? 100*(total-idle)/total : null;
    }

    private static (long Idle,long Kernel,long User)? CpuTimes() =>
        OperatingSystem.IsWindows() && GetSystemTimes(out var idle,out var kernel,out var user)
            ? (idle,kernel,user) : null;

    [DllImport("kernel32.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetSystemTimes(out long idle,out long kernel,out long user);

    [StructLayout(LayoutKind.Explicit,Size=64)]
    private struct MemoryStatus
    {
        [FieldOffset(0)] internal uint Size;
        [FieldOffset(8)] internal long Total;
        [FieldOffset(16)] internal long Available;
    }

    [DllImport("kernel32.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    // One device only. Adding free memory across cards would overstate what
    // can fit on the first adapter. Unsupported output leaves both values absent.
    internal static (int Free,int Total)? ParseVideoMemory(string text)
    {
        if (text.Length > 96 || text.Trim().Split(',') is not [var free,var total] ||
            !int.TryParse(free.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var a) ||
            !int.TryParse(total.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var b) ||
            b <= 0 || a > b) return null;
        return (a,b);
    }

    internal static (int Free,int Total,int? Utilization)? ParseGpu(string text)
    {
        if (text.Length>96 || text.Trim().Split(',') is not [var free,var total,var gpu] ||
            ParseVideoMemory(free+","+total) is not {} memory) return null;
        return (memory.Free,memory.Total,int.TryParse(gpu.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,
            out int percent) && percent is >=0 and <=100 ? percent : null);
    }

    private static async Task<(int Free,int Total,int? Utilization)?> VideoMemoryAsync(CancellationToken token)
    {
        try
        {
            var system = Environment.SystemDirectory;
            if (!Path.IsPathFullyQualified(system) ||
                !Path.GetFileName(system).Equals("System32",StringComparison.OrdinalIgnoreCase)) return null;
            var file = new FileInfo(Path.Combine(system,"nvidia-smi.exe"));
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                file.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var start = new ProcessStartInfo(file.FullName)
            {
                UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden,
                WorkingDirectory=system, RedirectStandardOutput=true, RedirectStandardError=true,
                ArgumentList={ "--id=0","--query-gpu=memory.free,memory.total,utilization.gpu","--format=csv,noheader,nounits" }
            };
            start.Environment.Clear();
            start.Environment["SystemRoot"] = Path.GetDirectoryName(system);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            token.ThrowIfCancellationRequested();
            using var query = Process.Start(start);
            if (query == null) return null;
            try
            {
                // The expected result is a single short line. Oversized or
                // stalled output cannot allocate an unbounded response.
                await query.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                if (query.ExitCode != 0) return null;
                var buffer = new char[97];
                int count = await query.StandardOutput.ReadBlockAsync(buffer.AsMemory(),timeout.Token).ConfigureAwait(false);
                return ParseGpu(new string(buffer,0,count));
            }
            finally
            {
                if (!query.HasExited) query.Kill();
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        Task remaining;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            remaining = worker;
        }
        await stop.CancelAsync().ConfigureAwait(false);
        await remaining.ConfigureAwait(false);
        stop.Dispose();
    }
}
