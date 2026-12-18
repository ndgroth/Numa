using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Numa.Core;
using Numa.Web.Services;
using Npgsql;

namespace Numa.Checks;

internal static class SharedReadingChecks
{
    internal static async Task CheckPickerAsync(BookCatalog catalog)
    {
        await SharedAutonomyChecks.RunAsync();
        const string owner = "paired-picker-check";
        var readings = new MemoryStore();
        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var library = new ReaderLibrary(catalog, readings, new TestIdentity(owner, registered: true), writer, menus);
        await using var sharedStore = new PostgresReadingStore("Host=127.0.0.1;Database=numa_reader_test;Username=numa_reader_app");
        var shared = new SharedLibrary(library, catalog, sharedStore, new EphemeralDataProtectionProvider());
        foreach (var book in catalog.Latest.Where(book => book.SharedStories.Any()))
        {
            await readings.GrantBookAsync(owner, book.Book.Id, default);
            var picker = await shared.SetupAsync(book.Book.Id);
            Check.That(picker.Roles.Select(role => role.ActionId).ToHashSet().SetEquals(picker.Routes.SelectMany(route => route.RoleIds)),
                "the picker offers every eligible role, including across alternate paired stories");
            var partnerCounts = picker.Roles.Select(role => picker.Routes.Where(route => route.RoleIds.Contains(role.ActionId))
                .SelectMany(route => route.RoleIds).Where(partner => partner != role.ActionId).Distinct().Count()).ToArray();
            Check.That(partnerCounts.SequenceEqual(partnerCounts.OrderDescending()), "the shortlist prioritizes compatible partners");
            foreach (var role in picker.Roles)
            {
                var baseline = book.Metadata.BaselineCastChapters;
                Check.That(role.Coverage.Baseline == (baseline != null) && (baseline is null ||
                    role.Coverage.Count == (baseline.GetValueOrDefault(role.ActionId)?.Length ?? 0)),
                    "the chart shows baseline evidence when the edition supplies it");
            }
            foreach (var route in picker.Routes)
                Check.That(shared.Describe(book.Book.Id, book.Book.Edition, route.Fingerprint)?.Route == route.Route,
                    "an invitation can recover its original route rather than the edition's first paired story");
            Console.WriteLine($"Passed the Read Together picker for {book.Book.Title} with {picker.Roles.Length} characters.");
        }
    }

    private static void CheckChapters(PublishedBook book, PairedStory story)
    {
        var roles = story.Roles;
        var sections = story.Sections;
        Check.That(!book.Metadata.SharedStories.Any() && roles.Distinct().Count() == roles.Length &&
            !roles.Contains("source-narrator") && sections[^1].Ending && sections.Length == book.TotalChapters + 1,
            "shared chapters use distinct playable characters through the complete book");
        Check.That(PairedStory.FromChapters(book.Book, book.Digest)?.Fingerprint == story.Fingerprint,
            "the edition regenerates the same invitation after restart");
        for (int seat = 0; seat < roles.Length; seat++)
        {
            var picker = book.Scene("choose-viewpoint");
            var action = PovChoices.ForOpening(book.Book, picker).Single(pair => pair.Person.Id == roles[seat]).Action;
            var entry = PovChoices.ChapterOpening(book.Book, book.Scene(action.To!))!.Value;
            Check.That(string.Join("\n\n", sections[0].Views[seat].Pages) == entry.Chapter.Passage[entry.Start..],
                "each reader begins at the same paragraph as the solo character");
            var cues = sections.SelectMany(section => section.Views[seat].PageSpeech!.SelectMany(page => page)).ToArray();
            Check.That(cues.Length > 0 && cues.All(line => line.CharacterId == roles[seat]),
                "only the selected character's lines are marked");
        }
        var open = Enumerable.Range(2, roles.Length - 2).ToArray();
        foreach (bool sync in new[] { false, true })
        {
            var state = SharedReading.Start(story, sync);
            for (int index = 0; index < sections.Length - 1; index++)
            {
                var count = sections[index].Views[0].Pages.Length;
                for (int page = 0; page < count; page++)
                {
                    var first = (page + index) % 2;
                    var turn = new SharedCommand(SharedMove.Next, index, page);
                    state = state.Apply(story, first, turn, open);
                    Check.That(state.Section == index && state.Positions[first].Ready == (sync || page == count - 1) &&
                        state.Positions[1 - first].Page == page, "the first reader respects the selected pace");
                    if (index == 0 && page == 0)
                        state = JsonSerializer.Deserialize<SharedReading>(JsonSerializer.Serialize(state))!;
                    state = state.Apply(story, 1 - first, turn, open);
                }
                Check.That(state.Section == index + 1 && state.Journal.Length == index + 1,
                    "both readers reach each chapter without waiting for empty seats");
            }
        }
        Console.WriteLine($"Passed {sections.Length - 1} shared chapters in both modes for {book.Book.Title} with " +
            string.Join(", ", roles.Select(id => book.Book.Characters.Single(person => person.Id == id).Name)) + ".");
    }

