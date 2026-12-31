using System.Security.Cryptography;
using System.Text;
using Numa.Core;

namespace Numa.Web.Services;

// Edit coordinates are always in the playable scene. A linked chapter can
// contain many more words than the viewpoint is entitled to use.
public sealed record PassageEdit(int Start, int Length, string Replacement);
public sealed record PassageRepair(int Version, int Revision, string SceneId, IReadOnlyList<PassageEdit> Edits)
{
    public int RoleStart { get; init; }
    public string SourceHash { get; init; } = "";
}

internal static class PassageRepairs
{
    private sealed record Change(int Offset, string Before, string After) : PassageClaim(Offset, Before, After);

    // The full opening supplies media and layout only. The authorized scene
    // starts at Anchor in that opening and at RoleStart in the saved words.
    private sealed record Window(Scene Source, int From, int Through, int Anchor, int Prefix)
    {
        internal int RoleStart => Prefix + (Anchor - From);
    }

    // Both the public map and the chapter plate require the entire authorized
    // excerpt. A similar phrase elsewhere must not grant access to either.
    internal static (Scene Chapter, int Start, int End)? LinkedOpening(BookEdition book, Scene role, Moment moment, int revision)
    {
        if (moment.Narration is not { } link || !CharacterReading.CanLinkChapter(moment) ||
            moment.ArrivalIndex != null || moment.ChangedClaims is { Count: > 0 } ||
            PovChoices.ChapterOpening(book,role) is not { } entry || link.SceneId != entry.Chapter.Id ||
            moment.SourceOffset != entry.Start || link.PrefixLength < 0 || link.PrefixLength > moment.Text.Length)
            return null;
        var matches = moment.Text.AsSpan(link.PrefixLength)
            .SequenceEqual(entry.Chapter.Passage.AsSpan(entry.Start,entry.End-entry.Start));
        return matches || Project(book,role,moment,revision) != null ? entry : null;
    }

    private static Window? Locate(BookEdition book, Scene role, Moment moment, int prefix)
    {
        if (prefix < 0 || prefix > moment.Text.Length || moment.SceneId != role.Id ||
            moment.ViewpointId != role.ViewpointId || role.Interventions.Count != 0 || role.ReplyReturn != null ||
            moment is not { Detour: null, ArrivalIndex: null, ChangedClaims: not { Count: > 0 },
                ReturnCut: null, ReadThrough: null, Expansion: null, Wording: null } ||
            !CharacterReading.CanLinkChapter(moment)) return null;
        if (moment.Narration == null)
            return moment.SourceOffset == null ? new(role, 0, role.Passage.Length, 0, prefix) : null;
        if (PovChoices.ChapterOpening(book, role) is not { } entry || moment.Narration.SceneId != entry.Chapter.Id ||
            moment.Narration.PrefixLength != prefix || moment.SourceOffset != entry.Start) return null;
        var anchor = role.SourceEntryOffset ?? entry.Chapter.Passage.IndexOf(role.Passage, StringComparison.Ordinal);
        return anchor >= entry.Start && anchor <= entry.End - role.Passage.Length
            ? new(entry.Chapter, entry.Start, entry.End, anchor, prefix) : null;
    }

    internal static bool Eligible(PublishedBook book, SavedRun save) => Target(book, save) != null;

    internal static Func<int,int,bool>? EditableRange(PublishedBook book, SavedRun save)
    {
        var target = Target(book,save);
        if (target == null) return null;
        var role = book.Scene(save.State.SceneId);
        return (start,length) =>
        {
            PassageEdit[] span = [new(start,length,"")];
            return !Protected(role,span,0) &&
                (target.Source==role || !Protected(target.Source,span,target.Anchor));
        };
    }

