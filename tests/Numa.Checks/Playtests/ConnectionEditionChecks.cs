using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// The chapter pair selects a playtest route only. Each review receives the
// character's saved citation and current passage through the ordinary reader.
internal static class ConnectionEditionChecks
{
    internal static async Task LocalAsync(string? model,bool automatic = false)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = model == null ? null : await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var writer = installed == null ? null : new StoryWriter(new LiteraryAudit.LocalAnalysis(http,installed.Name));
        if (automatic && writer != null) await UnmarkedMemoryChecks.LocalAsync(writer);
        var nika = new BookCatalog(Program.LatestBookPath("gold-rush")).Current("gold-rush");
        await TryAsync(nika,writer,"Helen Renwick",50,53,"back of the receipt",automatic);
        await TryAsync(nika,writer,"Karla",18,33,"booth strip",automatic);
        await TryAsync(nika,writer,"Eleanor Reich",51,67,"Philip kept away",automatic);
        await TryAsync(nika,writer,"Max",55,56,"show him the receipt",automatic);
        await TryAsync(nika,writer,"Max",15,84,"clinic card",automatic);
        var tolstoy = new BookCatalog(Program.LatestBookPath("war-and-peace")).Current("war-and-peace");
        await TryAsync(tolstoy,writer,"Pierre Bezukhov",85,86,"one shriveled finger",automatic);
    }

    private static async Task TryAsync(PublishedBook edition,StoryWriter? writer,string actor,
        int earlier,int later,string cue,bool automatic)
    {
        var book = edition.Book;
        var start = PreviewNavigation.Open(edition,edition.StartReading(null));
        var role = PovChoices.ForOpening(book,edition.Scene(start.State.SceneId)).Single(o => o.Person.Name == actor);
        var run = await PreviewNavigation.AdvanceAsync(edition,start,role.Action.Id,null,() => null);

        // Stay in this character's history. Never use a jump or manufacture
        // progress when a book requires an intervening decision.
        async Task<SavedRun> ReachAsync(SavedRun current,int chapter)
        {
            for (var step = 0; step < 110; step++)
            {
                var state = current.State;
                var scene = edition.Scene(state.SceneId);
                if (scene.Ending || scene.Chapter > chapter) break;
                if (scene.Chapter == chapter) return current;
                var onward = StoryEngine.Available(book,state).Where(a => a.To is { } id && id != scene.Id &&
                    edition.Scene(id).ViewpointId == role.Person.Id && edition.Scene(id).HistoryScope == scene.HistoryScope);
                var action = onward.FirstOrDefault(ReadingControls.Continue) ??
                    onward.FirstOrDefault(a => current.Moments[^1].Menu!.Any(card => card.Id == a.Id));
                if (action == null) break;
                if (automatic && edition.Scene(action.To!).Chapter == chapter)
                {
                    // Set only the arrival to test. Neither a phrase nor an
                    // earlier chapter is supplied to retrieval or review.
                    var settings = new GenerationSettings(GenerationMode.FullyDynamic,32,90) { ReviewMemories = true };
                    var turn = new ReaderTurn(() => writer,(b,s,_) => Task.FromResult(MenuComposer.Local(b,s)),(_,_,_) => null);
                    return await turn.AdvanceAsync(edition,current with { Generation = settings },
                        new(Guid.NewGuid(),state.Revision,action.Id,false,null,null),null,GenerationMode.FullyDynamic);
                }
                current = await PreviewNavigation.AdvanceAsync(edition,current,action.Id,null,() => null);
            }
            throw new InvalidOperationException($"Could not reach chapter {chapter} on {actor}’s route in {book.Title}.");
        }

        if (automatic)
        {
            var arrived = await ReachAsync(run,later);
            var state = arrived.State;
            var scene = edition.Scene(state.SceneId);
            var candidates = LiteraryArrival.ForReview(edition,arrived,scene);
            var result = arrived.Moments[^1].Connections?.SingleOrDefault();
            var wording = result?.Relation == "wording";
            Check.That(scene.Chapter == later && state.Directives.All(d => d.Intention == null) &&
                (result == null || (wording ? state.Turns.Any(t => t.ObservedPassage &&
                  edition.Scene(t.FromSceneId).Chapter == result.EarlierChapter &&
                  edition.Scene(t.FromSceneId).Passage.Contains(result.Earlier,StringComparison.Ordinal)) :
                  candidates.Any(c => c.Chapter == result.EarlierChapter && c.Memory.Evidence == result.Earlier)) &&
                 MemoryMatch.ValidQuote(scene.Passage,result.Current)),
                "a blind comparison uses a witnessed citation and current text without a reader mark");
            var mode = wording ? "offline" : $"candidate chapters {string.Join(", ",candidates.Select(c => c.Chapter))}";
            Check.That(candidates.Any(c => c.Chapter == earlier) || result?.EarlierChapter == earlier,
                $"{actor} retrieves the unmarked earlier chapter {earlier} on reaching chapter {later}");
            var resultText = result != null ? $"chapter {result.EarlierChapter} · {result.Relation}" :
                writer == null ? "retrieval only" : "no match";
            Console.WriteLine($"{book.Title} {book.Edition} · {actor} · chapter {later} · {mode} · {resultText}");
            return;
        }

        var first = await ReachAsync(run,earlier);
        var marked = await PreviewNavigation.AdvanceAsync(edition,first,null,"notice: " + cue,() => null);
        var memory = marked.State.Directives.Single(d => d.Intention?.Cue == cue);
        var citation = memory.Intention!.Evidence;
        var arrival = await ReachAsync(marked,later);
        var before = arrival.State;
        var passage = ReaderPlans.CompletePassage(edition,arrival);
        var route = $"{book.Title} {book.Edition} · {actor} · chapters {earlier} → {later}";
        Check.That(passage != null && !passage.Contains(cue,StringComparison.OrdinalIgnoreCase) &&
            PassageLayout.VisibleText(edition,first).Contains(citation,StringComparison.Ordinal) &&
            ReadingConnections.Candidates(book,edition.Scene(before.SceneId).At(before),before,passage,
                StoryEngine.Available(book,before),cue) is [var candidate] && candidate.Revision == memory.Revision,
            $"{route} has one visible memory requiring a comparison across changed wording");

        SavedRun response;
        try
        {
            response = await PreviewNavigation.AdvanceAsync(edition,arrival,null,"connect: " + cue,() => writer);
        }
        catch (InvalidOperationException failure) when (failure.Message.StartsWith("The passages did not support",StringComparison.Ordinal))
        {
            Check.That(ReaderPlans.For(edition,arrival)?.Intentions.Any(c => c.Id == memory.Revision) == true,
                "abstaining leaves the original intention available");
            Console.WriteLine($"{route} · abstained");
            return;
        }
        var after = response.State;
        var match = after.Directives.Single(d => d.Kind == "fulfilled" && d.Reference == memory.Revision).Connection;
        Check.That(match != null && match.Revision == memory.Revision && MemoryMatch.ValidRelation(match.Relation) &&
            MemoryMatch.ValidQuote(passage!,match.Quote) && response.Moments[^1].Source == Moment.ComparisonSource &&
            response.Moments[^1].Text == ReadingConnections.Compare(book,citation,match.Quote,match) &&
            after.Revision == before.Revision + 1 && after.SceneId == before.SceneId && after.Minute == before.Minute &&
            after.Facts.SequenceEqual(before.Facts) && after.CharacterMemories.SequenceEqual(before.CharacterMemories),
            $"{route} compares only the cited passages and grants no knowledge");
        Console.WriteLine($"{route} · reviewed interpretation · {match!.Relation}");
    }
}