    internal static void Run(BookCatalog catalog)
    {
        CheckFourRoles();
        foreach (var book in catalog.Latest)
        foreach (var story in book.SharedStories)
        {
            if (story.IsChapterReading)
            {
                CheckChapters(book, story);
                continue;
            }
            if (story.Version == 2)
            {
                CheckGroup(story);
                Console.WriteLine($"Passed both reading modes and group outcomes in {book.Book.Title} / {story.Title}.");
                continue;
            }
            foreach (var synchronized in new[] { false, true })
            {
                for (int section = 0; section < story.Sections.Length; section++)
                {
                    var current = story.Sections[section];
                    var state = new SharedReading(synchronized) { Section = section };
                    if (current.Ending)
                    {
                        Check.Throws<InvalidOperationException>(() => state.Apply(story, 0,
                            new(SharedMove.Next, section, 0)), "an ending cannot advance");
                        continue;
                    }
                    int last = current.Views[0].Pages.Length - 1;
                    for (int page = 0; page < last; page++)
                    {
                        var move = new SharedCommand(SharedMove.Next, section, page);
                        var waiting = state.Apply(story, 1, move);
                        Check.That(waiting.Positions[0].Page == page &&
                            waiting.Positions[1].Page == (synchronized ? page : page + 1), "each pace respects the other seat");
                        Check.Throws<InvalidOperationException>(() => waiting.Apply(story, 1, move), "duplicate page turns fail");
                        state = waiting.Apply(story, 0, move);
                    }

                    for (int first = 0; first < current.Next.Length; first++)
                    for (int second = 0; second < current.Next[first].Length; second++)
                    {
                        var left = new SharedCommand(SharedMove.Choose, section, last, first);
                        var right = new SharedCommand(SharedMove.Choose, section, last, second);
                        var pending = state.Apply(story, 0, left);
                        var restored = JsonSerializer.Deserialize<SharedReading>(JsonSerializer.Serialize(pending))!;
                        var result = restored.Apply(story, 1, right);
                        var reversed = state.Apply(story, 1, right).Apply(story, 0, left);
                        Check.That(result.Section == current.Next[first][second] && result.Journal.Length == 1 &&
                            result.Journal.SequenceEqual(reversed.Journal) && result.Section == reversed.Section &&
                            result.Positions.All(p => p == new ReadingPosition()), "one outcome regardless of arrival order or reload");
                        Check.Throws<InvalidOperationException>(() => result.Apply(story, 0, left), "a stale choice cannot cross scenes");
                    }
                }
            }
            Check.Throws<BookValidationException>(() => (story with { Roles = [story.Roles[0], story.Roles[0]] })
                .Validate(book.Book), "a shared edition needs distinct viewpoints");
            Console.WriteLine($"Passed both reading modes and every paired decision in {book.Book.Title} / {story.Title}.");
        }
    }

