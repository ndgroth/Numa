using Numa.Core;
using Microsoft.AspNetCore.DataProtection;

namespace Numa.Web.Services;

public sealed record SharedBook(string Id, string Title, string Edition, string Route, string[] Roles, string Cover,
    string Fingerprint, string[] RoleIds, int JointDecisions, bool IsChapterReading = false)
{
    // Display order is independent of the seat numbers in invitations and saved games.
    internal IReadOnlyList<int>? RankedSeats { get; init; }
    public int? AudienceAge { get; init; }
    internal IEnumerable<int> SeatOrder => RankedSeats ?? Enumerable.Range(0, Roles.Length);
}
public sealed record SharedSetup(SharedBook[] Routes, PersonaCard[] Roles)
{
    internal ChapterConditions? Opening { get; init; }
}
public sealed record SharedJournalEntry(string Title, string[] Pages, string? Choice)
{
    // A saved entry may start in the middle of a scene that the reader visited
    // in a former role. Never infer the original page from a display label.
    internal SharedPage? FirstPage { get; init; }
}
public sealed record SharedReaderProgress(int Seat, int Page, bool Ready, bool Decides);
public sealed record SharedView(SharedBook Book, int Seat, bool Invitation, bool Waiting, bool Synchronized, long Revision,
    int Section, string Title, bool Together, bool Ending, ReadingPosition Me, int[] OpenSeats, bool Host,
    int PageCount, string Passage, string[] EarlierPages, string[] Choices, SharedJournalEntry[] History, SharedLine[] Lines,
    SharedReaderProgress[] Others, bool CanContinue)
{
    public SharedJournalEntry[] Memories { get; init; } = [];
    internal ChapterConditions? Conditions { get; init; }
    public int SeatVersion { get; init; }
    public int[] AvailableRoles { get; init; } = [];
    internal int Reader { get; init; }
    internal Guid RoomId { get; init; }
    internal int MarkVersion { get; init; }
    internal bool IsMine(SharedLine line) => line.Seat == line.SeatFor(Reader);
    internal SharedCommand Command(SharedMove move, int? choice = null) =>
        new(move, Section, Me.Page, choice)
        {
            ExpectedSeat = Seat, ExpectedSeatVersion = SeatVersion,
            ExpectedMarkVersion = move is SharedMove.Remember or SharedMove.Forget ? MarkVersion : null
        };
    internal bool Saved(SharedPage page) => Memories.Any(entry => entry.FirstPage == page);
    internal bool AtMarkLimit => Memories.Length >= SharedReading.MaximumMarksPerReader;
    public bool PageSaved => Saved(new(Seat, Section, Me.Page));
    public bool NeedsPartner => Book.IsChapterReading && Book.Roles.Length - OpenSeats.Length < 2;
    public IReadOnlyList<SpokenSpan> Speech { get; init; } = [];
    public ReadingMap? Geography { get; init; }
}

public sealed class SharedLibrary(ReaderLibrary library, BookCatalog catalog, PostgresReadingStore store, IDataProtectionProvider protection)
{
    public SharedBook? Describe(string id, string edition, string? fingerprint = null)
    {
        var book = catalog.Edition(id, edition);
        if (!book.Public || book.UploadStatus != null || FindStory(book, fingerprint) is not { } story) return null;
        return Card(book, story);
    }

    private static PairedStory? FindStory(PublishedBook book, string? fingerprint) =>
        book.SharedStories.FirstOrDefault(story => fingerprint is null || story.Fingerprint == fingerprint);

    private static SharedBook Card(PublishedBook book, PairedStory story) =>
        new(book.Book.Id, book.Book.Title, book.Book.Edition, story.Title,
            story.Roles.Select(role => book.Book.Characters.Single(c => c.Id == role).Name).ToArray(),
            book.AssetUrl(book.Book.Cover)!, story.Fingerprint, [.. story.Roles], story.JointDecisions, story.IsChapterReading)
        {
            AudienceAge=book.AudienceAge,
            RankedSeats = Enumerable.Range(0, story.Roles.Length)
                .OrderByDescending(seat => book.ViewpointScore(story.Roles[seat])).ToArray()
        };

