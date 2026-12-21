using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ValidateAntiForgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublishPackageModel(PostgresReadingStore store, PlaytestEdition playtest, IWebHostEnvironment host) : PageModel
{
    private sealed record Receipt(int Version, string Folder, string ProjectRoot, string Master, string MasterSha256,
        string BaseEdition, string BaseDigest, string Fingerprint);

    public string? Error { get; private set; }
    public string? Confirmation { get; private set; }
    public string Fingerprint { get; private set; } = "";
    public string BaseDigest { get; private set; } = "";
    public string? Result { get; private set; }
    public string? Summary { get; private set; }
    public bool Published { get; private set; }
    public Task<IActionResult> OnGetAsync(CancellationToken token) => ReviewAsync(false, null, null, null, token);
    public Task<IActionResult> OnPostAsync([FromForm] string confirmation, [FromForm] string fingerprint,
        [FromForm] string baseDigest, CancellationToken token) =>
        ReviewAsync(true, confirmation, fingerprint, baseDigest, token);

    private async Task<IActionResult> ReviewAsync(bool post, string? confirmation, string? fingerprint,
        string? baseDigest, CancellationToken token)
    {
        try
        {
            if (!store.CanPublishLocalPackage) return NotFound();
            if (!await StudioPublication.CanPublishAsync(User, store)) return StatusCode(StatusCodes.Status403Forbidden);
            var file = new FileInfo(StudioPublication.ReceiptPath(host));
            if (!file.Exists) return NotFound();
            if (file.Length is < 1 or > 16384 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Invalid local review file.");
            var bytes = await System.IO.File.ReadAllBytesAsync(file.FullName, token);
            var key = Convert.ToHexString(SHA256.HashData(bytes));
            var review = JsonSerializer.Deserialize<Receipt>(bytes, JsonSerializerOptions.Web);
            if (review is not { Version: 1, MasterSha256.Length: 64, BaseDigest.Length: > 0, Fingerprint.Length: 64 } ||
                !Version.TryParse(review.BaseEdition, out var previous) ||
                new[] { review.Folder, review.ProjectRoot, review.Master }.Any(path =>
                    string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\")))
                throw new InvalidDataException("Prepare a version 1 review with absolute local paths.");
            if (post && (key != confirmation || review.Fingerprint != fingerprint || review.BaseDigest != baseDigest))
                throw new InvalidOperationException("The prepared edition changed. Review it again.");

            var proposed = BookCatalog.LoadEditionFolder(review.Folder).Edition;
            var book = proposed.Book;
            if (proposed.PublicationFingerprint() != review.Fingerprint || Version.Parse(book.Edition) <= previous)
                throw new InvalidDataException("The prepared edition must match the reviewed files and advance the shelf version.");
            await using var master = System.IO.File.OpenRead(review.Master);
            await using var references = System.IO.File.OpenRead(Path.Combine(review.Folder, "references.json"));
            if (master.Length is < 1 or > 8388608 || references.Length is < 1 or > 8388608)
                throw new InvalidDataException("The source exceeds the editorial import limits.");
            var sourceHash = Convert.ToHexString(await SHA256.HashDataAsync(master, token));
            var manifest = new byte[references.Length];
            await references.ReadExactlyAsync(manifest, token);
            using var json = JsonDocument.Parse(manifest);
            var path = json.RootElement.GetProperty("manuscript").GetProperty("path").GetString();
            var name = Path.GetFileName(Uri.UnescapeDataString(path ?? "").Replace('\\', '/'));
            if (sourceHash != review.MasterSha256.ToUpperInvariant() ||
                sourceHash != ShelfComparison.ManuscriptHash(manifest, book.Id, book.Edition) ||
                !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFullPath(review.Master).Equals(Path.GetFullPath(Path.Combine(review.ProjectRoot, "output", name)),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new InvalidDataException("The current manuscript and the reviewed edition must have the same source.");

            var live = ShelfComparison.ReadCurrent(await store.LoadTitleAsync(book.Id, token: token))
                ?? throw new InvalidOperationException("The previous edition is unavailable.");
            Published = live.PublicationFingerprint() == review.Fingerprint && live.Book.Edition == book.Edition;
            if (!Published && (live.Book.Edition != review.BaseEdition || live.Digest != review.BaseDigest))
                throw new InvalidOperationException("The shelf changed after the package was prepared. Review the current edition.");
            var routes = book.Scenes.Select(s => s.ViewpointId).ToHashSet(StringComparer.Ordinal);
            if (live.Book.Scenes.Any(s => !routes.Contains(s.ViewpointId)) ||
                !Published && ShelfChanges.Compare(live.Book, book, token).Removed > 0)
                throw new InvalidOperationException("This edition removes existing viewpoints or choices.");
            var active = await store.SoundPlacementSummaryAsync(book.Id, token);
            var inventory = await store.InventoryAsync(proposed, token);
            if (active is null || active.Edition != live.Book.Edition || inventory.Existing.Count != active.Active)
                throw new InvalidOperationException("Some active Foley placements cannot be carried forward. Review the edition again.");
            var mp3s = proposed.Assets.Where(p => p.Key.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)).ToArray();
            Summary = $"{book.Title} · {review.BaseEdition} → {book.Edition}. {proposed.TotalChapters:N0} chapters, " +
                $"{book.Scenes.Count:N0} scenes, {routes.Count:N0} viewpoints and {mp3s.Length:N0} MP3s. " +
                $"{active.Active:N0} active Foley placements retained and {active.Pending:N0} pending review.";
            Fingerprint = review.Fingerprint;
            BaseDigest = review.BaseDigest;
            if (!post)
            {
                Confirmation = key;
                return Page();
            }

            if (!Published)
            {
                await store.PublishEditionAsync(review.Folder, Fingerprint, review.BaseEdition, BaseDigest, token);
                Published = true;
            }
            else await store.RefreshDevelopmentPackageAsync(book.Id, token);
            await store.ImportEditorialAsync(review.Folder, review.ProjectRoot, token);
            var rows = await store.LoadTitleAsync(book.Id, token: token);
            var served = ShelfComparison.ReadCurrent(rows);
            var source = await store.EditorialFileAsync(book.Id, book.Edition, "manuscript.md", token);
            var sounds = await store.SoundPlacementSummaryAsync(book.Id, token);
            if (served?.PublicationFingerprint() != Fingerprint || source is null ||
                Convert.ToHexString(SHA256.HashData(source)) != sourceHash || sounds?.Edition != book.Edition ||
                sounds.Active != active.Active)
                throw new InvalidDataException("The published edition, manuscript or placement count could not be verified.");
            foreach (var (asset, localPath) in mp3s)
            {
                await using var original = System.IO.File.OpenRead(localPath);
                var stored = await store.BookAssetAsync(book.Id, book.Edition, asset, token);
                if (stored is null || !(await SHA256.HashDataAsync(original, token)).SequenceEqual(SHA256.HashData(stored)))
                    throw new InvalidDataException($"The stored recording {asset} differs from the reviewed MP3.");
            }
            if (playtest.BookId == book.Id) playtest.Load(rows);
            Result = $"Verified edition {book.Edition} on the shelf, including the manuscript, all {mp3s.Length:N0} MP3s and {sounds.Active:N0} Foley placements.";
        }
        catch (Exception ex) when (StudioEditionCache.IsPackageError(ex) || ex is DbException or TimeoutException or
            ArgumentException or BookValidationException)
        {
            Error = (Published ? "The edition is on the shelf. " : "") + ex.Message;
        }
        return Page();
    }
}
