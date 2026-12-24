namespace Numa.Core;

// All evidence in a study was already available to this viewpoint. The
// interpretation remains separate and can never satisfy a plot prerequisite.
public sealed record WorldStudy(int Revision,string SceneId,string ActorId,string Key,string Target,string Source,
    string Evidence,string? Interpretation)
{
    public const string ActionId = "reader:study";

    // Studies and comparisons cite the same sentence boundaries. Never
    // substitute a longer word just because it contains the requested text.
    internal static int FindPhrase(string passage, string target, StringComparison comparison)
    {
        static bool Part(char c) => char.IsLetterOrDigit(c) || c == '_' ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark;
        if (target.Length == 0) return -1;
        var at = 0;
        while ((at = passage.IndexOf(target,at,comparison)) >= 0)
        {
            int end = at + target.Length;
            if ((at == 0 || !Part(passage[at-1])) && (end == passage.Length || !Part(passage[end]))) return at;
            at++;
        }
        return -1;
    }

    internal static string? Excerpt(string passage, string target, bool exact = false)
    {
        int at = FindPhrase(passage,target,exact ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        int start = at, end = at + target.Length;
        while (start > 0 && at-start < (exact ? 80 : 180) && passage[start-1] is not ('\n' or '.' or '?' or '!')) start--;
        while (end < passage.Length && end-at < (exact ? 159 : 260) && passage[end] is not ('\n' or '.' or '?' or '!')) end++;
        if (end < passage.Length && passage[end] is '.' or '?' or '!') end++;
        if (char.IsLowSurrogate(passage[start])) start++;
        if (char.IsHighSurrogate(passage[end-1])) end--;
        return passage[start..end].Trim();
    }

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
