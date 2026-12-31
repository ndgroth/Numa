using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

// A plan is an index into a published passage. It makes no prediction about
// which transition the reader will take or what the later state will contain.
internal static class ChapterEvidence
{
    private const int Version = 1;
    private const int Window = 128;
    private const int MaxCitations = 8;

    internal static ChapterFocus[] Build(BookEdition book, SavedRun save, Scene[] targets,
        IReadOnlyList<ChapterFocus> previous, CancellationToken token,
        IReadOnlyList<ChapterDependency>? dependencies=null)
    {
        token.ThrowIfCancellationRequested();
        var state = save.State;
        if (state.Id == Guid.Empty || state.BookId != book.Id || state.Edition != book.Edition ||
            string.IsNullOrEmpty(save.EditionDigest) || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            state.Revision < 1 || save.Moments.Count < 2 || state.Turns.Count < save.Moments.Count - 1 ||
            book.FindScene(state.SceneId) is not { } here || here.ViewpointId == "source-narrator" ||
            !ChapterPlan.Supported(book,here) || save.Moments[^1] is not { Detour:null,ReadThrough:null } current ||
            current.SceneId != here.Id || current.Minute != state.Minute) return [];

        // Walk the committed tail once, irrespective of how many chapters
        // are in range. The journal index and story revision may differ.
        var occurrences = new Dictionary<string,List<int>>(StringComparer.Ordinal);
        var proof=new CausalReasoning(book,state,here,Window,token);
        foreach (var (step,skipped) in ContinuityHistory.Confirmed(book,save,here,false,Window,token))
        {
            var index = save.Moments.Count - 1 + step.Number - state.Revision;
            var outcome = ContinuityHistory.DeliveredOutcome(book,save,step,index);
            if (outcome == null || step.After.Request is { Length: > 0 } request &&
                outcome.Contains(request,StringComparison.Ordinal)) continue;
            if (proof.HasChanges) ContinuityHistory.Confirm(proof,book,here,state,step,outcome);
            var words = ContinuityHistory.Words(step.Turn.Label).Concat(ContinuityHistory.Words(outcome))
                .Concat(skipped.SelectMany(ContinuityHistory.Words));
            foreach (var word in words.Distinct(StringComparer.Ordinal))
            {
                if (!occurrences.TryGetValue(word,out var turns)) occurrences[word] = turns = [];
                if (turns.Count < MaxCitations) turns.Add(step.Number);
            }
        }

        var owner = book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        var first = state.Revision - Math.Min(Window,save.Moments.Count - 1) + 1;
        var older=(dependencies ?? []).Where(d=>d.LinkIndex!=null && d.CauseRevision>0 && d.CauseRevision<first)
            .ToLookup(d=>d.SceneId,StringComparer.Ordinal);
        var results = new List<ChapterFocus>();
        foreach (var scene in targets.Take(ChapterPlan.MaximumHorizon).DistinctBy(s => s.Id))
        {
            token.ThrowIfCancellationRequested();
            if (scene.Id == here.Id || scene.Chapter < here.Chapter || scene.ViewpointId != here.ViewpointId ||
                scene.HistoryScope != here.HistoryScope || !ChapterPlan.Supported(book,scene) ||
                book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter) != owner ||
                book.FindScene(scene.Id) != scene || scene.Passage.Length > 128 * 1024) continue;
            var source = Source(book,scene);
            var prior = previous.FirstOrDefault(p => p?.SceneId == scene.Id);
            if (prior == null || !Matches(prior,save,scene,source)) prior = null;
            var relevant = Terms(scene,occurrences.ContainsKey);
            var links=PassageReconciliation.Structured(proof.Anchors(scene,token));
            if (older.Contains(scene.Id) && book.AuthorPolicy?.PassageDependencies is {} approved)
            {
                var entries=links.SelectMany(g=>g.Select(n=>(Start:g.Key,Turn:n))).ToList();
                var sentences=ReasoningQuestions.Sentences(scene.Passage).ToArray();
                foreach (var item in older[scene.Id])
                {
                    if (item.LinkIndex is not int index || (uint)index>=approved.Count ||
                        approved[index].Destination!=scene.Id) continue;
                    int offset=scene.Passage.IndexOf(approved[index].Quote,StringComparison.Ordinal);
                    var anchor=sentences.FirstOrDefault(s=>s.Start<=offset && s.Start+s.Words.Length>offset);
                    if (anchor.Words!=null) entries.Add((anchor.Start,item.CauseRevision));
                }
                links=entries.Distinct().ToLookup(p=>p.Start,p=>p.Turn);
            }
            if (prior != null && !relevant.Any(w => occurrences[w][0] > prior.Revision) &&
                Proof(relevant,prior.Sentences,links) == prior.EvidenceHash)
            {
                results.Add(prior);
                continue;
            }
            var lines = new List<SentenceFocus>();
            foreach (var (start,text,score) in PassageReconciliation.Rank(scene,relevant,token,links))
            {
                var revisions = links[start].OrderDescending().Concat(ContinuityHistory.Words(text).Where(relevant.Contains)
                    .SelectMany(word => occurrences[word]).OrderDescending()).Distinct().Take(MaxCitations).ToArray();
                var old = prior?.Sentences.FirstOrDefault(s => s.Start == start && s.Length == text.Length);
                lines.Add(old != null && old.Score == score && old.Revisions.SequenceEqual(revisions)
                    ? old : new(start,text.Length,score,state.Revision,revisions));
            }
            // A bounded tail cannot disprove a recorded earlier decision.
            // Retain its offset as a hint only. The full foreground history
            // must still support every citation before any prompt is built.
            if (prior != null && first > 1)
            {
                foreach (var old in prior.Sentences.Where(p => p.Revisions.Any(i => i < first)))
                    if (lines.Count < 32 && !lines.Any(s => s.Start == old.Start)) lines.Add(old);
            }
            if (lines.Count == 0) continue;
            lines = lines.OrderByDescending(s => s.Score).ThenBy(s => s.Start).ToList();
            results.Add(new(Version,state.Id,save.EditionDigest,scene.Id,scene.ViewpointId,scene.Chapter,
                state.Revision,source,Proof(relevant,lines,links),lines.AsReadOnly()));
        }
        return results.ToArray();
    }

    internal static ChapterFocus? ForArrival(PublishedBook book, SavedRun save, Scene scene)
    {
        if (save.State.SceneId != scene.Id || save.Moments.LastOrDefault()?.SceneId != scene.Id ||
            ReadingWork.Current is not { Chapters: { } plan } job || save.EditionDigest != book.Digest ||
            !plan.Compatible(book.Book,save.State,job.Identity) ||
            plan.Focus.FirstOrDefault(f => f.SceneId == scene.Id) is not { } focus ||
            focus.Revision > plan.StoryRevision || !Matches(book.Book,focus,save,scene)) return null;
        return focus;
    }

    // At arrival the normal history search has already rechecked the full
    // reading, including the incoming choice. If the overlap changed, rerank.
    // Only the edition can provide sentence boundaries and the actual words.
    internal static (int Start,string Words,int Score)[]? Reuse(Scene scene, ChapterFocus focus,
        IReadOnlyList<ContinuityEvent> history, HashSet<string> relevant)
    {
        var terms = Terms(scene,relevant.Contains);
        var links=PassageReconciliation.Structured(history);
        if (Proof(terms,focus.Sentences,links) != focus.EvidenceHash) return null;
        var earned = history.Select(e => e.Revision).ToHashSet();
        var starts = focus.Sentences.Select(s => s.Start).ToHashSet();
        var actual = ReasoningQuestions.Sentences(scene.Passage).Where(s => starts.Contains(s.Start))
            .ToDictionary(s => s.Start,s => s.Words);
        var result = new List<(int,string,int)>();
        foreach (var line in focus.Sentences)
        {
            if (!line.Revisions.All(earned.Contains) || !actual.TryGetValue(line.Start,out var words) ||
                line.Length != words.Length || line.Score != PassageReconciliation.Score(line.Start,words,terms,links))
                return null;
            result.Add((line.Start,words,line.Score));
        }
        return result.ToArray();
    }

    private static HashSet<string> Terms(Scene scene, Func<string,bool> relevant)
    {
        var terms = ContinuityHistory.Words(scene.Passage).Where(relevant).ToHashSet(StringComparer.Ordinal);
        terms.ExceptWith(ContinuityHistory.Words(scene.ViewpointName ?? ""));
        return terms;
    }

    internal static bool Matches(BookEdition book, ChapterFocus item, SavedRun save, Scene scene) =>
        Matches(item,save,scene,Source(book,scene));

    private static bool Matches(ChapterFocus item, SavedRun save, Scene scene, string source) =>
        item.Version == Version && item.ReadingId == save.State.Id && item.EditionDigest == save.EditionDigest &&
        item.SceneId == scene.Id && item.ViewpointId == scene.ViewpointId && item.Chapter == scene.Chapter &&
        item.Revision >= 1 && item.Revision <= save.State.Revision && item.SourceHash == source &&
        item.Sentences is { Count: >= 1 and <= 32 } && item.Sentences.All(s =>
            s is { Start: >= 0, Length: >= 1 and <= 240, Score: > 0, PreparedAt: >= 1, Revisions.Length: >= 1 and <= MaxCitations } &&
            s.Start <= scene.Passage.Length - s.Length && s.PreparedAt <= item.Revision &&
            s.Revisions.All(i => i >= 1 && i <= s.PreparedAt)) &&
        item.Sentences.DistinctBy(s => s.Start).Count() == item.Sentences.Count;

    private static string Source(BookEdition book, Scene scene) => Hash(new
    {
        bookId = book.Id, book.Edition, scene.Id, scene.Chapter, scene.ViewpointId, scene.HistoryScope, scene.Passage,
        owner = book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter)
    });

    private static string Proof(HashSet<string> terms,IReadOnlyList<SentenceFocus> lines,ILookup<int,int> links) =>
        links.Count==0 ? Hash(new { words=terms.Order(StringComparer.Ordinal),lines }) :
        Hash(new { words=terms.Order(StringComparer.Ordinal),lines,
            anchors=links.OrderBy(g=>g.Key).Select(g=>new {start=g.Key,turns=g.Order()}) });

    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web)));
}
