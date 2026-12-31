using Numa.Core;

namespace Numa.Web.Services;

// A reading has one deterministic transition. These services work on the
// resolved destination only. The optional writer cannot move the story clock.
internal static class ReadingIntelligence
{
    internal static bool Plain(string text) => text.Trim()==text && text.Any(char.IsLetter) &&
        !text.Any(char.IsControl) && text.AsSpan().IndexOfAny("<>\u2028\u2029")<0 &&
        !text.Contains("://",StringComparison.Ordinal) && !SpeechAttribution.QuotationRanges(text).Any();

    internal static IReadOnlyList<ContinuityEvent> RelevantHistory(PublishedBook book,SavedRun save,Scene scene) =>
        ContinuityHistory.Match(book,save,scene.Passage,performedOnly:true);

    internal static string[] VisibleThreads(PublishedBook book,SavedRun save,Scene scene) =>
        OpportunityWindows.Visible(book.Book,scene,save.State)
            .Concat(ReaderIntentions.Visible(book.Book,scene,save.State)
                .Where(c=>c.ReadyAction==null && c.Cue!=null).Select(c=>c.Cue!))
            .Where(t=>t is {Length:>=6 and <=180} && !t.Any(char.IsControl) &&
                PassageSafety.Allows(book.Book,scene,save.State,t))
            .Distinct().Take(4).ToArray();

    internal static RecordedTurn? Delivered(PublishedBook book, SavedRun save)
    {
        if (save.EditionDigest!=book.Digest || save.State.BookId!=book.Book.Id ||
            save.State.Edition!=book.Book.Edition || save.State.Revision!=save.State.Turns.Count ||
            save.Moments.Count!=save.State.Revision+1 || save.State.Branch!=null ||
            ReadingWorld.Position(save.State)>=0 || ReaderIntentions.Freedom(save.State)==NarrativeFreedom.Faithful ||
            RecordedTurn.At(book.Book,save,save.Moments.Count-1) is not { SameViewpoint:true } step ||
            step.Turn.Revision!=save.State.Revision || step.After.SceneId!=save.State.SceneId ||
            step.Elapsed==null || step.After.Minute!=save.State.Minute ||
            step.Origin.HistoryScope!=step.Destination.HistoryScope || step.Origin.ViewpointId=="source-narrator" ||
            !step.HasVerifiedOrigin(book.Book,save) || step.Before is not {Detour:null,ReadThrough:null} ||
            step.After is not {Detour:null,Expansion:null,Wording:null,Source:"authored" or "ai"} ||
            step.Origin.Interventions.Count!=0 || step.Destination.Interventions.Count!=0 ||
            !AuthorialIntegrity.CanRewrite(book.Book,step.Destination) ||
            step.Destination.ReplyReturn!=null || step.Origin.ReplyReturn!=null ||
            book.Metadata.ChoiceWindows?.ContainsKey(step.Destination.Id)==true ||
            PovChoices.IsPicker(book.Book,step.Origin) || ActionTiming.WasInterrupted(step.Turn)) return null;
        return step;
    }

    internal static async Task<SavedRun> OnChoiceAsync(StoryWriter writer, PublishedBook book, SavedRun before,
        SavedRun resolved, TurnSubmission submission, bool canReview, Action<ArrivalWork> defer)
    {
        if (resolved.Generation is not {Mode:GenerationMode.FullyDynamic, Model:not null} settings ||
            !settings.Valid() || submission is {Intervention:not null} or {ChoosingPersona:true} or
                {ChangeEnvironment:true} || before.Moments[^1].Detour!=null) return resolved;

        bool arrival = before.State.SceneId != resolved.State.SceneId && submission.DialogueTarget==null;
        if (book.Book.AuthorPolicy!=null && (!AuthorialIntegrity.CanRewrite(book.Book,book.Scene(before.State.SceneId)) ||
            !AuthorialIntegrity.CanRewrite(book.Book,book.Scene(resolved.State.SceneId)))) return resolved;
        using var bus=ReadingWork.Current?.OpenAgents() ?? AgentBus.Offline();
        if (arrival) writer.RegisterArrival(bus,book,resolved,settings);
        var chapter=resolved.Moments[^1].Chapter;
        // Correct contradictions first. A literary beat must not interfere
        // with that correction or trigger a new pass over a hypothetical route.
        if (settings.ReconcilePassages && arrival)
            resolved = await ReadingWork.OptionalAsync("continuity",
                ()=>bus.AskAsync(AgentRole.Orchestrator,new StoryWriter.CorrectArrival(),chapter:chapter).AsTask(),
                resolved,default);
        if (!settings.LiteraryDirector && !settings.CharacterJournal ||
            Delivered(book,resolved) is not { } step) return resolved;

        if (settings.LiteraryDirector && arrival && step.After.Repair==null)
        {
            var current = resolved;
            resolved = await ReadingWork.OptionalAsync("literary-director",
                () => bus.AskAsync(AgentRole.Orchestrator,new StoryWriter.DirectArrival(step),chapter:chapter).AsTask(),
                current,default);
        }
        if (canReview && settings.CharacterJournal && CharacterJournal.Subject(book,resolved,step)!=null)
            defer(ArrivalWork.Journal);
        return resolved;
    }
}
