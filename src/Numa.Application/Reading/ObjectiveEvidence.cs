using Numa.Core;

namespace Numa.Web.Services;

internal enum ObjectiveEffect { Unknown, Advanced, Reversed }

// Compare the requested effect to the committed action or an independently
// recorded state transition. The language layer can suggest a topic, never
// award progress for sharing nouns with the outcome.
internal static class ObjectiveEvidence
{
    private static readonly HashSet<string> Negation=["no","not","never","avoid","without","pas","jamais","sans","eviter"];
    private static string[] Terms(string text)=>StoryEngine.MatchText(text).Split(' ',StringSplitOptions.RemoveEmptyEntries);
    private static int Custody(string goal)
    {
        var words=Terms(goal);
        if (words.Any(Negation.Contains)) return 0;
        return words.FirstOrDefault() switch
        {
            "get" or "recover" or "retrieve" or "regain" or "take" or "obtain" or
            "obtenir" or "reprendre" or "recuperer" or "récupérer" or "prendre"=>1,
            "discard" or "give" or "leave" or "drop" or "abandon" or "donner" or "laisser" or "abandonner"=>-1,
            _=>0
        };
    }

    internal static bool Conflict(string a,string b)
    {
        var left=Terms(a);
        var right=Terms(b);
        bool opposite=left.Any(Negation.Contains)!=right.Any(Negation.Contains) ||
            Custody(a) is 1 or -1 && Custody(a)==-Custody(b);
        if (!opposite) return false;
        var shared=ContinuityHistory.Words(a).Intersect(ContinuityHistory.Words(b)).Count();
        return shared>=2 || shared>0 && left.Where(s=>!Negation.Contains(s)).SequenceEqual(right.Where(s=>!Negation.Contains(s)));
    }

    internal static ObjectiveEffect Classify(BookEdition book,SavedRun save,RecordedTurn step,string goal)
    {
        var actor=step.Origin.ViewpointId;
        if (!step.SameViewpoint || step.Before.ViewpointId!=actor || step.After.ViewpointId!=actor ||
            step.After.ReadThrough!=null || step.Before.Detour!=null || step.After.Detour!=null ||
            step.Turn.Audit is {} audit && audit.Actor!=actor || step.Turn.ReportedSpeech ||
            ActionTiming.WasInterrupted(step.Turn) || step.Turn.Attempt?.Result is "failure" or "partial")
            return ObjectiveEffect.Unknown;
        if (GoalPlanning.Quantity(book,step.Destination,save.State,goal) is {} requirement)
        {
            var current=Situations.Last(save.State,requirement.SituationId,actor);
            if (current?.Revision!=step.Number) return ObjectiveEffect.Unknown;
            var earlier=save.State with {SituationHistory=save.State.SituationHistory.Where(s=>s.Revision<step.Number).ToList()};
            if (Situations.Last(earlier,requirement.SituationId,actor)?.Value==null) return ObjectiveEffect.Unknown;
            return Difference(Situations.Meets(earlier,requirement,actor),Situations.Meets(save.State,requirement,actor));
        }
        int direction=Custody(goal);
        if (direction!=0 && step.Before.PersonalItems is {} before &&
            step.After.PersonalItems is {} after)
        {
            var items=before.Concat(after).Where(i=>i.Name.Length>=2 &&
                WorldStudy.FindPhrase(goal,i.Name,StringComparison.OrdinalIgnoreCase)>=0 &&
                PassageSafety.Allows(book,step.Destination,save.State,i.Name)).DistinctBy(i=>i.Id).Take(2).ToArray();
            if (items is [var item])
            {
                bool Own(IEnumerable<PersonalItem> inventory)=>inventory.Any(i=>i.Id==item.Id && i.HolderId==actor &&
                    !i.Consumed && i.Placement==null && i.Container==null);
                var held=Own(before);
                var now=Own(after);
                if (held!=now && step.Turn.Audit?.Changes.Any(c=>
                    c.Kind=="item" && c.KnownTo.Contains(actor) && c.Subject==(item.SourceId ?? item.Id.ToString("N")))==true)
                    return direction==1 ? Difference(held,now) : Difference(now,held);
            }
        }
        var approved=RecordedTurn.AuthoredAction(book,step.Origin,step.Turn.ActionId);
        if (approved==null || approved.Label!=step.Turn.Label) return ObjectiveEffect.Unknown;
        if (Conflict(goal,approved.Label)) return ObjectiveEffect.Reversed;
        // Exact labels and approved aliases can establish intent without
        // ever passing the private objective into the writing provider.
        if (StoryEngine.MatchText(goal)==StoryEngine.MatchText(approved.Label) ||
            approved.Aliases.Any(s=>StoryEngine.MatchText(goal)==StoryEngine.MatchText(s)))
            return ObjectiveEffect.Advanced;
        if (Terms(goal).Any(Negation.Contains)) return ObjectiveEffect.Unknown;
        foreach (var fact in book.Facts.Where(f=>f.ReaderVisible && FactVisibility.ForViewpoint(f,step.Destination) &&
            StoryEngine.MatchText(f.Label)==StoryEngine.MatchText(goal)))
        {
            if (approved.Add.Contains(fact.Id) || approved.Remove.Contains(fact.Id))
                return Difference(step.Before.Facts.Contains(fact.Id),step.After.Facts.Contains(fact.Id));
        }
        return ObjectiveEffect.Unknown;
    }

    private static ObjectiveEffect Difference(bool before,bool after)=>before==after ? ObjectiveEffect.Unknown :
        after ? ObjectiveEffect.Advanced : ObjectiveEffect.Reversed;
}
