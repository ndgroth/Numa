using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed record HistoryChapter(ChapterPlan Plan,HistoryEncounter? Encounter,HistoryEncounter? Trigger)
{
    internal string Status => Encounter?.Treatment switch
    {
        "preserve" => "Retained", "replace" => "Replaced",
        _ => Plan.Treatment=="unknown" ? "Needs evidence" : "Not included"
    };
}

// Replay from a real opening, independently of the editor's active Preview.
// The URL contains only the ordinal of each choice in a bounded, versioned path.
internal sealed record HistoryStep(int Section, string Label, string Result, int Minutes);
internal sealed record HistoryOption(string Label, bool Suggested);
internal sealed record HistoryComparison(string Opportunity, IReadOnlyList<HistoryStep> Original,
    string? OriginalStop, IReadOnlyList<HistoryStep> Alternative, IReadOnlyList<HistoryOption> Options,
    string CurrentTitle, string CurrentPassage, int CurrentSection, bool Ended, bool Withdrawn,
    int Elapsed, string? Stance, string Steps, bool CanAdvance, int Advanced)
{
    internal const int MaximumSteps = 800;
    internal const int LegacyLimit = 20;
    internal const int AdvanceLimit = 24;
    internal bool Rejoined { get; init; }
    internal static bool Extended(AlternativeHistory path) => path.Continuation?.Reconstruction!=null || path.Future!=null;

    // At the reckoning the editor can try all three earned endings, the
    // continuation and the changed future. The reader's menu still supplies
    // at most four suggestions. Other eligible commands are marked by name.
    internal const int MaximumChoices = 5;
    internal static int ChoiceLimit(AlternativeHistory path) =>
        path.Future==null ? StoryEngine.MaximumSuggestions : MaximumChoices;
    private const int CheckpointBytes = 4*1024*1024;
    private sealed record Opening(Reading Initial, StoryAction? Prepare, List<HistoryStep> Source, string? Stop);
    private sealed record EditorKey(string Session);
    private sealed record ReplayKey(Guid Project, string Revision, string Digest, string Topic, string? Continuation, string? Future);
    private sealed record Checkpoint(ReplayKey Route, Opening Opening, string Steps, byte[] Saved, HistoryStep[] Taken, bool Withdrawn);

    private static Opening? Approach(PublishedBook edition, StudioDraft draft, AlternativeHistory history,
        string topic, int limit, CancellationToken token)
    {
        var book = edition.Book;
        var alternatives = draft.Histories!.Paths.Select(EditionCompiler.HistoryKey).ToHashSet(StringComparer.Ordinal);
        StoryAction? Forward(Reading state) => StoryEngine.Available(book,state).FirstOrDefault(a =>
            a.To != null && a.To != state.SceneId && book.FindScene(a.To)?.ViewpointId == history.Viewpoint &&
            (a.Topic == null || !alternatives.Contains(a.Topic)));

        var route = draft.Scenes.Where(s=>s.Viewpoint==history.Viewpoint).OrderBy(s=>s.Order).ToArray();
        var origin = Array.FindIndex(route,s=>s.Order==history.OriginOrder);
        if (origin < 0) return null;
        var originId = EditionCompiler.RouteSceneId(history.Viewpoint,origin);
        var sites = route.Index().Where(p => p.Item.Chapter==history.LaterChapter && p.Item.Evidence.Any(e =>
            e.ParagraphId==history.Later.ParagraphId && e.Quote.Contains(history.Later.Quote,StringComparison.Ordinal)))
            .Select(p=>EditionCompiler.RouteSceneId(history.Viewpoint,p.Index)).ToHashSet(StringComparer.Ordinal);
        var start = edition.StartReading(PovChoices.PickerScenario(book));
        var entry = PovChoices.ForOpening(book,edition.Scene(start.SceneId)).FirstOrDefault(p=>p.Person.Id==history.Viewpoint);
        if (entry.Action == null) return null;
        var state = StoryEngine.Apply(book,start,entry.Action.Id);
        var seen = new HashSet<string>();
        while (state.SceneId != originId)
        {
            token.ThrowIfCancellationRequested();
            if (seen.Count >= limit || !seen.Add(state.SceneId) || Forward(state) is not {} next) return null;
            state = StoryEngine.Apply(book,state,next.Id);
        }
        var initial = StoryEngine.Available(book,state);
        if (!initial.Any(a=>a.Topic==topic && a.To!=null)) return null;
        var prep = initial.FirstOrDefault(a=>a.Topic==topic && a.To==null);
        var original = new List<HistoryStep>();
        var baseline = state;
        var through = Math.Max(history.LaterChapter,history.Continuation?.Encounters.LastOrDefault()?.Chapter ?? 0);
        if (history.Future is {} future)
            through = Math.Max(through,future.Return?.Chapter ?? future.Encounters[^1].Chapter);
        bool reached = false;
        seen.Clear();
        while (original.Count < limit)
        {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(baseline.SceneId) || Forward(baseline) is not { To:{} destination } next ||
                edition.Scene(destination).Chapter>through || edition.Scene(destination).Ending) break;
            var prior = baseline;
            baseline = StoryEngine.Apply(book,baseline,next.Id);
            var arrival = edition.Scene(baseline.SceneId).At(baseline);
            original.Add(new(arrival.Chapter,next.Label,arrival.Title,baseline.Minute-prior.Minute));
            reached |= sites.Contains(baseline.SceneId);
            if (arrival.Chapter>=through && reached) break;
        }
        var stop = reached ? null : original.Count==limit ? "The source comparison reached its step limit." :
            "This route did not reach the cited event in the steps checked.";
        return new(state,prep,original,stop);
    }

    internal static async Task<HistoryComparison?> FollowAsync(PublishedBook edition, StudioDraft draft, StudioProject project,
        AlternativeHistory history, string steps, bool advance, IMemoryCache editions, string? session, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var book = edition.Book;
        var topic = EditionCompiler.HistoryKey(history);
        var longRoute = Extended(history);
        var limit = longRoute ? MaximumSteps : LegacyLimit;
        // A 384-encounter route would otherwise replay over 73,000 preceding
        // moves if an editor walked it one click at a time. Keep just the last
        // exact prefix, never a caller-supplied state. Undo can replay from origin.
        var editor = longRoute && session!=null ? new EditorKey(session) : null;
        var key = new ReplayKey(project.Id,project.Draft!,edition.Digest,topic,
            history.Continuation?.Fingerprint,history.Future?.Fingerprint);
        var cached = editor!=null && editions.Get<Checkpoint>(editor) is {} candidate && candidate.Route==key ? candidate : null;
        var opening = cached?.Opening ?? Approach(edition,draft,history,topic,
            longRoute ? MaximumSteps : MatchedHistory.ChapterApproachDepth,token);
        if (opening==null) return null;
        var cursor = cached!=null && steps.StartsWith(cached.Steps,StringComparison.Ordinal) ? cached : null;
        var state = opening.Initial;
        var run = cursor==null ? PreviewNavigation.Open(edition,state) :
            JsonSerializer.Deserialize<SavedRun>(cursor.Saved,JsonSerializerOptions.Web) ??
                throw new InvalidDataException("This comparison could not be restored.");
        var taken = new List<HistoryStep>(cursor?.Taken ?? []);
        var withdrawn = cursor?.Withdrawn ?? false;
        var reaction = history.Future?.Reaction;
        var contact = reaction==null ? null : HistoryReactions.ContactId(history);
        var wait = reaction==null ? null : HistoryReactions.WaitId(history);
        bool InHistory(StoryAction action) => action.Topic==topic || action.Id==contact || action.Id==wait;
        bool Rejoined() => history.Future?.Return!=null && taken.Count>0 && run.State.Turns.LastOrDefault() is {} last &&
            edition.Scene(last.FromSceneId).Actions.Any(a=>a.Id==last.ActionId && a.HistoryReturn!=null);
        StoryAction[] Options() => withdrawn || Rejoined() || edition.Scene(run.State.SceneId).Ending ? [] :
            StoryEngine.Available(book,run.State).Where(a=>InHistory(a) ||
                run.State.SceneId==state.SceneId && opening.Prepare!=null && a.To==null && a.Topic==null &&
                a.Requires.Any(f=>opening.Prepare.Add.Contains(f) && a.Remove.Contains(f))).Take(ChoiceLimit(history)).ToArray();
        async Task PlayAsync(StoryAction action)
        {
            token.ThrowIfCancellationRequested();
            var prior = run.State;
            run = await MatchedHistory.PlayAsync(edition,run,action.Id,token);
            withdrawn = !InHistory(action);
            taken.Add(new(edition.Scene(prior.SceneId).Chapter,action.Label,
                action.Id==wait ? run.Moments[^1].Text : run.State.Turns[^1].Passage,run.State.Minute-prior.Minute));
        }

        for (int i=taken.Count;i<steps.Length;i++)
        {
            var action = Options().ElementAtOrDefault(steps[i]-'1') ??
                throw new InvalidOperationException("The selected history step is unavailable.");
            await PlayAsync(action);
        }
        // Never commit, investigate, choose between two moves or end a route
        // automatically. Stop before the first genuine decision or closing move.
        bool SingleForward(StoryAction[] moves) => longRoute && taken.Count<limit &&
            run.State.SceneId!=state.SceneId && moves is [{To:{} destination,HistoryReturn:null}] &&
            destination!=run.State.SceneId && !edition.Scene(destination).Ending;
        var actions = Options();
        int advanced=0;
        while (advance && advanced<AdvanceLimit && SingleForward(actions))
        {
            await PlayAsync(actions[0]);
            advanced++;
            actions=Options();
        }
        if (advance && advanced==0) throw new InvalidOperationException("The route needs a decision here.");
        steps+=new string('1',advanced);
        if (editor!=null && cursor?.Steps!=steps)
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(run,JsonSerializerOptions.Web);
            if (bytes.Length<=CheckpointBytes)
                editions.Set(editor,new Checkpoint(key,opening,steps,bytes,[..taken],withdrawn),TimeSpan.FromMinutes(3));
            else editions.Remove(editor);
        }
        var current = edition.Scene(run.State.SceneId).At(run.State);
        var options = taken.Count==limit ? [] : actions.Select(a =>
            new HistoryOption(a.Label,run.Moments[^1].Menu?.Any(c=>c.Id==a.Id)==true)).ToArray();
        var stance = history.Counterpart == null ? null : book.Facts.FirstOrDefault(f =>
            f.ReaderVisible && f.Relationship is { } relation && relation.From==history.Viewpoint &&
            relation.To==history.Counterpart && run.State.Facts.Contains(f.Id) && !state.Facts.Contains(f.Id))?.Label;
        return new(ReaderActions.Opening(edition.Scene(state.SceneId).At(state),state),opening.Source,opening.Stop,taken,options,
            current.Title,ReaderActions.Opening(current,run.State),current.Chapter,current.Ending,withdrawn,run.State.Minute-state.Minute,
            stance,steps,SingleForward(actions),advanced) { Rejoined=Rejoined() };
    }
}
