using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Core;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record ManuscriptWorldHint(string Focus, string Quote);
internal sealed record BookProjectReference(string Path, string Sha256);
internal sealed record BookProjectReceipt(int Version, string Manuscript, IReadOnlyList<BookProjectReference> References,
    int CastProfiles, int WorldRecords, int WorldEvidence, int ArtworkPlacements, int Recordings)
{
    public IReadOnlyList<string> MissingArchiveReports { get; init; } = [];
    public string? HistoricalProfileReviewSha256 { get; init; }
    public string? SoundPlacements { get; init; }
}

internal sealed class BookProjectImporter(BookProjectFiles files, string directory, ISoundCatalogueStore? soundLibrary=null)
{
    internal const string ReceiptName = "project-import.json";
    internal const int MaximumReferenceBytes = 4 * 1024 * 1024;
    internal const int MaximumReferences = 1024;
    private const int MaximumWorldHintsPerChapter = 96;
    private readonly Dictionary<string, BookProjectReference> references = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, JsonElement> json = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, IReadOnlyList<ManuscriptWorldHint>> hints = [];
    private readonly Dictionary<int, List<string>> worldFingerprints = [];
    private readonly List<IFormFile> recordings = [];
    private string SnapshotPath(string path) => Path.Combine(directory, "project-input", path.Replace('/', Path.DirectorySeparatorChar));
    private long referenceBytes;
    private ImportedBook source = null!;
    private Dictionary<int, string> chapters = null!;
    private int worldRecords;

    internal async Task<ImportedBook> ImportWorldAsync(ImportedBook manuscript, CancellationToken token,
        string indexPath = "index.json")
    {
        try
        {
            source = manuscript;
            chapters = source.Chapters.ToDictionary(c => c.Number, c => string.Join("\n\n", c.Paragraphs.Select(p => p.Text)));
            var index = await RegisterAsync(indexPath, "world-index", 3, token);
            var path = String(Property(index, "source"), "path") ?? manuscript.FileName;
            await WorldAsync(indexPath, path, token);
            await File.WriteAllBytesAsync(Path.Combine(directory, ReceiptName), JsonSerializer.SerializeToUtf8Bytes(
                new BookProjectReceipt(1, path, references.Values.ToArray(), 0, worldRecords, hints.Values.Sum(list => list.Count), 0, 0),
                StudioWorkspace.Json), token);
            return WithWorldEvidence();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or DecoderFallbackException)
        {
            throw new InvalidDataException($"The world ZIP has invalid index data. {ex.Message}", ex);
        }
    }

    private ImportedBook WithWorldEvidence() => source with
    {
        WorldHints = hints,
        WorldFingerprints = worldFingerprints.ToDictionary(pair => pair.Key,
            pair => ManuscriptCast.Hash(pair.Value.Order(StringComparer.Ordinal).ToArray()))
    };

