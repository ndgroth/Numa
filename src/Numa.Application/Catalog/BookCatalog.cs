using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record PublishedBook(BookEdition Book, WorldGuide Guide, string Digest, IReadOnlyDictionary<string,string> Assets) : ISoundEdition
{
    internal StoryPackage? Package { get; init; }
    public StoryGeography? Geography => Metadata.ReadingMap ?? Guide.Geography;
    // Reading digests omit catalogue changes. Editorial approval covers the
    // effective metadata too, including the available shared routes.
    public string PublicationFingerprint()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes(Digest));
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(Metadata, JsonSerializerOptions.Web));
        if (Teaser != null)
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(Teaser, JsonSerializerOptions.Web));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private IReadOnlyDictionary<string, ViewpointCoverage>? coverage;
    private ViewpointImpact? impact;
    internal ViewpointImpact Impact => LazyInitializer.EnsureInitialized(ref impact, () => new ViewpointImpact(Book));
    public int ViewpointScore(string role) => Impact.Score(role);

    private IReadOnlyList<PairedStory>? sharedStories;
    public IReadOnlyList<PairedStory> SharedStories => LazyInitializer.EnsureInitialized(ref sharedStories, () =>
    {
        if (UploadStatus != null) return Array.Empty<PairedStory>();
        var authored = Metadata.SharedStories.ToArray();
        return authored.Length == 0 && PairedStory.FromChapters(Book, Digest) is { } chapters
            ? new[] { chapters } : authored;
    });
    public int TotalChapters { get; } = ViewpointCoverage.ChapterCount(Book);
    public ViewpointCoverage Coverage(string role) =>
        LazyInitializer.EnsureInitialized(ref coverage, () => ViewpointCoverage.Index(Book,Metadata.ChapterLabels))[role];
    public ViewpointCoverage BaselineCoverage(string role) => Metadata.BaselineCastChapters is { } baseline
        ? ViewpointCoverage.Summarize(baseline.GetValueOrDefault(role) ?? [], Coverage(role).TotalChapters, Metadata.ChapterLabels) with { Baseline = true }
        : Coverage(role);
    public CharacterIntro Introduction(StoryCharacter person)
    {
        if (Metadata.CharacterProfiles?.GetValueOrDefault(person.Id) is { } profile) return profile;
        if (person.Id == "source-narrator")
            return new("The original narration", "Follow the full text in chapter order, moving between characters as the author does.");
        var description = person.PublicDescription?.Trim();
        var coverage = Coverage(person.Id);
        var first = coverage.Runs.FirstOrDefault().First;
        var role = first > 0 ? $"Viewpoint from Chapter {first}" : "Playable viewpoint";
        if (string.IsNullOrEmpty(description))
            return new(role, $"Follow {person.Name} through the scenes available from this point of view.");
        var stop = description.IndexOfAny([',', '—', ';']);
        var sentence = description.IndexOf(". ", StringComparison.Ordinal);
        if (sentence > 0 && (stop < 0 || sentence < stop)) stop = sentence;
        var line = stop >= 12 ? description[..stop].TrimEnd() : description.TrimEnd('.');
        if (line.Length > 90)
        {
            var cut = line.LastIndexOf(' ', 89);
            line = cut > 0 ? line[..cut] + "…" : role;
        }
        return new(line.Length > 1 ? line : role, description);
    }
    internal IReadOnlyDictionary<string,string> ApprovedImages { get; init; } = new Dictionary<string,string>();

    // A cached catalogue can outlive a disk file. Check the actual served
    // bytes, including BLOBs, against the same review that selected the image.
    public async Task<byte[]?> AssetBytesAsync(string name,
        Func<string,string,string,CancellationToken,Task<byte[]?>> readStored,CancellationToken token)
    {
        if (!Assets.TryGetValue(name,out var path)) return null;
        var reviewed = ApprovedImages.TryGetValue(name,out var expected);
        byte[]? bytes;
        if (DatabaseBacked) bytes = await readStored(Book.Id,Book.Edition,name,token);
        else
        {
            if (!File.Exists(path) || reviewed && new FileInfo(path).Length > ReviewedImage.MaximumBytes) return null;
            bytes = await File.ReadAllBytesAsync(path,token);
        }
        return reviewed && bytes != null && !expected!.Equals(Convert.ToHexString(SHA256.HashData(bytes)),StringComparison.OrdinalIgnoreCase)
            ? null : bytes;
    }
    public EditionTeaser? Teaser
    {
        get;
        init
        {
            TeaserSlides = value?.For(Book.Id, Book.Edition, Digest) ?? [];
            field = value;
        }
    }
    public IReadOnlyList<BookTeaser> TeaserSlides { get; private init; } = [];
    // The shelf and the opening use the same published sequence. Keep the
    // original slide indexes when filtering older presentation packages.
    public IReadOnlyList<BookTeaser> PublicTeasers => TeaserSlides.Count > 0 ? TeaserSlides :
        Metadata.Presentation?.Slides.Select((slide, index) => (slide, index))
            .Where(item => item.slide.Public)
            .Select(item => new BookTeaser(item.slide.Text,
                AssetUrl(Book.Cover) + (item.slide.Image is null ? "" : $"?slide={item.index}"),
                item.slide.Video == null ? null : AssetUrl(Book.Cover) + $"?slide={item.index}&preview=clip")).ToArray() ?? [];
    public CatalogMetadata Metadata { get; init; } = new();
    public int? AudienceAge => Book.AdultReading ? Math.Max(18,Metadata.MinimumAge??0) : Metadata.MinimumAge;
    public bool DatabaseBacked { get; init; }
    public string? UploadStatus { get; init; }
    public bool Public => UploadStatus is null or "approved";
    public Reading StartReading(string? scenarioId) => Package?.StartReading(scenarioId) ?? StoryEngine.Start(Book, scenarioId);
    public Scene Scene(string id) => Book.FindScene(id) ?? throw new InvalidOperationException("The saved scene is unavailable.");
    public IEnumerable<WorldEntry> VisibleWorld(Scene scene, Reading state) =>
        Guide.VisibleIn(Book, scene, state);

    // A complete section can contain later observations past the current source cut.
    // Only send display labels, never definitions, thresholds or private history.
    internal IReadOnlyList<string> SituationContext(Scene scene, Reading state, string? alsoKnownTo = null) =>
        scene.Interventions.Count > 0 || scene.Id == "choose-viewpoint" ? [] :
        Situations.Visible(Book,scene,state,alsoKnownTo,limit:16);

    public IEnumerable<string> Experiences(Scene scene, Reading state) => Experiences(scene,state,includeEvidence:false);
    private IEnumerable<string> Experiences(Scene scene, Reading state,bool includeEvidence) =>
        scene.Interventions.Count > 0 || scene.Id == "choose-viewpoint" ? [] :
        WorldLaws.Visible(Book,scene,state).Concat(CharacterGrowth.Visible(Book,scene,state))
            .Concat(CharacterReality.Visible(Book,scene,state,includeEvidence)).Concat(StoryTime.Visible(Book,scene,state))
            .Concat(ReaderIntentions.VisibleEvents(scene,state))
            .Concat(ReadingConcepts.Context(scene,state))
            .Concat(Embodiment.Visible(Book,scene,state))
            .Concat(SocialDynamics.Visible(Book,scene,state)).Concat(ReadingWorld.Observations(scene,state,Book));

    public IEnumerable<string> ContextFor(Scene scene, Reading state) =>
        WorldRules.Observations(scene,state).Concat(WorldRules.RouteDescriptions(Book,scene,state))
            .Concat(Experiences(scene,state,includeEvidence:true))
            .Concat(SceneContinuity.VisibleConditions(Book,scene,state))
            .Concat(IncidentalActions.VisiblePlacements(scene, state))
            .Concat(VisibleWorld(scene, state).Select(entry => $"{entry.Name}. {entry.Description}"))
            .Concat(scene.At(state).People.Where(person=>!CharacterReality.Masked(scene,state,person.Id))
                .Select(person => (Person: person, Profile: Book.Characters.FirstOrDefault(character => character.Id == person.Id)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Profile?.PublicDescription))
                .Select(item => $"{item.Person.Name}. {item.Profile!.PublicDescription}"))
            .Where(line=>scene.World?.Reality?.Subtext.Count is not >0 || PassageSafety.Allows(Book,scene,state,line));
    public string? AssetUrl(string? name, Guid? readingId = null)
    {
        if (name is null || !Assets.ContainsKey(name)) return null;
        if (readingId.HasValue) return $"/readings/{readingId}/art/{Uri.EscapeDataString(name)}";
        return $"/book-covers/{Uri.EscapeDataString(Book.Id)}/{Uri.EscapeDataString(Book.Edition)}";
    }

    public Task<byte[]?> SoundBytesAsync(string name,
        Func<string,string,string,CancellationToken,Task<byte[]?>> readStored,CancellationToken token) =>
        Book.SoundFiles?.Contains(name,StringComparer.Ordinal) == true
            ? AssetBytesAsync(name,readStored,token) : Task.FromResult<byte[]?>(null);
}

