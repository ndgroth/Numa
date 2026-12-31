using Numa.Core;

namespace Numa.Web.Services;

// A shared display follows the slowest reader. Neither an unclaimed invitation
// nor a lone reader grants permission to put a private perspective on screen.
internal sealed record GroupScreen(string BookId, string Book, string Cover, string Title, string? Passage,
    long Revision, int Section, int Page, int Pages, bool Waiting, bool Finished, IReadOnlyList<string> Roles)
{
    internal ChapterConditions? Conditions { get; init; }
    internal int? AudienceAge { get; init; }
    internal IReadOnlyList<string> Earlier { get; init; } = [];

    internal static GroupScreen For(SharedRoom room, SharedBook book, PairedStory story)
    {
        if (room.Seat < 0 || room.State is not { } state) throw new KeyNotFoundException();
        var seats = Enumerable.Range(0, story.Roles.Length).Except(room.OpenSeats).ToArray();
        if (state.CatchingUp)
            state=seats.Where(state.Returning).Select(i=>state.PageFor(story,i))
                .MinBy(snapshot=>snapshot.Positions[0].Page) ?? throw new InvalidOperationException("The shared page has changed.");
        var section = story.Sections[state.Section];
        var page = seats.Min(i => state.Positions[i].Page);
        string? CommonPage(int index) => CommonText(seats.Select(i => section.Views[i].Pages[index]).ToArray(),
            story.IsChapterReading);
        var text = room.Waiting ? null : CommonPage(page);
        return new(book.Id, book.Title, book.Cover, room.Waiting ? book.Route : section.Title, text, room.Revision,
            state.Section, page, section.Views[0].Pages.Length, room.Waiting, room.Finished && !room.State!.CatchingUp,
            seats.Select(i => book.Roles[i]).ToArray())
        {
            AudienceAge=book.AudienceAge,
            Earlier = text != null && story.IsChapterReading
                ? Enumerable.Range(0, page).Select(CommonPage).OfType<string>().ToArray() : []
        };
    }

    internal static string? CommonText(IReadOnlyList<string> passages, bool chapters)
    {
        if (passages.Count < 2) return null;
        var shortest = passages.MinBy(p => p.Length)!;
        // A chapter reader can enter at a later paragraph on the first page.
        // Authored branches have no such guarantee. Require identical text.
        return passages.All(p => p == shortest || chapters && p.EndsWith("\n\n" + shortest, StringComparison.Ordinal))
            ? shortest : null;
    }
}
