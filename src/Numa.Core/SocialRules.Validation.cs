namespace Numa.Core;

public static partial class SocialDynamics
{
    internal static bool ValidRequirement(string actor,SocialRequirement r) => r != null && r.SubjectId != actor &&
        r.Aspect is "trust" or "suspicion" or "loyalty" or "reputation" or "resentment" &&
        r.Minimum >= -10 && r.Maximum <= 10 && r.Minimum <= r.Maximum;

    // Studio validates the exact labels before binding. Publication repeats the
    // same invariants against the final actor, action and development IDs.
    public static string? Problem(SocialRules social,string viewpoint,IReadOnlySet<string> cast,
        IReadOnlySet<string> localActions,IReadOnlyList<DevelopmentTrack> tracks)
    {
        static bool Text(string? s,int size) => !string.IsNullOrWhiteSpace(s) && s.Length <= size &&
            s.Trim()==s && !s.Any(char.IsControl);
        bool Present(string? id) => id != null && (id == viewpoint || cast.Contains(id));
        bool Track(string actor,string key) =>
            tracks.Any(t=>(t.ActorId ?? viewpoint)==actor && t.Key==key);
        bool Requirement(string actor,SocialRequirement r) => ValidRequirement(actor,r) && Present(r.SubjectId);
        if (!social.IsValid || social.Profiles.Any(p=>p == null || !Present(p.ActorId) || !Text(p.Detail,240) ||
            !Track(p.ActorId,p.Track) || p.Communication is { IsValid:false } ||
            p.Capabilities != null && (!p.Capabilities.IsValid || p.ActorId != viewpoint)) ||
            social.Profiles.DistinctBy(p=>(p.ActorId,p.Track,p.Below)).Count() != social.Profiles.Count)
            return "A profile shift requires a local character, an established development track and valid changed abilities.";
        foreach (var actor in social.Profiles.GroupBy(p=>p.ActorId))
            if (actor.Where(p=>p.Capabilities!=null).DistinctBy(p=>p.Track).Count()>1 ||
                actor.Where(p=>p.Communication!=null).DistinctBy(p=>p.Track).Count()>1)
                return "One development track must determine each actor's communication or physical profile.";
        if (social.Requirements.Any(g=>g==null || !localActions.Contains(g.ActionId) || !Requirement(viewpoint,g.Requires)) ||
            social.Requirements.DistinctBy(g=>(g.ActionId,g.Requires.SubjectId,g.Requires.Aspect)).Count()!=social.Requirements.Count)
            return "A relationship gate requires a local action and a distinct attitude of the viewpoint character.";
        if (social.Experiences.Any(e=>e==null || !localActions.Contains(e.ActionId) || !cast.Contains(e.ObserverId) ||
            e.ObserverId==viewpoint || !Text(e.Association,240) ||
            new[]{ e.Trust,e.Suspicion,e.Loyalty,e.Reputation }.Any(change=>change is < -1 or > 1)) ||
            social.Experiences.DistinctBy(e=>(e.ActionId,e.ObserverId)).Count()!=social.Experiences.Count)
            return "A social experience needs a local action, another participant and a change of at most one per attitude.";
        var keys = new HashSet<string>();
        foreach (var rule in social.Conversations)
        {
            if (rule==null || !Text(rule.Key,80) || !keys.Add(rule.Key) || !Text(rule.Topic,80) ||
                rule.Priority is < 0 or > 100 || rule.Delay is < 0 or > 525600 ||
                rule.WhenNegotiating!=null && (!rule.WhenAddressed ||
                    rule.WhenNegotiating is not ("offered" or "countered" or "accepted" or "declined" or
                        "claimed" or "disputed" or "broken" or "contradicted" or "released" or "withdrawn")) ||
                (rule.Goal!=null ? 1 : 0)+(rule.WhenAddressed ? 1 : 0)+(rule.ActionId!=null ? 1 : 0)!=1 ||
                (rule.Goal!=null ? !Text(rule.Goal,240) : rule.Delay!=0) ||
                rule.ActionId != null && !localActions.Contains(rule.ActionId) ||
                rule.Beats is not { Count: >= 1 and <= 8 } || rule.Beats[0] is not { IfResponse:null } ||
                rule.Requires != null && !Requirement(rule.ActorId,rule.Requires) ||
                rule.Motive != null && !rule.Motive.Valid(rule.ActorId,Present) ||
                rule.AfterDevelopment is { } key && !Track(rule.ActorId,key) ||
                rule.Believes is { } belief && (belief.CharacterId!=rule.ActorId ||
                    !Text(belief.Topic,80) || !Text(belief.Text,600)))
                return "Each conversation needs one trigger and prerequisites known to its initiating actor.";
            if (rule.Answers != null && !AnswerOption.Valid(rule, social.Conversations, viewpoint))
                return "An inquiry needs an audible question, distinct replies and valid local follow-ups.";
            if (rule.Reply is { } reply && (!rule.WhenAddressed || rule.WhenNegotiating != null ||
                    !reply.IsValid() || rule.Beats[0].ToId != viewpoint) ||
                rule.Estimates is { } estimates && (estimates.Count is < 1 or > 4 ||
                    estimates.Any(e=>e == null || !e.IsValid(rule.ActorId,Present)) ||
                    estimates.DistinctBy(e=>(e.SubjectId,e.AboutId,e.Topic,e.Aspect)).Count() != estimates.Count))
                return "A reply needs a valid question policy and distinct estimates held by the responding actor.";
            foreach (var beat in rule.Beats)
            {
                if (beat==null || !Present(beat.SpeakerId) || beat.SpeakerId == viewpoint || !Present(beat.ToId) ||
                    beat.SpeakerId==beat.ToId || !Text(beat.Text,300) || !CommunicationProfile.ValidSignal(beat.Text) ||
                    beat.Form is not ("say" or "interrupt" or "overlap" or "indirect" or "silence" or "gesture" or
                        "strain" or "whisper" or "hesitate" or "shout") ||
                    beat.Language != null && !Text(beat.Language,60) ||
                    beat.Intent is not (null or "inform" or "deceive" or "persuade" or "manipulate" or "correct" or
                        "vouch" or "accuse" or "support" or "betray") ||
                    beat.Intent is "vouch" or "accuse" && beat.AboutId==null ||
                    beat.AboutId != null && (!Present(beat.AboutId) || beat.AboutId==beat.SpeakerId) ||
                    beat.Inference != null && (!beat.Inference.IsValid(beat.ToId,Present) ||
                        beat.Inference.SubjectId != beat.SpeakerId || !beat.Verbal) ||
                    beat.MisunderstoodAs != null && (!Text(beat.MisunderstoodAs,240) || beat.MisunderstoodAs==beat.Text) ||
                    beat.Association != null && !Text(beat.Association,240) ||
                    beat.IfResponse is not (null or "heard" or "accepted" or "refused" or "doubted" or "conflicted" or "mistaken" or "corrected") ||
                    beat.Resistance is < 0 or > 10 || !beat.Verbal && (beat.Intent!=null || beat.Language!=null ||
                        beat.MisunderstoodAs!=null || beat.Association!=null || beat.AboutId!=null || beat.Resistance!=0))
                    return "Each line needs a present speaker and listener. Keep gestures, silence and spoken claims distinct.";
            }
        }
        return null;
    }
}
