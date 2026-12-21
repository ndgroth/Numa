namespace Numa.Core;

public sealed record InspectionSearch(int Minutes,string Incomplete)
{
    public string? LightFact { get; init; }
    public string? AccessFact { get; init; }
    public string? DistractionFact { get; init; }
    public string? Ability { get; init; }
    public int? ValidForMinutes { get; init; }
    public IReadOnlyList<string> AccessActions { get; init; }=[];
}

public sealed record SearchObservation(string Outcome,string? Limitation,IReadOnlyList<string> AccessActions);

public sealed partial class Scene
{
    internal HashSet<string>? SearchAccess { get; set; }
}

public sealed partial record Inspection
{
    // Never consult Fact until the observer could actually tell the two
    // outcomes apart. Repeating a brief glance does not deepen a search.
    private string? Limit(BookEdition book,Scene scene,Reading state,StoryAction action)
    {
        if (Search is not { } search) return null;
        if (!WorldRules.CanSense(scene,scene.ViewpointId,Sense) ||
            search.Ability is { } skill && scene.Capabilities?.Abilities.Contains(skill,StringComparer.OrdinalIgnoreCase)!=true)
            return "ability";
        if (search.AccessFact is { } access && !state.Facts.Contains(access) ||
            ItemId!=null && !Carriers.Accessible(book,scene,state,ItemId)) return "access";
        if (Sense=="sight" && (search.LightFact is { } light ? !state.Facts.Contains(light) :
            WorldRules.Active(state,"dark"))) return "light";
        if (search.DistractionFact is { } distraction && state.Facts.Contains(distraction) ||
            scene.World?.Social?.Attention?.Any(r=>r.ObserverId==scene.ViewpointId && r.SpeakerId==null &&
                (r.Distracted || r.Noise.Any(noise=>WorldRules.Active(state,noise))))==true) return "attention";
        return WorldRules.Duration(scene,action)<search.Minutes ? "time" : null;
    }

    // Only the person opening the container and actual witnesses can stop
    // relying on its last inspection. Access does not disclose its contents.
    internal static Reading RecordAccess(Scene scene,StoryAction action,Reading state)
    {
        if (ActionTiming.WasInterrupted(state.Turns[^1])) return state;
        var observers=state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m=>m.Revision==state.Revision)
            .Where(m=>m.SubjectId==scene.ViewpointId && m.SceneId==scene.Id &&
                m.Kind is "witnessed-action" or "heard-action" && CharacterReality.ActorPresent(scene,state,m.CharacterId))
            .Select(m=>m.CharacterId).Append(scene.ViewpointId).Distinct();
        var changes=observers.Select(actor=>new SocialChange(state.Revision,scene.Id,action.Id,actor,
            scene.ViewpointId,"search-access") { Minute=state.Minute });
        return state with { SocialHistory=[..state.SocialHistory,..changes] };
    }

    internal static bool Reopened(Reading state,CharacterMemory observation) =>
        observation.Search is { AccessActions.Count:>0 } search &&
        state.SocialHistory.AsEnumerable().Reverse().TakeWhile(s=>s.Revision>observation.Revision)
            .Any(s=>s.Kind=="search-access" && s.ActorId==observation.CharacterId && s.Revision<=state.Revision &&
                s.Minute<=state.Minute && search.AccessActions.Contains(s.Key));

    public static string? Status(Reading state,string viewer,string topic)
    {
        var known=state.CharacterMemories.FindLast(m=>m.CharacterId==viewer && m.Topic==topic && m.Search!=null &&
            m.Revision<=state.Revision && m.ObservedAt<=state.Minute && ReadingConcepts.Remembered(state,m));
        return known==null ? null : KnowledgeHistory.Stale(state,known) ? "stale" : known.Search!.Outcome;
    }

    // Surface the observed impediment, never a guess about what was inside.
    internal static IEnumerable<string> Visible(BookEdition book,Scene scene,Reading state)
    {
        if (book.FormatVersion<23 || !scene.Actions.Any(a=>a.Inspection?.Search!=null)) yield break;
        var known=state.CharacterMemories.FindLast(m=>m.CharacterId==scene.ViewpointId && m.SceneId==scene.Id &&
            m.Search!=null && m.Revision<=state.Revision && m.ObservedAt<=state.Minute && ReadingConcepts.Remembered(state,m));
        if (known?.Search is not { } latest) yield break;
        bool french=StoryEnvironment.French(book);
        var reason=KnowledgeHistory.Stale(state,known) ? (french ? "à vérifier de nouveau" : "needs checking again") :
            latest.Limitation switch
            {
                "time"=>french ? "temps insuffisant" : "more time needed",
                "light"=>french ? "éclairage insuffisant" : "more light needed",
                "access"=>french ? "accès limité" : "only partly accessible",
                "attention"=>french ? "attention détournée" : "attention divided",
                "ability"=>french ? "vérification hors de portée" : "unable to complete the check",
                _=>null
            };
        if (reason==null) yield break;
        var line=$"{known.Topic} · {reason}";
        if (PassageSafety.Allows(book,scene,state,line)) yield return line;
    }
}