    internal async Task<(ImportedBook Source, string? BookId, string? CastDigest, bool Artwork, IReadOnlyList<IFormFile> Recordings)> ImportAsync(
        CancellationToken token, bool useOcr, bool useCast, bool useArtwork)
    {
        try
        {
            var index = await RegisterAsync("index.json", "project-index", 2, token);
            var manuscript = index.GetProperty("source");
            var path = Required(manuscript, "path");
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".md" or ".pdf" or ".docx"))
                throw new InvalidDataException("The project index must identify a Markdown, PDF or DOCX manuscript.");
            var original = Path.Combine(directory, "original" + extension);
            await CopyAsync(files.Get(path, extension == ".md" ? ManuscriptImporter.MaximumTextBytes : ManuscriptImporter.MaximumUploadBytes),
                original, token);
            source = (await ManuscriptImporter.ImportAsync(original, token, useOcr)) with
            {
                FileName = Path.GetFileName(path)
            };
            CheckSource(manuscript, path);
            source = source with
            {
                DocumentTitle = Short(index, "title", 200) ?? source.DocumentTitle,
                DocumentAuthor = Short(index, "author", 160) ?? source.DocumentAuthor
            };
            chapters = source.Chapters.ToDictionary(c => c.Number, c => string.Join("\n\n", c.Paragraphs.Select(p => p.Text)));
            var registers = Property(index, "registers");
            var world = String(registers, "world") ?? String(manuscript, "register");
            if (world != null)
                await WorldAsync(world, path, token);
            var mapReference=String(registers,"readingMap");
            if (mapReference!=null && mapReference!=GeographyAgent.Register)
                throw new InvalidDataException($"Expected the reading map under {GeographyAgent.Register}.");
            if (mapReference!=null || files.Find(GeographyAgent.Register, MaximumReferenceBytes) != null)
            {
                var map=await JsonAsync(GeographyAgent.Register,token);
                if (String(map,"atlas") is { } atlas)
                {
                    if (atlas!="locations-map.json") throw new InvalidDataException("Unexpected geographic atlas filename.");
                    await DocumentAsync(GeographyAgent.Atlas,token);
                }
            }
            if (String(registers, "chapterCrosswalk") is { } crosswalk)
                await RegisterAsync(crosswalk, "chapter-crosswalk", 2, token);
            var missingReports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var area in Items(index, "areas"))
            foreach (var link in Items(area, "links"))
            {
                if (String(link, "path") is not { } document || !Path.GetExtension(document).Equals(".md", StringComparison.OrdinalIgnoreCase) ||
                    document.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
                // Historical reports are optional only as archive links. A required
                // reference to the same file still goes through the strict reader.
                if (String(area, "id") == "exports-and-audits" &&
                    document.StartsWith("output/history/", StringComparison.OrdinalIgnoreCase) &&
                    files.Find(document, MaximumReferenceBytes) is null)
                {
                    if (missingReports.Add(document) && missingReports.Count > MaximumReferences)
                        throw new InvalidDataException("The project contains too many missing archive reports.");
                    continue;
                }
                await DocumentAsync(document, token);
            }
            if (String(index, "instructions") is { } instructions) await DocumentAsync(instructions, token);

            string? historicalReview = null;
            (int Count, string? Digest) cast = (0, null);
            if (String(registers, "cast") is { } castRegister)
            {
                var castIndex = await RegisterAsync(castRegister, "cast-index", 2, token);
                historicalReview = CheckCastSource(castIndex, path, world, String(index, "bookId"));
                cast = await CastAsync(castIndex, useCast, token);
            }
            var artwork = String(registers, "artwork") is { } artPath
                ? await ArtworkAsync(artPath, useArtwork, token) : 0;
            var soundPlacements = String(registers, "sounds");
            IReadOnlyDictionary<int,IReadOnlyList<SoundPerformance>>? reviewed=null;
            if (soundPlacements is not null)
            {
                var sounds = await RegisterAsync(soundPlacements, "sound-placements", 1, token);
                reviewed=ProjectSoundDirection.Validate(sounds, Required(index, "bookId"), path, source.Sha256, chapters, token);
            }
            foreach (var item in Items(index, "soundFiles"))
            {
                var name = item.GetString() ?? throw new InvalidDataException("Each sound file must be a project-relative path.");
                if (recordings.Count == StoryRecording.MaximumFiles)
                    throw new InvalidDataException("Use up to 64 sound recordings per project.");
                var target = SnapshotPath(name);
                var entry = files.Get(name, StoryRecording.MaximumBytes);
                if (recordings.Sum(r => r.Length) + entry.Length > StoryRecording.MaximumTotalBytes)
                    throw new InvalidDataException("Use up to 64 MiB total for project sound recordings.");
                await CopyAsync(entry, target, token);
                recordings.Add(new LocalRecording(target, entry.Length));
            }
            await ImportTeasersAsync(index, token);
            if (soundLibrary!=null && Short(index,"bookId",64) is { } soundBook)
                await AuditImportedSoundsAsync(soundBook,reviewed,soundLibrary,token);
            var receipt = new BookProjectReceipt(1, path, references.Values.ToArray(), cast.Count, worldRecords,
                hints.Values.Sum(list => list.Count), artwork, recordings.Count)
            {
                MissingArchiveReports = missingReports.Order(StringComparer.Ordinal).ToArray(),
                HistoricalProfileReviewSha256 = historicalReview,
                SoundPlacements = soundPlacements
            };
            await File.WriteAllBytesAsync(Path.Combine(directory, ReceiptName),
                JsonSerializer.SerializeToUtf8Bytes(receipt, StudioWorkspace.Json), token);
            return (WithWorldEvidence(), Short(index, "bookId", 64),
                cast.Digest, artwork > 0 && useArtwork, recordings);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or DecoderFallbackException)
        {
            throw new InvalidDataException($"The book project has invalid index data. {ex.Message}", ex);
        }
    }

    private sealed record SourceSoundEdition(BookEdition Book,string Digest) : ISoundEdition;

    private async Task AuditImportedSoundsAsync(string id,
        IReadOnlyDictionary<int,IReadOnlyList<SoundPerformance>>? reviewed,ISoundCatalogueStore library,CancellationToken token)
    {
        // Use only the already parsed chapters and checked register. Scene IDs
        // for the private pass have no meaning in the later compiled edition.
        var book=new BookEdition {Id=id,Edition="source"};
        var events=new List<SoundPerformance>();
        foreach (var (number,passage) in chapters)
        {
            token.ThrowIfCancellationRequested();
            var scene=new Scene { Id=$"section-{number}", Chapter=number, Passage=passage,
                ViewpointId=FullBookCompiler.BaselineId };
            book.Scenes.Add(scene);
            if (reviewed?.GetValueOrDefault(number) is { } placements)
                events.AddRange(placements.Select(p=>p with {SceneId=scene.Id}));
        }
        try
        {
            var report=await FoleyPreparation.AuditSourceAsync(new SourceSoundEdition(book,source.Sha256),
                SoundDirector.ImportNeeds(book,token),events,library,token);
            await File.WriteAllBytesAsync(Path.Combine(directory,"sound-review-import.json"),
                JsonSerializer.SerializeToUtf8Bytes(report,StudioWorkspace.Json),token);
        }
        catch(Exception ex) when (FoleyImporter.Unavailable(ex))
        {
            // A disconnected catalogue cannot invalidate a checked project.
            // Studio rechecks after compilation, including map and cast data.
        }
    }

    internal async Task<TeaserSequence> ImportTeasersOnlyAsync(CancellationToken token)
    {
        var index = await RegisterAsync("index.json", "project-index", 2, token, includeViews: false);
        return await ImportTeasersAsync(index, token)
            ?? throw new InvalidDataException("This project has no approved Shop teaser sequence.");
    }

    private async Task<TeaserSequence?> ImportTeasersAsync(JsonElement index, CancellationToken token)
    {
        try
        {
            if (String(Property(index, "registers"), "teasers") is not { } path) return null;
            var register = await RegisterAsync(path, "teaser-index", 1, token, includeViews: false);
            if (Required(register, "pathBase") != "project-root" ||
                Required(register, "bookId") != Short(index, "bookId", 64))
                throw new InvalidDataException("The teaser register must use the project root and the project's book ID.");

            var shop = Property(register, "shop");
            if (shop.ValueKind == JsonValueKind.Undefined) return null;
            if (shop.ValueKind != JsonValueKind.Array || shop.GetArrayLength() > ShopPreviewPackage.MaxScenes)
                throw new InvalidDataException($"Use a Shop array with up to {ShopPreviewPackage.MaxScenes} scenes.");
            var frames = shop.EnumerateArray().Select(item => new EditionTeaser.Frame(
                Integer(item, "image") ?? 0, Required(item, "text"), Required(item, "sha256"), String(item, "videoSha256"))).ToArray();
            EditionTeaser.ValidateFrames(frames);

            // Only a reviewed video hash authorizes a film. Ignore private prompt paths, masters and working files.
            var videos = new Dictionary<int, string>();
            if (frames.Any(frame => frame.VideoSha256 != null))
            {
                foreach (var film in Items(register, "films"))
                {
                    var number = Property(film, "number");
                    if (number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var image) ||
                        !frames.Any(frame => frame.Image == image && frame.VideoSha256 != null)) continue;
                    if (!videos.TryAdd(image, Required(film, "shopVideo")))
                        throw new InvalidDataException($"Multiple films claim Shop scene {image}.");
                }
            }

            for (var i = 0; i < frames.Length; i++)
            {
                var frame = frames[i];
                await StageTeaserAsync(Required(shop[i], "poster"), $"scene-{frame.Image}.jpg", frame.Sha256, token);
                if (frame.VideoSha256 is not { } hash) continue;
                if (!videos.TryGetValue(frame.Image, out var video))
                    throw new InvalidDataException($"Missing reviewed film for Shop scene {frame.Image}.");
                await StageTeaserAsync(video, $"scene-{frame.Image}.mp4", hash, token);
            }
            var intro = await ImportIntroAsync(Property(register, "intro"), token);
            var sequence = new TeaserSequence(intro == null ? 1 : 2, Required(register, "bookId"), frames)
            {
                Intro = intro
            };
            await sequence.WriteManifestAsync(directory, token);
            return sequence;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or DecoderFallbackException)
        {
            throw new InvalidDataException($"The project has an invalid teaser register. {ex.Message}", ex);
        }
    }

    private async Task<TeaserIntro?> ImportIntroAsync(JsonElement register, CancellationToken token)
    {
        if (register.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
        var intro = new TeaserIntro(String(register, "voiceoverSha256"), String(register, "scoreSha256"),
            String(register, "subtitlesSha256"));
        intro.Validate();
        foreach (var name in TeaserIntro.TrackNames)
        {
            var key = Path.GetFileNameWithoutExtension(name);
            if (intro.HashFor(name) is { } hash)
                await StageTeaserAsync(Required(register, key), name, hash, token);
            else if (String(register, key) != null)
                throw new InvalidDataException($"Missing reviewed checksum for {name}.");
        }
        return intro;
    }

    private async Task StageTeaserAsync(string path, string name, string hash, CancellationToken token)
    {
        if (!Path.GetExtension(path).Equals(Path.GetExtension(name), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Expected a {Path.GetExtension(name)} file for {name}.");
        var entry = files.Get(path, TeaserMedia.Limit(name));
        var bytes = new byte[entry.Length];
        using (var buffer = new MemoryStream(bytes)) await entry.CopyAsync(buffer, token);
        TeaserMedia.Check(bytes, hash, name);
        var folder = Directory.CreateDirectory(Path.Combine(directory, TeaserSequence.DirectoryName));
        await using var target = new FileStream(Path.Combine(folder.FullName, name), FileMode.CreateNew, FileAccess.Write);
        await target.WriteAsync(bytes, token);
    }

    private void CheckSource(JsonElement metadata, string manuscript)
    {
        if (String(metadata, "path") is { } path && !path.Equals(manuscript, StringComparison.OrdinalIgnoreCase) ||
            String(metadata, "sha256") is { } hash && !hash.Equals(source.Sha256, StringComparison.OrdinalIgnoreCase) ||
            Integer(metadata, "chapterCount") is { } count && count != source.Chapters.Count)
            throw new InvalidDataException("A project register points to a different manuscript, chapter count or source checksum.");
    }

    private async Task WorldAsync(string world, string manuscript, CancellationToken token)
    {
        var index = await RegisterAsync(world, "world-index", 3, token);
        CheckSource(Property(index, "source"), manuscript);
        var documents = Items(index, "documents").ToDictionary(item => Required(item, "id"), item => Required(item, "path"),
            StringComparer.OrdinalIgnoreCase);
        var chapterDocuments = new Dictionary<int, HashSet<string>>();
        foreach (var entry in Items(index, "chapters"))
        {
            var number = Integer(entry, "chapter") ?? 0;
            if (!chapters.ContainsKey(number) || !chapterDocuments.TryAdd(number, Items(entry, "documents")
                    .Select(item => item.GetString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase)) ||
                chapterDocuments[number].Any(id => !documents.ContainsKey(id)))
                throw new InvalidDataException("The world index contains an unknown or duplicate chapter or document.");
        }
        foreach (var (id, document) in documents)
        {
            await DocumentAsync(document, token);
            AddWorldFingerprint(chapterDocuments.Where(pair => pair.Value.Contains(id)).Select(pair => pair.Key),
                id + ":" + references[document].Sha256);
        }
        if (String(index, "entryPoint") is { } entryPoint) await DocumentAsync(entryPoint, token);

        if (String(index, "records") is { } records)
        {
            var worldRecordsIndex = await RegisterAsync(records, "world-register", 2, token);
            foreach (var domain in Items(worldRecordsIndex, "domains"))
            {
                var id = Required(domain, "id");
                if (String(domain, "markdownView") is { } markdown) await DocumentAsync(markdown, token);
                foreach (var table in Items(domain, "tables"))
                foreach (var row in Items(table, "records"))
                {
                    if (++worldRecords > 16000) throw new InvalidDataException("The world register contains too many records.");
                    var kind = Required(table, "kind");
                    var scoped = Items(row, "evidence").Select(e => Integer(e, "chapter"))
                        .Concat(Items(row, "chapters").Select(c => c.TryGetInt32(out var number) ? number : (int?)null))
                        .OfType<int>().Where(chapters.ContainsKey).Distinct().ToArray();
                    AddWorldFingerprint(scoped.Length == 0 ? chapterDocuments.Where(pair => pair.Value.Contains(id)).Select(pair => pair.Key) : scoped,
                        ManuscriptCast.Hash(new { id, kind, row }));
                    if (Focus(kind) is not { } focus) continue;
                    foreach (var evidence in Items(row, "evidence"))
                        if (Integer(evidence, "chapter") is { } number &&
                            chapterDocuments.GetValueOrDefault(number)?.Contains(id) != false &&
                            String(evidence, "quote") is { } quote)
                            AddHint(number, focus, ManuscriptImporter.VisibleMarkdown(quote));
                    var observed = new[] { String(row, "name"), String(row, "position"), String(row, "setting") };
                    foreach (var chapter in Items(row, "chapters"))
                        if (chapter.TryGetInt32(out var number) && chapterDocuments.GetValueOrDefault(number)?.Contains(id) != false)
                            foreach (var phrase in observed.OfType<string>())
                                AddHint(number, focus, ManuscriptImporter.VisibleMarkdown(phrase));
                }
            }
        }
        if (String(index, "mapAtlas") is { } atlasPath)
        {
            var atlas = await RegisterAsync(atlasPath, "location-atlas", 1, token);
            foreach (var place in Items(atlas, "places"))
            {
                var sections = Items(place, "chapters").Select(chapter => chapter.GetInt32()).ToArray();
                AddWorldFingerprint(sections, ManuscriptCast.Hash(place));
                foreach (var number in sections) AddHint(number, "place and travel", Required(place, "name"));
            }
        }
    }

    private void AddWorldFingerprint(IEnumerable<int> sections, string fingerprint)
    {
        foreach (var number in sections.Where(chapters.ContainsKey))
        {
            if (!worldFingerprints.TryGetValue(number, out var chapter)) worldFingerprints[number] = chapter = [];
            chapter.Add(fingerprint);
        }
    }

    private void AddHint(int chapter, string focus, string evidence)
    {
        if (evidence.Length is < 4 or > 180 || !chapters.TryGetValue(chapter, out var text) ||
            !ContainsPhrase(text, evidence)) return;
        if (!hints.TryGetValue(chapter, out var existing)) hints[chapter] = existing = new List<ManuscriptWorldHint>();
        var target = (List<ManuscriptWorldHint>)existing;
        var hint = new ManuscriptWorldHint(focus, evidence);
        if (target.Count < MaximumWorldHintsPerChapter && !target.Contains(hint)) target.Add(hint);
    }

    internal static bool ContainsPhrase(string text, string phrase)
    {
        if (phrase.Length == 0) return false;
        for (var start = 0; start <= text.Length - phrase.Length;)
        {
            var at = text.IndexOf(phrase, start, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;
            var end = at + phrase.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) &&
                (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
            start = end;
        }
        return false;
    }

    private static string? Focus(string kind) => kind switch
    {
        "place" or "route" or "venue" or "institution" or "connection" or "room" => "place and travel",
        "sensory-boundary" or "viewpoint-condition" => "sensory access and physical limits",
        "weather" or "landscape" or "seasonal-context" => "weather and surroundings",
        "object" or "persistent-local-consequence" => "objects and persistent consequences",
        "interface" => "observable capabilities",
        "event" or "recurrence" or "local-rhythm" or "local-workflow" => "timing and local routines",
        "information-flow" => "witnesses and information flow",
        "ordinary-choice-context" => "practical choices",
        _ => null
    };

    private string? CheckCastSource(JsonElement index, string manuscript, string? world, string? bookId)
    {
        var review = Property(index, "profileReview");
        if (String(review, "source") is { } reviewed && !reviewed.Equals(manuscript, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The cast review points to another manuscript.");
        if (Property(review, "historical").ValueKind != JsonValueKind.True)
        {
            CheckSource(review, manuscript);
            return null;
        }
        // A previous review is provenance only. Require a separate world register
        // already verified by WorldAsync against the actual manuscript.
        if (world == null || bookId == null || String(index, "sourceIndex") != world ||
            String(json[world], "bookId") != bookId || Required(review, "source") != manuscript)
            throw new InvalidDataException("A historical cast review needs a current source index for this book.");
        var current = Property(json[world], "source");
        var hash = Required(review, "sha256");
        if (Required(current, "path") != manuscript || Integer(current, "chapterCount") != source.Chapters.Count ||
            !source.Sha256.Equals(Required(current, "sha256"), StringComparison.OrdinalIgnoreCase) ||
            hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Check the current source index and historical cast review checksum.");
        return hash;
    }

    private async Task<(int, string?)> CastAsync(JsonElement index, bool stage, CancellationToken token)
    {
        var people = new List<(JsonElement Character, BookProjectReference Register)>();
        foreach (var group in Items(index, "groups"))
        {
            var groupPath = Required(group, "register");
            var register = await RegisterAsync(groupPath, "cast-group", 2, token);
            foreach (var character in Items(register, "characters"))
            {
                if (people.Count == 512) throw new InvalidDataException("Use up to 512 cast profiles per book project.");
                people.Add((character, references[groupPath]));
            }
        }
        if (!stage || people.Count == 0) return (people.Count, null);
        var aliasesByPerson = CastAliases(index, people.Select(p => p.Character).ToArray(), token);
        var entries = new List<object>();
        var target = Path.Combine(directory, PersonalUploadInput.CastPackage);
        using (var output = ZipFile.Open(target, ZipArchiveMode.Create))
        {
            long total = 0;
            for (var i = 0; i < people.Count; i++)
            {
                var (person, register) = people[i];
                var name = Required(person, "name");
                var profile = Required(person, "profile");
                var folder = $"character-{i + 1:D3}/";
                var profileText = await DocumentAsync(profile, token);
                if (!FirstLine(profileText).Equals("# " + name, StringComparison.Ordinal))
                    throw new InvalidDataException($"The cast register name does not match the heading in {profile}.");
                // Archive the bytes already fingerprinted, even if the author
                // saves another edit while the rest of the cast is imported.
                var saved = new FileInfo(SnapshotPath(references[profile].Path));
                if (saved.Length > 128 * 1024) throw new InvalidDataException($"The profile {profile} exceeds 128 KiB.");
                total += await AddEntryAsync(output, folder + "profile.md", new(saved.Length, saved.OpenRead), token);
                var aliases = aliasesByPerson[i];
                var portraits = new List<object>();
                var single = String(person, "lookSelection") == "single-look";
                var selected = single
                    ? Items(person, "mugshots").Where(item => String(item, "id") == String(person, "defaultMugshotId")).ToArray()
                    : Items(person, "mugshots").Where(item => Items(item, "chapters").Any()).ToArray();
                var uniqueChapters = selected.SelectMany(item => Items(item, "chapters")).Select(item => item.GetInt32())
                    .GroupBy(chapter => chapter).Where(group => group.Count() == 1 && chapters.ContainsKey(group.Key))
                    .Select(group => group.Key).ToHashSet();
                for (var j = 0; j < selected.Length; j++)
                {
                    var mugshot = selected[j];
                    var image = Required(mugshot, "path");
                    var assigned = Items(mugshot, "chapters").Select(item => item.GetInt32()).Where(uniqueChapters.Contains).ToArray();
                    if (!single && assigned.Length == 0) continue;
                    var file = folder + $"portrait-{j + 1:D2}" + ImageExtension(image);
                    total += await AddEntryAsync(output, file, files.Get(image, 8 * 1024 * 1024), token);
                    if (single) portraits.Add(new { file, fromChapter = 1, toChapter = int.MaxValue });
                    else foreach (var chapter in assigned) portraits.Add(new { file, fromChapter = chapter, toChapter = chapter });
                }
                if (total > CastPackage.MaximumUploadBytes) throw new InvalidDataException("Project cast references exceed 128 MiB.");
                var origin = ProfileOrigin.FromRegister(person, name, profile, register, chapters);
                entries.Add(new { profile = folder + "profile.md", aliases, portraits, origin });
            }
            await WriteManifestAsync(output, "cast.json", new { version = 2, characters = entries }, token);
        }
        return (people.Count, await CastPackage.ValidateAndIndexAsync(target, token));
    }

    private List<string>[] CastAliases(JsonElement index, JsonElement[] people, CancellationToken token)
    {
        var names = people.Select(person => Required(person, "name")).ToArray();
        var blocked = Items(index, "disambiguation").SelectMany(item => Items(item, "terms"))
            .Select(item => StudioSource.Key(item.GetString() ?? "")).Concat(names.Select(StudioSource.Key))
            .ToHashSet(StringComparer.Ordinal);
        var firstNames = names.Select(name => name.Split(' ')[0]).ToArray();
        var firstCounts = firstNames.CountBy(StudioSource.Key).ToDictionary(StringComparer.Ordinal);
        var owners = new Dictionary<string, int>(StringComparer.Ordinal);
        var aliases = new List<string>[people.Length];
        // Resolve claims across every group before guessing any short names. Private
        // disclosure names and chapter-specific mentions are not global aliases.
        for (var i = 0; i < people.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            aliases[i] = [];
            if (Property(people[i], "aliases") is { ValueKind: JsonValueKind.Array } supplied &&
                supplied.GetArrayLength() > CastPackage.MaximumAliases)
                throw new InvalidDataException($"Use up to {CastPackage.MaximumAliases} aliases for {names[i]}.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in Items(people[i], "aliases"))
            {
                if (item.GetString() is not { } text || !StudioSource.Short(text, 120) || text.Any(char.IsControl)) continue;
                var alias = text.Trim();
                var key = StudioSource.Key(alias);
                if (key.Length == 0 || blocked.Contains(key)) continue;
                if (!owners.TryAdd(key, i) && owners[key] != i)
                {
                    blocked.Add(key);
                    continue;
                }
                if (seen.Contains(key) || !chapters.Values.Any(chapter => ContainsPhrase(chapter, alias))) continue;
                seen.Add(key);
                aliases[i].Add(alias);
            }
        }
        for (var i = 0; i < people.Length; i++)
        {
            aliases[i].RemoveAll(alias => blocked.Contains(StudioSource.Key(alias)));
            var first = firstNames[i];
            var key = StudioSource.Key(first);
            if (aliases[i].Count < CastPackage.MaximumAliases && key.Length > 0 && firstCounts[key] == 1 &&
                !blocked.Contains(key) && !owners.ContainsKey(key) &&
                Items(people[i], "mentions").Any(m => String(m, "kind") == "linked" && String(m, "text") is { } mention &&
                    (mention.Equals(first, StringComparison.OrdinalIgnoreCase) || mention.Equals(names[i], StringComparison.OrdinalIgnoreCase))) &&
                chapters.Values.Any(chapter => ContainsPhrase(chapter, first)))
                aliases[i].Add(first);
        }
        return aliases;
    }

    // The artwork ZIP has one flat namespace. Count distinct archive entries,
    // not placements, because alternate views can share one photograph.
    internal sealed class ArtworkNames
    {
        private readonly HashSet<string> files = new(StringComparer.OrdinalIgnoreCase);

        internal string Allocate(string image)
        {
            BookProjectFiles.CheckPath(image);
            var file = Path.GetFileName(image);
            var extension = ImageExtension(image);
            if (ApprovedArtwork.ValidImageName(file) && files.Add(file)) return file;
            var sequence = files.Count + 1;
            do { file = $"project-image-{sequence++:D4}" + extension; } while (!files.Add(file));
            return file;
        }
    }

    private async Task<int> ArtworkAsync(string path, bool stage, CancellationToken token)
    {
        var index = await RegisterAsync(path, "artwork-index", 2, token);
        var assets = new List<(string Path, string File)>();
        var pictures = new List<ApprovedArtwork.Picture>();
        var imageNames = new ArtworkNames();
        void Place(ApprovedArtwork.Picture picture)
        {
            if (pictures.Count >= ApprovedArtwork.MaximumPlacements || picture.Chapter is int number && !chapters.ContainsKey(number))
                throw new InvalidDataException("Artwork exceeds the placement limit or references an unknown chapter.");
            pictures.Add(picture);
        }
        ApprovedArtwork.Picture Add(string image, int? chapter = null, string? anchor = null, string? alt = null, string? side = null,
            string? hash = null, string? viewpoint = null, IReadOnlyList<string>? sceneIds = null)
        {
            var file = imageNames.Allocate(image);
            assets.Add((image, file));
            var picture = new ApprovedArtwork.Picture(file, hash, chapter, viewpoint, anchor, alt, side, sceneIds);
            Place(picture);
            return picture;
        }
        if (String(index, "cover") is { } cover) Add(cover);
        foreach (var plate in Items(index, "chapterPlates"))
            Add(Required(plate, "image"), Integer(plate, "chapter") ?? 0, hash: String(plate, "sha256"),
                viewpoint: String(plate, "viewpoint"));
        if (String(index, "insetPlacements") is { } insetsPath)
        {
            var insets = await JsonAsync(insetsPath, token);
            if (Integer(insets, "version") is not (1 or 2))
                throw new InvalidDataException("Use a supported artwork inset register version.");
            if (String(insets, "sha256") is { } hash && !hash.Equals(source.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The artwork inset register belongs to a different manuscript revision.");
            foreach (var inset in Items(insets, "insets"))
            {
                // A source line ties an inset to the manuscript; its legacy scene IDs can differ
                // between editions. An authored alternate has only the exact scene references.
                var sceneIds = Property(inset, "sourceLine").ValueKind == JsonValueKind.Number ? []
                    : Items(inset, "sceneIds").Select(id => id.GetString() ?? "").ToArray();
                var primary = Add(BookProjectFiles.RelativeTo(insetsPath, Required(inset, "image")), Integer(inset, "chapter") ?? 0,
                    Required(inset, "afterText"), Required(inset, "alt"), String(inset, "side"), String(inset, "sha256"),
                    String(inset, "viewpoint"), sceneIds.Length > 0 ? sceneIds : null);
                // Each additional use has its own scene and cue, but shares the approved image.
                foreach (var other in Items(inset, "alsoShow"))
                    Place(primary with { SceneIds = [Required(other, "sceneId")], AfterText = Required(other, "afterText"),
                        Side = String(other, "side") ?? primary.Side, Viewpoint = null });
            }
            if (stage && String(insets, "sha256") != null && String(index, "insetReader") is { } reader &&
                pictures.Any(p => p.SceneIds != null))
            {
                var passages = IllustratedPassage.Read(await DocumentAsync(reader, token, insetReader: true));
                var evidence = new IllustratedSource(1, source.Sha256, passages);
                await File.WriteAllBytesAsync(Path.Combine(directory, IllustratedSource.FileName),
                    JsonSerializer.SerializeToUtf8Bytes(evidence, StudioWorkspace.Json), token);
            }
        }
        if (!stage || pictures.Count == 0) return pictures.Count;
        var target = Path.Combine(directory, ApprovedArtwork.InputName);
        using (var output = ZipFile.Open(target, ZipArchiveMode.Create))
        {
            long total = 0;
            foreach (var (image, file) in assets)
            {
                var entry = files.Get(image, ApprovedArtwork.MaximumImageBytes);
                if ((total += entry.Length) > ApprovedArtwork.MaximumUploadBytes)
                    throw new InvalidDataException($"Project artwork exceeds {ApprovedArtwork.MaximumUploadMiB} MiB.");
                await AddEntryAsync(output, file, entry, token);
            }
            await WriteManifestAsync(output, "artwork.json", new { version = 1, pictures }, token);
        }
        await ApprovedArtwork.ValidateAsync(target, token);
        return pictures.Count;
    }

    private static string ImageExtension(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".jpg" or ".jpeg" or ".png" ? extension
            : throw new InvalidDataException($"Use JPEG or PNG artwork for {path}.");
    }

    private async Task<JsonElement> RegisterAsync(string path, string kind, int latest, CancellationToken token,
        bool includeViews = true)
    {
        var value = await JsonAsync(path, token);
        var schema = Required(value, "schema");
        if (schema.Length <= kind.Length + 1 || !schema.EndsWith("." + kind, StringComparison.Ordinal) || Integer(value, "version") is not int version ||
            version < 1 || version > latest || String(value, "pathBase") is not (null or "project-root"))
            throw new InvalidDataException($"Unsupported {kind} schema, version or path base in {path}.");
        if (!includeViews) return value;
        if (String(value, "markdownView") is { } view) await DocumentAsync(view, token);
        if (String(value, "readme") is { } readme) await DocumentAsync(readme, token);
        return value;
    }

    private async Task<JsonElement> JsonAsync(string path, CancellationToken token)
    {
        if (!json.TryGetValue(path, out var value))
        {
            value = JsonSerializer.Deserialize<JsonElement>(await DocumentAsync(path, token), StudioWorkspace.Json);
            if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Expected a JSON object in {path}.");
            json.Add(path, value);
        }
        return value;
    }

    private async Task<string> DocumentAsync(string path, CancellationToken token, bool insetReader = false)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (insetReader ? extension != ".html" : extension is not (".md" or ".json"))
            throw new InvalidDataException($"Expected a Markdown or JSON reference at {path}.");
        if (!references.ContainsKey(path))
        {
            var entry = files.Get(path, MaximumReferenceBytes);
            if (references.Count >= MaximumReferences || (referenceBytes += entry.Length) > 48 * 1024 * 1024)
                throw new InvalidDataException("The project contains too much linked reference material.");
            var target = SnapshotPath(path);
            await CopyAsync(entry, target, token);
            await using var saved = File.OpenRead(target);
            references.Add(path, new(path, Convert.ToHexString(await SHA256.HashDataAsync(saved, token))));
        }
        return (await File.ReadAllTextAsync(SnapshotPath(references[path].Path), new UTF8Encoding(false, true), token)).TrimStart('\uFEFF');
    }

    private static async Task CopyAsync(BookProjectFiles.Entry entry, string target, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        await entry.CopyAsync(output, token);
    }

    private static async Task<long> AddEntryAsync(ZipArchive zip, string name, BookProjectFiles.Entry entry, CancellationToken token)
    {
        await using var output = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        await entry.CopyAsync(output, token);
        return entry.Length;
    }

    private static async Task WriteManifestAsync(ZipArchive zip, string name, object value, CancellationToken token)
    {
        await using var manifest = zip.CreateEntry(name).Open();
        await JsonSerializer.SerializeAsync(manifest, value, StudioWorkspace.Json, token);
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var item) ? item : default;
    private static string? String(JsonElement value, string name) => Property(value, name) is var item &&
        item.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) ? item.GetString() : null;
    private static int? Integer(JsonElement value, string name) => Property(value, name) is var item &&
        item.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) ? item.GetInt32() : null;
    private static IEnumerable<JsonElement> Items(JsonElement value, string name) => Property(value, name) is var item &&
        item.ValueKind != JsonValueKind.Undefined ? item.EnumerateArray() : [];
    private static string Required(JsonElement value, string name) => String(value, name) is { Length: > 0 } text
        ? text : throw new InvalidDataException($"The project index needs {name}.");
    private static string? Short(JsonElement value, string name, int maximum) =>
        String(value, name) is { } text && StudioSource.Short(text, maximum) ? text : null;
    private static string FirstLine(string value) => value.Split('\n', 2)[0].Trim();

    private sealed class LocalRecording(string path, long length) : IFormFile
    {
        public string ContentType => "application/octet-stream";
        public string ContentDisposition => "";
        public IHeaderDictionary Headers { get; } = new HeaderDictionary();
        public long Length => length;
        public string Name => "soundFiles";
        public string FileName => Path.GetFileName(path);
        public Stream OpenReadStream() => File.OpenRead(path);
        public void CopyTo(Stream target) { using var input = OpenReadStream(); input.CopyTo(target); }
        public async Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
        {
            await using var input = OpenReadStream();
            await input.CopyToAsync(target, cancellationToken);
        }
    }
}
