namespace Numa.Core;

// All evidence in a study was already available to this viewpoint. The
// interpretation remains separate and can never satisfy a plot prerequisite.
public sealed record WorldStudy(int Revision,string SceneId,string ActorId,string Key,string Target,string Source,
    string Evidence,string? Interpretation)
{
    public const string ActionId = "reader:study";

    public static (StoryAction Action,Reading State) Record(BookEdition book,Reading state,WorldStudy study,bool french=false) =>
        RecordValidated(book,state,study,french,false);

    internal static (StoryAction Action,Reading State) Cite(BookEdition book,Reading state,WorldStudy study,
        string visible,bool french)
    {
        if (study.Source!="passage" || study.Interpretation!=null || study.Evidence.Length==0 ||
            !visible.Contains(study.Evidence,StringComparison.Ordinal))
            throw new InvalidOperationException("The selected passage does not support this observation.");
        return RecordValidated(book,state,study,french,true);
    }

    private static (StoryAction Action,Reading State) RecordValidated(BookEdition book,Reading state,WorldStudy study,
        bool french,bool cited)
    {
        var scene = book.FindScene(state.SceneId)?.At(state);
        if (scene == null || !cited && !ReaderIntentions.Available(scene,state) || study.ActorId != scene.ViewpointId ||
            study.SceneId != scene.Id || study.Revision > state.Revision+1 ||
            study.Interpretation != null && ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful)
            throw new InvalidOperationException("The study is unavailable to this viewpoint.");
        var text = study.Source switch
        {
            "edition" => $"Edition detail · {study.Evidence}",
            "observation" => $"Observed here · {study.Evidence}",
            _ => $"Passage · {study.Evidence}"
        };
        if (study.Interpretation != null) text += $"\n\nPossible interpretation · {study.Interpretation}";
        var action = new StoryAction
        {
            Id=ActionId, Label=french ? $"Examiner {study.Target}" : $"Study {study.Target}", Passage=text, IsReaderControl=true
        };
        var next = StoryEngine.ApplyResolved(book,state,action);
        return (action,study.Revision == next.Revision ? next with { Studies=[..state.Studies,study] } : next);
    }
}