public sealed record CharacterIntro(string Role, string Description);

public sealed record PresentationSlide(string Text, string? Image = null, int? Chapter = null, string? Viewpoint = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Public => Chapter == null && Viewpoint == null;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Video { get; init; }
}

public sealed record BookPresentation(int Version, IReadOnlyList<PresentationSlide> Slides, string? Sample = null,
    bool Trailer = false, bool Atmosphere = false, bool Banner = false)
{
    public const string Landscape = "preview.jpg";
    public const string Movie = "preview.mp4";
    public const string Audio = "preview.mp3";

    public const int MediaLimit = 16 * 1024 * 1024;
    public static bool IsSlideVideo(string file) =>
        file.Length == "teaser-1.mp4".Length && file.StartsWith("teaser-", StringComparison.Ordinal) &&
        file[7] is >= '1' and <= '6' && file.EndsWith(".mp4", StringComparison.Ordinal);

    public static void CheckMedia(Stream stream, string name)
    {
        if (stream.Length is < 12 or > MediaLimit)
            throw new BookValidationException($"Invalid size for {name}.");
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        stream.Position = 0;
        var valid = name switch
        {
            _ when name == Movie || IsSlideVideo(name) => header[4..8].SequenceEqual("ftyp"u8),
            Landscape => header[0] == 255 && header[1] == 216 && header[2] == 255,
            Audio => StoryRecording.IsAudio(stream, name),
            _ => false
        };
        if (!valid) throw new BookValidationException($"Invalid presentation media {name}.");
        stream.Position = 0;
    }
}

