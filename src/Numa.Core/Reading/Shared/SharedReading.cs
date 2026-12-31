using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Core;

// Version 1 uses the two-role matrix. Version 2 uses ordered group rules.
// Version 3 also records elapsed story time and role-specific observations.
public sealed partial record PairedStory(int Version, string Title, string Source, string[] Roles, SharedSection[] Sections)
{
    public const int MaximumRoles = 12;
    private const int MaximumPages = 32;
    private const int MaximumPageLength = 8000;
    private int groupJointDecisions;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[]? GroupFacts { get; init; }
    [JsonIgnore] public string Fingerprint { get; private set; } = "";
    [JsonIgnore] public int JointDecisions => Version >= 2 ? groupJointDecisions : Sections.Count(section => section.Next.Length > 1 &&
        section.Next.Any(row => row.Distinct().Count() > 1) &&
        section.Next.Skip(1).Any(row => !row.SequenceEqual(section.Next[0])));
    [JsonIgnore] public bool HasJointDecision => JointDecisions > 0;

    public void Validate(BookEdition book) => Validate(book, null);

    private void Validate(BookEdition book, string? chapterDigest)
    {
        if (Version is not (1 or 2 or 3) || string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Source) ||
            Roles is not { Length: >= 2 and <= MaximumRoles } || Version == 1 && (Roles.Length != 2 || GroupFacts is not null) ||
            Roles.Distinct(StringComparer.Ordinal).Count() != Roles.Length ||
            Roles.Any(id => !book.Characters.Any(c => c.Id == id)) ||
            Sections is not { Length: >= 2 and <= 256 })
            throw new BookValidationException("A shared story needs known, distinct cast members, a source and a supported version.");

