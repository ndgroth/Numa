namespace Numa.Core;

public static partial class ExpansionRules
{
    private static bool Current(BookEdition book, Scene scene, Reading state, ExplicitExpansion approval)
    {
        if (book.FormatVersion<BookEdition.ExpansionFormat || !book.HasExpansions || !book.AdultReading ||
            state.BookId!=book.Id || state.Edition!=book.Edition || state.SceneId!=scene.Id ||
            state.Revision!=state.Turns.Count || state.Minute<0 || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            !ReferenceEquals(book.FindScene(scene.Id),scene.Canonical) || CharacterReality.Interrupted(state) ||
            SceneContinuity.Passage(scene,state)!=scene.Passage) return false;
        var here=scene.At(state);
        var actor=scene.ViewpointId;
        var other=approval.PartnerId;
        if (!here.People.Any(p=>p.Id==other && !p.Masked && p.CanConverse) ||
            CharacterReality.Identity(state,other,actor) is { State:not "recognized" }) return false;
        bool Willing(string from,string to)
        {
            if (CharacterDeliberation.Withdrawn(book,state,from,to)) return false;
            var profile=CharacterDeliberation.Profile(book,here,state,from,to);
            return profile==null || profile.Pressure==0 && profile.Outlook!=SocialDecision.Decline;
        }
        bool Reaches(string from,string to) => CharacterDialogue.TryLanguage(here,from,to,out _) &&
            Attention.SoundReaches(here,state,from,to);
        if (!Reaches(actor,other) || !Reaches(other,actor) || !Willing(actor,other) || !Willing(other,actor)) return false;
        if (book.Calendar is { } calendar)
        {
            var days=state.Minute/calendar.MinutesPerDay;
            var year=(long)calendar.FirstYear + days/calendar.DaysPerYear;
            var day=days%calendar.DaysPerYear+1;
            if (calendar.Ages.Any(a=>(a.ActorId==actor || a.ActorId==other) &&
                year-a.BirthYear-(day<a.BirthDay ? 1 : 0)<18)) return false;
        }
        return true;
    }

    public static ExplicitExpansion? ForScene(BookEdition book, Scene scene, Reading state)
    {
        if (scene.Expansion is not { } approval || !Current(book,scene,state,approval) ||
            state.Turns.LastOrDefault()?.FromSceneId==scene.Id ||
            !PassageSafety.AllowsSupplement(book,scene,state,approval.Cue)) return null;
        var here=scene.At(state);
        foreach (var statement in scene.Speech)
        {
            if (statement.CharacterId!=scene.ViewpointId && statement.CharacterId!=approval.PartnerId) continue;
            var words=statement.CharacterId==scene.ViewpointId ? approval.ViewpointEvidence : approval.PartnerEvidence;
            if (!scene.Passage.AsSpan(statement.Start,statement.Length).SequenceEqual(words)) continue;
            var listener=statement.CharacterId==scene.ViewpointId ? approval.PartnerId : scene.ViewpointId;
            if (!Attention.SoundReaches(here,state,statement.CharacterId,listener,statement.Delivery)) return null;
        }
        foreach (var turn in state.Turns.TakeLast(4096).Reverse())
        {
            if (turn.Participation is not { } record ||
                !(record.ViewpointId==scene.ViewpointId && record.Scope.PartnerId==approval.PartnerId ||
                  record.ViewpointId==approval.PartnerId && record.Scope.PartnerId==scene.ViewpointId)) continue;
            if (record.Boundary!=null || record.Kind is "pressured" or "imposed" or "refused" or "withdrawn" or
                "ignored" or "suspended" or "paused") return null;
        }
        return approval;
    }

    public static ExplicitExpansion? ForAction(BookEdition book, Scene scene, Reading before, StoryAction action, Reading after)
    {
        if (action.Expansion is not { } approval || !scene.Actions.Contains(action) ||
            !Current(book,scene,before,approval) || after.Branch!=null || ReadingWorld.Position(after)>=0 ||
            after.Id!=before.Id || after.Edition!=book.Edition || after.BookId!=book.Id ||
            after.Revision!=before.Revision+1 || after.Turns.Count!=after.Revision ||
            after.Turns[^1] is not { Participation:{ Kind:"voluntary", AgreementRevision:int source,
                Boundary:null, Progress:{ Paused:false, Roles.Intimate:true } progress } receipt } turn ||
            action.Participation is not { Stage:not null } step || receipt.Scope!=step.Scope ||
            source<1 || source>before.Revision || turn.Passage!=action.Passage || turn.Response?.ResponseId!=null ||
            turn.ActionId!=action.Id || CharacterReality.Interrupted(after) ||
            after.SceneId==scene.Id && !Current(book,scene,after,approval) ||
            before.Turns[source-1] is not { Participation:{ Kind:"agreed" } grant } agreement ||
            agreement.Revision!=source || agreement.FromSceneId!=scene.Id || grant.Scope!=step.Scope ||
            after.Turns[source-1].Participation!=grant || after.Turns[source-1].ActionId!=agreement.ActionId ||
            after.Turns[source-1].Passage!=agreement.Passage ||
            !agreement.Passage.Contains(approval.ViewpointEvidence,StringComparison.Ordinal) ||
            !agreement.Passage.Contains(approval.PartnerEvidence,StringComparison.Ordinal) ||
            scene.Actions.Find(a=>a.Id==agreement.ActionId)?.Participation is not { Stages:{ } stages } terms ||
            terms.Roles!=progress.Roles || progress.Completed<1 || progress.Completed>stages.Count ||
            stages[progress.Completed-1]!=step.Stage || !StoryEngine.Available(book,before).Contains(action) ||
            !PassageSafety.Allows(book,scene,before,approval.Cue,approvedOutcome:action.Passage)) return null;
        try { StoryEngine.ResolvedTurn(book,before,action,after); }
        catch (InvalidOperationException) { return null; }
        return approval;
    }
}
