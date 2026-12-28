using Numa.Core;

namespace Numa.BookStudio;

// Pin the source and all affected encounters. Moving a listener or changing
// cited evidence requires fresh review, even if the opening is unchanged.
public sealed record ReviewedVoice(int Order,ConversationVoice Voice,string Fingerprint)
{
    public static ReviewedVoice Bind(StudioDraft draft,int order,ConversationVoice voice)
    {
        var route=draft.Scenes.Where(s=>s.Viewpoint==voice.ViewpointId).OrderBy(s=>s.Order).ToArray();
        int at=Array.FindIndex(route,s=>s.Order==order);
        if (at<0 || route[at].Chapter!=voice.FirstChapter || route[at].Viewpoint==FullBookCompiler.BaselineId ||
            voice.LastChapter<voice.FirstChapter || voice.LastChapter>route.Max(s=>s.Chapter) ||
            !Contact(route[at]) || route[at].Evidence.Count==0 ||
            !route[at].Passage.Contains(voice.Cue,StringComparison.Ordinal))
            throw new InvalidDataException("Review the original passage, period and cited speaker.");
        bool Contact(AdaptedScene s)=>s.Present.Contains(voice.ActorId) &&
            s.Participants.Any(p=>p.PersonId==voice.ActorId && p.CanConverse && p.Evidence.Count>0);
        var visits=route.Where(s=>s.Chapter>=voice.FirstChapter && s.Chapter<=voice.LastChapter &&
            s.Participants.Any(p=>p.PersonId==voice.ActorId && p.CanConverse)).ToList();
        if (visits.Any(s=>!Contact(s) || s.Evidence.Count==0) || visits[0].Order!=order)
            throw new InvalidDataException("Start with the first cited encounter in the period and review each speaking role.");
        var bound=voice with {SourceScene=EditionCompiler.RouteSceneId(voice.ViewpointId,at)};
        return new(order,bound,ManuscriptCast.Hash(new {bound,Visits=visits.Select(s=>
            new {s.Order,s.Chapter,s.Passage,s.Evidence,s.Participants,s.Present,s.World}).ToArray()}));
    }

    internal static IReadOnlyList<ConversationVoice>? Compile(StudioDraft draft)
    {
        if (draft.ConversationVoices is not {} entries) return null;
        if (entries.Count is <1 or >512 || entries.Any(e=>e?.Voice==null || e.Voice.Cue==null ||
            e!=Bind(draft,e.Order,e.Voice)))
            throw new InvalidDataException("Review the changed conversation period before compiling.");
        return entries.Select(e=>e.Voice).ToArray();
    }
}