    private static void CheckFourRoles()
    {
        string[] cast = ["ada", "beck", "cam", "dev"];
        var book = new BookEdition { Characters = cast.Select(role => new StoryCharacter { Id = role, Name = role }).ToList() };
        var views = cast.Select(role => new RolePassage([$"{role} reaches the door.", "The latch is visible now."], ["Offer to help", "Wait"])
            { UnclaimedChoice = 1 }).ToArray();
        SharedSection[] sections = [new("Arrival", views, [])
            {
                Rules = [.. Enumerable.Range(0, 4).Select(seat => new SharedRule(seat + 1) { Choices = [new(seat, 0)] }), new(5)],
                Conversations = [[0, 2], [1, 3]]
            }, .. Enumerable.Range(0, 5).Select(index => new SharedSection($"Outcome {index}",
                cast.Select(_ => new RolePassage([$"The group reaches outcome {index}."], [])).ToArray(), []))];
        var story = new PairedStory(2, "Four at a door", "Fixture", cast, sections);
        story.Validate(book);
        CheckGroup(story);
        foreach (var synchronized in new[] { false, true }) CheckRolePrivacy(story, synchronized);
        var partial = SharedReading.Start(story, true).Apply(story, 0, new(SharedMove.Next, 0, 0), [1, 2, 3]);
        Check.That(partial.Positions.All(position => position.Page == 1), "open roles track the synchronized page without blocking it");
        Check.Throws<InvalidOperationException>(() => partial.Apply(story, 1, new(SharedMove.Choose, 0, 1, 1), [1, 3]),
            "an unclaimed role cannot submit a choice");
        var waiting = partial.Apply(story, 0, new(SharedMove.Choose, 0, 1, 1), [1, 3]);
        Check.That(waiting.Section == 0, "a role claimed mid-scene participates in the next decision");
        var joined = waiting.Apply(story, 2, new(SharedMove.Choose, 0, 1, 0), [1, 3]);
        Check.That(joined.Section == 3 && joined.Journal[0].Choices![1] == 1 &&
            joined.Journal[0].ChoiceFor(1) is null && joined.Journal[0].ChoiceFor(2) == 0,
            "unclaimed choices resolve automatically without appearing as reader submissions");
        Check.That(sections[0].CanHear(2, 0) && !sections[0].CanHear(1, 0), "conversation groups keep out-of-earshot roles separate");
        var rules = sections[0].Rules!;
        var shadowed = story with { Sections = [sections[0] with { Rules = [rules[0], rules[0] with { To = 2 }, .. rules.Skip(1)] }, .. sections.Skip(1)] };
        Check.Throws<BookValidationException>(() => shadowed.Validate(book), "an unreachable group rule cannot masquerade as an outcome");

        var impossible = story with { GroupFacts = ["missing"], Sections =
            [sections[0] with { Rules = [.. rules.SkipLast(1).Select(rule => rule with { Requires = ["missing"] }), rules[^1]] }, .. sections.Skip(1)] };
        Check.Throws<BookValidationException>(() => impossible.Validate(book), "references to impossible flags do not make rules and endings reachable");

        var cosmetic = story with { GroupFacts = ["unused"], Sections =
            [sections[0] with { Rules = [.. rules.SkipLast(1).Select(rule => rule with { To = 1, Add = ["unused"] }), rules[^1] with { To = 1 }] }, sections[1]] };
        Check.Throws<BookValidationException>(() => cosmetic.Validate(book), "changing unused hidden state does not earn a reader seat");

        var legacy = new PairedStory(1, "A pair", "Fixture", cast.Take(2).ToArray(),
            [new("At the door", views.Take(2).Select(view => view with { Pages = [view.Pages[0]], UnclaimedChoice = null }).ToArray(), [[1, 2], [2, 1]]),
             .. sections.Skip(1).Take(2).Select(section => section with { Views = section.Views.Take(2).ToArray() })]);
        legacy.Validate(book);
        var beforeSecondPlayer = SharedReading.Start(legacy, false).Apply(legacy, 0, new(SharedMove.Choose, 0, 0, 1), [1]);
        Check.That(beforeSecondPlayer.Section == 2 && beforeSecondPlayer.Journal[0].Second == 0 && beforeSecondPlayer.Journal[0].ChoiceFor(1) is null,
            "a two-role story can start before its second role is claimed and uses the first authored choice by default");
        var swapped = SharedReading.Start(legacy, false).SwitchRole(legacy, 0, 1, [1])
            .Apply(legacy, 1, new(SharedMove.Choose, 0, 0, 1), [0]);
        Check.That(swapped.Journal.Single().SeatFor(0) == 1 && swapped.Journal.Single().ChoiceFor(1) == 1,
            "the paired journal keeps the role that actually made the choice");
        Console.WriteLine("Passed shared role eligibility, page position, private speech, recall and stale input checks.");
    }