    private async Task<PublishedBook> AccessibleAsync(string id, string edition)
    {
        if (!(await library.BooksForReaderAsync()).Any(card => card.Id == id && !card.Personal))
            throw new InvalidOperationException("Add this book to your bookshelf, then open the invitation again.");
        var book = catalog.Edition(id, edition);
        if (!book.Public || book.UploadStatus != null || !book.SharedStories.Any())
            throw new KeyNotFoundException();
        return book;
    }

    internal static ITimeLimitedDataProtector PortraitScope(IDataProtectionProvider provider, string owner, PublishedBook book) =>
        provider.CreateProtector("Numa.PairedPortrait.v1", owner, book.Digest).ToTimeLimitedDataProtector();

    public async Task<SharedSetup> SetupAsync(string id)
    {
        var latest = catalog.Current(id);
        await AccessibleAsync(id, latest.Book.Edition);
        var routes = latest.SharedStories.Select(story => Card(latest, story)).ToArray();
        var scope = PortraitScope(protection, await library.OwnerAsync(), latest);
        var opening = latest.Scene(latest.Book.StartScene);
        // A public character opening can have its own portrait even when the
        // cast has no default. Never search later scenes for a likeness.
        var picker = PovChoices.PickerScenario(latest.Book) is { } idOfPicker ? latest.Scene(idOfPicker) : opening;
        var entries = PovChoices.ForOpening(latest.Book, picker)
            .ToDictionary(entry => entry.Person.Id, entry => entry.Action, StringComparer.Ordinal);
        var roles = routes.SelectMany(route => route.RoleIds.Select(role => (Role: role, Route: route)))
            .GroupBy(pair => pair.Role, StringComparer.Ordinal)
            .OrderByDescending(group => latest.ViewpointScore(group.Key))
            .ThenByDescending(group => group.SelectMany(pair => pair.Route.RoleIds).Distinct(StringComparer.Ordinal).Count())
            .ThenByDescending(group => group.Sum(pair => pair.Route.JointDecisions)).Select(group =>
        {
            var role = group.Key;
            var person = latest.Book.Characters.Single(c => c.Id == role);
            var file = entries.TryGetValue(role, out var action)
                ? PovChoices.OpeningPortrait(latest.Book, person, action)
                : role == opening.ViewpointId ? opening.ViewpointPortrait ?? person.Portrait : person.Portrait;
            var url = file == null || !latest.Assets.ContainsKey(file) ? null :
                $"/together/portrait/{id}/{latest.Book.Edition}/{scope.Protect(file, TimeSpan.FromHours(2))}";
            var coverage = latest.BaselineCoverage(role);
            return new PersonaCard(role, person.Name, person.Aliases, url, coverage.Scenes)
                { Coverage = coverage, Introduction = latest.Introduction(person) };
        }).ToArray();
        return new(routes, roles) { Opening = ChapterConditions.For(latest, latest.SharedStories[0].Sections[0]) };
    }

    public async Task<Guid> StartAsync(SharedBook card, int seat, bool synchronized, CancellationToken token)
    {
        var book = await AccessibleAsync(card.Id, card.Edition);
        var story = FindStory(book, card.Fingerprint) ?? throw new KeyNotFoundException();
        if (seat < 0 || seat >= story.Roles.Length) throw new ArgumentOutOfRangeException(nameof(seat));
        return await store.StartSharedAsync(await library.OwnerAsync(), book, story, seat, synchronized, token);
    }

    public async Task<List<SharedSummary>> ShelfAsync(CancellationToken token) =>
        await store.SharedShelfAsync(await library.OwnerAsync(), token);

    public async Task<RoomStatus> StatusAsync(Guid id, bool heartbeat, CancellationToken token) =>
        await store.SharedStatusAsync(id, await library.OwnerAsync(), heartbeat, token);

    internal async Task<GroupScreen> ScreenAsync(Guid id, CancellationToken token)
    {
        var room = await store.SharedRoomAsync(id, await library.OwnerAsync(), token);
        if (room.Seat < 0 || room.State is null) throw new KeyNotFoundException();
        var (book, story) = await StoryAsync(room);
        var screen = GroupScreen.For(room, Card(book, story), story);
        return screen.Passage is null ? screen : screen with
        {
            Conditions = ChapterConditions.For(book, story.Sections[screen.Section])
        };
    }

    public async Task CancelAsync(Guid id, CancellationToken token) =>
        await store.CancelInvitationAsync(id, await library.OwnerAsync(), token);

