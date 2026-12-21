using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

// Published books live in PostgreSQL. These paths are for authoring workspaces,
// offline tools, and optional local services.
public static class NumaDataPaths
{
    public static string Root(string start, IConfiguration? configuration = null)
    {
        var solution = NumaLocalConnection.FindSolutionRoot(start);
        var configured = configuration?["Numa:Data:Path"] ?? Environment.GetEnvironmentVariable("Numa__Data__Path");
        if (!string.IsNullOrWhiteSpace(configured))
            return External(configured, solution);
        if (solution is not null)
            return Path.Combine(Path.GetDirectoryName(solution)!, "NumaData");
        var applicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(applicationData))
            throw new InvalidOperationException("Configure Numa:Data:Path outside the application directory.");
        return Path.Combine(applicationData, "Numa");
    }

    public static string Local(string start, string area, IConfiguration? configuration = null) =>
        Path.Combine(Root(start, configuration), "local", area);

    public static string Workspace(string start, string area, string? configured, IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configured) ? Local(start, area, configuration) :
            External(configured, NumaLocalConnection.FindSolutionRoot(start));

    private static string External(string path, string? solution)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, solution ?? Environment.CurrentDirectory));
        if (solution is null) return full;
        var relative = Path.GetRelativePath(solution, full);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Book workspaces must be outside the Numa source tree.");
        return full;
    }
}