    private static void CheckRolePrivacy(PairedStory story, bool synchronized)
    {
        var card = new SharedBook("door", story.Title, "1", story.Title, story.Roles, "", story.Fingerprint, story.Roles, 1);
        SharedView View(SharedReading state, int seat, int vacant) => SharedLibrary.CurrentView(
            new(Guid.NewGuid(), card.Id, card.Edition, story.Fingerprint, seat, false, synchronized, 0, state, [vacant], false, false),
            card, story, null);
        var state = SharedReading.Start(story, synchronized);
        foreach (var seat in new[] { 0, 1, 2 })
            state = state.Apply(story, seat, new(SharedMove.Next, 0, 0), [3]);
        state = state.Apply(story, 2, new(SharedMove.Message, 0, 1, Text: "Private", InCharacter: true, MessageId: Guid.NewGuid()), [3])
            .Apply(story, 0, new(SharedMove.Message, 0, 1, Text: "Group", MessageId: Guid.NewGuid()), [3])
            .Apply(story, 0, new(SharedMove.Remember, 0, 1), [3]);
        var before = View(state, 0, 3);
        Check.That(before.AvailableRoles is [3] && before.PageSaved && before.Lines.Length == 2,
            "only the vacant character is offered and the current reader heard the private line");
        var switched = state.SwitchRole(story, 0, 3, [3]);
        switched = JsonSerializer.Deserialize<SharedReading>(JsonSerializer.Serialize(switched))!;
        var other = View(switched, 1, 0);
        Check.That(other.AvailableRoles is [0] && other.Me == state.Positions[1] && switched.ReaderAt(1) == 1,
            "a competing reader still holds their original role and page after the claim");
        Check.Throws<InvalidOperationException>(() => switched.SwitchRole(story, 1, 3, other.OpenSeats),
            "the newly occupied seat cannot be claimed by the competing reader");
        var after = View(switched, 3, 0);
        Check.That(after.Me.Page == 1 && after.Section == 0 && after.Memories.Single().Title == before.Memories.Single().Title &&
            !after.PageSaved && after.Lines.Length == 2 && after.IsMine(after.Lines.Single(l => !l.InCharacter)) &&
            switched.Positions[0].Page == (synchronized ? 1 : 0) && switched.Positions[2] == state.Positions[2],
            "changing roles preserves the reader's page, saved original viewpoint, heard speech and chat identity");
        var replacement = View(switched.SwitchRole(story, 1, 0, [0]), 0, 1);
        Check.That(replacement.Memories.Length == 0 && replacement.Lines is [{ InCharacter: false } group] &&
            !replacement.IsMine(group), "taking the vacated role never grants the former reader's marks, speech or chat identity");
        var returned = switched.SwitchRole(story, 3, 0, [0]);
        foreach (var command in new[]
        {
            before.Command(SharedMove.Choose, 0), before.Command(SharedMove.Remember),
            before.Command(SharedMove.Message) with { Text = "Delayed", MessageId = Guid.NewGuid(), InCharacter = true }
        })
        {
            Check.Throws<InvalidOperationException>(() => switched.Apply(story, 3, command, [0]),
                "queued input cannot follow a reader into another role");
            Check.Throws<InvalidOperationException>(() => returned.Apply(story, 0, command, [3]),
                "leaving and returning to the same seat invalidates an older event");
        }
    }

