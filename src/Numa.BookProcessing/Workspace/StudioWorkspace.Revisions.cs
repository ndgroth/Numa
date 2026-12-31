using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed record SourceRevision(int Version, Guid Project, string Edition, IReadOnlyList<int> ChangedChapters,
    IReadOnlyList<int> AddedChapters, IReadOnlyList<int> RemovedChapters, IReadOnlyList<int> WorldChapters,
    IReadOnlyList<string> Profiles, IReadOnlyList<string> Portraits, IReadOnlyList<int> ReviewChapters,
    IReadOnlyList<string> References);

public sealed partial class StudioWorkspace
{
    private const string RevisionFile = "source-revision.json";
    private const string WordingFile = "revision-wording.json";
    private sealed record RevisionWording(int Version, string SourceSha256, List<EncounterWording> Edits);
    private sealed record RevisionBase(StudioProject Project, ImportedBook Source, StudioDraft? Draft);

    internal SourceRevision? Revision(Guid id) => File.Exists(FileIn(id, RevisionFile))
        ? Read<SourceRevision>(FileIn(id, RevisionFile)) : null;

    private async Task<RevisionBase> ReadRevisionBaseAsync(Guid id, string expected, CancellationToken token)
    {
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var project = Project(id);
            if (project.Id != id || (project.Draft ?? "source") != expected)
                throw new InvalidDataException("The earlier Studio project changed. Select its current version and retry.");
            await RetainAnalysisAsync(project, token);
            return new(project, Source(id), project.Draft is null ? null : Draft(project));
        }
        finally { gate.Release(); }
    }

    private string SharedAnalysis(Guid id) => Path.Combine(root, "revision-analysis", id.ToString("N"));

    private string AnalysisCache(StudioProject project, string name)
    {
        var shared = SharedAnalysis(project.RevisionCache ?? project.Id);
        return File.Exists(Path.Combine(shared, "ready")) ? Path.Combine(shared, name) : FileIn(project.Id, name);
    }

    private async Task RetainAnalysisAsync(StudioProject project, CancellationToken token)
    {
        var shared = SharedAnalysis(project.RevisionCache ?? project.Id);
        var ready = Path.Combine(shared, "ready");
        if (File.Exists(ready)) return;
        Directory.CreateDirectory(shared);
        foreach (var name in new[] { "cast-pass", "cast-cache", "voice-cache", "thread-cache", "setting-cache", "role-cache",
                     "ambition-cache", "initiative-cache",
                     "world-cache", "social-cache", "reunion-cache", "transfer-cache", "world-continuity-cache", "paired-cache",
                     "section-cache", "section-review-cache", "sound-cache", "dialogue-cache", "media-cache" })
        {
            var source = FileIn(project.Id, name);
            if (!Directory.Exists(source)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(source, "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) && name != "media-cache") continue;
                var target = Path.Combine(shared, name, Path.GetRelativePath(source, path));
                var staging = target + "." + Guid.NewGuid().ToString("N") + ".copy";
                try
                {
                    await CopyInputAsync(path, staging, token);
                    File.Move(staging, target, overwrite: true);
                }
                finally { if (File.Exists(staging)) File.Delete(staging); }
            }
        }
        await File.WriteAllTextAsync(ready, "1", token);
    }

    private async Task ReplaceRevisionAsync(StudioProject previous, StudioProject project, CancellationToken token)
    {
        var gate = Gate(previous.Id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(previous.Id);
            if (Project(previous.Id) != previous)
                throw new InvalidOperationException("The active Studio project changed during import. Reload and retry.");
            var old = new DirectoryInfo(Folder(previous.Id));
            var retired = Directory.CreateDirectory(Path.Combine(SharedAnalysis(project.RevisionCache!.Value), "superseded"));
            var target = Path.GetFullPath(Path.Combine(retired.FullName, previous.Id.ToString("N")));
            if (old.Parent?.FullName != root || Path.GetDirectoryName(target) != retired.FullName ||
                new[] { old, old.Parent, retired, retired.Parent!, retired.Parent!.Parent! }
                    .Any(directory => directory.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                throw new IOException("A Studio project or analysis directory cannot be a link.");
            Save(FileIn(project.Id, "project.json"), project);
            // Removing the root from the workspace makes the replacement visible in one step.
            // If Windows holds a file open, the retired directory stays outside the active workspace.
            old.MoveTo(target);
            progress.TryRemove(previous.Id, out _);
            try { EditionSoundFiles.DeleteStagingDirectory(target, retired.FullName, previous.Id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                services.GetService<Microsoft.Extensions.Logging.ILogger<StudioWorkspace>>()?.LogWarning(ex,
                    "Could not remove retired Studio project {Project}", previous.Id);
            }
        }
        finally { gate.Release(); }
    }
    private static string? AnalysisBaselineHash(StudioProject project) => project.RevisionCacheSourceHash;

    private List<EncounterWording> ReadWording(StudioProject project, ImportedBook source)
    {
        var path = FileIn(project.Id, WordingFile);
        if (project.RevisionCache == null || !File.Exists(path)) return [];
        var receipt = Read<RevisionWording>(path);
        return receipt.Version == 1 && receipt.SourceSha256 == source.Sha256 ? receipt.Edits : [];
    }

    internal StudioDraft CreateCompleteDraft(StudioProject project, ImportedBook source, StudioRequest request,
        ManuscriptCast? cast = null, CancellationToken token = default) =>
        CreateCompleteDraft(project,source,request,cast,token,out _);

    private StudioDraft CreateCompleteDraft(StudioProject project,ImportedBook source,StudioRequest request,
        ManuscriptCast? cast,CancellationToken token,out bool automatic)
    {
        var reference = personal || project.PreviousCastCount > 0 || project.RevisionCache != null ? null : FindReviewedMaterial(project);
        var register=FullBookCompiler.ReadCastIdentities(Folder(project.Id),source);
        automatic=reference==null && project.RevisionCache==null &&
            register is { Characters.Count:0,IgnoredNames.Count:0,Encounters.Count:0 };
        var draft = FullBookCompiler.CreateDraft(source, request, reference, token,register,cast);
        if (ReadWording(project, source) is { Count: > 0 } edits)
            FullBookCompiler.RestoreRevisionWording(source, draft, edits);
        return draft;
    }

    private async Task<(StudioProject Project, ImportedBook Source)> PrepareRevisionAsync(StudioProject project, ImportedBook source,
        RevisionBase baseline, bool bundle, CancellationToken token)
    {
        var previous = baseline.Project;
        project = project with { RevisionCache = previous.RevisionCache ?? previous.Id,
            InheritedAuthorPolicy = baseline.Draft?.AuthorPolicy ?? previous.InheritedAuthorPolicy,
            RevisionCacheSourceHash = previous.RevisionCacheSourceHash ?? baseline.Source.Sha256,
            BookId = previous.BookId, Edition = NextEdition(Version.Parse(previous.Edition)), Title = previous.Title,
            Author = previous.Author, Period = previous.Period, Viewpoints = previous.Viewpoints,
            KeyScenesOnly = previous.KeyScenesOnly, ThemeSelection=previous.ThemeSelection };
        if (!bundle)
        {
            await TeaserSequence.CopyAsync(Folder(previous.Id), Folder(project.Id), project.BookId, token);
            if (previous.CastDigest is { } previousCast)
            {
                var beforePath = FileIn(previous.Id, PersonalUploadInput.CastPackage);
                var newPath = FileIn(project.Id, PersonalUploadInput.CastPackage);
                if (project.CastDigest is { } newCast)
                    project = project with { CastDigest = await CastPackage.UpdateAsync(beforePath, previousCast, newPath, newCast, token) };
                else
                {
                    await CopyInputAsync(beforePath, newPath, token);
                    var report = FileIn(previous.Id, CastRelationshipReport.FileName);
                    if (File.Exists(report))
                        await CopyInputAsync(report, FileIn(project.Id, CastRelationshipReport.FileName), token);
                    project = project with { CastDigest = previousCast };
                }
            }
            if (!project.HasApprovedArtwork && previous.HasApprovedArtwork)
            {
                await CopyInputAsync(FileIn(previous.Id, ApprovedArtwork.InputName), FileIn(project.Id, ApprovedArtwork.InputName), token);
                // The old workspace is retired when this revision becomes active.
                // Keep the passage evidence with its matching artwork and text.
                var evidence = FileIn(previous.Id, IllustratedSource.FileName);
                if (source.Sha256 == baseline.Source.Sha256 && File.Exists(evidence))
                    await CopyInputAsync(evidence, FileIn(project.Id, IllustratedSource.FileName), token);
                project = project with { HasApprovedArtwork = true };
            }
            if (project.SoundRevision is null && SoundFolder(previous) is { } sounds)
            {
                project = project with { SoundRevision = Guid.NewGuid() };
                foreach (var name in EditionSoundFiles.Names(sounds))
                    await CopyInputAsync(Path.Combine(sounds, name), Path.Combine(SoundFolder(project)!, name), token);
            }
        }

        var oldChapters = baseline.Source.Chapters.ToDictionary(c => c.Number);
        var newChapters = source.Chapters.ToDictionary(c => c.Number);
        var added = newChapters.Keys.Except(oldChapters.Keys).Order().ToArray();
        var removed = oldChapters.Keys.Except(newChapters.Keys).Order().ToArray();
        var changed = newChapters.Values.Where(ch => oldChapters.TryGetValue(ch.Number, out var old) &&
            (old.Title != ch.Title || !old.Paragraphs.Select(p => p.Text).SequenceEqual(ch.Paragraphs.Select(p => p.Text))))
            .Select(ch => ch.Number).Order().ToArray();
        var newText = changed.Concat(added).ToHashSet();
        var stableIds = newChapters.Keys.Where(ch => !newText.Contains(ch)).SelectMany(ch => oldChapters[ch].Paragraphs)
            .Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        source = source with { Chapters = source.Chapters.Select(ch => ch with
        {
            Paragraphs = ch.Paragraphs.Select((paragraph, index) => paragraph with
            {
                Id = !newText.Contains(ch.Number) ? oldChapters[ch.Number].Paragraphs[index].Id :
                    stableIds.Add(paragraph.Id) ? paragraph.Id : $"revision-{project.Id:N}-{ch.Number}-{index + 1}"
            }).ToArray()
        }).ToArray() };
        var world = newChapters.Keys.Where(ch => baseline.Source.WorldFingerprints?.GetValueOrDefault(ch) !=
                source.WorldFingerprints?.GetValueOrDefault(ch) || !(baseline.Source.WorldHints?.GetValueOrDefault(ch) ?? [])
                .SequenceEqual(source.WorldHints?.GetValueOrDefault(ch) ?? []))
            .Order().ToArray();
        var before = await ProfilesAsync(previous, token);
        var after = await ProfilesAsync(project, token);
        var identities = before.Keys.Union(after.Keys).ToArray();
        var profiles = identities.Where(id => before.GetValueOrDefault(id)?.Digest != after.GetValueOrDefault(id)?.Digest).ToArray();
        var portraits = identities.Where(id => before.GetValueOrDefault(id)?.PortraitDigest != after.GetValueOrDefault(id)?.PortraitDigest).ToArray();
        string[] NamesOf(IEnumerable<string> ids) => ids.Select(id => (after.GetValueOrDefault(id) ?? before[id]).Name)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();

        var revisions = profiles.SelectMany(id => new[] { before.GetValueOrDefault(id), after.GetValueOrDefault(id) })
            .OfType<CastPackage.RevisionProfile>().ToArray();
        var affectedProfiles = revisions.SelectMany(person => person.Names).Select(StudioSource.Key)
            .Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var review = changed.Concat(added).Concat(world).ToHashSet();
        review.UnionWith(revisions.SelectMany(person => person.CitedChapters));
        if (affectedProfiles.Count > 0)
        {
            var terms = string.Join('|', affectedProfiles.OrderByDescending(name => name.Length).Select(Regex.Escape));
            var matcher = new Regex($@"(?:^| )({terms})(?: |$)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            foreach (var chapter in source.Chapters)
            {
                token.ThrowIfCancellationRequested();
                if (chapter.Paragraphs.Any(p => matcher.IsMatch(StudioSource.Key(p.Text)))) review.Add(chapter.Number);
            }
        }
        if (baseline.Draft is { } draft)
        {
            var cast = draft.Cast.Where(p => p.Aliases.Prepend(p.Name).Any(name => affectedProfiles.Contains(StudioSource.Key(name))))
                .Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var scene in draft.Scenes)
                if (cast.Contains(scene.Viewpoint) || scene.Present.Any(cast.Contains) || scene.Participants.Any(p => cast.Contains(p.PersonId)))
                    review.Add(scene.Chapter);

            // Recheck both ends of a cited thread or an authored callback when one end changed.
            var dirty = review.Concat(removed).ToHashSet();
            foreach (var thread in draft.Threads.Where(t => t.Beats.Any(b => dirty.Contains(b.Chapter))))
                review.UnionWith(thread.Beats.Select(b => b.Chapter));
            foreach (var scene in draft.Scenes)
            foreach (var target in scene.Choices.Select(choice => choice.CallbackTarget?.Order / 100).OfType<int>())
                if (dirty.Contains(scene.Chapter) || dirty.Contains(target))
                {
                    review.Add(scene.Chapter);
                    review.Add(target);
                }
        }
        review.IntersectWith(newChapters.Keys);
        // Only a completed draft has passed the compiler's citation checks. Keep
        // its edits private when the previous workspace is retired. A pending
        // profile-only revision can carry the same receipt through another edit.
        var edits = previous.Build != null && baseline.Draft is { IncludesCompleteSource: true } built
            ? FullBookCompiler.EditedEncounters(built, baseline.Source, token)
            : baseline.Draft == null && source.Sha256 == baseline.Source.Sha256 ? ReadWording(previous, source) : [];
        if (edits.Count > 0) Save(FileIn(project.Id, WordingFile), new RevisionWording(1, source.Sha256, edits));
        var keys = (baseline.Source.RevisionReviewKeys ?? new Dictionary<int, string>())
            .Where(pair => newChapters.ContainsKey(pair.Key)).ToDictionary();
        foreach (var chapter in review)
            keys[chapter] = ManuscriptCast.Hash(new { project.Id, chapter });
        var references = bundle ? ChangedReferences(ProjectImport(previous.Id), ProjectImport(project.Id)) : [];
        Save(FileIn(project.Id, RevisionFile), new SourceRevision(1, previous.Id, previous.Edition, changed, added, removed,
            world, NamesOf(profiles), NamesOf(portraits), review.Order().ToArray(), references));
        return (project, source with { RevisionReviewKeys = keys.Count == 0 ? null : keys });
    }

    private async Task<IReadOnlyDictionary<string, CastPackage.RevisionProfile>> ProfilesAsync(StudioProject project, CancellationToken token) =>
        project.CastDigest is { } digest
            ? (await CastPackage.LoadAsync(FileIn(project.Id, PersonalUploadInput.CastPackage), digest, token)).RevisionProfiles()
            : new Dictionary<string, CastPackage.RevisionProfile>();

    private static string[] ChangedReferences(BookProjectReceipt? previous, BookProjectReceipt? current)
    {
        var before = (previous?.References ?? []).ToDictionary(r => r.Path, r => r.Sha256, StringComparer.OrdinalIgnoreCase);
        var after = (current?.References ?? []).ToDictionary(r => r.Path, r => r.Sha256, StringComparer.OrdinalIgnoreCase);
        return before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(path => before.GetValueOrDefault(path) != after.GetValueOrDefault(path)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static async Task CopyInputAsync(string source, string target, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await using var input = File.OpenRead(source);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        await input.CopyToAsync(output, token);
    }
}