        var known = (GroupFacts ?? []).ToHashSet(StringComparer.Ordinal);
        if (GroupFacts is { Length: > 64 } || known.Count != (GroupFacts?.Length ?? 0) ||
            known.Any(fact => string.IsNullOrWhiteSpace(fact) || fact.Length > 80))
            throw new BookValidationException("Shared story facts need distinct, short names.");
        var reachable = new HashSet<int> { 0 };
        for (var index = 0; index < Sections.Length; index++)
        {
            var section = Sections[index];
            if (!reachable.Contains(index) || section is null || string.IsNullOrWhiteSpace(section.Title) ||
                section.Views is null || section.Views.Length != Roles.Length || section.Next is null)
                throw new BookValidationException($"Invalid or unreachable shared section {index}.");
            foreach (var view in section.Views)
            {
                if (view is null || view.Pages is not { Length: >= 1 and <= MaximumPages } ||
                    view.Pages.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > MaximumPageLength) ||
                    section.Ending && view.Pages.Length != 1 ||
                    view.Choices is null || view.Choices.Length > StoryEngine.MaximumSuggestions ||
                    view.Choices.Any(c => string.IsNullOrWhiteSpace(c) || c.Length > 200) ||
                    view.Choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() != view.Choices.Length ||
                    view.UnclaimedChoice is int automatic && (Version == 1 || automatic < 0 || automatic >= view.Choices.Length) ||
                    section.Ending && view.Choices.Length != 0 || Version == 1 && !section.Ending && view.Choices.Length == 0)
                    throw new BookValidationException($"Invalid pages or choices in shared section {index}.");
            }
            if (section.Views.Any(view => view.Pages.Length != section.Views[0].Pages.Length))
                throw new BookValidationException($"Mismatched page counts in shared section {index}.");
            if (Version == 1 && (section.Rules is not null || section.Conversations is not null ||
                section.Next.Length != section.Views[0].Choices.Length ||
                section.Next.Any(row => row is null || row.Length != section.Views[1].Choices.Length)))
                throw new BookValidationException($"Invalid paired outcomes in shared section {index}.");
            if (Version >= 2) ValidateGroupSection(section, index, known);
            ValidateWorld(section,index);
            foreach (var next in Version == 1 ? section.Next.SelectMany(row => row) : (section.Rules ?? []).Select(rule => rule.To))
            {
                if (next <= index || next >= Sections.Length)
                    throw new BookValidationException($"Invalid shared destination from section {index}.");
                reachable.Add(next);
            }
        }
        if (chapterDigest != null)
        {
            // Generated pages and speaker cues are determined by the edition and this layout version.
            Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { Layout = "shared-chapters-v1", chapterDigest, Roles })));
            return;
        }
        if (Version >= 2) groupJointDecisions = SharedOutcomeValidation.Check(this);
        Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
    }

    private static void ValidateGroupSection(SharedSection section, int index, HashSet<string> known)
    {
        var rules = section.Rules ?? [];
        if (section.Next.Length != 0 || rules.Length > 48 ||
            rules.Any(rule => rule is null) || rules.Length > 0 &&
            (!rules[^1].Fallback || rules.Take(rules.Length - 1).Any(rule => rule.Fallback)))
            throw new BookValidationException($"Group section {index} needs ordered rules followed by one unconditional fallback.");
        if (section.Conversations is { } groups)
        {
            var seats = new HashSet<int>();
            if (groups.Any(group => group is not { Length: >= 2 } ||
                group.Any(seat => seat < 0 || seat >= section.Views.Length || !seats.Add(seat))))
                throw new BookValidationException($"Invalid conversation group in shared section {index}.");
        }
        for (var ruleIndex = 0; ruleIndex < rules.Length; ruleIndex++)
        {
            var rule = rules[ruleIndex];
            var choices = rule.Choices ?? [];
            if (choices.Any(choice => choice is null || choice.Seat < 0 || choice.Seat >= section.Views.Length ||
                choice.Choice < 0 || choice.Choice >= section.Views[choice.Seat].Choices.Length) ||
                choices.DistinctBy(choice => choice.Seat).Count() != choices.Length ||
                !ValidFacts(rule.Requires) || !ValidFacts(rule.Forbids) || !ValidFacts(rule.Add) || !ValidFacts(rule.Remove) ||
                (rule.Requires ?? []).Intersect(rule.Forbids ?? []).Any() || (rule.Add ?? []).Intersect(rule.Remove ?? []).Any())
                throw new BookValidationException($"Unsupported choice or fact in shared section {index}.");
            if (rules.Take(ruleIndex).Any(previous => previous.Covers(rule)))
                throw new BookValidationException($"An earlier rule always takes precedence in shared section {index}.");
        }

        bool ValidFacts(string[]? facts) => facts is null ||
            facts.Length <= known.Count && facts.Distinct(StringComparer.Ordinal).Count() == facts.Length && facts.All(known.Contains);
    }
}