    private static async Task CheckRoleChangesAsync(BookCatalog catalog, PublishedBook book, PairedStory story, string connection)
    {
        await using var store = new PostgresReadingStore(connection);
        var readers = new MemoryStore();
        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var protection = new EphemeralDataProtectionProvider();
        async Task<SharedLibrary> Library(string owner)
        {
            await readers.GrantBookAsync(owner, book.Book.Id, default);
            return new(new ReaderLibrary(catalog, readers, new TestIdentity(owner, registered: true), writer, menus),
                catalog, store, protection);
        }
        var host = await Library("switch-host");
        var partner = await Library("switch-partner");
        var id = await store.StartSharedAsync("switch-host", book, story, 0, synchronized: false, default);
        await partner.JoinAsync(id, 1, default);
        await host.BeginAsync(id, default);
        await host.MoveAsync(id, new(SharedMove.Remember, 0, 0), default);
        if (story.Sections[0].Views[0].Pages.Length > 1)
            await host.MoveAsync(id, new(SharedMove.Next, 0, 0), default);
        var initial = await host.ReadAsync(id, default);
        await Check.ThrowsAsync<InvalidOperationException>(() => host.SwitchRoleAsync(id, initial.Revision, 1, default),
            "an occupied role cannot be taken");
        async Task<bool> Claim(SharedLibrary library)
        {
            try { await library.SwitchRoleAsync(id, initial.Revision, 2, default); return true; }
            catch (InvalidOperationException) { return false; }
        }
        var results = await Task.WhenAll(Claim(host), Claim(partner));
        var after = await host.ReadAsync(id, default);
        var other = await partner.ReadAsync(id, default);
        Check.That(results.Count(won => won) == 1 && after.Seat == (results[0] ? 2 : 0) && other.Seat == (results[1] ? 2 : 1) &&
            after.Revision == initial.Revision + 1 && other.Revision == after.Revision &&
            !after.AvailableRoles.Contains(2) && !other.AvailableRoles.Contains(2) &&
            after.Memories.Length == 1 && other.Memories.Length == 0 && after.Me.Page == initial.Me.Page && other.Me.Page == 0 && after.Section == 0 &&
            after.OpenSeats.Contains(results[0] ? 0 : 1), "only one reader wins the seat and private memories stay with their owner");
        Console.WriteLine("Passed concurrent shared character changes and private page recall in PostgreSQL.");
    }

