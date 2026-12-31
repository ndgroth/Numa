using System.Collections.Frozen;
using System.Text.Json;

namespace Numa.Web.Icons;

public enum ReaderIconName
{
    Home,
    Search,
    Bookshelf,
    Menu,
    BookOpen,
    Shop,
    Review,
    Feedback,
    Account,
    Next,
    Previous,
    Add,
    Pin,
    Pinned,
    Journal,
    Fork,
    Download,
    Upload,
    ReviewUploads,
    Share,
    Link,
    Email,
    Restart,
    Play,
    Delete,
    Expand,
    Collapse,
    Lock,
    Settings,
    Fullscreen,
    ExitFullscreen,
    ReadTogether,
    Music
}

internal sealed record ReaderIconAsset(string AssetId, string ViewBox, string Markup);

internal static class ReaderIcons
{
    private sealed record Manifest(ReaderIconAsset[] Assets);

    private static readonly FrozenDictionary<string, ReaderIconAsset> Assets = Load();

    // The top-level destinations use simple silhouettes at both remote and phone sizes.
    private static ReaderIconAsset Outline(string name, string path) =>
        new(name, "0 0 24 24", $"<path fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linejoin=\"round\" stroke-linecap=\"round\" d=\"{path}\"/>");

    private static readonly FrozenDictionary<ReaderIconName, ReaderIconAsset> Destinations =
        new Dictionary<ReaderIconName, ReaderIconAsset>
        {
            [ReaderIconName.Home] = Outline("Home", "M3 10 12 3l9 7v11h-6v-7H9v7H3z"),
            [ReaderIconName.Music] = Outline("Music", "M9 17V6l12-3v11M9 10l12-3M9 17a3.5 2.8 0 1 1-7 0 3.5 2.8 0 1 1 7 0M21 14a3.5 2.8 0 1 1-7 0 3.5 2.8 0 1 1 7 0"),
            [ReaderIconName.Bookshelf] = Outline("Library", "M3 4v16M7 4v16M11 7v13M15 5l5 15"),
            [ReaderIconName.ReadTogether] = Outline("Together", "M14 8a4 4 0 1 1-8 0 4 4 0 0 1 8 0zM2 20a8 6 0 0 1 16 0M17 5a3.5 3.5 0 0 1 0 6.7M19 14a6 6 0 0 1 3 6"),
            [ReaderIconName.Account] = Outline("Profile", "M16.5 8a4.5 4.5 0 1 1-9 0 4.5 4.5 0 0 1 9 0zM4 21a8 6 0 0 1 16 0"),
            [ReaderIconName.Search] = Outline("Search", "M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0zM15 15l6 6"),
            [ReaderIconName.Upload] = Outline("My uploads", "M12 15V3m-5 5 5-5 5 5M3 14v5a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-5"),
            [ReaderIconName.Settings] = Outline("Settings", "M3 7h3m5 0h10M3 17h10m5 0h3M11 7a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0zM18 17a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0z"),
            [ReaderIconName.Menu] = Outline("Menu", "M3 6h18M3 12h18M3 18h18")
        }.ToFrozenDictionary();

    public static ReaderIconAsset Get(ReaderIconName name) => Destinations.TryGetValue(name, out var icon) ? icon : Assets[name switch
    {
        ReaderIconName.BookOpen => "Content/Books/Book Open",
        ReaderIconName.Shop => "Shopping Ecommerce/Shops/Shop",
        ReaderIconName.Review => "Interface Essential/Edit/Pencil Write",
        ReaderIconName.Feedback => "Messages Chat/Messages People/Messages People User Check",
        ReaderIconName.Next => "Arrows Diagrams/Arrows/Arrow Right",
        ReaderIconName.Previous => "Arrows Diagrams/Arrows/Arrow Left",
        ReaderIconName.Add => "Interface Essential/Remove Add/Add",
        ReaderIconName.Pin => "Interface Essential/Pin/Pin",
        ReaderIconName.Pinned => "Interface Essential/Form Validation/Check Circle",
        ReaderIconName.Journal => "Interface Essential/Layouts/Layout Agenda",
        ReaderIconName.Fork => "Arrows Diagrams/Diagrams/Diagram Split Horizontal",
        ReaderIconName.Download => "Internet Network Servers/Upload Download/Download Arrow",
        ReaderIconName.ReviewUploads => "Coding apps websites/Bug Security/Shield Check",
        ReaderIconName.Share => "Interface Essential/Share/Share",
        ReaderIconName.Link => "Interface Essential/Link Unlink/Hyperlink",
        ReaderIconName.Email => "Emails/Envelopes/Envelope",
        ReaderIconName.Play => "Interface Essential/Multimedia Controls/Button Play",
        ReaderIconName.Delete => "Ecology/Recycling/Recycling Trash Bin",
        ReaderIconName.Expand => "Arrows Diagrams/Arrows/Arrow Down",
        ReaderIconName.Collapse => "Arrows Diagrams/Arrows/Arrow Up",
        ReaderIconName.Lock => "Interface Essential/Lock Unlock/Lock",
        ReaderIconName.Fullscreen => "Interface Essential/Expand Retract/Expand",
        ReaderIconName.ExitFullscreen => "Interface Essential/Expand Retract/Shrink",
        ReaderIconName.Restart => "Interface Essential/Multimedia Controls/Button Refresh Arrow",
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    }];

    private static FrozenDictionary<string, ReaderIconAsset> Load()
    {
        using var stream = typeof(ReaderIcons).Assembly.GetManifestResourceStream("Numa.Icons.StreamlineDuotone")
            ?? throw new InvalidOperationException("The embedded Streamline icon pack is missing.");
        var manifest = JsonSerializer.Deserialize<Manifest>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The embedded Streamline icon pack is empty.");
        return manifest.Assets.ToFrozenDictionary(asset => asset.AssetId, StringComparer.Ordinal);
    }
}