public sealed record CatalogMetadata
{
    // Catalogue maps are bound to the text without changing the saved
    // narrative digest or the fingerprints of the existing shared routes.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StoryGeography? ReadingMap { get; init; }

    public IEnumerable<string> AssetNames(BookEdition book)
    {
        foreach (var image in book.PublicImages()) yield return image;
        foreach (var sound in book.SoundFiles ?? []) yield return sound;
        if (Presentation?.Banner == true && !book.PublicImages().Contains(BookPresentation.Landscape))
            yield return BookPresentation.Landscape;
        if (Presentation?.Trailer == true) yield return BookPresentation.Movie;
        if (Presentation?.Atmosphere == true) yield return BookPresentation.Audio;
        if (Presentation != null)
            foreach (var clip in Presentation.Slides.Select(s => s.Video).OfType<string>().Distinct(StringComparer.Ordinal))
                yield return clip;
    }

    // Publishing, snapshot refresh and checkout must agree on listing terms.
    public static CatalogMetadata Parse(ReadOnlySpan<byte> utf8)
    {
        if (utf8.StartsWith(Encoding.UTF8.Preamble)) utf8 = utf8[Encoding.UTF8.Preamble.Length..];
        var metadata = JsonSerializer.Deserialize<CatalogMetadata>(utf8, JsonSerializerOptions.Web);
        if (metadata is null || metadata.Author is not null && string.IsNullOrWhiteSpace(metadata.Author) ||
            metadata.MinimumAge is < 0 or > 120 || metadata.PriceCents is < 0 || metadata.Genres is null || metadata.CountryRatings is null ||
            metadata.Currency is not { Length: 3 } || !metadata.Currency.All(char.IsAsciiLetter) ||
            metadata.Genres.Any(string.IsNullOrWhiteSpace) ||
            metadata.CountryRatings.Any(r => r.Key.Length != 2 || string.IsNullOrWhiteSpace(r.Value)))
            throw new InvalidDataException("Invalid catalogue metadata.");
        return metadata;
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, WeatherOutlook>? WeatherByScene { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, SceneLighting>? LightingByScene { get; init; }
    // UTF-16 boundaries after which a new date or space interrupts the previous soundscape.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, IReadOnlyList<int>>? WeatherSoundBreaks { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, ChoiceWindow>>? ChoiceWindows { get; init; }
    public IReadOnlyList<string>? ChapterLabels { get; init; }
    public string ChapterLabel(int chapter) => ChapterLabels is { } labels && chapter > 0 && chapter <= labels.Count
        ? labels[chapter-1] : chapter.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public IReadOnlyDictionary<string, CharacterIntro>? CharacterProfiles { get; init; }
    public void ValidateSharedStories(BookEdition book, StoryGeography? geography = null)
    {
        if (ReadingMap is { } overlay)
        {
            if (overlay.Version != 3 || overlay.Scenes is not { Count: > 0 })
                throw new BookValidationException("A catalogue map requires a version 3 scene index.");
            overlay.Validate(book);
            GeographyCoverage.RequireRetention(geography,overlay);
            geography=overlay;
        }
        if (PairedStories is not { Count: <= 48 } || PairedStories.Any(s => s is null))
            throw new BookValidationException("An edition can supply up to 48 additional paired stories.");
        var routes = SharedStories.ToArray();
        var places = geography?.Places.Select(place => place.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var story in routes)
        {
            story.Validate(book);
            foreach (var view in story.Sections.SelectMany(section => section.Views))
                if (view.Map is { } position && (places is null || position.PlaceId is null ||
                    !places.Contains(position.PlaceId) || position.KnownPlaces is not { Count: <= 64 } ||
                    position.KnownPlaces.Any(place => place is null || !places.Contains(place))))
                    throw new BookValidationException($"'{story.Title}' has a shared map position without a matching place.");
        }
        if (routes.DistinctBy(story => story.Fingerprint).Count() != routes.Length)
            throw new BookValidationException("Each paired story must be distinct.");
        if (PairedStories.Any(story => story.Version == 1 && !story.HasJointDecision))
            throw new BookValidationException("A paired story needs a decision where each player can affect the outcome.");
    }

    internal void ValidateReaderMetadata(BookEdition book)
    {
        if (Presentation is { } show)
        {
            var images = book.PublicImages().ToHashSet(StringComparer.Ordinal);
            if (show.Banner) images.Add(BookPresentation.Landscape);
            if (show is not { Version: 1, Slides.Count: <= 6 } || show.Sample?.Length > 4000 ||
                show.Slides.Any(s => s is null || string.IsNullOrWhiteSpace(s.Text) || s.Text.Length > 240 ||
                    s.Image is not null && !images.Contains(s.Image) ||
                    s.Video != null && (!s.Public || s.Image == null || !BookPresentation.IsSlideVideo(s.Video))))
                throw new BookValidationException("Use presentation version 1 with up to six short captions and published images.");
            foreach (var slide in show.Slides.Where(slide => !slide.Public))
            {
                if (slide.Chapter is < 1 || !book.Scenes.Any(scene =>
                    (slide.Chapter == null || scene.Chapter == slide.Chapter) &&
                    (slide.Viewpoint == null || scene.ViewpointId == slide.Viewpoint)))
                    throw new BookValidationException("A preview needs a chapter and viewpoint that occur together in the edition.");
            }
        }
        ChoiceWindow.Validate(book, ChoiceWindows);
        WeatherOutlook.Validate(book, WeatherByScene);
        SceneLighting.Validate(book, LightingByScene);
        if (WeatherSoundBreaks is { } breaks)
        {
            foreach (var (id, offsets) in breaks)
            {
                if (book.FindScene(id) is not { } scene || PovChoices.IsPicker(book, scene) ||
                    offsets is not { Count: > 0 and <= StorySound.MaximumPassageSounds })
                    throw new BookValidationException($"Invalid weather sound breaks for {id}.");
                var previous = 0;
                foreach (var offset in offsets)
                {
                    if (offset <= previous || offset >= scene.Passage.Length ||
                        !char.IsWhiteSpace(scene.Passage[offset - 1]) || char.IsWhiteSpace(scene.Passage[offset]))
                        throw new BookValidationException($"Weather sound breaks for {id} must be ordered word starts.");
                    previous = offset;
                }
            }
        }
        if (ChapterLabels is { } labels && (labels.Count != book.Scenes.Max(s => s.Chapter) ||
            labels.Any(label => string.IsNullOrWhiteSpace(label) || label.Length > 12 || !label.All(char.IsAsciiLetterOrDigit)) ||
            labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() != labels.Count))
            throw new BookValidationException("Supply one distinct alphanumeric label per chapter.");
        var ids = book.Characters.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (BaselineCastChapters is { } baseline)
        {
            var total = book.Scenes.Max(s => s.Chapter);
            if (baseline.Any(entry => !ids.Contains(entry.Key) || entry.Value is null ||
                entry.Value.Any(chapter => chapter < 1 || chapter > total) || !entry.Value.SequenceEqual(entry.Value.Distinct().Order())))
                throw new BookValidationException("Baseline coverage needs known cast IDs and sorted, distinct chapter numbers.");
        }
        if (CharacterProfiles is null) return;
        foreach (var (id, intro) in CharacterProfiles)
            if (!ids.Contains(id) || intro == null || string.IsNullOrWhiteSpace(intro.Role) ||
                intro.Role.Length > 110 || string.IsNullOrWhiteSpace(intro.Description) || intro.Description.Length > 1200)
                throw new BookValidationException($"Invalid public introduction for {id}.");
    }
    public PairedStory? ReadTogether { get; init; }
    public IReadOnlyList<PairedStory> PairedStories { get; init; } = [];
    public IReadOnlyDictionary<string, int[]>? BaselineCastChapters { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<PairedStory> SharedStories => ReadTogether is { } original ? PairedStories.Prepend(original) : PairedStories;
    public string? Author { get; init; }
    public string? Description { get; init; }
    public bool Unlisted { get; init; }
    public int? MinimumAge { get; init; }
    public string[] Genres { get; init; } = [];
    public Dictionary<string, string> CountryRatings { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool CatalogueOnly { get; init; }
    public bool IncludedWithAccount { get; init; }
    public bool Sample { get; init; }
    public int? PriceCents { get; init; }
    // Included titles can carry a list price. Other priced titles require
    // ownership even when an older package omitted the catalogue-only flag.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RequiresPurchase => PriceCents is > 0 && !IncludedWithAccount;
    public string Currency { get; init; } = "EUR";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BookPresentation? Presentation { get; init; }
    public string Tagline { get; init; } = "";
}

public sealed class BookCatalog
{
    private sealed record Snapshot(Dictionary<(string, string), PublishedBook> Editions, IReadOnlyList<PublishedBook> Latest);
    private Snapshot snapshot = new([], []);
    public IReadOnlyList<PublishedBook> Latest => Volatile.Read(ref snapshot).Latest;
    public int EditionCount => Volatile.Read(ref snapshot).Editions.Count;

    public BookCatalog() { }

    private static void CheckReview(IReadOnlyDictionary<string,string> approved,string file,byte[] hash)
    {
        if (approved.TryGetValue(file,out var expected) && !expected.Equals(Convert.ToHexString(hash),StringComparison.OrdinalIgnoreCase))
            throw new BookValidationException($"The illustration {file} no longer matches the reviewed image.");
    }

    public void Replace(IReadOnlyList<StoredEdition> records, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var loaded = new Dictionary<(string, string), PublishedBook>();
        foreach (var record in records)
        {
            token.ThrowIfCancellationRequested();
            var package = StoryPackage.Load(record.Book, record.World, record.Modules.Select(m => (m.Name, m.Content)).ToArray());
            token.ThrowIfCancellationRequested();
            var book = package.Book;
            if (book.Id != record.Id || book.Edition != record.Edition || !Version.TryParse(book.Edition, out _))
                throw new FormatException("Stored edition identity does not match its package.");
            var metadata = CatalogMetadata.Parse(record.Metadata);
            token.ThrowIfCancellationRequested();
            metadata.ValidateSharedStories(book, package.Guide.Geography);
            token.ThrowIfCancellationRequested();
            metadata.ValidateReaderMetadata(book);
            if (record.UploadStatus is not null)
            {
                var paid = record.UploadStatus == "approved" && record.UploadPriceCents > 0;
                metadata = metadata with
                {
                    CatalogueOnly = paid, IncludedWithAccount = !paid,
                    PriceCents = paid ? record.UploadPriceCents : 0, Currency = "EUR"
                };
            }
            token.ThrowIfCancellationRequested();
            var hashes = new Dictionary<string, byte[]>(record.Assets.Count, StringComparer.Ordinal);
            foreach (var asset in record.Assets)
            {
                token.ThrowIfCancellationRequested();
                if (asset is not { Name.Length: > 0, Hash.Length: SHA256.HashSizeInBytes } || !hashes.TryAdd(asset.Name, asset.Hash))
                    throw new InvalidOperationException("The stored edition contains an invalid or duplicate asset.");
            }
            token.ThrowIfCancellationRequested();
            var files = new Dictionary<string, string>(hashes.Count, StringComparer.Ordinal);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            digest.AppendData(package.BookDigest.Span);
            digest.AppendData(package.WorldDigest.Span);
            var approved = book.ReviewedImages().DistinctBy(i=>i.File).ToDictionary(i=>i.File,i=>i.Sha256);
            foreach (var name in metadata.AssetNames(book))
            {
                token.ThrowIfCancellationRequested();
                if (!hashes.TryGetValue(name, out var assetHash))
                    throw new InvalidOperationException($"The stored edition is missing asset {name}.");
                CheckReview(approved,name,assetHash);
                files.Add(name, name);
                digest.AppendData(Encoding.UTF8.GetBytes(name));
                digest.AppendData(assetHash);
            }
            var hash = Convert.ToHexString(digest.GetHashAndReset());
            if (hash != record.Digest) throw new InvalidOperationException("Stored edition digest does not match its contents.");
            if (record.ReaderMedia is { } media && record.UploadStatus is null)
                ReaderMediaGuide.Parse(media).Apply(book,metadata.ReadingMap??package.Guide.Geography,hash,hashes,files,approved);
            loaded.Add((book.Id, book.Edition), new(book, package.Guide, hash, files)
                { Package = package, Metadata = metadata, ApprovedImages=approved, DatabaseBacked = true, UploadStatus = record.UploadStatus,
                    Teaser = record.UploadStatus == null && !metadata.Unlisted ? record.Teaser : null });
        }
        token.ThrowIfCancellationRequested();
        var next = new Snapshot(loaded, ListedBooks(loaded.Values));
        token.ThrowIfCancellationRequested();
        Volatile.Write(ref snapshot, next);
    }

    // Older input packages must not reappear when the latest edition is unlisted.
    private static IReadOnlyList<PublishedBook> ListedBooks(IEnumerable<PublishedBook> editions) =>
        editions.Where(p => p.Public).GroupBy(p => p.Book.Id)
            .Select(group => group.MaxBy(p => Version.Parse(p.Book.Edition))!)
            .Where(p => !p.Metadata.Unlisted).OrderBy(p => p.Book.Title).ToList();

    public BookCatalog(string directory) : this(directory, SearchOption.AllDirectories) { }

    // Authoring checks must inspect exactly this package, including an unlisted
    // one. A nested edition or an older sibling must never stand in for it.
    public static (PublishedBook Edition, StoryPackage Package) LoadEditionFolder(string directory)
    {
        var catalog = new BookCatalog(directory, SearchOption.TopDirectoryOnly);
        var edition = catalog.snapshot.Editions.Values.Single();
        return (edition, edition.Package!);
    }

    private BookCatalog(string directory, SearchOption search)
    {
        var editions = new Dictionary<(string, string), PublishedBook>();
        foreach (var path in Directory.EnumerateFiles(directory, "book.json", search).Order())
        {
            var folder = Path.GetDirectoryName(path)!;
            var metadataPath = Path.Combine(folder, "catalog.json");
            var metadata = File.Exists(metadataPath) ? CatalogMetadata.Parse(File.ReadAllBytes(metadataPath)) : new CatalogMetadata();
            var package = StoryPackage.Load(folder);
            var book = package.Book;
            metadata.ValidateSharedStories(book, package.Guide.Geography);
            metadata.ValidateReaderMetadata(book);
            if (!Version.TryParse(book.Edition, out _))
                throw new FormatException($"Use a numeric edition for {book.Id}.");
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            digest.AppendData(package.BookDigest.Span);
            digest.AppendData(package.WorldDigest.Span);
            var approved = book.ReviewedImages().DistinctBy(i=>i.File).ToDictionary(i=>i.File,i=>i.Sha256);
            long soundBytes = 0;
            var assetFolder = StoryPackage.ContentDirectory(folder, "assets");
            foreach (var name in metadata.AssetNames(book))
            {
                var sound = book.SoundFiles?.Contains(name,StringComparer.Ordinal) == true;
                var preview = BookPresentation.IsSlideVideo(name) ||
                    name == BookPresentation.Landscape && metadata.Presentation?.Banner == true ||
                    name == BookPresentation.Movie && metadata.Presentation?.Trailer == true ||
                    name == BookPresentation.Audio && metadata.Presentation?.Atmosphere == true;
                if (!sound && !preview && (Path.GetFileName(name) != name || name.Contains('\\') || name.Contains('/') ||
                    !new[] { ".jpg", ".jpeg", ".png", ".webp" }.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)))
                    throw new FormatException($"Invalid public image name {name}.");
                var asset = Path.Combine(assetFolder, name);
                if (!File.Exists(asset))
                    throw new FileNotFoundException($"Published edition {book.Id} references missing asset {name}.", asset);
                files.Add(name, asset);
                digest.AppendData(Encoding.UTF8.GetBytes(name));
                if (preview && File.GetAttributes(asset).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("A presentation file cannot be a link.");
                using var content = File.OpenRead(asset);
                if (preview) BookPresentation.CheckMedia(content, name);
                if (sound)
                {
                    if ((soundBytes += content.Length) > StoryRecording.MaximumTotalBytes || !StoryRecording.IsAudio(content,name))
                        throw new BookValidationException($"Invalid or oversized sound recording {name}.");
                    content.Position = 0;
                }
                var hash = SHA256.HashData(content);
                CheckReview(approved,name,hash);
                digest.AppendData(hash);
            }
            var readingDigest = Convert.ToHexString(digest.GetHashAndReset());
            editions.Add((book.Id, book.Edition), new(book, package.Guide, readingDigest, files)
                { Package = package, Metadata = metadata, ApprovedImages=approved,
                    Teaser = TeaserSequence.Load(folder, book.Id, book.Edition, readingDigest, metadata.Unlisted) });
        }
        if (editions.Count == 0) throw new InvalidOperationException($"No book editions found in {directory}.");
        snapshot = new Snapshot(editions, ListedBooks(editions.Values));
    }

    public PublishedBook Current(string id) => Latest.FirstOrDefault(b => b.Book.Id == id)
        ?? throw new KeyNotFoundException("This book is not on the shelf.");
    internal PublishedBook? Find(VolumeReference reference) =>
        Volatile.Read(ref snapshot).Editions.GetValueOrDefault((reference.BookId, reference.Edition));
    internal IEnumerable<PublishedBook> PrivateBooks(IReadOnlySet<string> ids) =>
        Volatile.Read(ref snapshot).Editions.Values.Where(p => !p.Public && ids.Contains(p.Book.Id));
    public PublishedBook Edition(string id, string edition) => Volatile.Read(ref snapshot).Editions.TryGetValue((id, edition), out var book)
        ? book : throw new KeyNotFoundException("The saved edition is unavailable.");
    public PublishedBook For(SavedRun run) => For(ReadingEdition.From(run));

    public PublishedBook For(ReadingEdition reading)
    {
        var book = Edition(reading.BookId, reading.Edition);
        if (book.Digest != reading.Digest)
            throw new InvalidOperationException("This reading belongs to an earlier revision of this edition. Restore its original package to continue.");
        return book;
    }
}

public sealed record StoredFile(string Name, byte[] Content);
public sealed record StoredAssetHash(string Name, byte[] Hash);
public sealed record StoredEdition(string Id, string Edition, byte[] Book, byte[] World, byte[] Metadata, string Digest,
    IReadOnlyList<StoredFile> Modules, IReadOnlyList<StoredAssetHash> Assets)
{
    public EditionTeaser? Teaser { get; init; }
    public byte[]? ReaderMedia { get; init; }
    public string? UploadStatus { get; init; }
    public int UploadPriceCents { get; init; }
}

// Upload projects have editable drafts. Catalogue grants open the published edition's review and playtest.
public sealed record AuthorProjects(IReadOnlyDictionary<string, Guid> Uploads, IReadOnlySet<string> Catalogue);

public interface IUploadAccess
{
    Task<AuthorProjects> AuthorProjectsAsync(string owner);
    Task<bool> CanReadUploadAsync(string? owner, string bookId);
    Task<bool> IsAdministratorAsync(string owner);
}

public interface IWorldSearch
{
    Task<IReadOnlyList<string>> SearchWorldAsync(string id, string edition, IReadOnlyList<string> visibleIds, string query);
}

public interface IEditionEditorialFiles
{
    Task<byte[]?> EditorialFileAsync(string bookId, string edition, string name, CancellationToken token);
}

public interface IProfileEditionSource
{
    Task<PublishedBook> ForReadingAsync(PublishedBook edition, CancellationToken token);
}