    private static Window? Target(PublishedBook book, SavedRun save)
    {
        var state = save.State;
        if (save.EditionDigest != book.Digest || state.BookId != book.Book.Id || state.Edition != book.Book.Edition ||
            state.Revision < 1 || state.Turns.Count != state.Revision || save.Moments.Count != state.Revision + 1 ||
            state.Environment != null || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful || save.Moments[^1] is not { Repair: null } moment ||
            book.Book.FindScene(state.SceneId) is not { } role || moment.SceneId != role.Id ||
            book.Metadata.ChoiceWindows?.ContainsKey(role.Id) == true ||
            !AuthorialIntegrity.CanRewrite(book.Book,role) ||
            SceneContinuity.Passage(role, state) != role.Passage) return null;
        var turn = state.Turns[^1];
        if (turn.Revision != state.Revision || turn.SceneId != role.Id || turn.FromSceneId == role.Id ||
            save.Moments[^2].SceneId != turn.FromSceneId || save.Moments[^2] is not { Detour: null, ReadThrough: null } ||
            book.Book.FindScene(turn.FromSceneId) is not { } origin || origin.ViewpointId != role.ViewpointId ||
            PovChoices.IsPicker(book.Book, origin) || origin.ReplyReturn != null) return null;
        var parts = PassageLayout.Parts(book.Book, save, save.Moments.Count - 1);
        if (parts.ArrivalStart is not int at || parts.ArrivalSpeech != null || at < parts.VisibleStart ||
            Locate(book.Book, role, moment, at) is not { } window ||
            !MatchesOpening(moment,at,window.Source.Passage.AsSpan(window.From,window.Through-window.From)))
            return null;
        return window;
    }

    // Clock and world observations can follow a complete standalone opening.
    // They are outside the edit range. Linked excerpts still require exact equality.
    private static bool MatchesOpening(Moment moment,int at,ReadOnlySpan<char> opening)
    {
        var saved=moment.Text.AsSpan(at);
        return saved.SequenceEqual(opening) || moment.Narration==null &&
            saved.StartsWith(opening,StringComparison.Ordinal) &&
            saved[opening.Length..].StartsWith("\n\n",StringComparison.Ordinal) &&
            moment.GeneratedSpeech?.Any(line=>line.Start>=at)!=true;
    }

