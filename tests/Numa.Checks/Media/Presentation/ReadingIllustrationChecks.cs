using Numa.Web.Components;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingIllustrationChecks
{
    internal static void Run(ReadingView opening)
    {
        ReadingView Turn(int index) => opening with
        {
            History = Enumerable.Repeat(opening.History[0], index + 1).ToArray(),
            ImageUrl = $"/plates/{index}", SourceSegments = [], CanShowGeneratedImage = true
        };
        var image = new ReadingIllustration();
        bool Receive(int turn, string? url = null, bool pending = false, bool authored = false) =>
            image.Receive(opening.Id, turn, image.Request, url, pending, authored);

        image.Show(Turn(0));
        var initial = image.Url!;
        image.Loaded(image.Request, initial);
        image.Show(Turn(1));
        Check.That(image.Url == initial && Receive(1, pending:true) && image.Preparing &&
            Receive(1) && !image.Preparing && image.Url == initial,
            "a rejected generation preserves the loaded opening instead of a different authored plate");
        image.Show(Turn(2));
        Check.That(Receive(2) && image.Url == initial, "a cached failure needs no preceding progress notification");
        image.Show(Turn(3));
        Check.That(Receive(3, "blob:ready") && !Receive(3) && image.Url == "blob:ready",
            "only one terminal image response can change the scene");
        image.Show(Turn(4) with { ImageUrl = null });
        Check.That(Receive(4) && image.Url == "blob:ready", "a failed download retains a decoded illustration");
        image.Show(Turn(5));
        Check.That(Receive(5, authored:true) && image.Url == "/plates/5?plate=true&turn=5",
            "an ordinary authored scene restores its own plate");
        image.Show(Turn(6) with { ImageUrl = null });
        Check.That(Receive(6) && image.Url is null, "an unloaded plate is never reused as a fallback");

        image.Show(Turn(1));
        Check.That(Receive(1, "blob:departure"), "a departure picture is visible before a journey");
        image.Show(Turn(2) with { Location = "Station platform" });
        Check.That(image.Url == "/plates/2?plate=true&turn=2" && Receive(2) && image.Url == "/plates/2?plate=true&turn=2",
            "travel immediately uses the destination plate even if replacement generation fails");
        image.Loaded(image.Request, image.Url!);
        image.Show(Turn(3) with { Location = "Ticket office", ImageUrl = null });
        Check.That(image.Url is null && Receive(3) && image.Url is null,
            "an unillustrated destination never retains the old place's photo");

        foreach (var restricted in new[] {
            Turn(2) with { Id = Guid.NewGuid() }, Turn(2) with { ViewpointId = "different-viewpoint" },
            Turn(2) with { CanShowGeneratedImage = false },
            Turn(2) with { SourceSegments = [new([], 1, []), new([], null, [])] }
        })
        {
            image.Show(Turn(1));
            Check.That(Receive(1, "blob:private"), "the first viewpoint has an illustration");
            image.Show(restricted);
            Check.That(image.Url != "blob:private", "illustrations don't cross readings, viewpoints or disclosure boundaries");
        }

        var segmented = Turn(3) with { SourceSegments = [new([], 1, []), new([], null, [])] };
        image.Show(segmented);
        var stale = image.Request;
        image.Show(segmented, 1, "later-part");
        Check.That(!image.CanRequest && image.Url == "/plates/3?plate=true&turn=3&source=later-part",
            "the last source segment reveals only its authorized plate");
        image.Show(segmented);
        Check.That(!image.Receive(opening.Id, 3, stale, "blob:late", false, false) && image.Url is null,
            "a late callback is ignored even after returning to the same turn");

        image.Show(Turn(4));
        Check.That(Receive(4, "blob:earlier"), "a previous scene has generated artwork");
        image.Show(Turn(5) with { UsesChapterNarration = true });
        Check.That(!image.CanRequest && image.Url == "/plates/5?plate=true&turn=5",
            "a linked chapter displays the approved illustration immediately without requesting a replacement");
        image.Loaded(image.Request, image.Url!);
        image.Show(Turn(6) with { ImageUrl = null });
        Check.That(Receive(6) && image.Url is null, "a changed situation never retains the earlier chapter image");
    }
}