public sealed record SharedSection(string Title, RolePassage[] Views, int[][] Next, bool Together = true)
{
    // Derived only from the complete-book path. Not part of an authored route or its fingerprint.
    [JsonIgnore] public string? ChapterSceneId { get; internal init; }
    [JsonIgnore] public int? ChapterMinute { get; internal init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? DurationMinutes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SharedRule[]? Rules { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[][]? Conversations { get; init; }
    [JsonIgnore] public bool Ending => Next.Length == 0 && Rules is not { Length: > 0 };

    public bool CanHear(int listener, int speaker) => Conversations is null ? Together :
        Conversations.Any(group => group.Contains(listener) && group.Contains(speaker));

    public bool HasReaderDecision(IReadOnlyCollection<int> openSeats) =>
        Views.Where((_, seat) => !openSeats.Contains(seat)).Any(view => view.Choices.Length > 0);
}

public sealed record SharedChoiceCondition(int Seat, int Choice);
public sealed record SharedRule(int To)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SharedObservation[]? Observations { get; init; }
    public SharedChoiceCondition[]? Choices { get; init; }
    public string[]? Requires { get; init; }
    public string[]? Forbids { get; init; }
    public string[]? Add { get; init; }
    public string[]? Remove { get; init; }
    [JsonIgnore] public bool Fallback => Choices is not { Length: > 0 } && Requires is not { Length: > 0 } && Forbids is not { Length: > 0 };

    internal bool Matches(int?[] choices, HashSet<string> facts) =>
        (Choices ?? []).All(choice => choices[choice.Seat] == choice.Choice) &&
        (Requires ?? []).All(facts.Contains) && !(Forbids ?? []).Any(facts.Contains);

    internal bool Covers(SharedRule other) =>
        (Choices ?? []).All(choice => (other.Choices ?? []).Contains(choice)) &&
        (Requires ?? []).All(fact => (other.Requires ?? []).Contains(fact, StringComparer.Ordinal)) &&
        (Forbids ?? []).All(fact => (other.Forbids ?? []).Contains(fact, StringComparer.Ordinal));
}

public sealed record RolePassage(string[] Pages, string[] Choices)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? UnclaimedChoice { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SharedMapPosition? Map { get; init; }
    [JsonIgnore] public SpokenSpan[][]? PageSpeech { get; init; }
    internal int? ResolveChoice(ReadingPosition position, bool unclaimed)
    {
        // Both route formats use the first authored choice for an open role.
        // A version 2 view may explicitly name another choice.
        if (unclaimed)
            return Choices.Length == 0 ? null : UnclaimedChoice ?? 0;
        if (Choices.Length == 0) return null;
        if (!position.Ready || position.Page != Pages.Length - 1 ||
            position.Choice is not int choice || (uint)choice >= Choices.Length)
            throw new InvalidOperationException("This character still needs a decision from their reader.");
        return choice;
    }
}
public sealed record SharedMapPosition(string PlaceId)
{
    public IReadOnlyList<string> KnownPlaces { get; init; } = [];
}
public sealed record ReadingPosition(int Page = 0, bool Ready = false, int? Choice = null);
public sealed record SharedDecision(int Section, int First, int Second)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SharedResolution? Outcome { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int?[]? Choices { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? UnclaimedSeats { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? Readers { get; init; }
    public int SeatFor(int reader) => Readers is null ? reader : Array.IndexOf(Readers, reader);
    public int? ChoiceFor(int seat) => UnclaimedSeats?.Contains(seat) == true ? null :
        Choices is { } group ? group[seat] : seat == 0 ? First : Second;
}
public sealed record SharedLine(Guid Id, int Section, int Seat, bool InCharacter, string Text)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? Readers { get; init; }
    // A seat claimed later must not retroactively receive private dialogue.
    // Older saves have no occupancy record and retain their existing audience.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? AbsentSeats { get; init; }
    public int SeatFor(int reader) => Readers is null ? reader : Array.IndexOf(Readers, reader);
    public bool VisibleTo(PairedStory story,int reader)
    {
        if (!InCharacter) return true;
        int listener=SeatFor(reader);
        return (uint)Section<story.Sections.Length && (uint)Seat<story.Roles.Length &&
            (uint)listener<story.Roles.Length && AbsentSeats?.Contains(listener)!=true &&
            (listener==Seat || story.Sections[Section].CanHear(listener,Seat));
    }
    public bool Confirms(SharedCommand command, int reader, int seat) =>
        command.Move == SharedMove.Message && Id == command.MessageId && Section == command.Section &&
        Seat == seat && SeatFor(reader) == seat && InCharacter == command.InCharacter && Text == command.Text?.Trim();
}
public sealed record SharedPageMark(int Reader, int Seat, int Section, int Page);
public sealed record SharedPage(int Seat, int Section, int Page);
public enum SharedMove
{
    Next, Choose, Withdraw, Message, Remember, Forget,
    SetObjective, GrantMove, RevokeMove, UseGrant, ReadOn, JoinReview, LeaveReview
}
public sealed record SharedCommand(SharedMove Move, int Section, int Page, int? Choice = null,
    string? Text = null, bool InCharacter = false, Guid MessageId = default)
{
    public int? ExpectedSeat { get; init; }
    public int? ExpectedSeatVersion { get; init; }
    public SharedPage? TargetPage { get; init; }
    public int? ExpectedMarkVersion { get; init; }
    public int? OtherSeat { get; init; }
    public int? OtherVersion { get; init; }
    public Guid? GrantId { get; init; }
}

public sealed partial record SharedReading(bool Synchronized)
{
    public const int MaximumMarksPerReader = 200;
    public int Section { get; init; }
    public ReadingPosition[] Positions { get; init; } = [new(), new()];
    public SharedDecision[] Journal { get; init; } = [];
    public SharedLine[] Lines { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[]? Facts { get; init; }

    // Stable reader indices keep personal history and marks with the reader
    // while choices and speech remain attributed to the role that made them.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? Readers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SharedPageMark[]? Marks { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? MarkVersions { get; init; }
    public int ReaderAt(int seat) => Readers?[seat] ?? seat;
    public int MarkVersion(int reader) => MarkVersions?[reader] ?? 0;

    // A group revision also changes when another reader acts. An individual
    // version distinguishes a delayed vote from a new vote after withdrawal,
    // even on the same page. Older saves start each seat at version zero.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? SeatVersions { get; init; }
    public int SeatVersion(int seat) => SeatVersions?[seat] ?? 0;

    private SharedReading UpdatePositions(ReadingPosition[] positions, int seat, int? target = null)
    {
        var versions = SeatVersions?.ToArray() ?? new int[positions.Length];
        versions[seat]++;
        if (target is int other) versions[other]++;
        return this with { Positions = positions, SeatVersions = versions };
    }

    private bool InvalidOpenSeats(IReadOnlyCollection<int> openSeats) =>
        openSeats.Count >= Positions.Length || openSeats.Distinct().Count() != openSeats.Count ||
        openSeats.Any(i => (uint)i >= Positions.Length || Positions[i].Ready || Positions[i].Choice != null);

    // A vacant role can still be unavailable to a reader who owes a decision.
    // The chooser and the authoritative transition must give the same answer.
    public bool CanSwitchRole(PairedStory story, int seat, int target, IReadOnlyCollection<int> openSeats) =>
        SwitchRestriction(story, seat, target, openSeats) is null;

    private string? SwitchRestriction(PairedStory story, int seat, int target, IReadOnlyCollection<int> openSeats)
    {
        if (CatchingUp) return "Wait for everyone to reach the next section before changing roles.";
        if ((uint)seat >= Positions.Length || (uint)target >= Positions.Length ||
            story.Roles.Length != Positions.Length || InvalidOpenSeats(openSeats) || openSeats.Contains(seat) || !openSeats.Contains(target) ||
            story.Sections[Section].Ending || Positions[seat].Ready)
            return "That character is unavailable. Check the current cast.";
        var section = story.Sections[Section];
        if (section.Views[seat].Choices.Length > 0 && section.Views[target].Choices.Length == 0 &&
            Positions.Where((_, i) => i != seat && !openSeats.Contains(i) && section.Views[i].Choices.Length > 0).Any(p => p.Ready))
            return "Finish the group decision before changing character.";
        return null;
    }

    public SharedReading SwitchRole(PairedStory story, int seat, int target, IReadOnlyCollection<int> openSeats)
    {
        RequireWorld(story);
        if (SwitchRestriction(story, seat, target, openSeats) is { } problem)
            throw new InvalidOperationException(problem);
        var readers = Readers?.ToArray() ?? Enumerable.Range(0, Positions.Length).ToArray();
        (readers[seat], readers[target]) = (readers[target], readers[seat]);
        var positions = Positions.ToArray();
        positions[target] = new(positions[seat].Page);
        positions[seat] = new(Synchronized ? positions[target].Page : 0);
        return ClearGrants(UpdatePositions(positions, seat, target) with { Readers = readers },seat,target);
    }

    public static SharedReading Start(PairedStory story, bool synchronized) =>
        new(synchronized) { Positions = StartPositions(story.Roles.Length),
            WorldFingerprint = story.Version == 3 ? story.Fingerprint : null };

    private static ReadingPosition[] StartPositions(int count) => Enumerable.Repeat(new ReadingPosition(), count).ToArray();

    private bool CanSavePage(PairedStory story, int seat, SharedPage page)
    {
        if ((uint)page.Section >= story.Sections.Length || (uint)page.Seat >= Positions.Length ||
            (uint)page.Page >= story.Sections[page.Section].Views[page.Seat].Pages.Length)
            return false;
        if (page.Section == Section) return page.Seat == seat && page.Page <= Positions[seat].Page;
        var reader = ReaderAt(seat);
        return Journal.Any(turn => turn.Section == page.Section && turn.SeatFor(reader) == page.Seat);
    }

    private SharedReading UpdateMark(PairedStory story, int seat, SharedCommand command)
    {
        if (command.Page != Positions[seat].Page)
            throw new InvalidOperationException("That page is no longer active.");
        var reader = ReaderAt(seat);
        var page = command.TargetPage ?? new SharedPage(seat, Section, command.Page);
        var save = command.Move == SharedMove.Remember;
        // A former role's pin stays removable. New pins must come from the
        // active role's visible pages or the role recorded for this reader.
        if (save && !CanSavePage(story, seat, page))
            throw new InvalidOperationException("That page is unavailable in your journal.");

        var mark = new SharedPageMark(reader, page.Seat, page.Section, page.Page);
        var marks = Marks ?? [];
        if (marks.Contains(mark) == save) return this;

        // A delayed removal must not erase a later re-save. Original clients
        // could only remember the current page and supplied no mark version.
        if (command.ExpectedMarkVersion is int expected ? expected != MarkVersion(reader) : !save || command.TargetPage != null)
            throw new InvalidOperationException("Your saved pages changed. Check them before trying again.");
        if (save && marks.Count(m => m.Reader == reader) >= MaximumMarksPerReader)
            throw new InvalidOperationException($"You’ve saved {MaximumMarksPerReader} pages. Remove one from Saved passages to make room.");

        var versions = MarkVersions?.ToArray() ?? new int[Positions.Length];
        versions[reader]++;
        return this with
        {
            Marks = save ? [.. marks, mark] : marks.Where(item => item != mark).ToArray(),
            MarkVersions = versions
        };
    }

    public SharedReading Apply(PairedStory story, int seat, SharedCommand command, IReadOnlyCollection<int>? openSeats = null,
        IReadOnlyCollection<int>? absentSeats=null)
    {
        RequireWorld(story);
        openSeats ??= [];
        if (seat < 0 || seat >= Positions.Length || Positions.Length != story.Roles.Length ||
            InvalidOpenSeats(openSeats) || openSeats.Contains(seat) ||
            command.ExpectedSeat is int expected && expected != seat ||
            command.ExpectedSeatVersion is int version && version != SeatVersion(seat))
            throw new InvalidOperationException("The shared scene has changed.");
        if (ProgressFor(seat) is {} prior) return CatchUp(story,seat,command,prior);
        if (command.Section!=Section) throw new InvalidOperationException("The shared scene has changed.");
        if (command.Move is SharedMove.SetObjective or SharedMove.GrantMove or SharedMove.RevokeMove or
            SharedMove.UseGrant or SharedMove.ReadOn or SharedMove.JoinReview or SharedMove.LeaveReview)
            return Coordinate(story,seat,command,openSeats,absentSeats);
        if (CatchingUp && command is {Move:SharedMove.Message,InCharacter:true})
            throw new InvalidOperationException("Wait for the other readers to reach this section.");
        var next=MoveCurrent(story,seat,command,openSeats);
        return command.Move is SharedMove.Next or SharedMove.Choose or SharedMove.Withdraw
            ? ClearGrants(next,seat) : next;
    }

    private SharedReading MoveCurrent(PairedStory story,int seat,SharedCommand command,IReadOnlyCollection<int> openSeats)
    {
        var section = story.Sections[Section];
        var view = section.Views[seat];
        var current = Positions[seat];
        if (command.Move is SharedMove.Remember or SharedMove.Forget)
            return UpdateMark(story, seat, command);
        if (command.Move == SharedMove.Message)
        {
            const string unavailable = "You can’t send that message here.";
            var text = command.Text?.Trim();
            if (command.MessageId == Guid.Empty || string.IsNullOrWhiteSpace(text) || text.Length > 500 ||
                command.InCharacter && (command.Page != current.Page || section.Ending || !Enumerable.Range(0, Positions.Length)
                    .Any(other => other != seat && !openSeats.Contains(other) && section.CanHear(other, seat))))
                throw new InvalidOperationException(unavailable);
            if (Lines.FirstOrDefault(item => item.Id == command.MessageId) is { } sent)
            {
                if (!sent.Confirms(command, ReaderAt(seat), seat))
                    throw new InvalidOperationException(unavailable);
                return this;
            }
            var line = new SharedLine(command.MessageId, Section, seat, command.InCharacter, text)
            {
                Readers=Readers,
                AbsentSeats=command.InCharacter && openSeats.Count>0 ? openSeats.Order().ToArray() : null
            };
            return this with { Lines = [.. Lines.TakeLast(99), line] };
        }

        if (current.Page != command.Page || section.Ending)
            throw new InvalidOperationException("That page is no longer active.");

        var lastPage = current.Page == view.Pages.Length - 1;
        var hasDecision = section.HasReaderDecision(openSeats);
        var updated = command.Move switch
        {
            SharedMove.Withdraw when current.Ready => new ReadingPosition(current.Page),
            SharedMove.Next when !lastPage && !current.Ready => Synchronized
                ? current with { Ready = true } : new ReadingPosition(current.Page + 1),
            SharedMove.Next when lastPage && !hasDecision && !current.Ready => current with { Ready = true },
            SharedMove.Choose when lastPage && !current.Ready && command.Choice is int index &&
                index >= 0 && index < view.Choices.Length => new ReadingPosition(current.Page, true, index),
            _ => throw new InvalidOperationException("That action is unavailable on this page.")
        };

        var positions = Positions.ToArray();
        positions[seat] = updated;
        if (!lastPage)
            return UpdatePositions(Synchronized && positions.Where((_, index) => !openSeats.Contains(index)).All(p => p.Ready)
                ? Enumerable.Repeat(new ReadingPosition(current.Page + 1), positions.Length).ToArray() : positions, seat);

        if (positions.Where((_, index) => !openSeats.Contains(index) && (!hasDecision || section.Views[index].Choices.Length > 0)).Any(p => !p.Ready))
            return UpdatePositions(positions, seat);

        var choices = positions.Select((position, index) =>
            section.Views[index].ResolveChoice(position, openSeats.Contains(index))).ToArray();
        var unclaimed = openSeats.Count > 0 ? openSeats.Order().ToArray() : null;
        if (story.Version >= 2)
        {
            var facts = (Facts ?? []).ToHashSet(StringComparer.Ordinal);
            var (rule,outcome) = Resolve(section,choices,unclaimed,facts,Minute);
            return this with { Section = rule.To, Positions = StartPositions(positions.Length), SeatVersions = null,
                Facts = facts.Order(StringComparer.Ordinal).ToArray(),
                Journal = [.. Journal, new SharedDecision(Section, 0, 0)
                    { Choices = choices, UnclaimedSeats = unclaimed, Readers = Readers, Outcome = outcome }] };
        }

        int first = choices[0]!.Value;
        int second = choices[1]!.Value;
        return this with
        {
            Section = section.Next[first][second],
            Positions = [new(), new()],
            SeatVersions = null,
            Journal = [.. Journal, new SharedDecision(Section, first, second) { UnclaimedSeats = unclaimed, Readers = Readers }]
        };
    }
}