    internal static SavedRun? Apply(PublishedBook book, SavedRun save, IReadOnlyList<PassageEdit> edits)
    {
        if (edits is not { Count: >= 1 and <= 3 } || edits.Any(e => e == null) ||
            Target(book, save) is not { } window) return null;
        var role = book.Scene(save.State.SceneId);
        var ordered = edits.OrderBy(e => e.Start).ToArray();
        if (!Valid(role, ordered) || window.Source != role && Protected(window.Source, ordered, window.Anchor)) return null;
        var items = ItemContinuity.For(role, save.State, role.Passage, true, style: book.Book.NarrativeStyle);
        foreach (var edit in ordered)
        {
            if (!PassageSafety.AllowsSupplement(book.Book, role, save.State, edit.Replacement) ||
                items.Contradicts(edit.Replacement) ||
                CharacterConsistency.Prose(edit.Replacement, role.Passage.Substring(edit.Start, edit.Length)) != null)
                return null;
        }
        var moment = save.Moments[^1];
        var corrected = Replace(moment.Text, ordered, window.RoleStart);
        if (moment.Connections?.Any(link => !corrected.Contains(link.Current,StringComparison.Ordinal)) == true)
            return null;
        var repair = new PassageRepair(1, save.State.Revision, role.Id, Array.AsReadOnly(ordered))
            { RoleStart = window.RoleStart, SourceHash = Hash(role.Passage) };
        var updated = moment with { Text = corrected, Repair = repair };
        return save with { Moments = [..save.Moments.SkipLast(1), updated] };
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static bool Valid(Scene scene, IReadOnlyList<PassageEdit> edits)
    {
        if (edits is not { Count: >= 1 and <= 3 }) return false;
        var text = scene.Passage;
        int end = 0;
        foreach (var edit in edits)
        {
            if (edit is not { Length: >= 1 and <= 480, Replacement.Length: >= 1 and <= 480 } ||
                edit.Start < end || edit.Start > text.Length - edit.Length ||
                string.IsNullOrWhiteSpace(edit.Replacement) || edit.Replacement.Any(char.IsControl) ||
                edit.Replacement.AsSpan().IndexOfAny("\"“”«»\u2028\u2029") >= 0 ||
                SpeechAttribution.QuotationRanges(edit.Replacement).Any()) return false;
            end = edit.Start + edit.Length;
            var old = text.AsSpan(edit.Start, edit.Length);
            if (char.IsLowSurrogate(old[0]) || char.IsHighSurrogate(old[^1]) ||
                old.IndexOfAny('\n','\r') >= 0 || old.SequenceEqual(edit.Replacement)) return false;
        }
        return !Protected(scene, edits, 0);
    }

    private static bool Protected(Scene scene, IReadOnlyList<PassageEdit> edits, int anchor)
    {
        bool Overlaps(int start, int end) => edits.Any(e => anchor + e.Start < end && anchor + e.Start + e.Length > start);
        bool Touches(string cue)
        {
            var at = scene.Passage.IndexOf(cue, StringComparison.Ordinal);
            return at >= 0 && Overlaps(at, at + cue.Length);
        }
        return scene.Speech.Any(s => Overlaps(s.Start, s.Start + s.Length)) ||
            SpeechAttribution.QuotationRanges(scene.Passage).Any(r => Overlaps(r.Start.Value, r.End.Value)) ||
            scene.Interventions.Any(c => Overlaps(c.Offset, c.Offset)) ||
            scene.Claims.Any(c => Overlaps(c.Start, c.Start + c.Quote.Length)) ||
            scene.PassageSounds?.Any(s => Overlaps(s.Start, s.Start + s.Length)) == true ||
            scene.Insets?.Any(i => Touches(i.AfterText)) == true ||
            scene.PlateEvidence is { } plate && Overlaps(plate.Start, plate.End) ||
            scene.LiteraryCues.Any(c => Touches(c.Quote)) || scene.Perspectives.Any(p => Touches(p.Quote)) ||
            scene.Interior is { } interior && Touches(interior.Cue);
    }

    private static string Replace(string original, IReadOnlyList<PassageEdit> edits, int offset)
    {
        var text = new StringBuilder(original);
        foreach (var edit in edits.Reverse())
            text.Remove(offset + edit.Start, edit.Length).Insert(offset + edit.Start, edit.Replacement);
        return text.ToString();
    }

    internal static string? RolePassage(Scene scene, Moment moment)
    {
        if (moment.Repair is not { Version: 1, Revision: > 0, RoleStart: >= 0 } repair ||
            repair.SceneId != scene.Id || moment.SceneId != scene.Id || moment.ViewpointId != scene.ViewpointId ||
            repair.RoleStart > moment.Text.Length || repair.SourceHash != Hash(scene.Passage) ||
            !Valid(scene, repair.Edits)) return null;
        var role = Replace(scene.Passage, repair.Edits, 0);
        return moment.Text.AsSpan(repair.RoleStart).StartsWith(role, StringComparison.Ordinal) ? role : null;
    }

    // Reconstruct from the edition every time. Neither speech offsets nor
    // authorization for an image or map can come from saved replacement text.
    internal static ResolvedOpening? Project(BookEdition book, Scene role, Moment moment, int revision)
    {
        if (moment.Repair is not { } repair || repair.Revision != revision ||
            RolePassage(role, moment) is not { } rewritten) return null;
        var prefix = moment.Narration?.PrefixLength ?? repair.RoleStart;
        if (Locate(book, role, moment, prefix) is not { } window || window.RoleStart != repair.RoleStart ||
            window.Source != role && Protected(window.Source, repair.Edits, window.Anchor)) return null;
        var source = window.Source;
        var passage = source == role ? rewritten : Replace(source.Passage, repair.Edits, window.Anchor);
        int length = window.Through - window.From + (rewritten.Length - role.Passage.Length);
        if (!MatchesOpening(moment,prefix,passage.AsSpan(window.From,length))) return null;
        var changes = repair.Edits.Select(e => new Change(window.Anchor + e.Start,
            role.Passage.Substring(e.Start,e.Length), e.Replacement)).ToArray();
        var opening = new ResolvedOpening(passage, source.Speech, changes);
        return opening with { Speech = source.Speech.Select(s => s with { Start = opening.Position(s.Start) }).ToArray() };
    }
}