    public async Task BeginAsync(Guid id, CancellationToken token)
    {
        var owner = await library.OwnerAsync();
        var room = await store.SharedRoomAsync(id, owner, token);
        var (_, story) = await StoryAsync(room);
        if (story.IsChapterReading && story.Roles.Length - room.OpenSeats.Length < 2)
            throw new InvalidOperationException("Wait for another reader to choose a character.");
        await store.BeginSharedAsync(id, owner, token);
    }

    private async Task<(PublishedBook Book, PairedStory Story)> StoryAsync(SharedRoom room)
    {
        var book = await AccessibleAsync(room.BookId, room.Edition);
        var story = FindStory(book, room.Fingerprint) ?? throw new InvalidOperationException("This reading needs its original paired edition.");
        return (book, story);
    }

    public async Task JoinAsync(Guid id, int seat, CancellationToken token)
    {
        var owner = await library.OwnerAsync();
        var room = await store.SharedRoomAsync(id, owner, token);
        await StoryAsync(room);
        if (room.State == null) await store.ClaimSeatAsync(id, owner, seat, token);
        else if (seat != room.Seat) throw new InvalidOperationException("You already have a role in this story.");
    }

    public async Task SwitchRoleAsync(Guid id, long revision, int target, CancellationToken token)
    {
        var owner = await library.OwnerAsync();
        var room = await store.SharedRoomAsync(id, owner, token);
        if (room.Waiting || room.Finished || room.State == null || room.Revision != revision)
            throw new InvalidOperationException("The group has changed. Check the current cast.");
        var (_, story) = await StoryAsync(room);
        var next = room.State.SwitchRole(story, room.Seat, target, room.OpenSeats);
        await store.SwitchSharedRoleAsync(room, owner, target, next, token);
    }

    public async Task MoveAsync(Guid id, SharedCommand command, CancellationToken token)
    {
        var owner = await library.OwnerAsync();
        var room = await store.SharedRoomAsync(id, owner, token);
        if (room.Waiting || room.State == null) throw new KeyNotFoundException();
        var (_, story) = await StoryAsync(room);
        async Task<SharedRoom> Refresh()
        {
            var current = await store.SharedRoomAsync(id, owner, token);
            await StoryAsync(current);
            return current;
        }
        await SubmitAsync(room, story, command, Refresh,
            (current, next, finished) => store.TrySaveSharedAsync(current, owner, next, finished, token), token);
    }

    // Keep the initiating reader's move fixed across a failed revision check.
    // A concurrent claim, vote or withdrawal by another reader is re-evaluated
    // against the new roster before resolving any open role's choice.
    internal static async Task SubmitAsync(SharedRoom initial, PairedStory story, SharedCommand command,
        Func<Task<SharedRoom>> refresh, Func<SharedRoom, SharedReading, bool, Task<bool>> save, CancellationToken token)
    {
        if (initial.State == null || (uint)initial.Seat >= initial.State.Positions.Length)
            throw new KeyNotFoundException();
        command = command with
        {
            ExpectedSeat = command.ExpectedSeat ?? initial.Seat,
            ExpectedSeatVersion = command.ExpectedSeatVersion ?? initial.State.SeatVersion(initial.Seat)
        };
        for (int attempt = 0; attempt < PairedStory.MaximumRoles + 2; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var room = attempt == 0 ? initial : await refresh();
            if (room.Waiting || room.State == null || room.Id != initial.Id || room.Fingerprint != story.Fingerprint)
                throw new KeyNotFoundException();
            var next = room.State.Apply(story, room.Seat, command, room.OpenSeats);
            if (next == room.State || await save(room, next, story.Sections[next.Section].Ending))
                return;
        }
        throw new InvalidOperationException("The group just made a change. Try again.");
    }

    public async Task<SharedView> ReadAsync(Guid id, CancellationToken token)
    {
        var room = await store.SharedRoomAsync(id, await library.OwnerAsync(), token);
        var card = Describe(room.BookId, room.Edition, room.Fingerprint) ?? throw new KeyNotFoundException();
        if (room.Waiting || room.State == null)
            return new(card, room.Seat, room.State == null, room.Waiting, room.Synchronized, room.Revision,
                0, "", false, false, new(), room.OpenSeats, room.Host, 0, "", [], [], [], [], [], false) { RoomId = room.Id };

        var (published, story) = await StoryAsync(room);
        return CurrentView(room, card, story, published.Guide.Geography) with
        {
            Conditions = ChapterConditions.For(published, story.Sections[room.State.Section])
        };
    }

