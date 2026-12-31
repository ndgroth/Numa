using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Numa.Web.Services;

public static class NumaLocalConnection
{
    public const string HomeEnvironmentName = "Home";

    public static string SolutionRoot(string start) => FindSolutionRoot(start) ??
        throw new IOException("Could not locate Numa.slnx.");

    public static string? FindSolutionRoot(string start)
    {
        foreach (var path in new[] { start, AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var dir = new DirectoryInfo(Path.GetFullPath(path)); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "Numa.slnx"))) return dir.FullName;
        return null;
    }

    public static string Resolve(IConfiguration config, string start)
    {
        if (!string.IsNullOrWhiteSpace(config["Numa:Database:ConnectionString"])) return config["Numa:Database:ConnectionString"]!;
        var root = SolutionRoot(start);
        var marker = Path.Combine(root, "local", "postgres-owner.json");
        if (!File.Exists(marker)) throw new IOException("Start the local Numa database with scripts/Start-Local.ps1 -DatabaseOnly.");
        using var owner = JsonDocument.Parse(File.ReadAllText(marker));
        if (!owner.RootElement.TryGetProperty("project", out var project) || !string.Equals(
                Path.GetFullPath(project.GetString() ?? ""), root, StringComparison.OrdinalIgnoreCase) ||
            !owner.RootElement.TryGetProperty("port", out var portValue) || !portValue.TryGetInt32(out var port) || port is < 1024 or > 65535)
            throw new InvalidOperationException("The local Numa database ownership marker is invalid.");
        var password = File.ReadAllText(Path.Combine(root, "local", "credentials", "pg-app.txt")).Trim();
        if (password.Length != 64 || !password.All(Uri.IsHexDigit)) throw new InvalidOperationException("Invalid local Numa database credential.");
        return new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = port, Database = "numa_reader_dev",
            Username = "numa_reader_app", Password = password, SslMode = SslMode.Disable }.ConnectionString;
    }
}
