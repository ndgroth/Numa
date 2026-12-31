using System.Text.Json;
using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Web.Services;

// Numbers are local citations. An alternative was passed over at this decision
// only. It is never a claim that the event could not have happened later.
internal sealed record ContinuityEvent(int Number, int Chapter, string Chosen, string Outcome, string[] NotChosen)
{
    [System.Text.Json.Serialization.JsonIgnore] internal int Revision { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal bool Causal { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal int[] CausalStarts { get; init; }=[];
    [System.Text.Json.Serialization.JsonIgnore] internal CausalAnchor[] Conditions { get; init; }=[];
}

internal static class ContinuityHistory
{
    private const int HistoryLimit = 4096;
    private const int MaximumEvents = 32;
    private const int ByteLimit = 6500;
    private sealed record Candidate(int Revision, RecordedTurn Step, string[] Terms, string[] Alternatives,CausalAnchor[] Starts);
    private static readonly ConditionalWeakTable<SavedRun,ConditionalWeakTable<BookEdition,
        Lazy<IReadOnlyDictionary<int,CausalAnchor[]>>>> Links=new();
    private static readonly IReadOnlyDictionary<int,CausalAnchor[]> None=new Dictionary<int,CausalAnchor[]>();

    internal static IReadOnlySet<int> CausalTurns(PublishedBook book,SavedRun save) =>
        CausalLinks(book,save).Keys.ToHashSet();

    private static IReadOnlyDictionary<int,CausalAnchor[]> CausalLinks(PublishedBook book,SavedRun save)
    {
        var state=save.State;
        if (state.Id==Guid.Empty || state.BookId!=book.Book.Id || state.Edition!=book.Book.Edition ||
            save.EditionDigest!=book.Digest || state.Revision<1 || state.Turns.Count!=state.Revision ||
            save.Moments.Count!=state.Revision+1 || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            book.Book.FindScene(state.SceneId) is not {} here || here.ViewpointId=="source-narrator" ||
            save.Moments[^1] is not {Detour:null,ReadThrough:null,Expansion:null,Wording:null} last ||
            last.Minute!=state.Minute || last.SceneId!=here.Id || last.ViewpointId!=here.ViewpointId ||
            !last.Text.Contains(here.Passage,StringComparison.Ordinal)) return None;
        return Links.GetOrCreateValue(save).GetValue(book.Book,edition=>new(()=>
        {
            var proof=new CausalReasoning(edition,state,here,HistoryLimit,default);
            if (!proof.HasChanges) return None;
            foreach (var (step,_) in Confirmed(edition,save,here,true,HistoryLimit,default))
            {
                if (!proof.Candidate(step.Turn) || step.Typed ||
                    DeliveredOutcome(edition,save,step,step.Number) is not {} outcome) continue;
                Confirm(proof,edition,here,state,step,outcome);
            }
            return proof.Anchors(here,default);
        })).Value;
    }

    internal static void Confirm(CausalReasoning proof,BookEdition edition,Scene here,Reading state,
        RecordedTurn step,string outcome)
    {
        if (step.Typed || !proof.Candidate(step.Turn) ||
            step.After is not {ReadThrough:null,Expansion:null,Wording:null} ||
            RecordedTurn.AuthoredAction(edition,step.Origin,step.Turn.ActionId) is not {} action ||
            !Allowed(edition,here,state,step.Origin,here.Passage,step.Turn.Label) ||
            !Allowed(edition,here,state,step.Origin,here.Passage,step.Turn.Passage) ||
            outcome!=step.Turn.Passage && !Allowed(edition,here,state,step.Origin,here.Passage,outcome)) return;
        proof.Confirm(step.Turn,action,step.Before.Facts,step.After.Facts,step.Before.PersonalItems,step.After.PersonalItems);
    }

    private static bool Allowed(BookEdition book,Scene here,Reading state,Scene origin,string passage,string text) =>
        PassageSafety.Allows(book,here,state,text,visiblePassage:passage) &&
        (origin.Claims.Count==0 || PassageSafety.Allows(book,origin,state,text,visiblePassage:passage));

    internal static IReadOnlyList<ContinuityEvent> Match(PublishedBook book, SavedRun save, string passage,
        bool performedOnly=false,IReadOnlySet<int>? causalTurns=null)
    {
        var state = save.State;
        var edition = book.Book;
        if (state.BookId != edition.Id || state.Edition != edition.Edition || save.EditionDigest != book.Digest ||
            state.Turns.Count != state.Revision || save.Moments.Count < 2 || state.Branch != null ||
            ReadingWorld.Position(state) >= 0 ||
            edition.FindScene(state.SceneId) is not { } here || here.ViewpointId == "source-narrator" ||
            here.Interventions.Count != 0 || PovChoices.IsPicker(edition, here) ||
            save.Moments[^1] is not { Detour:null, ReadThrough:null } current || current.SceneId != here.Id ||
            current.Minute != state.Minute || string.IsNullOrWhiteSpace(passage) ||
            !current.Text.Contains(passage, StringComparison.Ordinal)) return [];

        var terms = Words(passage).ToHashSet(StringComparer.Ordinal);
        terms.ExceptWith(Words(here.ViewpointName ?? ""));
        var links=passage==here.Passage ? CausalLinks(book,save) : None;
        if (terms.Count == 0 && links.Count==0) return [];
        var matches = new List<Candidate>();
        var frequency = new Dictionary<string, int>(StringComparer.Ordinal);
        var last = save.Moments.Count - 1;
        foreach (var (step,skipped) in Confirmed(edition,save,here,performedOnly,HistoryLimit,default))
        {
            var turn = step.Turn;
            var overlap = Words(turn.Label).Concat(Words(turn.Passage)).Concat(skipped.SelectMany(Words))
                .Where(terms.Contains).Distinct(StringComparer.Ordinal).ToArray();
            CausalAnchor[] starts=causalTurns?.Contains(step.Number)==false ? [] : links.GetValueOrDefault(step.Number) ?? [];
            if (overlap.Length == 0 && starts.Length==0) continue;
            foreach (var word in overlap) frequency[word] = frequency.GetValueOrDefault(word) + 1;
            matches.Add(new(step.Number,step,overlap,overlap.Length==0 ? [] : skipped,starts));
        }
        var graph=matches.Count>1 ? ReadingKnowledge.Causes(book,save) : CausalMemory.Empty;
        return Select(edition,save,here,passage,terms,matches,frequency,last,graph);
    }

    // Both the full reader and a bounded tail window use absolute turn
    // numbers. A background plan never certifies a passage as already read.
    internal static IEnumerable<(RecordedTurn Step, string[] Skipped)> Confirmed(BookEdition edition,
        SavedRun save, Scene here, bool performedOnly, int limit, CancellationToken token)
    {
        var state = save.State;
        var owner = edition.ProfileIdentities.At(here.ViewpointId, null, here.Chapter);
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var last = save.Moments.Count - 1;
        // Walk from the saved head. An inconsistent link ends the trusted chain.
        // No other reading, discarded branch or unchosen outcome participates.
        for (var i = last; i >= Math.Max(1, last - Math.Min(limit,HistoryLimit) + 1); i--)
        {
            token.ThrowIfCancellationRequested();
            if (RecordedTurn.At(edition, save, i) is not { } step || step.Elapsed == null ||
                step.Turn.Minute != step.After.Minute) break;
            var turn = step.Turn;
            var origin = step.Origin;
            if (!step.SameViewpoint || origin.ViewpointId != here.ViewpointId ||
                !step.HasVerifiedOrigin(edition,save) || origin.HistoryScope != here.HistoryScope ||
                step.Destination.HistoryScope != here.HistoryScope || origin.Chapter > here.Chapter ||
                edition.ProfileIdentities.At(origin.ViewpointId, null, origin.Chapter) != owner ||
                edition.ProfileIdentities.At(step.Destination.ViewpointId, null, step.Destination.Chapter) != owner ||
                !AuthorialIntegrity.CanRewrite(edition,origin) || !AuthorialIntegrity.CanRewrite(edition,step.Destination) ||
                turn.Audit is { } audit && audit.Actor != here.ViewpointId || ActionTiming.WasInterrupted(turn) ||
                turn.Attempt?.Result is "failure" or "partial" || turn.Label.Length is 0 or > 200) continue;

            var label = StoryEngine.MatchText(turn.Label);
            if (label.Length == 0) continue;
            selected.Add(label);
            if (origin.Interventions.Count != 0 || step.Destination.Interventions.Count != 0 ||
                step.Before is not { Detour:null, ReadThrough:null } ||
                step.After is not { Detour:null, Sequence:null, Source:"authored" or "ai" } ||
                step.After.Title != turn.Label || turn.Passage.Length is 0 or > 2400 ||
                step.Typed && step.After.Request is { Length: > 0 } request &&
                    turn.Passage.Contains(request, StringComparison.Ordinal) ||
                PovChoices.IsPicker(edition, origin) ||
                !ReadingContext.IsDecision(edition, origin, step.Before, step.After, turn)) continue;
            var choice = RecordedTurn.AuthoredAction(edition, origin, turn.ActionId);
            if (choice != null ? choice.Label != turn.Label :
                step.Typed || step.Before.Menu?.Any(c => c.Id == turn.ActionId && c.Label == turn.Label) != true ||
                turn.Offered?.Contains(turn.ActionId) != true) continue;
            var skipped = performedOnly ? [] : DecisionJournal.Alternatives(edition, origin, step.Before, turn)
                .Where(s => s.Length <= 200 && !selected.Contains(StoryEngine.MatchText(s))).ToArray();
            yield return (step,skipped);
        }
    }

    private static IReadOnlyList<ContinuityEvent> Select(BookEdition edition, SavedRun save, Scene here,
        string passage, HashSet<string> terms, List<Candidate> matches, Dictionary<string,int> frequency, int last,
        CausalMemory graph)
    {
        var state = save.State;
        // Rare shared terms outrank common ones even across many chapters.
        // Validate disclosure on a bounded shortlist before releasing any text.
        var chosen = new List<(int Revision, ContinuityEvent Event)>();
        var seen = new HashSet<(string, string)>();
        var remaining = ByteLimit - 2;
        foreach (var candidate in matches.Where(c => c.Starts.Length>0 || c.Terms.Length > 1 || frequency[c.Terms[0]] <= 2)
            .OrderByDescending(c=>c.Starts.Length>0).ThenByDescending(c => c.Terms.Sum(w => 1d / frequency[w]))
            .ThenByDescending(c=>graph.Weight(c.Revision)).ThenByDescending(c => c.Revision)
            .DistinctBy(c => (c.Step.Turn.Label, c.Step.Turn.Passage)).Take(MaximumEvents * 4))
        {
            var step = candidate.Step;
            var turn = step.Turn;
            bool Safe(string text)=>Allowed(edition,here,state,step.Origin,passage,text);
            if (!Safe(turn.Label) || !Safe(turn.Passage)) continue;
            var outcome = DeliveredOutcome(edition, save, step, last + candidate.Revision - state.Revision);
            if (outcome == null || outcome != turn.Passage && !Safe(outcome) ||
                step.After.Request is { Length: > 0 } request && outcome.Contains(request, StringComparison.Ordinal)) continue;
            var skipped = candidate.Alternatives.Where(Safe).ToArray();
            if (candidate.Starts.Length==0 &&
                !Words(turn.Label).Concat(Words(outcome)).Concat(skipped.SelectMany(Words)).Any(terms.Contains) ||
                !seen.Add((turn.Label, outcome))) continue;
            var item = new ContinuityEvent(MaximumEvents, step.Origin.Chapter, turn.Label, outcome, skipped)
                {
                    Revision=candidate.Revision,Causal=candidate.Starts.Length>0,
                    CausalStarts=candidate.Starts.Select(a=>a.Start).Distinct().ToArray(),
                    Conditions=candidate.Starts.Where(a=>a.Effect!=CausalEffect.Related).ToArray()
                };
            var size = JsonSerializer.SerializeToUtf8Bytes(item, JsonSerializerOptions.Web).Length + 1;
            if (size > remaining) continue;
            remaining -= size;
            chosen.Add((candidate.Revision, item));
            if (chosen.Count == MaximumEvents) break;
        }
        return chosen.OrderBy(c => c.Revision).Select((c, i) => c.Event with { Number = i + 1 }).ToArray();
    }

    internal static IEnumerable<string> Words(string text) => CharacterRecall.SignificantWords(text)
        .Where(word => word.Length >= 4 && !SceneObservation.FunctionWord(word));

    internal static string? DeliveredOutcome(BookEdition book, SavedRun save, RecordedTurn step, int index)
    {
        var text = step.After.JournalText;
        if (step.After.Source == "authored")
            return text.StartsWith(step.Turn.Passage, StringComparison.Ordinal) &&
                (step.After.Narration == null || step.After.Narration.PrefixLength >= step.Turn.Passage.Length)
                ? step.Turn.Passage : null;
        // Generated wording can differ from the engine's receipt. Isolate
        // only the displayed action, never an appended destination passage.
        var parts = PassageLayout.Parts(book, save, index);
        if (parts.OutcomeStart < parts.VisibleStart || parts.OutcomeEnd > text.Length ||
            parts.OutcomeEnd <= parts.OutcomeStart || parts.OutcomeEnd - parts.OutcomeStart > 2400 ||
            step.Origin.Id != step.Destination.Id && parts.ArrivalStart == null) return null;
        return text[parts.OutcomeStart..parts.OutcomeEnd].Trim();
    }
}
