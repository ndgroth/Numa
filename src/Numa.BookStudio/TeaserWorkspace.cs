using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record TeaserScene(string Id, string Title, int Number, string Caption, string Photo, string Manifest, string BookId);
public sealed record ReferenceSlot(string Role, string Prompt, string? Hash);
public sealed record VideoPlan(int Version, Guid Id, DateTimeOffset Saved, string Scene, string SourceHash,
    string Model, decimal Estimate, string Direction, ReferenceSlot[] Slots)
{
    public const int Count = 20;
    public TeaserModel Format => TeaserModel.Options.Single(m => m.Key == Model);
    public string Prompt => string.Join("\n", Slots.Select((s,i) => $"@Image{i+1} {s.Role.Trim()}")) + "\n" + Direction.Trim();
    public bool Complete => Slots.Length == Count && Slots.All(s => s.Hash != null && !string.IsNullOrWhiteSpace(s.Role))
        && Slots.Select(s => s.Hash).Distinct().Count() == Count && !string.IsNullOrWhiteSpace(Direction)
        && Prompt.Length <= 6000 && Format.MaxImages >= Count && Estimate == Format.Estimate;
}

public sealed class TeaserWorkspace(string root)
{
    public string Folder => Path.Combine(root, "local", "teaser-videos");
    public string DirectoryFor(Guid id) => Path.Combine(Folder, "plans", id.ToString("N"));
    public string ImageFile(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit)
        ? Path.Combine(Folder, "images", hash) : throw new InvalidDataException("Invalid reference ID.");

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    public async Task<IReadOnlyList<TeaserScene>> ScenesAsync(CancellationToken token)
    {
        var path = Path.Combine(root, "shop-previews");
        var scenes = new List<TeaserScene>();
        if (!Directory.Exists(path)) return scenes;
        foreach (var dir in Directory.EnumerateDirectories(path).Order().Take(128))
        {
            foreach (var name in new[] { "teaser.json", "shop.json" })
            {
                var manifest = Path.Combine(dir, name);
                if (!File.Exists(manifest)) continue;
                if (new FileInfo(manifest).Length > 1024 * 1024) continue;
                var bytes = await File.ReadAllBytesAsync(manifest, token);
                void Add(string id, string title, int n, string text, string folder)
                {
                    var key = Hash(Encoding.UTF8.GetBytes($"{Path.GetFileName(dir)}/{name}/{id}/{n}"));
                    scenes.Add(new(key, title, n, text, Path.Combine(folder, $"scene-{n}.jpg"), manifest, id));
                }
                if (name == "teaser.json")
                {
                    var edition = EditionTeaser.Parse(bytes);
                    foreach (var frame in edition.Frames)
                        Add(edition.BookId, edition.BookId.Replace('-', ' ') + " · " + edition.Edition, frame.Image, frame.Text, dir);
                }
                else if (ShopPreviewPackage.Parse(bytes) is { Version: 3 } package)
                    foreach (var book in package.Books)
                        foreach (var frame in book.Teaser!)
                            Add(book.Id, book.Title, frame.Image, frame.Text, Path.Combine(dir, book.Id));
            }
        }
        return scenes.OrderBy(s => s.Title).ThenBy(s => s.Number).ToArray();
    }

