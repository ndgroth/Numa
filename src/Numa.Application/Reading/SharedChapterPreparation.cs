using Numa.Core;

namespace Numa.Web.Services;

// Only the confirmed role's opening can leave this service. A prepared page
// contains ordinary layout data, never a choice, private chat or future state.
public sealed class SharedChapterOpening
{
    private readonly string text;
    private readonly IReadOnlyList<PassageBlock> blocks;
    public ChapterConditions? Conditions { get; }

    internal SharedChapterOpening(PublishedBook book, SharedSection section, int seat)
    {
        text = section.Views[seat].Pages[0];
        blocks = CorrespondenceLayout.Page(text);
        Conditions = ChapterConditions.For(book, section)?.Prepare(text, blocks);
    }

    public IReadOnlyList<PassageBlock>? ForPage(string passage) => passage == text ? blocks : null;
}

// Scoped to one circuit. Work starts only at the end of a shared section.
// Skip rather than queue work behind another room. The normal renderer can
// always produce identical results if the group moves before we finish.
public sealed class SharedChapterPreparation : IDisposable
{
    private static readonly SemaphoreSlim Workers = new(2, 2);
    private readonly Lock gate = new();
    private Batch? active;
    private bool disposed;
    internal Task Completion { get { lock (gate) return active?.Work ?? Task.CompletedTask; } }

    private sealed record Position(string Owner, Guid Room, string Book, string Edition, string Digest,
        string Fingerprint, int Seat, int Reader, int SeatVersion, int Section, long Revision);

    private sealed class Batch(Position key, PublishedBook book, SharedReading state, int[] vacancies,
        CancellationTokenSource stop, Task<Dictionary<int, SharedChapterOpening>> work) : IDisposable
    {
        internal Position Key => key;
        internal Task<Dictionary<int, SharedChapterOpening>> Work => work;
        internal bool Cancelled => stop.IsCancellationRequested;
        private readonly int count = state.Journal.Length;
        // The v3 clock depends on the bounded chain of confirmed transitions.
        // No messages or personal marks participate in revalidation.
        private readonly SharedReading before = state with
        {
            Journal = state.Journal.LastOrDefault()?.Outcome!=null ? [..state.Journal] : [],
            Lines = [], Marks = null, MarkVersions = null, Positions = [.. state.Positions],
            Readers = state.Readers?.ToArray(), SeatVersions = state.SeatVersions?.ToArray(), Facts = state.Facts?.ToArray()
        };

        internal SharedChapterOpening? Confirmed(Position now, PublishedBook current, PairedStory story,
            SharedReading after, int[] openSeats)
        {
            if (Cancelled || !Work.IsCompletedSuccessfully || !ReferenceEquals(book, current) ||
                now.Revision != Key.Revision + 1 || now.Section == Key.Section ||
                now != (Key with { Revision = now.Revision, Section = now.Section, SeatVersion = 0 }) ||
                !openSeats.SequenceEqual(vacancies) || after.Synchronized != before.Synchronized ||
                after.Journal.Length != count + 1 || after.Journal[^1].Section != Key.Section ||
                after.Journal[^1].SeatFor(Key.Reader) != Key.Seat ||
                !Work.Result.TryGetValue(now.Section, out var page)) return null;

            var source = story.Sections[Key.Section];
            bool decides = source.HasReaderDecision(openSeats);
            var pending = Enumerable.Range(0, before.Positions.Length).Where(i => !openSeats.Contains(i) &&
                (!decides || source.Views[i].Choices.Length > 0) && !before.Positions[i].Ready).Take(2).ToArray();
            if (pending is not [var seat]) return null;
            // Recheck the *recorded* last move against the source snapshot.
            // No hypothetical votes are cast and the projection is discarded.
            var receipt = after.Journal[^1];
            if (story.Version >= 2 && receipt.Choices?.Length != before.Positions.Length) return null;
            var command = new SharedCommand(decides ? SharedMove.Choose : SharedMove.Next, Key.Section,
                before.Positions[seat].Page, receipt.ChoiceFor(seat))
                { ExpectedSeat = seat, ExpectedSeatVersion = before.SeatVersion(seat) };
            SharedReading expected;
            try
            {
                after.RequireWorld(story);
                expected = before.Apply(story, seat, command, openSeats);
            }
            catch (InvalidOperationException) { return null; }
            if (expected.Section != after.Section || expected.Journal.Length!=before.Journal.Length+1 ||
                expected.Journal[^1] is not {} confirmed ||
                !SharedChronology.Matches(confirmed.Outcome,receipt.Outcome) ||
                !expected.Positions.SequenceEqual(after.Positions) ||
                !(expected.Facts ?? []).SequenceEqual(after.Facts ?? []) ||
                !(confirmed.UnclaimedSeats ?? []).SequenceEqual(receipt.UnclaimedSeats ?? [])) return null;
            for (int i = 0; i < expected.Positions.Length; i++)
                if (expected.ReaderAt(i) != after.ReaderAt(i) || receipt.SeatFor(after.ReaderAt(i)) != i ||
                    confirmed.ChoiceFor(i) != receipt.ChoiceFor(i)) return null;
            return page.ForPage(story.Sections[now.Section].Views[now.Seat].Pages[0]) != null ? page : null;
        }

        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }

    public SharedChapterOpening? Observe(string owner, Guid room, long revision, int seat, int[] openSeats,
        PublishedBook book, PairedStory story, SharedReading state, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (disposed) return null;
            if (string.IsNullOrWhiteSpace(owner) || room == Guid.Empty || revision < 0 ||
                (uint)seat >= story.Roles.Length || state.Positions.Length != story.Roles.Length ||
                state.Readers != null && state.Readers.Length != state.Positions.Length ||
                state.SeatVersions != null && state.SeatVersions.Length != state.Positions.Length ||
                (uint)state.Section >= story.Sections.Length || openSeats.Contains(seat) ||
                story.Roles.Length - openSeats.Length < 2 || string.IsNullOrEmpty(story.Fingerprint) ||
                !book.SharedStories.Any(route => ReferenceEquals(story, route)))
            {
                Clear();
                return null;
            }
            var key = new Position(owner, room, book.Book.Id, book.Book.Edition, book.Digest, story.Fingerprint,
                seat, state.ReaderAt(seat), state.SeatVersion(seat), state.Section, revision);
            if (active is { Cancelled:false } batch && (batch.Key == key ||
                batch.Key.Room == room && batch.Key.Revision > revision)) return null;
            var vacancies = openSeats.Order().ToArray();
            var page = active?.Confirmed(key, book, story, state, vacancies);
            Clear();
            var section = story.Sections[state.Section];
            if (!section.Ending && state.Positions[seat].Page == section.Views[seat].Pages.Length - 1 &&
                Workers.Wait(0))
            {
                var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
                var jobToken = lifetime.Token;
                var facts = (state.Facts ?? []).ToHashSet(StringComparer.Ordinal);
                var work = Task.Run(() => Prepare(book, story, section, seat, vacancies, facts, jobToken));
                active = new(key, book, state, vacancies, lifetime, work);
            }
            return page;
        }
    }

    private static Dictionary<int, SharedChapterOpening> Prepare(PublishedBook book, PairedStory story,
        SharedSection section, int seat, int[] openSeats, HashSet<string> facts, CancellationToken token)
    {
        try
        {
            // Ignore private votes. Only earned facts and the edition's rules
            // for vacant roles can narrow the possible pages during discussion.
            bool Possible(SharedRule rule) => (rule.Requires ?? []).All(facts.Contains) &&
                !(rule.Forbids ?? []).Any(facts.Contains) && (rule.Choices ?? []).All(c => !openSeats.Contains(c.Seat) ||
                    section.Views[c.Seat].ResolveChoice(new(), true) == c.Choice);
            var next = story.Version == 1 ? section.Next.SelectMany(row => row) :
                (section.Rules ?? []).Where(Possible).Select(r => r.To);
            var result = new Dictionary<int, SharedChapterOpening>();
            foreach (int index in next.Distinct().Take(StoryEngine.MaximumSuggestions))
            {
                if (token.IsCancellationRequested) return [];
                result[index] = new(book, story.Sections[index], seat);
            }
            return result;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or
            System.Text.RegularExpressions.RegexMatchTimeoutException) { return []; }
        finally { Workers.Release(); }
    }

    public void Clear()
    {
        lock (gate)
        {
            active?.Dispose();
            active = null;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Clear();
        }
    }
}
