using Numa.Core;

namespace Numa.Web.Services;

// A model selection or a free-form instruction cannot enlarge the edition's
// permissions. An existing published action is still resolved through Core.
internal static class CreativePermission
{
    private sealed record Permission : IAgentQuestion<bool>;
    internal static async ValueTask CheckAsync(BookEdition book,Scene scene,Reading state,TurnSubmission submission,
        string? request,IReadOnlyList<StoryAction> available,CancellationToken token)
    {
        if (book.AuthorPolicy==null) return;
        using var bus=ReadingWork.Current?.OpenAgents(token) ?? AgentBus.Offline(token);
        if (ReadingWork.Current!=null && bus.Identity.ReadingId!=state.Id)
            throw new AgentDeclinedException("The selected reading has changed.");
        bus.Handle<Permission,bool>(AgentDirectory.Permission,
            (_,_,_)=>{ CheckInput(book,scene,submission,request,available); return ValueTask.FromResult(true); });
        await bus.AskAsync(AgentRole.Orchestrator,new Permission(),token,scene.Chapter);
    }

    internal static bool Dialogue(BookEdition book,Scene scene,string partner) =>
        book.AuthorPolicy==null || AuthorialIntegrity.CanConverse(book,scene,partner);

    internal static bool Profiles(BookEdition book,Scene scene) =>
        book.AuthorPolicy==null || book.AuthorPolicy.PersonalityChanges && !AuthorialIntegrity.Protected(book,scene) &&
        !scene.People.Any(p=>AuthorialIntegrity.CharacterProtected(book,p.Id));

    internal static void CheckInput(BookEdition book,Scene scene,TurnSubmission submission,string? request,
        IReadOnlyList<StoryAction> available)
    {
        if (book.AuthorPolicy is not {} policy) return;
        bool locked=AuthorialIntegrity.Protected(book,scene);
        if (submission.ChangeEnvironment && (locked || !policy.HistoricalChanges))
            throw new InvalidOperationException("The author has restricted this interaction. Choose an available action.");
        if (request!=null && submission.DialogueTarget==null && !submission.ChangeEnvironment &&
            (locked || !policy.HistoricalChanges) && StoryEngine.MatchAction(available,request)==null)
            throw new InvalidOperationException("At this point the author allows only the published actions.");
    }

    internal static void Validate(BookEdition book, Reading before, Reading after)
    {
        if (book.AuthorPolicy is not {} policy || after.Turns.LastOrDefault() is not {} turn) return;
        var origin=book.FindScene(before.SceneId)!;
        if (RecordedTurn.AuthoredAction(book,origin,turn.ActionId)!=null) return;
        if (policy.ProtectedFacts.Any(id=>before.Facts.Contains(id)!=after.Facts.Contains(id)))
            throw new InvalidOperationException("This outcome would alter a protected story fact.");
        if (!policy.NewRelationships && after.Facts.Except(before.Facts).Any(id=>
            book.FactsById.GetValueOrDefault(id)?.Relationship!=null))
            throw new InvalidOperationException("This edition restricts new relationships.");
    }
}