    internal static SharedView CurrentView(SharedRoom room, SharedBook card, PairedStory story, StoryGeography? geography)
    {
        var state = room.State ?? throw new KeyNotFoundException();
        var section = story.Sections[state.Section];
        var view = section.Views[room.Seat];
        var me = state.Positions[room.Seat];
        var others = state.Positions.Select((position, seat) => new SharedReaderProgress(seat, position.Page, position.Ready,
            section.Views[seat].Choices.Length > 0)).Where(position => position.Seat != room.Seat && !room.OpenSeats.Contains(position.Seat)).ToArray();
        var reader = state.ReaderAt(room.Seat);
        var marks = (state.Marks ?? []).Where(mark => mark.Reader == reader).Reverse().ToArray();
        var history = state.Journal.Select(turn =>
        {
            var prior = story.Sections[turn.Section];
            var seat = turn.SeatFor(reader);
            var mine = prior.Views[seat];
            return new SharedJournalEntry(prior.Title, mine.Pages, turn.ChoiceFor(seat) is int choice ? mine.Choices[choice] : null)
                { FirstPage = new(seat, turn.Section, 0) };
        }).ToArray();
        var lines = state.Lines.Where(line => !line.InCharacter || line.Seat == line.SeatFor(reader) ||
            story.Sections[line.Section].CanHear(line.SeatFor(reader), line.Seat)).ToArray();
        var lastPage = me.Page == view.Pages.Length - 1;
        return new(card, room.Seat, false, false, room.Synchronized, room.Revision,
            state.Section, section.Title, others.Any(other => section.CanHear(room.Seat, other.Seat)), section.Ending, me,
            room.OpenSeats, room.Host, view.Pages.Length, view.Pages[me.Page], view.Pages[..me.Page], lastPage ? view.Choices : [],
            history, lines, others, !section.Ending && (!lastPage || !section.HasReaderDecision(room.OpenSeats)))
        {
            Reader = reader,
            RoomId = room.Id,
            AvailableRoles = card.SeatOrder.Where(target => room.OpenSeats.Contains(target) &&
                state.CanSwitchRole(story, room.Seat, target, room.OpenSeats)).ToArray(),
            SeatVersion = state.SeatVersion(room.Seat),
            MarkVersion = state.MarkVersion(reader),
            Memories = marks.Select(mark => new SharedJournalEntry(
                $"{story.Sections[mark.Section].Title} · {card.Roles[mark.Seat]} · Page {mark.Page + 1}",
                [story.Sections[mark.Section].Views[mark.Seat].Pages[mark.Page]], null)
                { FirstPage = new(mark.Seat, mark.Section, mark.Page) }).ToArray(),
            Speech = view.PageSpeech?[me.Page] ?? [],
            Geography = Map(geography, section, card.Roles, room)
        };
    }

    internal static ReadingMap? Map(StoryGeography? geography, SharedSection section, IReadOnlyList<string> roles, SharedRoom room)
    {
        if (room is { Seat: < 0 } or { Waiting: true } or { State: null } || geography is null ||
            section.Views[room.Seat].Map is not { } current) return null;

        var known = current.KnownPlaces.ToHashSet(StringComparer.Ordinal);
        var places = geography.Places.Where(place => place.Id == current.PlaceId || known.Contains(place.Id))
            .Select(place => new ReadingMapPlace(place.Id, place.Name, place.Kind, place.Point,
                place.Id == current.PlaceId, place.Id == current.PlaceId ? "here" : "no-route", null)).ToArray();
        if (places.Length == 0) return null;
        var readers = new List<ReadingMapReader>();
        for (var seat = 0; seat < section.Views.Length; seat++)
        {
            if (room.OpenSeats.Contains(seat) || section.Views[seat].Map is not { } location) continue;
            var isYou = seat == room.Seat;
            var visible = location.PlaceId == current.PlaceId
                ? section.CanHear(room.Seat, seat) : known.Contains(location.PlaceId);
            if (!isYou && !visible) continue;
            readers.Add(new(location.PlaceId, roles[seat], room.ReaderNames.GetValueOrDefault(seat) ??
                (isYou ? null : $"Guest {seat + 1}"), isYou));
        }
        return new(geography.Credit, current.PlaceId, roles[room.Seat], [], places, [], []) { Readers = readers };
    }
}
