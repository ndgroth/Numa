using Numa.Core;

namespace Numa.Web.Services;

internal static class LiteraryArrival
{
    // Prove the whole character passage was actually present. A cut, excerpt
    // from another viewpoint, substituted opening or side scene is insufficient.
    internal static bool Observed(PublishedBook book,SavedRun run,Scene scene,ChoicePage? page)
    {
        bool windowed = book.Metadata.ChoiceWindows?.ContainsKey(scene.Id) == true;
        if (windowed || scene.LiteraryCues.Count == 0 && scene.Perspectives.Count == 0 &&
            (scene.ViewpointId == "source-narrator" || book.Book.FormatVersion >= BookEdition.LiteraryFormat))
        {
            if (!book.Book.HasBehaviorEvidence(scene.Id) || windowed && page == null ||
                page != null && page.End != ChoiceWindow.WordCount(run.Moments[^1].Text)) return false;
        }
        return SourceReading.CurrentCut(run) == null && page?.Remainder(book,run) == null &&
            Canonical(book,run,scene) &&
            PassageLayout.VisibleText(book,run).Contains(scene.Passage,StringComparison.Ordinal);
    }

    private static bool Canonical(PublishedBook book,SavedRun run,Scene scene)
    {
        var state = run.State;
        var last = run.Moments[^1];
        return scene.Id == state.SceneId && scene.Id == last.SceneId && scene.ReplyReturn == null &&
            !PovChoices.IsPicker(book.Book,scene) && state.Branch == null && ReadingWorld.Position(state) < 0 &&
            last is { Detour:null, ReadThrough:null, ArrivalIndex:null, ChangedClaims:not { Count:>0 }, Source:"authored" or "ai" } &&
            (last.SourceOffset == null || last.Narration != null) &&
            last.Text.Contains(scene.Passage,StringComparison.Ordinal) &&
            SceneContinuity.Passage(scene,state) == scene.Passage;
    }

    internal static SavedRun OnArrival(PublishedBook book,SavedRun run,Scene scene)
    {
        if (scene.LiteraryLinks.Count == 0 && book.Book.FormatVersion >= BookEdition.LiteraryFormat ||
            book.Metadata.ChoiceWindows?.ContainsKey(scene.Id) == true ||
            !Canonical(book,run,scene)) return run;
        var links = LiteraryMemory.Reviewed(book.Book,run.State,scene);
        if (links.Count == 0 && LiteraryMemory.RepeatedWords(book.Book,run.State,scene) is { } repeat)
            links = [repeat];
        if (links.Count == 0) return run;
        bool french = StoryEnvironment.French(book.Book);
        var comparisons = links.Select(pair => new PassageConnection(Heading(pair.Relation,french),
            pair.Chapter,pair.Earlier,pair.Current,pair.Relation) { French=french, Behavior=pair.Behavior }).ToArray();
        return WithConnections(run,comparisons);
    }

    internal static bool CanReview(PublishedBook book,SavedRun run,Scene scene) =>
        run.Generation is { Mode:GenerationMode.FullyDynamic, ReviewMemories:true } &&
        scene.Passage.Length <= MemoryMatch.PassageLimit && Canonical(book,run,scene) &&
        ReaderPlans.CompletePassage(book,run)==scene.Passage;

    internal static IReadOnlyList<LiteraryCandidate> ForReview(PublishedBook book,SavedRun run,Scene scene) =>
        CanReview(book,run,scene) ? LiteraryMemory.ForReview(book.Book,run.State,scene) : [];

    internal static async Task<SavedRun> ReviewAsync(PublishedBook book,SavedRun run,Scene scene,
        StoryWriter writer,IReadOnlyList<LiteraryCandidate> candidates)
    {
        // A pool exclusively about promises already has a narrower review
        // contract for performance, deadlines and breach. Retain that route.
        var match = await writer.ReviewConnectionAsync(scene.Passage,candidates.Select(c => c.Memory).ToArray(),
            considerBehavior:candidates.Any(c => !c.Commitment), visibleBehavior:(reading,earlier,later) =>
                reading.Visible(book.Book,run.State,scene,earlier,later) != null);
        return ApplyMatch(book,run,scene,candidates,match);
    }

    internal static SavedRun RestoreConnection(PublishedBook book,SavedRun run,PassageConnection connection)
    {
        if (run.Moments[^1].Connections!=null) return run;
        var scene=book.Scene(run.State.SceneId).At(run.State);
        var candidates=ForReview(book,run,scene);
        var source=candidates.FirstOrDefault(c=>c.Chapter==connection.EarlierChapter &&
            c.Memory.Evidence==connection.Earlier);
        if (source==null || !MemoryMatch.ValidQuote(scene.Passage,connection.Current) ||
            connection.Relation=="behavior" != (connection.Behavior!=null)) return run;
        var match=new MemoryMatch(source.Memory.Revision,connection.Relation,connection.Current)
            {Behavior=connection.Behavior};
        return ApplyMatch(book,run,scene,candidates,match);
    }

    private static SavedRun ApplyMatch(PublishedBook book,SavedRun run,Scene scene,
        IReadOnlyList<LiteraryCandidate> candidates,MemoryMatch? match)
    {
        var french = StoryEnvironment.French(book.Book);
        if (match?.Heading(french) is not { } heading ||
            candidates.FirstOrDefault(c => c.Memory.Revision == match.Revision) is not { } source ||
            !PassageSafety.Allows(book.Book,scene,run.State,match.Quote)) return run;
        var behavior = match.Behavior?.Visible(book.Book,run.State,scene,source.Memory.Evidence,match.Quote);
        if (match.Behavior != null && behavior == null) return run;
        return WithConnections(run,[new(heading,source.Chapter,source.Memory.Evidence,match.Quote,match.Relation)
            { French=french, Behavior=behavior }]);
    }

    private static SavedRun WithConnections(SavedRun run,IReadOnlyList<PassageConnection> comparisons) =>
        run with { Moments = [..run.Moments.SkipLast(1),run.Moments[^1] with { Connections=comparisons }] };

    private static string Heading(string relation,bool french) => (relation,french) switch
    {
        ("confirmation",false) => "Possible confirmation",
        ("confirmation",true) => "Confirmation possible",
        ("reinterpretation",false) => "An earlier detail takes on new meaning",
        ("reinterpretation",true) => "Un détail prend un autre sens",
        ("disclosure",false) => "A detail comes to light",
        ("disclosure",true) => "Un détail se révèle",
        ("contradiction",false) => "A possible contradiction",
        ("contradiction",true) => "Contradiction possible",
        ("consequence",false) => "A possible consequence",
        ("consequence",true) => "Conséquence possible",
        ("wording",false) => "Repeated wording",
        ("wording",true) => "Des mots qui reviennent",
        (_,true) => "Ce qui a changé",
        _ => "What changed"
    };
}
