namespace Numa.Core;

internal sealed record ReviewedQuestion(string Text, string? Person, int Revision, bool Incoming,
    string Status, bool Open);

public static partial class SocialDynamics
{
    internal static IEnumerable<ReviewedQuestion> ReviewQuestions(BookEdition book, Scene scene, Reading state)
    {
        if (scene.Id != state.SceneId || !ReaderIntentions.Available(scene,state)) yield break;
        var viewer = scene.ViewpointId;
        var incoming = Inquiries(scene,state).Concat(state.SocialHistory.AsEnumerable().Reverse()
            .Where(s => s.SceneId != scene.Id && s.SubjectId == viewer && s.Inquiry != null &&
                s.Revision <= state.Revision && s.Minute <= state.Minute)
            .DistinctBy(s => (s.SceneId,s.ActorId,s.Key)));
        foreach (var question in incoming.Where(Open).Take(64))
        {
            if (question.Inquiry is not { } inquiry || CharacterReality.Masked(scene,state,question.ActorId)) continue;
            // The topic of an incoming question can be a private motive.
            // Quote only a line this viewpoint actually heard and remembers.
            var heard = state.CharacterMemories.FindLast(m => m.CharacterId == viewer && m.SubjectId == question.ActorId &&
                m.SceneId == question.SceneId && m.Revision == inquiry.Started && m.Kind == "heard-from" &&
                m.Item == inquiry.Question && ReadingConcepts.Remembered(state,m));
            if (heard == null || heard.Revision > state.Revision) continue;
            var person = ReadingReview.Person(book,scene,state,question.ActorId);
            var label = question.Response switch
            {
                "partial" => "My answer was incomplete",
                "deferred" => "I put off my answer",
                "evaded" => "I sidestepped the question",
                _ => "Waiting for my answer"
            };
            var text = $"{person ?? "Someone"} asked “{heard.Item}” · {label}";
            if (PassageSafety.Allows(book,scene,state,text))
                yield return new(text,person,heard.Revision,true,question.Response!,true);
        }
        foreach (var question in Asked(state,viewer).Take(128))
        {
            if (CharacterReality.Masked(scene,state,question.SubjectId)) continue;
            var status = question.Response switch
            {
                "pending" => "Still waiting", "partial" => "Partial answer", "deferred" => "Reply deferred",
                "evaded" => "Question sidestepped", "answered" => "Answered", "refused" => "Declined to answer",
                _ => null
            };
            if (status == null) continue;
            var person = ReadingReview.Person(book,scene,state,question.SubjectId);
            var form = question.Detail is "who" or "what" or "where" or "when" or "why" or "how" or "whether"
                ? $" ({question.Detail})" : "";
            var text = $"{person ?? "My question"} · {question.Key}{form} · {status}";
            if (PassageSafety.Allows(book,scene,state,text))
                yield return new(text,person,question.Revision,false,question.Response!,Open(question));
        }
    }
}
