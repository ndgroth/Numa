using Numa.Core;

namespace Numa.Web.Services;

// A browser remembers which images were displayed, using only numeric
// positions. It cannot provide a URL, a cast id or a character name.
public sealed record SeenPicture(int Turn, string Kind, int Word);
public sealed record GalleryPicture(int Turn, int Chapter, string Scene, string? Person, string Url);

public sealed class ReadingArtwork
{
    private readonly PublishedBook edition;
    private readonly SavedRun reading;
    private readonly IReadOnlyList<Lazy<IReadOnlyList<PassageBlock>>> passages;

    internal ReadingArtwork(PublishedBook edition, SavedRun reading, IReadOnlyList<Lazy<IReadOnlyList<PassageBlock>>> passages)
    {
        this.edition = edition;
        this.reading = reading;
        this.passages = passages;
    }

    // Resolve only the requested page. The asset endpoint independently
    // verifies access when a thumbnail or the enlarged picture is requested.
    public IReadOnlyList<GalleryPicture> Page(IEnumerable<SeenPicture> seen, int part, string? source)
    {
        var current = reading.Moments.Count - 1;
        var window = SourceReading.Window(edition, reading, part);
        var result = new List<GalleryPicture>();
        foreach (var mark in seen.Take(24))
        {
            if (mark.Turn < 0 || mark.Turn > current || mark.Turn == current && window == null) continue;
            var moment = reading.Moments[mark.Turn];
            var scene = edition.Scene(moment.SceneId);
            if (PovChoices.IsPicker(edition.Book,scene)) continue;
            string? file, person = null;
            var active = mark.Turn == current;
            var args = new List<string>();
            if (active && source != null) args.Add("source=" + Uri.EscapeDataString(source));
            if (mark.Kind == "scene")
            {
                if (active && !window!.Value.Complete && !SourceReading.ReviewedPlate(edition,reading,window.Value.End) ||
                    moment.Detour != null || moment.ReadThrough != null) continue;
                file = active ? PassageLayout.CurrentIllustration(edition,reading) : moment.Image;
                args.Add("plate=true");
            }
            else if (mark.Kind == "actor")
            {
                if (active && !window!.Value.Complete ||
                    PassageLayout.HistoricalActor(edition,reading,mark.Turn) is not { } actor) continue;
                file = actor.Portrait;
                person = actor.Name;
            }
            else if (mark.Kind == "speaker")
            {
                var block = passages[mark.Turn].Value.LastOrDefault(b => b.WordStart <= mark.Word);
                if (block?.Portrait == null || block.Speaker == null || active && block.TextStart >= window!.Value.End ||
                    mark.Word >= block.WordStart + block.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length) continue;
                file = block.Portrait;
                person = block.Speaker;
            }
            else continue;
            if (edition.AssetUrl(file, reading.State.Id) is not { } url) continue;
            if (!active || mark.Kind != "actor") args.Add($"turn={mark.Turn}");
            if (args.Count > 0) url += "?" + string.Join('&', args);
            result.Add(new(mark.Turn, moment.Chapter, scene.Title, person, url));
        }
        return result;
    }
}
