using System.Collections;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record JournalEntryView(HistoryCard Turn, Lazy<IReadOnlyList<PassageBlock>> Passage);

public sealed partial class ReaderLibrary
{
    private const int CallbackLookback = 32;

    public async Task<IReadOnlyList<JournalEntryView>> JournalPageAsync(Guid id, int revision, int firstTurn, int count,
        CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstTurn);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, JournalWindow.Limit - 1);
        var first = Math.Max(0, firstTurn - 1);
        var owner = await OwnerAsync();
        var window = await store.ReadWindowAsync(owner, id, first, count + (firstTurn - first), token);
        CheckRevision(window.Row, revision);
        var book = catalog.For(window.Save).Book;
        if (firstTurn > window.LastTurn) throw new KeyNotFoundException("That turn is unavailable.");
        // An explicit response already carries its cause. Only an older, fact-gated
        // choice near the start of this page can need a second bounded read.
        JournalWindow? prior = null;
        if (first > 1 && window.Save.State.Turns.Take(CallbackLookback).Any(t =>
            t.Revision >= firstTurn && CallbackFact(book, t) != null))
        {
            var start = Math.Max(1, firstTurn - CallbackLookback);
            prior = await store.ReadWindowAsync(owner, id, start, first - start, token);
            CheckRevision(prior.Row, revision);
        }
        return Enumerable.Range(firstTurn, window.LastTurn - firstTurn + 1).Select(turn =>
            new JournalEntryView(HistoryCardFor(book, window.Save, turn, window.LastTurn, prior),
                new(() => PassageLayout.At(book, window, turn)))).ToArray();
    }

    private static HistoryCard HistoryCardFor(BookEdition book, SavedRun save, int turn, int lastTurn, JournalWindow? prior = null)
    {
        int index = save.Moments.Count - 1 - (lastTurn - turn);
        var moment = save.Moments[index];
        var origin = save.Moments[Math.Max(0, index - 1)];
        var scene = book.FindScene(origin.SceneId);
        var card = new HistoryCard(turn, moment.Title, moment.JournalText, moment.Minute, origin.Chapter, scene?.ViewpointName);
        if (moment.Direction is {Version:1,Technique:"return" or "pattern",EarlierTurn:int callback} direction &&
            direction.Revision==turn && direction.Actor==moment.ViewpointId && direction.Scene==moment.SceneId &&
            moment.Repair?.Revision==turn && callback>0 && callback<turn)
        {
            if (direction.SupportingTurns is {Length:>=2 and <=32} turns && turns[0]==callback &&
                turns.All(n=>n>0 && n<turn) && turns.Distinct().Order().SequenceEqual(turns))
                return card with { EarlierChoiceTurn=callback,SupportingTurns=turns };
            if (direction.Technique=="return") return card with { EarlierChoiceTurn=callback };
        }
        if (turn < 2 || scene == null || scene.ViewpointId == "source-narrator" || moment.ViewpointId != scene.ViewpointId ||
            moment.Source != "authored" || moment.Detour != null ||
            book.FindScene(moment.SceneId) is not { } destination || destination.ViewpointId != scene.ViewpointId ||
            turn == save.State.Revision && destination.Interventions.Count > 0 ||
            PassageLayout.IncomingTurn(save.State, turn, lastTurn) is not { } result ||
            result.Revision != turn || result.FromSceneId != scene.Id || result.SceneId != moment.SceneId ||
            result.Passage.Length == 0 || !card.Text.StartsWith(result.Passage, StringComparison.Ordinal) ||
            moment.Narration is { } excerpt && excerpt.PrefixLength < result.Passage.Length) return card;

        // Expose only a backward pointer. The response ID, witnesses, private
        // reasons and possible future decisions never belong in the journal.
        if (result.Response is { ResponseId: { } id, CauseRevision: int cause } && cause > 0 && cause < turn &&
            book.Responses?.Any(r => r.Id == id && r.SubjectId == scene.ViewpointId &&
                r.Effect.SceneId == scene.Id && r.Effect.ActionId == result.ActionId &&
                result.Passage.EndsWith("\n\n" + r.Passage, StringComparison.Ordinal)) == true)
            return card with { EarlierChoiceTurn = cause };

        if (result.OfferRevision is int reply && reply>0 && reply<turn &&
            (book.ResponseIndex?.MatchesMove(result,reply)==true ||
             book.Responses?.Any(r=>r.SubjectId==scene.ViewpointId && ResponseIndex.MatchesRecall(r,result,reply))==true))
            return card with { EarlierChoiceTurn=reply };
        if (result.Wear?.EarlierRevision is int earlierContact && earlierContact > 0 && earlierContact < turn &&
            scene.World?.Body?.Demands.FirstOrDefault(d=>d.ActionId==result.ActionId)?.Wear is { Recall:not null })
            return card with { EarlierChoiceTurn=earlierContact };
        if (CallbackFact(book, result) is not { } fact || !origin.Facts.Contains(fact)) return card;
        for (int n = turn - 1; n >= Math.Max(1, turn - CallbackLookback); n--)
        {
            var earlier = PassageLayout.IncomingTurn(save.State, n, lastTurn) ??
                (prior == null ? null : PassageLayout.IncomingTurn(prior.Save.State, n, prior.LastTurn));
            if (earlier?.Audit is not { } audit || earlier.Revision != n) continue;
            var change = audit.Changes.FirstOrDefault(c => c.Kind == "fact" && c.Subject == fact);
            if (change == null) continue;
            if (change.Effect == "established" && change.CauseRevision == n && audit.Actor == scene.ViewpointId &&
                change.KnownTo.Contains(scene.ViewpointId) && book.FindScene(earlier.FromSceneId)?.Actions.Any(a =>
                    a.Id == earlier.ActionId && !ReadingControls.Utility(a) && a.Add.Contains(fact)) == true)
                return card with { EarlierChoiceTurn = n };
            break;
        }
        return card;
    }

    private static string? CallbackFact(BookEdition book, Turn turn)
    {
        if (turn.Response != null || book.FindScene(turn.FromSceneId) is not { } scene ||
            scene.Actions.Find(a => a.Id == turn.ActionId) is not { Requires: [var key] } action ||
            ReadingControls.Utility(action) || action.Passage != turn.Passage) return null;
        return book.Facts.Any(f => f.Id == key && f.Kind == "knowledge" && FactVisibility.ForViewpoint(f, scene)) ? key : null;
    }

    // The active passage is used repeatedly. The rest of the journal is
    // projected when a reader opens a tool that needs it.
    private sealed class JournalProjection<T>(int count, Func<int, T> project) : IReadOnlyList<T>
    {
        private readonly Lazy<T> current = new(() => project(count - 1));
        public int Count => count;
        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
                return index == count - 1 ? current.Value : project(index);
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
