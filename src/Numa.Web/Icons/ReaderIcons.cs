using System.Collections.Frozen;
using System.Text.Json;

namespace Numa.Web.Icons;

public enum ReaderIconName
{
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
    ReadTogether
}

internal sealed record ReaderIconAsset(string AssetId, string ViewBox, string Markup);

internal static class ReaderIcons
{
    private sealed record Manifest(ReaderIconAsset[] Assets);

    private static readonly FrozenDictionary<string, ReaderIconAsset> Assets = Load();

    public static ReaderIconAsset Get(ReaderIconName name) => Assets[name switch
    {
        ReaderIconName.Bookshelf => "Furnitures Decoration/Shelf/Shelf Books",
        ReaderIconName.Menu => "Interface Essential/Menu/Navigation Menu",
        ReaderIconName.BookOpen => "Content/Books/Book Open",
        ReaderIconName.ReadTogether => "Users/Geometric Close Up Multiple Users/Multiple Users Network",
        ReaderIconName.Shop => "Shopping Ecommerce/Shops/Shop",
        ReaderIconName.Review => "Interface Essential/Edit/Pencil Write",
        ReaderIconName.Feedback => "Messages Chat/Messages People/Messages People User Check",
        ReaderIconName.Account => "Users/Geometric Full Body Single User Neutral/Single Neutral Shield",
        ReaderIconName.Next => "Arrows Diagrams/Arrows/Arrow Right",
        ReaderIconName.Previous => "Arrows Diagrams/Arrows/Arrow Left",
        ReaderIconName.Add => "Interface Essential/Remove Add/Add",
        ReaderIconName.Pin => "Interface Essential/Pin/Pin",
        ReaderIconName.Pinned => "Interface Essential/Form Validation/Check Circle",
        ReaderIconName.Journal => "Interface Essential/Layouts/Layout Agenda",
        ReaderIconName.Fork => "Arrows Diagrams/Diagrams/Diagram Split Horizontal",
        ReaderIconName.Download => "Internet Network Servers/Upload Download/Download Arrow",
        ReaderIconName.Upload => "Business Products/Data Files/Data File Upload",
        ReaderIconName.ReviewUploads => "Coding apps websites/Bug Security/Shield Check",
        ReaderIconName.Share => "Interface Essential/Share/Share",
        ReaderIconName.Link => "Interface Essential/Link Unlink/Hyperlink",
        ReaderIconName.Email => "Emails/Envelopes/Envelope",
        ReaderIconName.Play => "Interface Essential/Multimedia Controls/Button Play",
        ReaderIconName.Delete => "Ecology/Recycling/Recycling Trash Bin",
        ReaderIconName.Expand => "Arrows Diagrams/Arrows/Arrow Down",
        ReaderIconName.Collapse => "Arrows Diagrams/Arrows/Arrow Up",
        ReaderIconName.Lock => "Interface Essential/Lock Unlock/Lock",
        ReaderIconName.Settings => "Interface Essential/Controls/Settings Horizontal",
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
