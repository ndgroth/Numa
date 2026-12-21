using Numa.Core;

namespace Numa.BookStudio;

public sealed partial class StudioWorkspace
{
    private string SoundRoot(Guid project) => FileIn(project,"sound-files");
    private string? SoundFolder(StudioProject project) => project.SoundRevision is Guid revision
        ? Path.Combine(SoundRoot(project.Id),revision.ToString("N")) : null;
    public IReadOnlyList<string> SoundFiles(StudioProject project) => EditionSoundFiles.Names(SoundFolder(project));
    internal RecordingInventory Recordings(StudioProject project) => new(SoundFolder(project));

    internal string? RecordingPath(StudioProject project, string name) =>
        SoundFolder(project) is { } folder && StoryRecording.Parse(name) != null &&
        SoundFiles(project).Contains(name, StringComparer.Ordinal) ? Path.Combine(folder, name) : null;

    internal static void CheckSoundRevision(StudioProject project, Guid? expectedSounds, string? expectedBuild)
    {
        if (project.SoundRevision != expectedSounds || project.Build != expectedBuild)
            throw new InvalidOperationException("The project changed. Reload it before updating its sound files.");
    }

    public async Task UpdateSoundFilesAsync(Guid id, IReadOnlyList<IFormFile> uploads, IReadOnlyList<string> remove,
        Guid? expectedSounds, string? expectedBuild, CancellationToken token)
    {
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var project = Project(id);
            CheckSoundRevision(project, expectedSounds, expectedBuild);
            if (uploads.Count == 0 && remove.Count == 0)
                throw new InvalidDataException("Choose recordings to upload or remove.");
            IReadOnlyList<ArtworkPlacement>? artwork = null;
            if (project.Build is not null)
            {
                if (project.Review is not null)
                    PublicationReadiness.VerifyReviewedBuild(BuildPath(project), project);
                artwork = PlaytestReport(project)?.Artwork;
                if (project.HasApprovedArtwork && artwork is not { Count: > 0 })
                    throw new InvalidDataException("Rebuild the edition to recover its artwork review before changing recordings.");
                if (project.Draft is null && (project.Review is not null || artwork is not null))
                    throw new InvalidDataException("Restore the draft before refreshing the review for new recordings.");
            }
            var updated = await StageSoundsAsync(project,uploads,remove,token);
            var editions = FileIn(id,"editions");
            Guid? build = null;
            string? stagedFoley = null;
            try
            {
                if (project.Build is not null)
                {
                    build = Guid.NewGuid();
                    updated = updated with { Build = build.Value.ToString("N"), Published = null, Review = null };
                    if (project.Published == project.Build)
                    {
                        var version = Version.Parse(project.Edition);
                        updated = updated with { Edition = NextEdition(version) };
                    }
                    var target = BuildPath(updated);
                    EditionSoundFiles.CopyPackage(BuildPath(project),target,token);
                    await EditionSoundFiles.WriteAsync(target,SoundFolder(updated),token,updated.Edition);
                    var (edition, package) = LoadBuild(target, updated);
                    if (project.Draft is not null)
                    {
                        var draft = Draft(project);
                        var source = StudioSections.Select(Source(id),project.Sections);
                        var register = draft.IncludesCompleteSource ? FullBookCompiler.ReadCastIdentities(Folder(id),source) : null;
                        // Only the recordings changed. The playtest cannot infer omitted or ambiguous pictures
                        // from the compiled scenes, so retain every placement finding from the original build.
                        var report = (await EditionPlaytest.RunAsync(package,draft,token,source,register))
                            with { Artwork = artwork };
                        updated = SaveReviewedBuild(updated, report, edition);
                    }
                    stagedFoley = await CarryRecordingBuildFoleyAsync(project, updated, edition, token);
                }
                token.ThrowIfCancellationRequested();
                Save(FileIn(id,"project.json"),updated);
            }
            catch
            {
                if (stagedFoley is not null) File.Delete(stagedFoley);
                if (updated.SoundRevision is Guid revision)
                    EditionSoundFiles.DeleteStagingDirectory(SoundFolder(updated)!,SoundRoot(id),revision);
                if (build is Guid revisionBuild)
                    EditionSoundFiles.DeleteStagingDirectory(BuildPath(updated),editions,revisionBuild);
                throw;
            }
        }
        finally { gate.Release(); }
    }

    internal static string NextEdition(Version version) => version.Revision < 0
        ? new Version(version.Major, version.Minor, checked(Math.Max(version.Build, 0) + 1)).ToString()
        : new Version(version.Major, version.Minor, version.Build, checked(version.Revision + 1)).ToString();

    private async Task<StudioProject> StageSoundsAsync(StudioProject project, IReadOnlyList<IFormFile> uploads,
        IReadOnlyList<string> remove, CancellationToken token)
    {
        var plan = Recordings(project).Plan(uploads.Select(file => (file.FileName, file.Length)).ToArray(), remove);
        var prior = SoundFolder(project);
        if (plan.Incoming.Count + plan.Retained.Count == 0) return project with { SoundRevision = null };

        var revision = Guid.NewGuid();
        var updated = project with { SoundRevision = revision };
        var folder = Directory.CreateDirectory(SoundFolder(updated)!).FullName;
        try
        {
            foreach (var recording in plan.Retained)
            {
                token.ThrowIfCancellationRequested();
                File.Copy(Path.Combine(prior!,recording.Name),Path.Combine(folder,recording.Name));
            }
            foreach (var (index,recording) in plan.Incoming.Index())
            {
                var name = recording.Name;
                await using var target = File.Create(Path.Combine(folder,name));
                await uploads[index].CopyToAsync(target,token);
                target.Position = 0;
                if (!StoryRecording.IsAudio(target,name))
                    throw new InvalidDataException($"The file {name} does not contain the expected MP3 or WAV audio.");
            }
            return updated;
        }
        catch
        {
            EditionSoundFiles.DeleteStagingDirectory(folder,SoundRoot(project.Id),revision);
            throw;
        }
    }
}
