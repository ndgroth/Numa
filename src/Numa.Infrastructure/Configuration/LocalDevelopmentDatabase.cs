using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Numa.Web.Services;

public enum LocalDatabaseStage { Connect, Access, Memory }

public static class LocalDevelopmentDatabase
{
    public static async Task ConfigureAsync(IConfiguration configuration, IHostEnvironment environment,
        CancellationToken cancellationToken = default, Action<LocalDatabaseStage>? onStage = null)
    {
        if (!environment.IsDevelopment() || !OperatingSystem.IsWindows() ||
            !string.IsNullOrWhiteSpace(configuration["Numa:Database:ConnectionString"]))
            return;

        var root = FindRoot(environment.ContentRootPath);
        if (root is null) return;
        var launcher = Path.Combine(root, "scripts", "Start-Local.ps1");
        if (!File.Exists(launcher)) return;

        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = onStage is not null,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        // Let Windows PowerShell construct its own module path when launched from PowerShell 7 or an IDE.
        start.Environment.Remove("PSModulePath");
        foreach (var argument in new[] { "-NoProfile", "-File", launcher, "-DatabaseOnly" })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the local Numa database launcher.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            if (onStage is not null)
            {
                // Forward only the known stage identifiers, never script output or connection details.
                while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
                    switch (line)
                    {
                        case "numa:connect": onStage(LocalDatabaseStage.Connect); break;
                        case "numa:access": onStage(LocalDatabaseStage.Access); break;
                        case "numa:memory": onStage(LocalDatabaseStage.Memory); break;
                    }
            }
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The local Numa database did not start within 60 seconds. Run scripts/Start-Local.ps1 -DatabaseOnly for details.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException("The local Numa database could not be started. Run scripts/Start-Local.ps1 -DatabaseOnly for details.");

        configuration["Numa:Database:ConnectionString"] = NumaLocalConnection.Resolve(configuration,root);
    }

    private static string? FindRoot(string path)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(path)); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Numa.slnx")))
                return directory.FullName;
        return null;
    }
}