    internal static async Task CheckStorageAsync(BookCatalog catalog, int port)
    {
        var connectionString = $"Host=127.0.0.1;Port={port};Database=numa_reader_test;Username=numa_reader_app";
        foreach (var edition in catalog.Latest)
            if (edition.SharedStories.FirstOrDefault(s => s.IsChapterReading && s.Roles.Length >= 3) is { } chapters)
                await CheckRoleChangesAsync(catalog, edition, chapters, connectionString);
        if (!catalog.Latest.Any(edition => edition.Metadata.SharedStories.Any(story => story.Roles.Length == 3)))
        {
            Check.That(catalog.Latest.Any(b => b.SharedStories.Any(s => s.IsChapterReading && s.Roles.Length >= 3)),
                "supply a shared chapter or group fixture");
            return;
        }
        var book = catalog.Latest.First(edition => edition.Metadata.SharedStories.Any(story => story.Roles.Length == 3));
        var legacy = book.Metadata.SharedStories.First(story => story.Version == 1);
        var group = book.Metadata.SharedStories.First(story => story.Roles.Length == 3);
        var oldFingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            legacy.Version, legacy.Title, legacy.Source, legacy.Roles,
            Sections = legacy.Sections.Select(section => new { section.Title, section.Views, section.Next, section.Together })
        })));
        Check.That(oldFingerprint == legacy.Fingerprint, "version 1 invitations retain their original route fingerprints");
        var migratedId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        var oldState = SharedReading.Start(legacy, synchronized: true);
        if (legacy.Sections[0].Views[0].Pages.Length > 1)
            oldState = oldState.Apply(legacy, 0, new(SharedMove.Next, 0, 0));
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var oldSchema = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS numa_reader.shared_readings (
                    id uuid PRIMARY KEY, book_id text NOT NULL, edition text NOT NULL, fingerprint text NOT NULL,
                    host text NOT NULL, guest text CHECK (guest <> host), host_seat integer NOT NULL CHECK (host_seat IN (0,1)),
                    synchronized boolean NOT NULL, revision bigint NOT NULL DEFAULT 0, state bytea NOT NULL, finished boolean NOT NULL DEFAULT false,
                    updated timestamptz NOT NULL DEFAULT now(), host_seen timestamptz DEFAULT now(), guest_seen timestamptz DEFAULT now()
                )
                """, connection);
            await oldSchema.ExecuteNonQueryAsync();
            await using var seed = new NpgsqlCommand("""
                INSERT INTO numa_reader.shared_readings(id,book_id,edition,fingerprint,host,guest,host_seat,synchronized,revision,state)
                VALUES ($1,$3,$4,$5,'old-host','old-guest',1,true,7,$6), ($2,$3,$4,$5,'pending-host',NULL,0,true,0,$6)
                """, connection);
            seed.Parameters.AddWithValue(migratedId);
            seed.Parameters.AddWithValue(pendingId);
            seed.Parameters.AddWithValue(book.Book.Id);
            seed.Parameters.AddWithValue(book.Book.Edition);
            seed.Parameters.AddWithValue(oldFingerprint);
            seed.Parameters.AddWithValue(JsonSerializer.SerializeToUtf8Bytes(oldState, JsonSerializerOptions.Web));
            await seed.ExecuteNonQueryAsync();
        }

        await using var store = new PostgresReadingStore(connectionString);
        var oldRoom = await store.SharedRoomAsync(migratedId, "old-guest", default);
        Check.That(oldRoom is { Seat: 0, Waiting: false, Revision: 7 } && oldRoom.State!.Positions.SequenceEqual(oldState.Positions) &&
            (await store.SharedRoomAsync(migratedId, "old-host", default)).Seat == 1, "migration preserves both legacy seats and the partial turn");
        var oldInvitation = await store.SharedRoomAsync(pendingId, "new-guest", default);
        Check.That(oldInvitation.State is null && oldInvitation.OpenSeats.SequenceEqual([1]), "migration preserves unused invitation links");
        await store.ClaimSeatAsync(pendingId, "new-guest", 1, default);
        Check.That(!(await store.SharedRoomAsync(pendingId, "new-guest", default)).Waiting, "a migrated invitation can still be accepted");

        var id = await store.StartSharedAsync("group-host", book, group, 2, synchronized: false, default);
        async Task<string?> Claim(string owner)
        {
            try { await store.ClaimSeatAsync(id, owner, 0, default); return owner; }
            catch (InvalidOperationException) { return null; }
        }
        var claims = await Task.WhenAll(Claim("reader-a"), Claim("reader-b"));
        var winner = claims.OfType<string>().Single();
        var remaining = winner == "reader-a" ? "reader-b" : "reader-a";
        var openRoom = await store.SharedRoomAsync(id, remaining, default);
        Check.That(openRoom is { State: null, Waiting: true } && openRoom.OpenSeats.SequenceEqual([1]),
            "concurrent claims assign a role once and reveal no private reading to the remaining guest");
        var hostBefore = await store.SharedRoomAsync(id, "group-host", default);
        Check.That(hostBefore is { Host: true, Seat: 2 } &&
            !await store.TrySaveSharedAsync(hostBefore, "group-host", hostBefore.State!, false, default),
            "a room starts after all three roles are claimed");
        await store.ClaimSeatAsync(id, remaining, 1, default);

        var readers = new MemoryStore();
        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var protection = new EphemeralDataProtectionProvider();
        SharedLibrary For(string owner) => new(new ReaderLibrary(catalog, readers, new TestIdentity(owner, registered: true), writer, menus),
            catalog, store, protection);
        foreach (var owner in new[] { winner, remaining, "group-host" }) await readers.GrantBookAsync(owner, book.Book.Id, default);
        var first = For(winner);
        var second = For(remaining);
        var third = For("group-host");
        var firstSeat = await store.SharedRoomAsync(id, winner, default);
        Check.That(!await store.TrySaveSharedAsync(firstSeat, remaining, firstSeat.State!, false, default),
            "A group member cannot commit a different reader's seat snapshot.");
        var choices = group.Sections[0].Views;
        Check.That(choices.All(view => view.Pages.Length == 1 && view.Choices.Length > 0), "use a fixture with a three-role opening decision");
        await Task.WhenAll(first.MoveAsync(id, new(SharedMove.Choose, 0, 0, 0), default),
            second.MoveAsync(id, new(SharedMove.Choose, 0, 0, 0), default), third.MoveAsync(id, new(SharedMove.Choose, 0, 0, 0), default));
        var next = await first.ReadAsync(id, default);
        Check.That(next.Section == 1 && next.History.Length == 1, "three concurrent choices advance the persisted room exactly once");
        await first.MoveAsync(id, new(SharedMove.Message, 1, 0, Text: "Can you hear this?", InCharacter: true, MessageId: Guid.NewGuid()), default);
        Check.That((await second.ReadAsync(id, default)).Lines.Length == 0 && (await third.ReadAsync(id, default)).Lines.Length == 1,
            "character dialogue reaches only the roles in earshot");
        await Check.ThrowsAsync<InvalidOperationException>(() => second.MoveAsync(id,
            new(SharedMove.Message, 1, 0, Text: "Can you hear me?", InCharacter: true, MessageId: Guid.NewGuid()), default),
            "an out-of-earshot observer cannot send dialogue into the conversation");
        await Task.WhenAll(first.MoveAsync(id, new(SharedMove.Choose, 1, 0, 0), default), third.MoveAsync(id, new(SharedMove.Choose, 1, 0, 0), default));
        var ending = await second.ReadAsync(id, default);
        Check.That(ending is { Ending: true, Section: 2 } && ending.History[^1].Choice is null &&
            (await second.ShelfAsync(default)).Single(room => room.Id == id).Finished, "an observing role never has to vote and can reopen the shared ending");
        Check.That((await store.SharedStatusAsync(id, "group-host", true, default)).OnlineSeats.SequenceEqual([0,1]),
            "group heartbeat reports online seats without exposing accounts");
        var account = Guid.NewGuid().ToString("N");
        await store.CreateAccountAsync(account, "Test reader", $"{account}@example.test", "US", "test-fixture", "group-host", []);
        Check.That((await store.SharedRoomAsync(id, account, default)) is { Seat: 2, Host: true } &&
            (await store.SharedShelfAsync(account, default)).Any(room => room.Id == id && room.Finished),
            "creating an account transfers the browser's group role and ending");

        const string earlyHost = "early-host", lateReader = "late-reader", finalReader = "final-reader";
        foreach (var owner in new[] { earlyHost, lateReader, finalReader }) await readers.GrantBookAsync(owner, book.Book.Id, default);
        var early = For(earlyHost);
        var late = For(lateReader);
        var last = For(finalReader);
        var earlyRoom = await store.StartSharedAsync(earlyHost, book, group, 0, synchronized: true, default);
        await Check.ThrowsAsync<InvalidOperationException>(() => late.BeginAsync(earlyRoom, default), "only the host can start with open roles");
        await early.BeginAsync(earlyRoom, default);
        await early.MoveAsync(earlyRoom, new(SharedMove.Choose, 0, 0, 0), default);
        var activeInvite = await late.ReadAsync(earlyRoom, default);
        Check.That(activeInvite is { Invitation: true, Waiting: false, Passage: "" } && activeInvite.OpenSeats.SequenceEqual([1, 2]),
            "an active invitation keeps open role status without disclosing passages");
        var beforeClaim = await store.SharedRoomAsync(earlyRoom, earlyHost, default);
        await late.JoinAsync(earlyRoom, 1, default);
        Check.That(!await store.TrySaveSharedAsync(beforeClaim, earlyHost, beforeClaim.State!, false, default),
            "a late claim invalidates decisions prepared against the earlier cast");
        await last.JoinAsync(earlyRoom, 2, default);
        Check.That(await last.ReadAsync(earlyRoom, default) is { Section: 1, Seat: 2, OpenSeats.Length: 0 } &&
            (await late.ReadAsync(earlyRoom, default)).History.Single().Choice is null,
            "late readers claim available roles at the current scene and inherit only their viewpoint");
        await Task.WhenAll(early.MoveAsync(earlyRoom, new(SharedMove.Choose, 1, 0, 0), default),
            last.MoveAsync(earlyRoom, new(SharedMove.Choose, 1, 0, 0), default));
        Check.That(await late.ReadAsync(earlyRoom, default) is { Ending: true, Section: 2 }, "late readers follow the existing story through its ending");

        var observingHost = await store.StartSharedAsync(earlyHost, book, group, 1, synchronized: false, default);
        await early.BeginAsync(observingHost, default);
        await early.MoveAsync(observingHost, new(SharedMove.Choose, 0, 0, 0), default);
        Check.That(await early.ReadAsync(observingHost, default) is { Section: 1, CanContinue: true, Choices.Length: 0 },
            "an observer can continue when all roles choosing in that section are unclaimed");
        await early.MoveAsync(observingHost, new(SharedMove.Next, 1, 0), default);
        Check.That(await early.ReadAsync(observingHost, default) is { Ending: true }, "an unclaimed cast can resolve the next decision by its defaults");
        await Check.ThrowsAsync<KeyNotFoundException>(() => last.ReadAsync(observingHost, default), "an outstanding invitation closes when the story ends");
        Console.WriteLine("Passed PostgreSQL migration, concurrent seat claims, three-reader turns, private dialogue and saved endings.");
        Console.WriteLine("Passed starting with open roles, late claims and shared progress after joining.");
    }

    private static void CheckGroup(PairedStory story)
    {
        foreach (var synchronized in new[] { false, true })
        {
            var pending = new Queue<SharedReading>();
            pending.Enqueue(SharedReading.Start(story, synchronized));
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var endings = new HashSet<int>();
            while (pending.TryDequeue(out var state) && visited.Count < 256)
            {
                if (!visited.Add($"{state.Section}/{string.Join(',', state.Facts ?? [])}")) continue;
                var scene = story.Sections[state.Section];
                if (scene.Ending) { endings.Add(state.Section); continue; }
                var seats = Enumerable.Range(0, story.Roles.Length).ToArray();
                var deciding = seats.Where(seat => scene.Views[seat].Choices.Length > 0).ToArray();
                var last = scene.Views[0].Pages.Length - 1;
                foreach (var page in Enumerable.Range(0, last))
                foreach (var seat in synchronized || deciding.Length == 0 ? seats : deciding)
                    state = state.Apply(story, seat, new(SharedMove.Next, state.Section, page));
                foreach (var observer in seats.Except(deciding))
                    Check.Throws<InvalidOperationException>(() => state.Apply(story, observer,
                        new(SharedMove.Choose, state.Section, state.Positions[observer].Page, 0)), "a character without a decision cannot submit a choice");

                IEnumerable<int[]> combinations = [Array.Empty<int>()];
                foreach (var seat in deciding)
                    combinations = combinations.SelectMany(prefix => Enumerable.Range(0, scene.Views[seat].Choices.Length)
                        .Select(choice => prefix.Append(choice).ToArray()));
                foreach (var choices in combinations.Take(128))
                {
                    var orders = deciding.Length == 0 ? seats : deciding;
                    SharedReading Resolve(IEnumerable<int> ordering)
                    {
                        var result = state;
                        foreach (var seat in ordering)
                        {
                            var command = deciding.Length == 0 ? new SharedCommand(SharedMove.Next, state.Section, last) :
                                new SharedCommand(SharedMove.Choose, state.Section, last, choices[Array.IndexOf(deciding, seat)]);
                            result = JsonSerializer.Deserialize<SharedReading>(JsonSerializer.Serialize(result))!.Apply(story, seat, command);
                        }
                        return result;
                    }
                    var forward = Resolve(orders);
                    var reverse = Resolve(orders.Reverse());
                    Check.That(forward.Section > state.Section && forward.Section == reverse.Section &&
                        (forward.Facts ?? []).SequenceEqual(reverse.Facts ?? []) &&
                        forward.Journal[^1].Choices!.SequenceEqual(reverse.Journal[^1].Choices!),
                        "order and reloads preserve group decisions and their authored facts");
                    pending.Enqueue(forward);
                }
            }
            Check.That(endings.Count > 0, "at least one group ending is reachable in both reading modes");
            if (story.Roles.Length <= 3 && story.Sections.Length <= 20 && visited.Count < 256)
                Check.That(endings.Count == story.Sections.Count(section => section.Ending), "every ending in a small group route is reachable");
        }
    }
}
