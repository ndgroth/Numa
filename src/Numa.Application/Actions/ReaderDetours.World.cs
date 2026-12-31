using Numa.Core;

namespace Numa.Web.Services;

public static partial class ReaderDetours
{
    public const string ContinueChapter = "world-continue-chapter";
    public const string ChapterRequest = "Continue into the next chapter";

    public static bool WantsChapter(SavedRun save,string? actionId,string? request) =>
        save.Moments[^1].Menu?.Any(c => c.Id == ContinueChapter) == true &&
        (actionId == ContinueChapter || string.Equals(request,ChapterRequest,StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<DialoguePartner> Contacts(Scene scene, Reading state, Moment last, BookEdition? book = null)
    {
        if (scene.Ending || last.Detour?.Ending == true) return [];
        IReadOnlyList<DialoguePartner> For(Scene encounter)
        {
            var contacts = DialoguePartner.For(encounter);
            return book?.AuthorPolicy == null ? contacts : contacts.Where(c =>
                CreativePermission.Dialogue(book,scene,CharacterReality.Contact(encounter,c.Id))).ToArray();
        }
        var authored = last.Detour == null ? For(scene.At(state)) : [];
        if (state.Additions.Count == 0 || book != null && !CanDevelop(book,scene,state)) return authored;
        return [..authored,..For(ReadingWorld.Encounter(scene,state))];
    }

    public static async Task<Reading?> TryWorldSpeechAsync(PublishedBook book, Reading state, string? target, string? request,
        string? mode, Func<StoryWriter?> writerForRequest)
    {
        if (state.Additions.Count == 0 || request == null) return null;
        if (target != null && !target.StartsWith("world:",StringComparison.Ordinal)) return null;
        var scene = book.Scene(state.SceneId);
        var encounter = ReadingWorld.Encounter(scene,state);
        if (target == null)
        {
            if (encounter.People.Count == 0) return null;
            if (CharacterDialogue.QuotedRequest(encounter,request) is not { } speech)
            {
                CharacterDialogue.CheckSpokenRequest(encounter,request);
                return null;
            }
            (target,request,mode) = speech;
        }
        if (!CanDevelop(book.Book,scene,state) || !CreativePermission.Dialogue(book.Book,scene,target))
            throw new InvalidOperationException("The author has restricted this additional conversation.");
        var (action,next) = ReadingWorld.Speak(book.Book,state,target,request,mode);
        if (ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful ||
            action.Speech.Count != 1 || action.Speech[0].Length != action.Passage.Length ||
            !CharacterDialogue.CanReply(encounter,next,target,out _) || writerForRequest() is not { Enabled:true } writer)
            return next;
        var reply = await writer.ReplyAsync(book,next,encounter.People.Single(p => p.Id == target),request,encounter);
        return reply is null || !CanDevelop(book.Book,scene,state) || !CreativePermission.Dialogue(book.Book,scene,target)
            ? next : CharacterDialogue.WithLocalReply(encounter,next,target,reply);
    }

    private static List<ChoiceCard> Menu(PublishedBook book,Reading state,ReaderDetour detour)
    {
        if (detour.Ending) return [];
        var permitted = Authorized(book.Book,book.Scene(state.SceneId),state,detour);
        if (detour.Recollection || !permitted && !detour.Visiting)
            return detour.Independent ? [] : [new(ReturnFromDetour,"Return to the story")];
        var choices = permitted ? detour.Choices.Select((c,i) => new ChoiceCard($"detour-{i}",MenuLabel(detour,c))).ToList() : [];
        if (permitted && !detour.Visiting && (state.Branch?.Chapters.Count > 0 ||
            detour.Goal is { Episode: < MaximumEpisodes } goal && VerifiedGoal(book,state,goal) != null))
            choices.Add(new(ContinueChapter,ChapterRequest));
        int reserved = !detour.Independent && !detour.Visiting ? 1 : 0;
        if (reserved > 0 && detour.ReturnAction is { } route && route.Revision == state.Revision &&
            route.SceneId == state.SceneId && choices.Count + reserved < StoryEngine.MaximumSuggestions)
            choices.Add(new(route.ActionId,route.Label));
        var local = ReadingWorld.Available(book.Book,book.Scene(state.SceneId),state);
        if (detour.Visiting && !local.Any(a => a.WorldAction?.Kind == "back"))
            throw new InvalidOperationException("This route no longer has a safe return.");
        choices.AddRange(local.Where(a => !choices.Any(c => c.Label == a.Label))
            .Take(StoryEngine.MaximumSuggestions - choices.Count - reserved).Select(a => new ChoiceCard(a.Id,a.Label)));
        if (reserved > 0) choices.Add(new(ReturnFromDetour,"Return to the story"));
        return choices;
    }

    public static async Task<SavedRun> WorldMomentAsync(PublishedBook book, SavedRun save, Reading state,
        string? request, Func<PublishedBook,Reading,Task<List<ChoiceCard>>> menuForScene)
    {
        var turn = state.Turns[^1];
        var scene = book.Scene(state.SceneId).At(state);
        if (book.Book.AuthorPolicy != null && (state.WorldHistory.LastOrDefault() is not { } change ||
            change.Revision != state.Revision || change.SceneId != scene.Id || change.ActorId != scene.ViewpointId ||
            !AuthorialIntegrity.AllowsWorldAction(book.Book,scene,state,
                new(change.Kind,change.Target,change.Position,Relationship:change.Relationship))))
            throw new InvalidOperationException("This additional interaction is unavailable.");
        var previous = save.Moments[^1].Detour;
        var home = previous?.Visiting == true ? previous.Home : previous;
        var location = ReadingWorld.Location(scene,state);
        var detour = ReadingWorld.Position(state) < 0 ? home : new ReaderDetour(location,location,turn.Passage,[])
            { Visiting=true, Home=home, Independent=state.Branch != null };
        if (detour is { Visiting:false })
            detour = detour with { ReturnAction=OfferReturn(book,save,state,detour) };
        var menu = detour == null ? await menuForScene(book,state) : Menu(book,state,detour);
        var moment = new Moment(turn.Label,scene.Id,detour?.Location ?? location,
            state.Branch?.Chapters.LastOrDefault()?.Number ?? scene.Chapter,state.Minute,[..state.Facts],
            turn.Passage,null,request,"world",menu,scene.ViewpointId,[..state.PersonalItems],[..state.CharacterMemories],
            [..state.CharacterBeliefs],[..state.CharacterTraits])
        {
            Detour=detour, GeneratedSpeech=turn.Speech, ArrivalIndex=SceneContinuity.ArrivalIndex(scene,state),
            ChangedClaims=SceneContinuity.ChangedClaims(scene,state)
        };
        // A map excursion returns to the original viewpoint and its current
        // opening. Re-evaluate the authorized picture after elapsed time.
        if (detour is null && state.WorldHistory.LastOrDefault() is { Kind: "back" } homecoming &&
            state.Additions[homecoming.Target].Detail.Route?.MapWalk is not null)
            moment = CharacterReading.Open(book, state, moment with
            {
                Source = "authored",
                Text = turn.Passage + "\n\n" + ReaderActions.Opening(scene, state),
                Image = PassageLayout.Illustration(scene, state)
            });
        return save with { State=ReaderActions.RememberMenu(state,save.Moments[^1]), Moments=[..save.Moments,moment] };
    }

    private static IEnumerable<string> InteractionText(WorldDetail detail)
    {
        if (detail.Route is { } route)
        {
            yield return route.Go.Label; yield return route.Go.Outcome;
            yield return route.Back.Label; yield return route.Back.Outcome;
        }
        if (detail.Object is { } item)
        {
            yield return item.Take.Label; yield return item.Take.Outcome;
            yield return item.Use.Label; yield return item.Use.Outcome;
            yield return item.Leave.Label; yield return item.Leave.Outcome;
        }
        if (detail.Resident?.Communication.Signal is { } signal) yield return signal;
        if (detail.Resident?.Exchange is { } talk)
        {
            yield return talk.Label; yield return talk.Question; yield return talk.Answer; yield return talk.Relationship;
        }
    }
}
