using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record StudioProject(Guid Id, string Title, string Author, string BookId, string Edition, string Period,
    string Viewpoints, string Pdf, int Pages, int Chapters, int Paragraphs, DateTimeOffset Created,
    string? Draft = null, string? Build = null, string? Published = null, string Sections = "", bool KeyScenesOnly = false, bool Illustrated = false)
{
    public string? PreparedFor { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ThemeSelection { get; init; }
    [JsonIgnore]
    public string[] ThemeDisciplines => ThemeSelection?.Split(',',StringSplitOptions.RemoveEmptyEntries) ?? [];
    public bool? PendingCompleteBook { get; init; }
    public int PreviousCastCount { get; init; }
    public string? CastDigest { get; init; }
    public bool HasApprovedArtwork { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BuildReview? Review { get; init; }
    // Personal upload recovery restores project.json together with the original and extracted text.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CastSeed? UploadCast { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SoundRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? RevisionCache { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RevisionCacheSourceHash { get; init; }
    // A replacement manuscript may outlive its previous project before
    // its first draft has been compiled.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Numa.Core.AuthorPolicy? InheritedAuthorPolicy { get; init; }
}
public sealed record StudioStatus(string Stage, string Detail, int Completed = 0, int Total = 0, bool Busy = false, bool ResumeUpload = false);

public sealed partial class StudioWorkspace
{
    public const int MaximumPublicTextBytes = ManuscriptImporter.MaximumTextBytes;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false };
    private readonly string root;
    private readonly string cityGazetteerPath;
    private readonly bool personal;
    private readonly string? benchmarkBook;
    private readonly string analysisDepth;
    private readonly IServiceProvider services;
    private readonly CancellationToken stopping;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> gates = new();
    private sealed class GenerationJob(CancellationTokenSource stop)
    {
        internal CancellationTokenSource Stop { get; } = stop;
        internal Task Completion { get; set; } = Task.CompletedTask;
        internal bool DeleteRequested { get; set; }
    }

    private readonly ConcurrentDictionary<Guid, GenerationJob> jobs = new();
    private readonly ConcurrentDictionary<Guid, StudioStatus> progress = new();
    private readonly SemaphoreSlim modelSlot = new(1, 1);
    public StudioWorkspace(IConfiguration config, IServiceProvider services, IHostApplicationLifetime lifetime)
        : this(config, services, lifetime, personal: false) { }

    internal StudioWorkspace(IConfiguration config, IServiceProvider services, IHostApplicationLifetime lifetime, bool personal)
    {
        this.personal = personal;
        benchmarkBook=BenchmarkReview.ReferenceId(config);
        analysisDepth=WholeBookHierarchy.Normalize(config[personal ? "Numa:Uploads:AnalysisDepth" : "Numa:Studio:AnalysisDepth"]);
        var configured = config[personal ? "Numa:Uploads:Path" : "Numa:Studio:Path"];
        root = NumaDataPaths.Workspace(AppContext.BaseDirectory, personal ? "personal-uploads" : "book-studio", configured, config);
        cityGazetteerPath = Path.Combine(NumaDataPaths.Root(AppContext.BaseDirectory, config), "geography", "cities15000.zip");
        var other = config[personal ? "Numa:Studio:Path" : "Numa:Uploads:Path"];
        if (string.Equals(root, NumaDataPaths.Workspace(AppContext.BaseDirectory, personal ? "book-studio" : "personal-uploads", other, config),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException("Personal uploads and the editorial workspace require separate directories.");
        this.services = services;
        stopping = lifetime.ApplicationStopping;
    }
    private IStoryProvider Writer(IServiceScope scope) => personal
        ? scope.ServiceProvider.GetRequiredKeyedService<IStoryProvider>(BookProcessingServices.AnalysisClient)
        : scope.ServiceProvider.GetRequiredService<IStoryProvider>();
    internal static IStoryProvider PreparationWriter(IStoryProvider writer) =>
        writer is OpenRouterClient router ? router.ForManuscriptPreparation() : writer;
    // Studio routes take a GUID and resolve an editorial folder. Distinct leaf names
    // keep the private project out of those routes even under an aliased root path.
    private string ProjectPrefix => personal ? "private-" : "";
    public string Folder(Guid id) => Path.Combine(root, $"{ProjectPrefix}{id:N}");
    private bool ProjectId(string folder, out Guid id)
    {
        var name = Path.GetFileName(folder);
        id = default;
        return name.StartsWith(ProjectPrefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(name.AsSpan(ProjectPrefix.Length), "N", out id);
    }
    public string BuildPath(StudioProject project) => Path.Combine(Folder(project.Id), "editions", project.Build ?? throw new InvalidOperationException("Compile the draft first."));
    public EditionPlaytestReport? PlaytestReport(StudioProject project)
    {
        if (project.Build is null) return null;
        var path = Path.Combine(BuildPath(project), "authoring", EditionPlaytest.FileName);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        if (project.Review is { } review &&
            (review.Build != project.Build || PublicationReadiness.HashReport(stream) != review.ReportHash))
            throw new InvalidDataException("This playtest has changed since review. Rebuild the saved draft.");
        return JsonSerializer.Deserialize<EditionPlaytestReport>(stream, Json)
            ?? throw new InvalidDataException("The saved playtest is empty.");
    }

    private static (PublishedBook Edition, Numa.Core.StoryPackage Package) LoadBuild(string directory, StudioProject project)
    {
        var result = BookCatalog.LoadEditionFolder(directory);
        if (result.Edition.Book.Id != project.BookId || result.Edition.Book.Edition != project.Edition)
            throw new InvalidDataException("This build belongs to a different book or edition.");
        return result;
    }

    private StudioProject SaveReviewedBuild(StudioProject project, EditionPlaytestReport report, PublishedBook? edition)
    {
        var folder = BuildPath(project);
        var path = Path.Combine(folder, "authoring", EditionPlaytest.FileName);
        Save(path, report);
        if (personal) return project;
        ArgumentNullException.ThrowIfNull(edition);
        using var stream = File.OpenRead(path);
        return project with
        {
            Review = new(project.Build!, edition.PublicationFingerprint(), PublicationReadiness.HashReport(stream))
        };
    }
    private string FileIn(Guid id, string name) => Path.Combine(Folder(id), name);
    private SemaphoreSlim Gate(Guid id) => gates.GetOrAdd(id, _ => new(1, 1));
    public StudioProject Project(Guid id) => Read<StudioProject>(FileIn(id, "project.json"));
    public ImportedBook Source(Guid id) => Read<ImportedBook>(FileIn(id, "source.json"));
    internal BookProjectReceipt? ProjectImport(Guid id) => File.Exists(FileIn(id, BookProjectImporter.ReceiptName))
        ? Read<BookProjectReceipt>(FileIn(id, BookProjectImporter.ReceiptName)) : null;
    public string DraftPath(StudioProject project) => FileIn(project.Id, $"draft-{project.Draft ?? throw new InvalidOperationException("Generate a draft first.")}.json");
    public StudioDraft Draft(StudioProject project) => Read<StudioDraft>(DraftPath(project));
    public async Task<(StudioProject Project, ImportedBook Source, StudioDraft? Draft)?> ReadReviewAsync(
        Guid id, CancellationToken token, bool includeDraft = true)
    {
        var path = FileIn(id, "project.json");
        if (!File.Exists(path)) return null;
        var project = await ReadAsync<StudioProject>(path, token);
        var source = await ReadAsync<ImportedBook>(FileIn(id, "source.json"), token);
        var draft = !includeDraft || project.Draft is null ? null : await ReadAsync<StudioDraft>(DraftPath(project), token);
        return (project, source, draft);
    }

    private IEnumerable<string> ProjectDirectories() => Directory.Exists(root) ? Directory.EnumerateDirectories(root) : [];

    public IEnumerable<StudioProject> Projects() => ProjectDirectories().Where(d => ProjectId(d, out _))
        .Select(d => Path.Combine(d, "project.json")).Where(File.Exists).Select(Read<StudioProject>).OrderByDescending(p => p.Created);
    public StudioStatus Status(Guid id) => progress.TryGetValue(id, out var status) ? status :
        File.Exists(FileIn(id, "status.json")) ? Read<StudioStatus>(FileIn(id, "status.json")) : new("Ready", "Source available.");

    // A worker heartbeat describes only work running in this process. A
    // checkpoint on disk can belong to a previous, interrupted attempt.
    public StudioStatus? ActiveProgress(Guid id) =>
        progress.TryGetValue(id, out var status) && status.Busy && jobs.ContainsKey(id) ? status : null;
    private static T Read<T>(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(file, Json) ?? throw new InvalidDataException("A workspace file is empty.");
    }
    private static async Task<T> ReadAsync<T>(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonSerializer.DeserializeAsync<T>(file, Json, token) ?? throw new InvalidDataException("A workspace file is empty.");
    }
    private static void Save<T>(string path, T value)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(temp)) JsonSerializer.Serialize(file, value, Json);
            if (value is StudioStatus) AtomicRename.ReplaceFile(temp,path);
            else File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public CastSeed PreviousCast(Guid id, string? revision = null)
    {
        var project = Project(id);
        if (project.Id != id || project.Draft is null || Status(id).Busy ||
            revision != null && revision != project.Draft)
            throw new InvalidDataException("Choose a completed cast from the latest draft.");
        return CastSeed.From(Draft(project));
    }

    // Only the server-side catalogue supplies text. Reader file uploads remain PDF-only.
    public async Task<StudioProject> ImportPublicTextAsync(byte[] bytes, string fileName, string title,
        string author, CancellationToken token, bool gutenberg = true)
    {
        if (!personal) throw new InvalidOperationException("Catalogue imports require a personal workspace.");
        var source = ManuscriptImporter.ImportPublicText(bytes, fileName, title, author, token, gutenberg);
        var id = Guid.NewGuid();
        var project = CreateProject(id, source);
        Directory.CreateDirectory(Folder(id));
        try
        {
            await File.WriteAllBytesAsync(FileIn(id, "original.txt"), bytes, token);
            Save(FileIn(id, "source.json"), source);
            Save(FileIn(id, "project.json"), project);
            return project;
        }
        catch
        {
            RemovePrivateFiles(id);
            throw;
        }
    }

    private static StudioProject CreateProject(Guid id, ImportedBook source, string? bookId = null)
    {
        var title = source.DocumentTitle ?? Path.GetFileNameWithoutExtension(source.FileName);
        var slug = Slug().Replace(title.ToLowerInvariant(), "-").Trim('-');
        if (bookId is not null && !BookKey().IsMatch(bookId)) throw new InvalidDataException("The project bookId must use lowercase letters, digits and hyphens.");
        return new StudioProject(id, title, source.DocumentAuthor ?? "",
            bookId ?? (slug.Length is 0 or > 64 ? $"book-{id:N}" : slug), "1.0.0", "", "", source.FileName, source.PageCount,
            source.Chapters.Count, source.Chapters.Sum(c => c.Paragraphs.Count), DateTimeOffset.UtcNow, KeyScenesOnly: true);
    }

    public async Task<StudioProject> ImportAsync(IFormFile? manuscript, CancellationToken token, bool useOcr = false,
        IReadOnlyList<IFormFile>? soundFiles = null, CastSeed? previousCast = null, IFormFile? artwork = null,
        IFormFile? castPackage = null, IFormFile? projectZip = null, string? projectFolder = null,
        (Guid Project, string Draft)? revisionOf = null, IFormFile? worldZip = null)
    {
        projectFolder = string.IsNullOrWhiteSpace(projectFolder) ? null : projectFolder.Trim();
        var sourceCount = (manuscript is null ? 0 : 1) + (projectZip is null ? 0 : 1) + (projectFolder is null ? 0 : 1);
        if (sourceCount > 1 || sourceCount == 0 && (revisionOf is null || castPackage is null && worldZip is null) ||
            personal && revisionOf != null || worldZip is not null && (revisionOf is null || projectZip is not null || projectFolder is not null))
            throw new InvalidDataException("Choose a manuscript or book project, or select the current Studio project to revise with a cast or world ZIP.");
        var extension = Path.GetExtension(manuscript?.FileName)?.ToLowerInvariant();
        if (personal && extension != ".pdf" || manuscript is not null &&
            (extension is not (".pdf" or ".docx" or ".md") || manuscript.Length <= 0 ||
                manuscript.Length > (extension == ".md" ? ManuscriptImporter.MaximumTextBytes : ManuscriptImporter.MaximumUploadBytes)))
            throw new InvalidDataException(personal ? "Select a PDF up to 512 MiB." : "Select a PDF or DOCX up to 512 MiB, or Markdown up to 16 MiB.");
        var baseline = revisionOf is { } prior ? await ReadRevisionBaseAsync(prior.Project, prior.Draft, token) : null;
        if (baseline?.Draft is { } earlierDraft) previousCast = CastSeed.From(earlierDraft);
        var bundle = projectZip is not null || projectFolder is not null;
        var id = Guid.NewGuid();
        var dir = Folder(id);
        Directory.CreateDirectory(dir);
        try
        {
            ImportedBook source;
            string? bookId = null, castDigest = null;
            bool approved = false;
            IReadOnlyList<IFormFile> recordings = [];
            if (manuscript is not null)
            {
                var path = FileIn(id, "original" + extension);
                await using (var file = File.Create(path)) await manuscript.CopyToAsync(file, token);
                source = (await ManuscriptImporter.ImportAsync(path, token, useOcr)) with
                {
                    FileName = Path.GetFileName(manuscript.FileName)
                };
            }
            else if (bundle)
            {
                using var files = projectZip is not null ? BookProjectFiles.FromZip(projectZip, token)
                    : BookProjectFiles.FromDirectory(projectFolder!);
                (source, bookId, castDigest, approved, recordings) = await new BookProjectImporter(files, dir,
                    personal ? null : services.GetService<Numa.Foley.ISoundCatalogueStore>())
                    .ImportAsync(token, useOcr, castPackage is null, artwork is null);
            }
            else
            {
                source = baseline!.Source;
                var name = "original" + Path.GetExtension(source.FileName).ToLowerInvariant();
                await CopyInputAsync(FileIn(baseline.Project.Id, name), FileIn(id, name), token);
            }
            if (worldZip is not null)
            {
                using var files = BookProjectFiles.FromZip(worldZip, token);
                source = await new BookProjectImporter(files, dir).ImportWorldAsync(source, token);
            }
            else if (baseline is not null && !bundle)
                source = source with { WorldHints = baseline.Source.WorldHints, WorldFingerprints = baseline.Source.WorldFingerprints };
            if (baseline is not null && bookId is not null && bookId != baseline.Project.BookId)
                throw new InvalidDataException("The imported book project must use the active project's book ID.");
            var project = CreateProject(id, source, bookId) with
            {
                CastDigest = castDigest, HasApprovedArtwork = approved
            };
            if (recordings.Count > 0) project = await StageSoundsAsync(project, recordings, [], token);
            if (soundFiles is { Count: > 0 }) project = await StageSoundsAsync(project,soundFiles,[],token);
            if (artwork is not null)
            {
                await ApprovedArtwork.StageAsync(artwork, dir, token);
                project = project with { HasApprovedArtwork = true };
            }
            if (castPackage != null)
                project = project with { CastDigest = await CastPackage.StageAsync(castPackage, dir, token) };
            if (baseline is not null)
                (project, source) = await PrepareRevisionAsync(project, source, baseline, bundle, token);
            Save(FileIn(id, "source.json"), source);
            if (previousCast is { Cast.Count: > 0 })
            {
                if (personal) project = project with { UploadCast = previousCast };
                else Save(FileIn(id,"previous-cast.json"),previousCast);
                project = project with { PreviousCastCount = previousCast.Cast.Count };
            }
            if (baseline is null) Save(FileIn(id, "project.json"), project);
            else await ReplaceRevisionAsync(baseline.Project, project, token);
            return project;
        }
        catch
        {
            // This GUID directory was created by this import and has not been exposed as a project.
            if (personal) RemovePrivateFiles(id);
            else EditionSoundFiles.DeleteStagingDirectory(dir, root, id);
            throw;
        }
    }

    public async Task DeletePersonalProjectAsync(Guid id)
    {
        if (!personal || id == Guid.Empty)
            throw new InvalidOperationException("Only a personal manuscript can be removed here.");
        var gate = Gate(id);
        Task completion;
        await gate.WaitAsync();
        try
        {
            if (!jobs.TryGetValue(id, out var job))
            {
                RemovePrivateFiles(id);
                return;
            }
            job.DeleteRequested = true;
            await job.Stop.CancelAsync();
            completion = job.Completion;
        }
        finally { gate.Release(); }
        // The worker needs this same gate to complete its last write or perform deletion.
        await completion;
    }

    private void RemovePrivateFiles(Guid id)
    {
        var directory = new DirectoryInfo(Folder(id));
        if (!personal || directory.Parent?.FullName != root || !ProjectId(directory.FullName, out var actual) || actual != id)
            throw new InvalidOperationException("Unexpected personal manuscript path.");
        if (directory.Exists)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 ||
                (directory.Parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A personal manuscript directory cannot be a link.");
            // A cancelled import may have only a partially written original, before its manifest exists.
            if (File.Exists(FileIn(id, "project.json")) && Project(id).Id != id)
                throw new InvalidDataException("This manuscript belongs to another project.");
            directory.Delete(recursive: true);
        }
        progress.TryRemove(id, out _);
    }

    private StudioProject Settings(Guid id, string title, string author, string key, string edition, string period, string viewpoints,
        string sections = "", bool keyScenesOnly = false,IReadOnlyList<string>? themeDisciplines=null)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 || string.IsNullOrWhiteSpace(author) || author.Length > 160 ||
            !BookKey().IsMatch(key) || !Version.TryParse(edition, out _) || edition.Length > 24 ||
            period.Length > 1200 || viewpoints.Length > 1000 || Names(viewpoints).Length > 8 || Names(viewpoints).Any(n => n.Length > 120))
            throw new InvalidDataException("Enter a title, author, lowercase book ID and numeric edition.");
        var current = Project(id);
        if (key != current.BookId && TeaserSequence.Read(Folder(id)) != null)
            throw new InvalidDataException("Keep the book ID associated with the approved Shop teasers.");
        if (Revision(id) is { } revision && (key != current.BookId || Version.Parse(edition) <= Version.Parse(revision.Edition)))
            throw new InvalidDataException("Keep the book ID and choose an edition number higher than the source version it replaces.");
        _ = StudioSections.Select(Source(id), sections);
        var themes=LiterarySpecialists.ThemeSelection(themeDisciplines ?? current.ThemeDisciplines);
        return current with { Sections = sections.Trim(), KeyScenesOnly = keyScenesOnly, Title = title.Trim(), Author = author.Trim(),
            BookId = key, Edition = edition, Period = period.Trim(), Viewpoints = viewpoints.Trim(),
            ThemeSelection=personal || themes.Length==0 ? null : string.Join(',',themes) };
    }
    public async Task SaveSetupAsync(Guid id, string title, string author, string key, string edition, string period, string viewpoints,
        string sections = "", bool keyScenesOnly = false,IReadOnlyList<string>? themeDisciplines=null)
    {
        var gate = Gate(id);
        await gate.WaitAsync();
        try
        {
            RequireIdle(id);
            var project = Settings(id, title, author, key, edition, period, viewpoints, sections, keyScenesOnly,themeDisciplines);
            if (project == Project(id)) return;
            Save(FileIn(id, "project.json"), project with { Build = null, Review = null, Published = null, PreparedFor = null, PendingCompleteBook = null });
            var status = new StudioStatus("Settings saved", "Generate with these settings, or check an edited draft.");
            progress[id] = status;
            Save(FileIn(id, "status.json"), status);
        }
        finally { gate.Release(); }
    }

    public async Task GenerateAsync(Guid id, string title, string author, string key, string edition, string period, string viewpoints,
        string sections = "", bool keyScenesOnly = false, bool completeBook = false, bool automaticUpload = false,
        IReadOnlyList<string>? themeDisciplines=null)
        => await StartGenerationAsync(id, title, author, key, edition, period, viewpoints, sections, keyScenesOnly,
            completeBook, automaticUpload, default,themeDisciplines);

    public async Task GenerateUploadAsync(StudioProject project, PersonalUpload upload, CancellationToken token)
    {
        var job = await StartGenerationAsync(upload.Id, upload.Title, upload.Author, upload.BookId, upload.Edition,
            project.Period, project.Viewpoints, "", false, completeBook: true, automaticUpload: true, token);
        await job.Completion;
    }

    private async Task<GenerationJob> StartGenerationAsync(Guid id, string title, string author, string key, string edition,
        string period, string viewpoints, string sections, bool keyScenesOnly, bool completeBook, bool automaticUpload,
        CancellationToken token,IReadOnlyList<string>? themeDisciplines=null)
    {
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var p = Settings(id, title, author, key, edition, period, viewpoints, completeBook ? "" : sections, keyScenesOnly,themeDisciplines);
            if (p.RevisionCache is not null && !completeBook)
                throw new InvalidOperationException("Build the complete revision. Studio reuses analysis where the inputs still match.");
            return await QueueAsync(p, completeBook, automaticUpload && completeBook, allowResume: automaticUpload, token);
        }
        finally { gate.Release(); }
    }

    // Called with this project's gate held for both a new request and a recovered upload.
    private async Task<GenerationJob> QueueAsync(StudioProject project, bool completeBook, bool automaticUpload, bool allowResume,
        CancellationToken token = default)
    {
        await EnsureDatabaseAsync();
        token.ThrowIfCancellationRequested();
        using var scope = services.CreateScope();
        if (!Writer(scope).Enabled)
            throw new InvalidOperationException("Set Numa:Ai:ApiKey in Numa user secrets or OPENROUTER_API_KEY before generating.");
        var id = project.Id;
        bool resume = allowResume && project.Build is null;
        if (resume && completeBook && project.PendingCompleteBook is null && project.PreparedFor is null &&
            project.Draft is not null && project == Project(id))
        {
            var source = Source(id);
            if (ResumeMode(project,source,Draft(project),Status(id) with { Busy=false }) == true)
                project = project with { PreparedFor=GenerationKey(project,source,true) };
        }
        var p = project with { Build = null, Review = null, Published = null, Illustrated = !project.HasApprovedArtwork, PreparedFor = resume ? project.PreparedFor : null,
            PendingCompleteBook = completeBook };
        var stop = CancellationTokenSource.CreateLinkedTokenSource(stopping, token);
        var job = new GenerationJob(stop);
        if (!jobs.TryAdd(id,job)) { stop.Dispose(); throw new InvalidOperationException("Generation is already running."); }
        try
        {
            if (!resume) File.Delete(FileIn(id,"preparation-routes.json"));
            Save(FileIn(id,"project.json"),p);
            var queued = new StudioStatus("Queued","Waiting for the local authoring worker.",Busy:true,ResumeUpload:automaticUpload);
            Save(FileIn(id,"status.json"),automaticUpload ? queued :
                new StudioStatus("Paused","Resume generation to continue from saved checkpoints."));
            progress[id] = queued;
            job.Completion = Task.Run(() => RunAsync(p,Names(p.Viewpoints),completeBook,resume,job));
            return job;
        }
        catch { jobs.TryRemove(id,out _); stop.Dispose(); throw; }
    }

    public async Task ResumeUploadsAsync(CancellationToken token)
    {
        foreach (var folder in ProjectDirectories())
        {
            token.ThrowIfCancellationRequested();
            if (!ProjectId(folder, out var id)) continue;
            var gate = Gate(id);
            await gate.WaitAsync(token);
            try
            {
                if (jobs.ContainsKey(id) || !File.Exists(FileIn(id,"status.json")) || !Read<StudioStatus>(FileIn(id,"status.json")).ResumeUpload) continue;
                var p = Project(id);
                // Build is committed only after the package, its art and all coverage checks succeed.
                if (p.Build is null) await QueueAsync(p,completeBook:true,automaticUpload:true,allowResume:true);
                else SetStatus(id,new("Ready to play","The completed edition is ready."));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or
                ArgumentException or System.Data.Common.DbException or System.ComponentModel.Win32Exception)
            {
                SetStatus(id,new("Needs attention",ex.Message));
            }
            finally { gate.Release(); }
        }
    }

    private void SetStatus(Guid id, StudioStatus status)
    {
        Save(FileIn(id,"status.json"),status);
        progress[id] = status;
    }

    private Task EnsureDatabaseAsync(CancellationToken token = default) => LocalDevelopmentDatabase.ConfigureAsync(
        services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>(), token);

    private sealed record RouteCheckpoint(string InputKey, string? StartingDraft, StudioDraft Draft);

    private string GenerationKey(StudioProject project, ImportedBook manuscript, bool completeBook)
    {
        var key=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 3, analysisDepth, manuscript.Sha256, project.Title, project.Author, project.BookId, project.Edition,
            project.Period, project.Viewpoints, project.Sections, project.KeyScenesOnly, completeBook
        })));
        // Preserve the key for existing workspaces without a thematic review.
        return completeBook && project.ThemeSelection!=null ? ManuscriptCast.Hash(new {key,project.ThemeSelection}) : key;
    }

    // Older builds saved the complete draft and its source hash before compiling,
    // but had no pending-generation marker. An explicit resume can adopt that draft.
    private bool? ResumeMode(StudioProject project, ImportedBook source, StudioDraft? draft, StudioStatus status)
    {
        if (project.Build != null || status.Busy || status.Stage is
            "Ready to play" or "Settings saved" or "Review required") return null;
        if (project.PendingCompleteBook is {} mode) return mode;
        if (!project.Illustrated) return null;
        if (draft is { IncludesCompleteSource:true } && draft.VoiceAnalysis?.SourceSha256 == source.Sha256 &&
            draft.Scenes.All(s => s.WorldPrepared && (s.Viewpoint==FullBookCompiler.BaselineId || s.SocialNotes != null)))
            return true;
        // A whole-book import creates the role cache; selected-section adaptations use another path.
        return draft is null && project.Sections.Length == 0 && Directory.Exists(FileIn(project.Id,"role-cache")) ? true : null;
    }

    public string? ResumeToken(StudioProject project, ImportedBook source, StudioDraft? draft, StudioStatus status) =>
        ResumeMode(project,source,draft,status) is {} mode ? GenerationKey(project,source,mode) : null;

    public async Task ResumeGenerationAsync(Guid id, string expected, string? expectedDraft)
    {
        var gate = Gate(id);
        await gate.WaitAsync();
        try
        {
            RequireIdle(id);
            var p = Project(id);
            var source = Source(id);
            var draft = p.Draft is null ? null : Draft(p);
            if (p.Draft != expectedDraft || ResumeMode(p,source,draft,Status(id)) is not {} mode ||
                GenerationKey(p,source,mode) != expected)
                throw new InvalidOperationException("The saved import has changed. Reload the project.");
            await QueueAsync(p,mode,automaticUpload:false,allowResume:true);
        }
        finally { gate.Release(); }
    }

    private async Task RunAsync(StudioProject p, string[] names, bool completeBook, bool resume, GenerationJob job)
    {
        var id = p.Id;
        var stop = job.Stop;
        StudioStatus finished;
        try
        {
            await modelSlot.WaitAsync(stop.Token);
            try
            {
                using var measurement=new ImportMeasurement();
                using var scope = services.CreateScope();
                var provider = Writer(scope);
                var preparation = PreparationWriter(provider);
                var manuscript = Source(id);
                var source = StudioSections.Select(manuscript, p.Sections);
                var reporter = new ProgressSink(update => progress[id] = new(update.Stage, update.Detail, update.Completed, update.Total, true));
                var inputKey = GenerationKey(p, manuscript, completeBook);
                var deferStudy = scope.ServiceProvider.GetRequiredService<IConfiguration>()
                    .GetValue("Numa:Studio:DeferStudyDetails",false);
                var preparedDraft = resume && p.Draft != null && p.PreparedFor == inputKey;
                StudioDraft draft;
                if (preparedDraft)
                {
                    reporter.Report(new("Resuming prepared draft", 0, 1, "Continuing compilation with the saved world, cast and choices."));
                    draft = Draft(p);
                }
                else
                {
                    var checkpoint = FileIn(id, "preparation-routes.json");
                    var previous = resume && File.Exists(checkpoint) ? Read<RouteCheckpoint>(checkpoint) : null;
                    if (previous?.InputKey == inputKey && previous.StartingDraft == p.Draft)
                        draft = previous.Draft;
                    else
                    {
                        draft = await PrepareRoutesAsync(p, names, completeBook, manuscript, source, scope, provider, preparation, reporter, stop.Token);
                        // A source-based role can be a valid fallback. Keep its exact content for
                        // downstream checkpoints even if a later request could produce new prose.
                        Save(checkpoint, new RouteCheckpoint(inputKey, p.Draft, draft));
                    }
                }

                using var sectionStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                var concurrency = ImportConcurrency();
                // Chapter choices use the source, voice and threads. The other
                // branch prepares the scene state they will be bound to later.
                var sectionWork = concurrency > 1 && draft.IncludesCompleteSource && !NeedsVoiceAnalysis(draft,source)
                    ? PrepareSectionsAsync(p,source,draft,preparation,new ProgressSink(_ => { }),concurrency / 2,sectionStop.Token)
                    : null;
                try
                {
                    if (preparedDraft)
                    {
                        if (draft.Scenes.Any(s => s.SituationEvidence is null))
                            draft = await WorldPreparation.EnrichAsync(draft,source,preparation,AnalysisCache(p,"world-cache"),reporter,stop.Token,
                                deferStudyDetails:deferStudy,fallbackToSource:true);
                        draft = await SocialPreparation.PrepareReunionsAsync(draft,source,preparation,AnalysisCache(p,"reunion-cache"),reporter,stop.Token);
                        if (draft.SourceReviewVersion < TransferPreparation.SourceReviewVersion)
                            draft = await TransferPreparation.RefreshSourceAsync(draft,source,preparation,AnalysisCache(p,"transfer-cache"),reporter,stop.Token);
                    }
                    else
                    {
                        draft = await WorldPreparation.EnrichAsync(draft,source,preparation,AnalysisCache(p,"world-cache"),reporter,stop.Token,
                            refreshPrepared:true,deferStudyDetails:deferStudy,fallbackToSource:true);
                        draft = await SocialPreparation.EnrichAsync(draft,source,preparation,AnalysisCache(p,"social-cache"),reporter,stop.Token,concurrency);
                        draft = await SocialPreparation.PrepareReunionsAsync(draft,source,preparation,AnalysisCache(p,"reunion-cache"),reporter,stop.Token);
                        draft = await TransferPreparation.EnrichAsync(draft,source,preparation,AnalysisCache(p,"transfer-cache"),reporter,stop.Token);
                        draft = await MaterialContinuity.EnrichAsync(draft,source,preparation,AnalysisCache(p,"world-continuity-cache"),reporter,stop.Token,requireCompletedAnalysis:true);
                        if (draft.Literary is { } analysis)
                        {
                            var limit = Math.Clamp(1+analysis.Windows/80,1,3);
                            var review = SceneImprovement.Plan(draft,limit:limit);
                            draft = await SceneImprovement.ImproveAsync(draft,review,preparation,AnalysisCache(p,"role-cache"),
                                reporter,stop.Token);
                            draft = await AlternativeHistories.ContinueAsync(draft,source,preparation,
                                AnalysisCache(p,"thread-cache"),reporter,stop.Token,
                                services.GetRequiredService<IConfiguration>().GetValue("Numa:Studio:ReconstructionLimit",
                                    AlternativeHistories.ChapterLimit));
                        }
                        if (!personal) draft = await PairedRoutePreparation.PrepareAsync(draft,source,preparation,AnalysisCache(p,"paired-cache"),stop.Token);
                    }
                    finished = await CompileDraftAsync(p,source,draft,stop.Token,inputKey,sectionWork);
                }
                finally
                {
                    if (sectionWork is not null)
                    {
                        await sectionStop.CancelAsync();
                        // Compilation propagates any failure it encounters when awaiting section work.
                        await ((Task)sectionWork).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    }
                }
            }
            finally { modelSlot.Release(); }
        }
        catch (OperationCanceledException) { finished = new("Paused", "Resume with the same settings to reuse completed work."); }
        catch (ModelPaymentRequiredException ex) { finished = new("Provider payment required", ex.Message); }
        catch (ModelReservationException ex) { finished = new("Provider requests pending", ex.Message); }
        catch (AiCreditsException ex) { finished = new("AI credits required",ex.Message + " Retry to continue from your saved work."); }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.PaymentRequired)
        { finished = new("Provider payment required", "OpenRouter declined an artwork request (HTTP 402). Check the image model’s billing allowance, then retry."); }
        catch (Exception ex) { finished = new("Needs attention", ex.Message); }
        var gate = Gate(id);
        await gate.WaitAsync();
        try
        {
            if (job.DeleteRequested)
            {
                RemovePrivateFiles(id);
                return;
            }
            if (finished.Stage=="Paused" && stopping.IsCancellationRequested && Read<StudioStatus>(FileIn(id,"status.json")).ResumeUpload)
                finished = new("Interrupted","The upload will continue from its checkpoints when Studio starts.",ResumeUpload:true);
            SetStatus(id,finished);
        }
        finally { jobs.TryRemove(id, out _); stop.Dispose(); gate.Release(); }
    }

    private async Task<StudioDraft> PrepareRoutesAsync(StudioProject project, string[] names, bool completeBook,
        ImportedBook manuscript, ImportedBook source, IServiceScope scope, IStoryProvider provider, IStoryProvider preparation,
        IProgress<StudioProgress> reporter, CancellationToken token)
    {
        var id = project.Id;
        var prior = project.Draft == null ? null : Draft(project);
        var seed = prior != null ? CastSeed.From(prior) : personal ? project.UploadCast :
            project.PreviousCastCount > 0 ? Read<CastSeed>(FileIn(id,"previous-cast.json")) : null;
        var supplied = project.CastDigest is { } digest
            ? await CastPackage.LoadAsync(FileIn(id, PersonalUploadInput.CastPackage), digest, token) : null;
        if (supplied != null)
        {
            supplied.WriteIdentities(Folder(id), source, token);
            if (!File.Exists(FileIn(id, CastRelationshipReport.FileName)))
                await supplied.WriteRelationshipsAsync(Folder(id), token);
        }
        var baselineSourceHash = AnalysisBaselineHash(project);
        var cast = await ManuscriptCast.ReadAsync(source,seed,completeBook ? preparation : provider,
            AnalysisCache(project,"cast-pass"),reporter,token,readLiterature:completeBook);
        var voice = await ManuscriptVoiceAnalysis.AnalyzeAsync(manuscript,provider,AnalysisCache(project,"voice-cache"),reporter,token,
            baselineSourceHash);
        LiteraryAnalysis.Result? literary = null;
        if (cast.Literary is { } reading)
        {
            var store = scope.ServiceProvider.GetService<PostgresReadingStore>();
            var priority = store == null || reading.Observations.Count==0 ? null : await store.ImportPriorityAsync(token);
            var cache = AnalysisCache(project,"thread-cache");
            literary = await WholeBookAnalysis.ReadAsync(source,reading,preparation,cache,priority,reporter,token,analysisDepth);
        }
        var threads = literary?.Threads ?? await StudioStoryThreads.AnalyzeAsync(source,preparation,
            AnalysisCache(project,"thread-cache"),reporter,token,requireCompletedAnalysis:true,baselineSourceHash:baselineSourceHash);
        var request = new StudioRequest(project.Title,project.Author,project.Period,names,project.KeyScenesOnly)
            { AuthorPolicy=prior?.AuthorPolicy ?? project.InheritedAuthorPolicy,
                Voice=voice.Voice,Threads=threads,DeferParticipation=true };
        StudioDraft draft;
        if (completeBook)
        {
            reporter.Report(new("Building complete text", 0, source.Chapters.Count, "Linking every section and the requested viewpoints."));
            draft = CreateCompleteDraft(project, source, request, cast, token,out var automatic) with { Literary = literary?.Reading };
            if (string.IsNullOrWhiteSpace(project.Period))
                draft = draft with { Setting=await CompleteSetting.InferAsync(provider,source,draft.Setting,
                    AnalysisCache(project,"setting-cache"),token,draft.Literary) };
            draft = cast.Reconcile(draft,source);
            if (supplied != null) draft = supplied.BindProfiles(draft);
            if (draft.Literary is {Connections:null} evidence)
            {
                var links=await NarrativeConnections.ReadAsync(source,evidence,draft.Cast,preparation,
                    AnalysisCache(project,"thread-cache"),analysisDepth,reporter,token);
                draft=draft with {Literary=evidence with {Connections=links}};
            }
            draft = await FullCastProfiles.EnrichAsync(draft,provider,AnalysisCache(project,"cast-cache"),reporter,token,source,seed);
            draft = await CausalReading.PrepareAsync(draft,source,preparation,
                AnalysisCache(project,"thread-cache"),reporter,token,
                recoverMissing:automatic && seed==null && supplied==null,discover:true);
            draft = await FullRoleEnrichment.EnrichAsync(draft,provider,AnalysisCache(project,"role-cache"),reporter,token,
                concurrency:scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue("Numa:Studio:WritingConcurrency",6),
                revisionReviewKeys:source.RevisionReviewKeys,source:source);
            draft = await AlternativeHistories.PrepareAsync(draft,source,preparation,
                AnalysisCache(project,"thread-cache"),reporter,token);
        }
        else
        {
            draft = await new StudioAnalysis(provider).GenerateAsync(source,request,FileIn(id,"checkpoints"),reporter,token);
            draft = cast.Reconcile(draft,source);
            if (supplied != null) draft = supplied.BindProfiles(draft);
        }
        return draft with { Voice=voice.Voice, VoiceAnalysis=voice.Analysis };
    }

    private StudioDraft? FindReviewedMaterial(StudioProject p)
    {
        if(p.Draft is not null && Draft(p) is { IncludesCompleteSource:false } existing) return existing;
        // An excerpt project may use different physical page numbers. The compiler relocates its
        // evidence into the full manuscript and only admits a scene if its quotations match.
        return Projects().Where(candidate=>candidate.Id!=p.Id && candidate.Build is not null && candidate.Draft is not null &&
                string.Equals(candidate.Author,p.Author,StringComparison.OrdinalIgnoreCase) &&
                candidate.Title.StartsWith(p.Title,StringComparison.OrdinalIgnoreCase))
            .Select(Draft).Where(draft=>!draft.IncludesCompleteSource)
            .OrderByDescending(draft=>draft.Cast.Count).Select(draft=>draft with { AuthorPolicy=null }).FirstOrDefault();
    }

    public async Task CancelAsync(Guid id)
    {
        var gate = Gate(id);
        await gate.WaitAsync();
        try
        {
            if (jobs.TryGetValue(id,out var job))
            {
                if (job.DeleteRequested) return;
                Save(FileIn(id,"status.json"),new StudioStatus("Paused","Resume generation to continue from saved checkpoints."));
                progress[id] = new("Pausing","Saving completed work.",Busy:true);
                await job.Stop.CancelAsync();
            }
            else if (File.Exists(FileIn(id,"status.json")) && Read<StudioStatus>(FileIn(id,"status.json")).ResumeUpload)
                SetStatus(id,new("Paused","Resume generation to continue from saved checkpoints."));
        }
        finally { gate.Release(); }
    }
    private void RequireIdle(Guid id)
    {
        if (jobs.ContainsKey(id)) throw new InvalidOperationException("Pause generation before changing this draft.");
    }

    public async Task SetApprovedArtworkAsync(Guid id, IFormFile artwork, CancellationToken token)
    {
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var project = Project(id);
            await ApprovedArtwork.StageAsync(artwork, Folder(id), token);
            Save(FileIn(id, "project.json"), project with { HasApprovedArtwork = true });
        }
        finally { gate.Release(); }
    }
    public async Task UpdateDraftAsync(Guid id, IFormFile file, string? expected, CancellationToken token)
    {
        if (file.Length is 0 or > 32 * 1024 * 1024) throw new InvalidDataException("Choose a draft JSON file up to 32 MiB.");
        await using var stream = file.OpenReadStream();
        var draft = await JsonSerializer.DeserializeAsync<StudioDraft>(stream, Json, token) ?? throw new InvalidDataException("Empty draft.");
        if (draft.Cast.Any(c => c is null) || draft.Scenes.Any(s => s is null || s.Choices.Any(c => c is null) ||
            s.Details.Any(d => d is null) || s.Evidence.Any(e => e is null)) || draft.Cast.Any(c => c.Evidence.Any(e => e is null)))
            throw new InvalidDataException("Remove null cast, scene or evidence records before uploading the draft.");
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var p = Project(id);
            if (p.Draft != expected) throw new InvalidOperationException("The draft has changed. Reload the project.");
            if (string.IsNullOrWhiteSpace(p.Author)) throw new InvalidDataException("Save the book’s title and author before compiling.");
            var current = p.Draft == null ? null : Draft(p);
            if (!JsonSerializer.SerializeToUtf8Bytes(draft.Histories, Json).AsSpan()
                .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(current?.Histories, Json)))
                throw new InvalidDataException("Rebuild alternative histories from the reviewed source before changing the draft.");
            if (draft.ApprovedResponses.Count != 0 && (current == null ||
                draft.ApprovedResponses.Except(current.ApprovedResponses).Any()))
                throw new InvalidDataException("Review new or edited responses beside their source in Book Studio.");
            if (!(draft.ApprovedConversations ?? []).SequenceEqual(current?.ApprovedConversations ?? []))
                throw new InvalidDataException("Review or withdraw conversations beside their source in Book Studio.");
            if (!(draft.ApprovedExpansions ?? []).SequenceEqual(current?.ApprovedExpansions ?? []))
                throw new InvalidDataException("Review or withdraw explicit expansions beside their source in Book Studio.");
            if (!(draft.ApprovedTreatments ?? []).SequenceEqual(current?.ApprovedTreatments ?? []))
                throw new InvalidDataException("Review or withdraw literary treatments beside their source in Book Studio.");
            if (!(draft.ApprovedReplies ?? []).SequenceEqual(current?.ApprovedReplies ?? []))
                throw new InvalidDataException("Review or withdraw reply scenes beside their source in Book Studio.");
            if (!(draft.SpeakerReviews ?? []).SequenceEqual(current?.SpeakerReviews ?? []))
                throw new InvalidDataException("Confirm or withdraw speakers beside their source in Book Studio.");
            var status = await CompileDraftAsync(p, StudioSections.Select(Source(id), p.Sections), draft, token, localBuild: personal);
            progress[id] = status;
            Save(FileIn(id, "status.json"), status);
        }
        finally { gate.Release(); }
    }
    public Task UpdateAuthorPolicyAsync(Guid id,string expected,Numa.Core.AuthorPolicy policy,CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return EditAsync(id,expected,current=>
        {
            // Inside the same project lock as the optimistic revision check.
            // Catch invalid links before allocating a revision. The compiler
            // repeats validation against the actual replacement edition.
            var project=Project(id);
            if (project.Build==expected)
            {
                var existing=Numa.Core.StoryPackage.Load(BuildPath(project));
                try { Numa.Core.AuthorialIntegrity.ValidateReferences(existing.Book,policy); }
                catch (Numa.Core.BookValidationException error) { throw new InvalidDataException(error.Message,error); }
            }
            return current with {AuthorPolicy=policy};
        },token,requireBuild:true,localBuild:true);
    }

    public async Task EditAsync(Guid id, string expected, Func<StudioDraft, StudioDraft> edit, CancellationToken token,
        int? reviewScene = null, bool requireBuild = false, bool localBuild = false)
    {
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var project = Project(id);
            if (project.Draft is null || project.Draft != expected)
                throw new InvalidOperationException("The draft changed in another tab. Open the latest revision before editing.");
            var source = StudioSections.Select(Source(id), project.Sections);
            var original = Draft(project);
            var revised = edit(original);
            if (!personal && reviewScene is int index)
            {
                var scene = revised.Scenes[index];
                try
                {
                    await EnsureDatabaseAsync();
                    using var scope = services.CreateScope();
                    var reviewer = new StudioSceneReviewer(Writer(scope));
                    revised.Scenes[index] = scene with { ReviewFindings = await reviewer.ReviewAsync(revised, source, scene, token) };
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or System.Data.Common.DbException or HttpRequestException)
                {
                    revised.Scenes[index] = scene with { ReviewFindings = [.. scene.ReviewFindings, $"The requested source review did not complete. {ex.Message}"] };
                }
            }
            var status = await CompileDraftAsync(project, source, revised, token, localBuild: personal || localBuild,
                reviewEdit: requireBuild || !original.ApprovedResponses.SequenceEqual(revised.ApprovedResponses) ||
                    !(original.ApprovedReplies ?? []).SequenceEqual(revised.ApprovedReplies ?? []) ||
                    !(original.SpeakerReviews ?? []).SequenceEqual(revised.SpeakerReviews ?? []) ||
                    !(original.ApprovedConversations ?? []).SequenceEqual(revised.ApprovedConversations ?? []));
            progress[id] = status;
            Save(FileIn(id, "status.json"), status);
        }
        finally { gate.Release(); }
    }

    private async Task<StudioStatus> CompileDraftAsync(StudioProject project, ImportedBook source, StudioDraft draft, CancellationToken token,
        string? preparedFor = null, Task<List<ChapterOpportunity>>? sectionWork = null, bool reviewEdit = false,
        bool localBuild = false)
    {
        try { return await CompileVersionAsync(project,source,draft,token,preparedFor,sectionWork,reviewEdit,localBuild); }
        catch (Exception ex) when (!jobs.ContainsKey(project.Id))
        {
            var failure = ex is OperationCanceledException
                ? new StudioStatus("Paused","The build was paused. Completed generation requests can be reused.")
                : new StudioStatus("Needs attention",ex.Message);
            progress[project.Id] = failure;
            Save(FileIn(project.Id,"status.json"),failure);
            throw;
        }
    }

    private int ImportConcurrency() => Math.Clamp(services.GetRequiredService<IConfiguration>()
        .GetValue("Numa:Studio:ImportConcurrency",6),1,8);

    internal Task<StudioDraft> PrepareThemeStudyAsync(StudioProject project,StudioDraft draft,ImportedBook source,
        IStoryProvider provider,IProgress<StudioProgress>? report,CancellationToken token) =>
        !personal && project.PendingCompleteBook==true && project.ThemeDisciplines is {Length:>0} disciplines
            ? LiterarySpecialists.PrepareThemesAsync(draft,source,provider,AnalysisCache(project,"thread-cache"),
                report,token,disciplines,services.GetRequiredService<IConfiguration>()["Numa:Studio:ThemeReference"])
            : Task.FromResult(draft with {ThemeStudy=null});

    private static bool NeedsVoiceAnalysis(StudioDraft draft, ImportedBook source) => draft.Voice is null ||
        draft.VoiceAnalysis is { } provenance &&
        (provenance.Version != ManuscriptVoiceAnalysis.Version || provenance.SourceSha256 != source.Sha256);

    private async Task<List<ChapterOpportunity>> PrepareSectionsAsync(StudioProject project, ImportedBook source, StudioDraft draft,
        IStoryProvider provider, IProgress<StudioProgress> progress, int concurrency, CancellationToken token)
    {
        var writer = new SourceOpportunities(provider);
        var period = string.IsNullOrWhiteSpace(project.Period) ? draft.Setting.Period : project.Period;
        var choices = await writer.PrepareAsync(source,project.Title,period,AnalysisCache(project,"section-cache"),progress,token,
            draft.Voice,draft.Threads,concurrency,AnalysisBaselineHash(project),draft.Literary);
        return await writer.ReviewAsync(source,choices,AnalysisCache(project,"section-review-cache"),progress,token,concurrency);
    }

    private async Task<StudioStatus> CompileVersionAsync(StudioProject p, ImportedBook source, StudioDraft draft, CancellationToken token,
        string? preparedFor, Task<List<ChapterOpportunity>>? sectionWork, bool reviewEdit, bool localBuild)
    {
        // A legacy upload or resumed checkpoint has no permissions field.
        // Require an explicit replacement policy to change existing limits.
        if (draft.AuthorPolicy==null && (p.Draft==null ? p.InheritedAuthorPolicy : Draft(p).AuthorPolicy) is { } policy)
            draft=draft with { AuthorPolicy=policy };
        draft = WorldPreparation.RestoreFallbackNotes(draft);
        var cast = p.CastDigest is { } digest
            ? await CastPackage.LoadAsync(FileIn(p.Id, PersonalUploadInput.CastPackage), digest, token) : null;
        // Uploaded drafts can predate the review or contain stale private IDs.
        // Resolve these from the verified cast before any generation work.
        draft = draft with { CastIdentities = cast?.ReviewIdentities(draft) };
        if (preparedFor != null)
        {
            progress[p.Id] = new("Checking participation", "Matching named speakers and listeners to local source passages.", Busy: true);
            draft = ParticipationImport.Prepare(draft, source, token);
            if (draft.IncludesCompleteSource && draft.Initiatives == null && !localBuild && !reviewEdit)
            {
                using var initiativeScope = services.CreateScope();
                draft = await InitiativeReview.EnrichAsync(draft,source,Writer(initiativeScope),AnalysisCache(p,"initiative-cache"),
                    new ProgressSink(update => progress[p.Id] = new(update.Stage,update.Detail,update.Completed,update.Total,true)),token);
            }
        }
        if (cast != null && !File.Exists(FileIn(p.Id, CastRelationshipReport.FileName)))
            await cast.WriteRelationshipsAsync(Folder(p.Id), token);
        if (draft.ApprovedResponses.Count > 0)
        {
            if (cast == null) throw new InvalidDataException("Character responses require a verified cast package.");
            new ResponseReview(cast.Relationships).Validate(draft);
        }
        var deferCommit = reviewEdit || draft.ApprovedResponses.Count > 0 || draft.ApprovedConversations is { Count: > 0 } ||
            draft.ApprovedReplies is { Count: > 0 } || draft.SpeakerReviews is { Count: > 0 } ||
            draft.ApprovedExpansions is { Count: > 0 } || draft.ApprovedTreatments is {Count:>0};
        if (NeedsVoiceAnalysis(draft,source))
        {
            using var voiceScope = services.CreateScope();
            var analysisSource = string.IsNullOrWhiteSpace(p.Sections) ? source : Source(p.Id);
            var voice = await ManuscriptVoiceAnalysis.AnalyzeAsync(analysisSource,localBuild ? StudioModelCalls.CacheOnly : Writer(voiceScope),
                AnalysisCache(p,"voice-cache"),token:token,baselineSourceHash:AnalysisBaselineHash(p));
            draft = draft with { Voice=voice.Voice, VoiceAnalysis=voice.Analysis };
        }
        var version = Guid.NewGuid();
        var revision = version.ToString("N");
        p = p with { Draft = revision, InheritedAuthorPolicy = null, Build = null, Review = null, Published = null, PreparedFor = preparedFor,
            PendingCompleteBook = preparedFor != null ? p.PendingCompleteBook : null };
        Save(DraftPath(p), draft);
        // Keep the previous manifest live until all policy references have
        // been checked against the compiled edition, including rebuilt IDs.
        var deferManifest=deferCommit || draft.AuthorPolicy!=null;
        if (!deferManifest) Save(FileIn(p.Id, "project.json"), p);
        var roles = new List<string>();
        var requests = Names(p.Viewpoints);
        var errors = new List<string>();
        if (requests.Length == 0)
            roles.AddRange((draft.Scenes ?? []).Where(s => s is not null).Select(s => s.Viewpoint).Distinct(StringComparer.Ordinal));
        foreach (var requested in requests)
        {
            var key = StudioSource.Key(requested);
            var matches = (draft.Cast ?? []).Where(c => c is not null && (c.Aliases ?? []).Append(c.Name).Append(c.Id)
                .Any(name => !string.IsNullOrWhiteSpace(name) && StudioSource.Key(name) == key)).ToArray();
            if (matches.Length != 1) errors.Add($"The draft must identify one playable character named {requested}. Check the name and aliases.");
            else if (!roles.Contains(matches[0].Id)) roles.Add(matches[0].Id);
        }
        if (draft.IncludesCompleteSource)
        {
            foreach (var role in draft.Scenes!.Select(scene => scene.Viewpoint).Distinct(StringComparer.Ordinal))
                if (!roles.Contains(role)) roles.Add(role);
        }
        errors.AddRange(EditionCompiler.Check(draft, source, roles));
        if (errors.Count > 0)
        {
            if (deferManifest) throw new InvalidDataException(string.Join("\n", errors.Take(12)));
            if (p.PreparedFor != null) Save(FileIn(p.Id, "project.json"), p with { PreparedFor = null });
            return new("Review required", string.Join("\n", errors.Take(12)));
        }
        // The manifest now references a validated, fully prepared draft. Recovery
        // no longer needs the larger intermediate copy of the character routes.
        if (preparedFor != null && !deferManifest) File.Delete(FileIn(p.Id, "preparation-routes.json"));
        using var scope = services.CreateScope();
        var report = new ProgressSink(update => progress[p.Id] = new(update.Stage,update.Detail,update.Completed,update.Total,true));
        var writer = localBuild ? StudioModelCalls.CacheOnly : Writer(scope);
        var preparation = PreparationWriter(writer);
        BenchmarkReview? firstReview=null;
        if (preparedFor != null && !localBuild && !reviewEdit && !deferCommit)
        {
            if (draft.IncludesCompleteSource && draft.Literary?.SourceHash==source.Sha256 &&
                draft.Direction==null && draft.DecisionReview==null)
            {
                var reference=await BenchmarkReview.ReferenceAsync(benchmarkBook,
                    scope.ServiceProvider.GetService<PostgresReadingStore>(),token);
                draft=await BenchmarkReview.PrepareAsync(draft,source,roles,reference,preparation,
                    AnalysisCache(p,"benchmark-cache"),report,token);
                firstReview=draft.BenchmarkReview;
            }
            draft = await LiteraryDirection.PrepareAsync(draft,source,preparation,
                AnalysisCache(p,"direction-cache"),report,token,firstReview?.Priorities);
            var beforeRevision=draft;
            draft = await LiterarySpecialists.PrepareAsync(draft,source,roles,preparation,
                AnalysisCache(p,"thread-cache"),report,token);
            draft=await PrepareThemeStudyAsync(p,draft,source,preparation,report,token);
            draft = await ConsequenceEditing.ImproveAsync(draft,source,roles,preparation,
                AnalysisCache(p,"role-cache"),report,token);
            draft = await AlternativeHistories.DevelopAsync(draft,source,roles,preparation,
                AnalysisCache(p,"thread-cache"),report,token);
            draft = await AmbitionReview.PrepareAsync(draft,source,roles,preparation,
                AnalysisCache(p,"ambition-cache"),report,token);
            draft = await GroupReview.PrepareAsync(draft,source,preparation,
                AnalysisCache(p,"group-cache"),report,token);
            if (firstReview!=null)
            {
                draft=await firstReview.ConfirmAsync(beforeRevision,draft,source,roles,report,token);
                firstReview=draft.BenchmarkReview;
            }
        }
        List<ChapterOpportunity>? opportunities = null;
        if (draft.IncludesCompleteSource)
        {
            if (sectionWork is { IsCompleted: false })
                report.Report(new("Checking chapter discoveries",0,source.Chapters.Count,"Waiting for the chapter choices prepared alongside the world."));
            opportunities = await (sectionWork ?? PrepareSectionsAsync(p,source,draft,preparation,report,ImportConcurrency(),token));
        }
        draft = await FullBookAmbience.ApplyAsync(draft,preparation,AnalysisCache(p,"sound-cache"),report,token,source.WorldHints,
            manifestDirectory: FileIn(p.Id,"sound-cache"));
        draft = await ManuscriptGeography.PrepareAsync(draft,source,preparation,cityGazetteerPath,
            AnalysisCache(p,"geography-cache"),report,token,allowProvider:preparedFor is not null);
        if (firstReview!=null) draft=firstReview.Finish(draft);
        Save(DraftPath(p),draft);
        EditionCompiler.WriteVersion(Path.Combine(Folder(p.Id), "editions"), version, p.BookId, p.Edition, p.Title, p.Author, draft, source, roles);
        var directory = BuildPath(p with { Build=revision });
        if (ProjectImport(p.Id) is { } projectImport)
            Save(Path.Combine(directory, "authoring", BookProjectImporter.ReceiptName), projectImport);
        if (Revision(p.Id) is { } sourceRevision)
            Save(Path.Combine(directory, "authoring", RevisionFile), sourceRevision);
        if (opportunities is not null)
        {
            SourceOpportunities.Bind(directory,source,opportunities,draft);
            await SourceSpeech.ApplyAsync(directory,writer,AnalysisCache(p,"dialogue-cache"),report,token,ImportConcurrency());
        }
        if (draft.IncludesCompleteSource) await RestoreArtworkRoutesAsync(p, source, directory, token);
        if (cast != null) await cast.ApplyAsync(directory, token);
        IReadOnlyList<ArtworkPlacement>? artwork = null;
        if (p.HasApprovedArtwork)
        {
            report.Report(new("Placing approved artwork", 0, 0, "Checking the chapter, viewpoint and text of each placement."));
            artwork = await ApprovedArtwork.ApplyAsync(FileIn(p.Id, ApprovedArtwork.InputName), directory, token);
        }
        else if (p.Illustrated)
        {
            var illustrator = scope.ServiceProvider.GetRequiredService<StudioIllustrator>();
            var cache = AnalysisCache(p,"media-cache");
            if (personal) await illustrator.IllustrateUploadAsync(directory,cache,report,token,cacheOnly: localBuild);
            else await illustrator.IllustrateRevisionAsync(directory,cache,FileIn(p.Id,"media-cache"),report,token,cacheOnly: localBuild);
        }
        var sounds = SoundFolder(p);
        if (sounds != null)
            await EditionSoundFiles.WriteAsync(directory,sounds,token);
        if (!personal) await TeaserSequence.CopyAsync(Folder(p.Id), directory, p.BookId, token);
        await GeographyAgent.PrepareBuildAsync(directory,FileIn(p.Id,"project-input"),token);
        var (edition, verified) = personal && sounds == null
            ? (null, Numa.Core.StoryPackage.Load(directory))
            : LoadBuild(directory, p);
        var detail = draft.IncludesCompleteSource ? CompleteEditionCoverage.Verify(directory,verified,source,draft,p.Illustrated && artwork is null)
            : "The edition passed coherence and story engine checks.";
        report.Report(new("Playtesting the edition", 0, 1, "Following routes and checking what choices leave in the saved reading."));
        var register = draft.IncludesCompleteSource ? FullBookCompiler.ReadCastIdentities(Folder(p.Id),source) : null;
        var playtest = (await EditionPlaytest.RunAsync(verified,draft,token,source,register)) with
        {
            Artwork = artwork
        };
        var built = p with { Build = revision, PendingCompleteBook = null, PreparedFor = null };
        if (!personal && edition is not null && scope.ServiceProvider.GetService<FoleyImporter>() is { } foley)
        {
            report.Report(new("Preparing Foley",0,edition.Book.Scenes.Count,"Matching approved recordings to audible scene cues."));
            detail+=" "+await PrepareFoleyAsync(built,edition,foley,!localBuild,token);
        }
        playtest=playtest with {Effort=ImportMeasurement.Snapshot()};
        Save(FileIn(p.Id, "project.json"), SaveReviewedBuild(built, playtest, edition));
        if (preparedFor != null && deferManifest) File.Delete(FileIn(p.Id, "preparation-routes.json"));
        return new("Ready to play", $"{detail} Playtested {playtest.RoutesCompleted} routes.");
    }
    internal async Task<ShelfComparison> CompareShelfAsync(Guid id, string expected, CancellationToken token)
    {
        if (personal) throw new InvalidOperationException("Personal uploads require catalogue review in Numa.");
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var project = Project(id);
            if (project.Build is null || project.Build != expected || project.Review is not { } review || review.Build != expected)
                throw new InvalidOperationException("Reload and review the current build first.");
            var (candidate, _) = LoadBuild(BuildPath(project), project);
            if (candidate.PublicationFingerprint() != review.Fingerprint)
                throw new InvalidDataException("This edition changed after review. Rebuild and review it again.");
            await EnsureDatabaseAsync();
            using var scope = services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<PostgresReadingStore>();
            var live = ShelfComparison.ReadCurrent(await store.LoadTitleAsync(project.BookId, token: token));
            var manifest = live == null ? null : await store.EditorialFileAsync(project.BookId, live.Book.Edition,
                "authoring/adaptation.json", token);
            var manuscript = live == null ? null : ShelfComparison.ManuscriptHash(
                await store.EditorialFileAsync(project.BookId, live.Book.Edition, "references.json", token),
                project.BookId, live.Book.Edition);
            var publishable = live == null || Version.Parse(project.Edition) > Version.Parse(live.Book.Edition) ||
                project.Edition == live.Book.Edition && review.Fingerprint == live.PublicationFingerprint();
            return new(expected, live?.Book.Edition, live?.Digest, ShelfComparison.AdaptationHash(manifest),
                candidate.Digest, publishable, ShelfChanges.Compare(live?.Book, candidate.Book, token))
                { ManuscriptSha256 = manuscript };
        }
        finally { gate.Release(); }
    }

    public async Task<StudioProject> PublishAsync(Guid id, string expected, string? shelfEdition = null,
        string? shelfDigest = null, CancellationToken token = default)
    {
        if (personal) throw new InvalidOperationException("Personal uploads require catalogue review in Numa.");
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var p = Project(id);
            if (p.Build is null || p.Build != expected) throw new InvalidOperationException("Reload and review the current build first.");
            var review = PublicationReadiness.VerifyReviewedBuild(BuildPath(p), p);
            await EnsureDatabaseAsync();
            using var scope = services.CreateScope();
            var foley=scope.ServiceProvider.GetService<FoleyImporter>();
            await scope.ServiceProvider.GetRequiredService<PostgresReadingStore>().PublishEditionAsync(
                BuildPath(p), expectedFingerprint: review.Fingerprint,
                expectedCurrentEdition: shelfEdition, expectedCurrentDigest: shelfDigest, token: token,
                prepare:foley is null ? null : (edition,ct)=>PublishFoleyAsync(p,edition,foley,ct));
            var published = p with { Published = p.Build };
            Save(FileIn(id, "project.json"), published);
            return published;
        }
        finally { gate.Release(); }
    }
    private static string[] Names(string value) => value.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex Slug();
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")] private static partial Regex BookKey();
    private sealed class ProgressSink(Action<StudioProgress> report) : IProgress<StudioProgress>
    {
        public void Report(StudioProgress value) => report(value);
    }
}

