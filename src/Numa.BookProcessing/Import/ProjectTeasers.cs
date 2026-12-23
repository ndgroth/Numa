using Numa.Web.Services;

namespace Numa.BookStudio;

public static class ProjectTeasers
{
    // Refresh promotional media without compiling a new reading or running any providers.
    public static async Task<TeaserSequence> AttachAsync(string project, PostgresReadingStore database,
        CancellationToken token)
    {
        using var files = BookProjectFiles.FromDirectory(project);
        var stage = Directory.CreateTempSubdirectory("numa-project-teasers-");
        try
        {
            var sequence = await new BookProjectImporter(files, stage.FullName).ImportTeasersOnlyAsync(token);
            await database.ImportProjectTeasersAsync(Path.Combine(stage.FullName, TeaserSequence.DirectoryName), sequence, token);
            return sequence;
        }
        finally { stage.Delete(recursive: true); }
    }
}