    public static async Task SaveAsync<T>(string file, T value, CancellationToken token)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web), token);
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }

    public static async Task<T> ReadAsync<T>(string file, CancellationToken token) =>
        JsonSerializer.Deserialize<T>(await File.ReadAllBytesAsync(file, token), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("Invalid video workspace file.");

    public Task<VideoPlan> PlanAsync(Guid id, CancellationToken token) =>
        ReadAsync<VideoPlan>(Path.Combine(DirectoryFor(id), "plan.json"), token);

    public async Task<IReadOnlyList<VideoPlan>> HistoryAsync(TeaserScene scene, CancellationToken token)
    {
        var dir = Path.Combine(Folder, "scenes", scene.Id);
        var plans = new List<VideoPlan>();
        if (Directory.Exists(dir))
            foreach (var item in new DirectoryInfo(dir).EnumerateFiles("*.id").OrderByDescending(f => f.LastWriteTimeUtc).Take(50))
                plans.Add(await PlanAsync(Guid.Parse(Path.GetFileNameWithoutExtension(item.Name)), token));
        return plans;
    }

    private const int ImageLimit = 8 * 1024 * 1024, SetLimit = 32 * 1024 * 1024;
    private static string Mime(byte[] bytes)
    {
        using var buffer = new MemoryStream(bytes, false);
        if (StbImageSharp.ImageInfo.FromStream(buffer) is not { Width: > 0 and <= 10000, Height: > 0 and <= 10000 })
            throw new InvalidDataException("Unreadable or oversized reference photograph.");
        if (bytes is [255, 216, 255, ..]) return "image/jpeg";
        if (bytes.Length > 8 && bytes[0] == 137 && bytes.AsSpan(1,7).SequenceEqual("PNG\r\n\x1a\n"u8)) return "image/png";
        throw new InvalidDataException("Select JPEG or PNG photographs.");
    }

    public async Task<VideoPlan> DraftAsync(TeaserScene scene, IFormCollection form, CancellationToken token)
    {
        var format = TeaserModel.Options.SingleOrDefault(m => m.Key == form["model"].ToString())
            ?? throw new InvalidDataException("Choose a supported video format.");
        var source = Hash(await File.ReadAllBytesAsync(scene.Photo, token));
        var slots = new List<ReferenceSlot>();
        var images = new HashSet<string>();
        var total = 0L;
        Directory.CreateDirectory(Path.Combine(Folder, "images"));
        for (var i = 0; i < VideoPlan.Count; i++)
        {
            var role = form[$"role{i}"].ToString().Trim();
            var prompt = form[$"prompt{i}"].ToString().Trim();
            if (role.Length > 120 || prompt.Length > 4000) throw new InvalidDataException("Shorten the reference notes.");
            string? hash = null;
            var upload = form.Files.GetFile($"image{i}");
            var previous = form[$"hash{i}"].ToString();
            if (upload is { Length: > 0 } || previous.Length > 0)
            {
                var size = upload is { Length: > 0 } ? upload.Length : new FileInfo(ImageFile(previous)).Length;
                if (size > ImageLimit || (total += size) > SetLimit)
                    throw new InvalidDataException("Allow up to 8 MiB per photo and 32 MiB for the set.");
                byte[] bytes;
                if (upload is { Length: > 0 })
                {
                    using var buffer = new MemoryStream((int)size);
                    await upload.CopyToAsync(buffer, token);
                    bytes = buffer.ToArray();
                }
                else bytes = await File.ReadAllBytesAsync(ImageFile(previous), token);
                _ = Mime(bytes);
                hash = Hash(bytes);
                if (source == hash || !images.Add(hash))
                    throw new InvalidDataException("Use separate photos for every reference. Keep the teaser for comparison only.");
                var dest = ImageFile(hash);
                if (!File.Exists(dest))
                {
                    var temp = dest + "." + Guid.NewGuid().ToString("N");
                    try { await File.WriteAllBytesAsync(temp, bytes, token); File.Move(temp, dest, true); }
                    finally { File.Delete(temp); }
                }
            }
            slots.Add(new(role, prompt, hash));
        }
        var plan = new VideoPlan(1, Guid.NewGuid(), DateTimeOffset.UtcNow, scene.Id, source, format.Key,
            format.Estimate, form["direction"].ToString(), slots.ToArray());
        if (plan.Direction.Length > 3400) throw new InvalidDataException("Shorten the scene direction.");
        var dir = Directory.CreateDirectory(DirectoryFor(plan.Id)).FullName;
        await File.WriteAllTextAsync(Path.Combine(dir, "video-prompt.txt"), plan.Prompt, token);
        for (int i = 0; i < plan.Slots.Length; i++)
            if (plan.Slots[i].Prompt.Length > 0)
                await File.WriteAllTextAsync(Path.Combine(dir, $"reference-{i+1:D2}-prompt.txt"), plan.Slots[i].Prompt, token);
        await SaveAsync(Path.Combine(dir, "plan.json"), plan, token);
        var index = Directory.CreateDirectory(Path.Combine(Folder, "scenes", scene.Id));
        await File.WriteAllTextAsync(Path.Combine(index.FullName, $"{plan.Id:N}.id"), "", token);
        return plan;
    }

    public async Task<IReadOnlyList<string>> ReferencesAsync(VideoPlan plan, TeaserScene scene, CancellationToken token)
    {
        if (!plan.Complete || plan.Version != 1 || plan.Scene != scene.Id ||
            plan.SourceHash != Hash(await File.ReadAllBytesAsync(scene.Photo, token)))
            throw new InvalidDataException("Review the current scene and complete all 20 reference slots.");
        var urls = new List<string>();
        var size = 0L;
        foreach (var slot in plan.Slots)
        {
            var path = ImageFile(slot.Hash!);
            var length = new FileInfo(path).Length;
            if (length > ImageLimit || (size += length) > SetLimit) throw new InvalidDataException("Oversized reference set.");
            var bytes = await File.ReadAllBytesAsync(path, token);
            if (slot.Hash != Hash(bytes) || slot.Hash == plan.SourceHash)
                throw new InvalidDataException("A reference has changed since review.");
            urls.Add($"data:{Mime(bytes)};base64,{Convert.ToBase64String(bytes)}");
        }
        return urls;
    }

    public static string ContentType(byte[] bytes) => Mime(bytes);
}
