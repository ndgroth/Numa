using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class SocialDynamics
{
    // A coordinator can join two questions, two subjects of a single
    // question or two ordinary actions. Split only before a question word.
    [GeneratedRegex(@"(?:^|(?:[.?!;,]\s*|\s+(?:and|et)\s+))(?:and\s+|et\s+)?(?<word>who|whose|what|when|where|why|which|how|qui|que|quoi|quand|où|pourquoi|quel|quelle|quels|quelles|comment|combien|(?:can|could|will|would|did|do|have|are)\s+you)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex QuestionStart();

    private static string FirstReply(string words)
    {
        if (!words.EndsWith('?') || QuestionStart().Match(words) is not { Success:true, Index:>0 } next)
            return words;
        return words[..next.Index].TrimEnd();
    }

    private static IEnumerable<string> Clauses(string words)
    {
        var markers = QuestionStart().Matches(words);
        if (!words.EndsWith('?') || markers.Count == 0)
        {
            yield return words;
            yield break;
        }
        for (int i=0; i<markers.Count && i<4; i++)
        {
            int from = markers[i].Groups["word"].Index;
            int to = i+1 < markers.Count ? markers[i+1].Index : words.Length;
            yield return words[from..to].Trim();
        }
    }

    private static bool RefersBack(string text)
    {
        var words = StoryEngine.NormalizeWords(text).Split(' ');
        return words.Length == 1 || words.Any(w => w is "it" or "that" or "this" or "then" or "ça" or "cela");
    }

    // A short follow-up stays with the actual interlocutor, even after
    // saving. Never inspect a listener's private memories to choose whom to ask.
    private static string? QuestionTarget(Scene scene, Reading state, string words)
    {
        if (!words.EndsWith('?') || QuestionStart().Match(words) is not { Success:true, Index:0 }) return null;
        if (StoryEngine.NormalizeWords(words).Split(' ').Contains("i")) return null;
        var previous = state.CharacterMemories.FindLast(m => m.CharacterId == scene.ViewpointId &&
            m.SceneId == scene.Id && m.Kind is "said-to" or "heard-from" && ReadingConcepts.Remembered(state,m));
        if (previous == null || !ReaderIntentions.CurrentEncounter(state,scene,previous.Revision) ||
            !CharacterDialogue.Partners(scene).Any(p => p.Id == previous.SubjectId) ||
            !CharacterReality.ActorPresent(scene,state,previous.SubjectId) ||
            CharacterReality.Masked(scene,state,previous.SubjectId)) return null;
        var context = RecentSubject(scene,state,previous.SubjectId);
        if (context == null || !RefersBack(Clauses(words).First())) return null;
        return previous.SubjectId;
    }

    private static SocialChange? RecentSubject(Scene scene,Reading state,string partner) =>
        state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.SceneId == scene.Id &&
            (s.ActorId == scene.ViewpointId && s.SubjectId == partner && s.Kind == "question" ||
             s.SubjectId == scene.ViewpointId && s.ActorId == partner && s.Inquiry != null &&
                s.Response is "answered" or "partial" or "demonstrated" or "misleading") &&
            ReaderIntentions.CurrentEncounter(state,scene,s.Revision));

    // The combined transcript keeps each original exchange key and therefore
    // its repeat policy. Only its rendered text and speech offsets are joined.
    private static SocialChange Combined(SocialChange first,SocialChange second)
    {
        int offset = first.Detail!.Length + 2;
        var lines = (first.Speech ?? []).Concat((second.Speech ?? [])
            .Select(s => s with { Start=s.Start + offset })).ToList();
        return second with { Detail=first.Detail + "\n\n" + second.Detail, Speech=lines.Count>0 ? lines : null };
    }
}
