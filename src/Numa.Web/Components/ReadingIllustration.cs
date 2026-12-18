using Numa.Web.Services;

namespace Numa.Web.Components;

// One reader component owns one visible illustration. A failed request never
// promotes the next scene's plate, or a previous plate that never loaded.
public sealed class ReadingIllustration
{
    private readonly record struct Frame(Guid Reading, int Turn, string? Viewpoint, int Part, bool Sight, bool Complete);
    private Frame? frame;
    private string? authored, loaded;

    public int Request { get; private set; }
    public string? Url { get; private set; }
    public bool Preparing { get; private set; }
    public bool CanRequest { get; private set; }

    public void Show(ReadingView? reading, int part = 0, string? source = null)
    {
        Frame? next = reading is null ? null : new(reading.Id, reading.History.Count - 1, reading.ViewpointId, part,
            reading.CanShowGeneratedImage, reading.SourceSegments.ElementAtOrDefault(part)?.AfterParagraph is null);
        if (next == frame) return;

        Request++;
        Preparing = false;
        CanRequest = next is { Sight: true, Turn: > 0, Part: 0 };
        // Never carry art through a fork, a change of eyes, or a source boundary.
        if (next is not { Sight: true, Complete: true, Part: 0 } current ||
            frame is not { Sight: true, Complete: true } previous ||
            previous.Reading != current.Reading || previous.Turn + 1 != current.Turn || previous.Viewpoint != current.Viewpoint)
            loaded = null;

        frame = next;
        authored = next is { Sight: true, Complete: true } visible && reading?.ImageUrl is { } plate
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
