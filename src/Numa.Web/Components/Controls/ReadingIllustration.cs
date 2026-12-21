using Numa.Web.Services;

namespace Numa.Web.Components;

// One reader component owns one visible illustration. A failed request never
// promotes the next scene's plate, or a previous plate that never loaded.
public sealed class ReadingIllustration
{
    private readonly record struct Frame(Guid Reading, int Turn, string? Viewpoint, string Location, int Part, bool Sight, bool Complete,
        bool ChapterNarration);
    private Frame? frame;
    private string? authored, loaded;

    public int Request { get; private set; }
    public string? Url { get; private set; }
    public bool Preparing { get; private set; }
    public bool CanRequest { get; private set; }

    public void Show(ReadingView? reading, int part = 0, string? source = null)
    {
        Frame? next = reading is null ? null : new(reading.Id, reading.History.Count - 1, reading.ViewpointId, reading.Location, part,
            reading.CanShowGeneratedImage, reading.SourceSegments.ElementAtOrDefault(part)?.AfterParagraph is null,
            reading.UsesChapterNarration);
        if (next == frame) return;

        Request++;
        Preparing = false;
        var reviewed = reading?.SourceSegments.ElementAtOrDefault(part)?.IncludesPlate == true;
        CanRequest = !reviewed && next is { Sight: true, Turn: > 0, Part: 0, ChapterNarration: false };
        // A previous plate may cover a pending replacement in the same place.
        // Never let it stand in for the destination after travel.
        if (next is not { Sight: true, Complete: true, Part: 0, ChapterNarration: false } current ||
            frame is not { Sight: true, Complete: true, ChapterNarration: false } previous ||
            previous.Reading != current.Reading || previous.Turn + 1 != current.Turn ||
            previous.Viewpoint != current.Viewpoint || previous.Location != current.Location)
            loaded = null;

        frame = next;
        authored = next is { Sight: true } visible && (visible.Complete || reviewed) && reading?.ImageUrl is { } plate
            ? $"{plate}?plate=true&turn={visible.Turn}" + (source is null ? "" : $"&source={Uri.EscapeDataString(source)}")
            : null;
        Url = loaded ?? authored;
    }

    public void Loaded(int request, string url)
    {
        if (request == Request && url == Url) loaded = url;
    }

    public bool Receive(Guid reading, int turn, int request, string? url, bool pending, bool useAuthored)
    {
        if (!CanRequest || request != Request || frame?.Reading != reading || frame?.Turn != turn) return false;
        Preparing = pending;
        if (pending) return true;

        CanRequest = false;
        if (!string.IsNullOrWhiteSpace(url))
            Url = loaded = url; // The browser has already decoded this image.
        else if (useAuthored && Url != authored)
        {
            Url = authored;
            loaded = null;
        }
        return true;
    }
}
