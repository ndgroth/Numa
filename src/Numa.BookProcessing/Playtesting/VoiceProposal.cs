using Numa.Core;

namespace Numa.BookStudio;

internal sealed record VoiceProposal(string ActorId,string ViewpointId,int FirstChapter,int LastChapter,
    string SourceScene,string Cue,string Aim,string Rebuke,string Deflect,string Warning,string Gesture,
    string Recall,string Repair,string PublicName,IReadOnlyList<string> Withheld,string Request)
{
    public string? ListenerName { get; init; }
    public IReadOnlyList<string> ListenerWithheld { get; init; }=[];
    internal ConversationVoice Bind()=>new(ActorId,ViewpointId,FirstChapter,LastChapter,SourceScene,Cue,Aim,
        Rebuke,Deflect,Warning,Gesture,Recall,Repair,PublicName,Withheld)
        {ListenerName=ListenerName,ListenerWithheld=ListenerWithheld};

    internal bool Valid(BookEdition book)=>StudioSource.Short(Request,600) && CharacterDialogue.IsCommandReport(Request) &&
        Bind().Valid(book);
}

internal sealed record VoiceTrial(string Listener,string Response,string Tactic,string Pressed,string Repaired,
    IReadOnlyList<VoiceReturn> Later,int Contacts);
internal sealed record VoiceReturn(int Chapter,string? Reminder,string? Answer,bool QuietAfterRepair,bool QuietWhenSkipped);

internal sealed partial class AgencyPlaytest
{
    internal VoiceTrial? CompareVoice(VoiceProposal sample,CancellationToken token,string? request=null)
    {
        token.ThrowIfCancellationRequested();
        if (!sample.Valid(book)) return null;
        var voice=sample.Bind();
        var source=book.FindScene(sample.SourceScene)!;
        var words=request ?? sample.Request;
        bool reported=CharacterDialogue.IsCommandReport(words);
        foreach (var before in Visits(source,token).Take(4))
        {
            token.ThrowIfCancellationRequested();
            if (voice.Rehearse(book,EditionPlaytest.Restore(before),words,reported) is not {} delivered ||
                SocialDynamics.Transcript(delivered) is not {Exchange:{Stage:"opening"} first,Detail:{} line}) continue;
            var spoken=EditionPlaytest.Restore(delivered);
            if (voice.Rehearse(book,spoken,"I insist.",false) is not {} pressure ||
                SocialDynamics.Transcript(pressure) is not {Exchange.Stage:"insist",Detail:{} insist} ||
                voice.Rehearse(book,spoken,"I'm sorry.",false) is not {} repair ||
                SocialDynamics.Transcript(repair) is not {Exchange.Stage:"apology",Detail:{} apology}) continue;
            var returns=new List<VoiceReturn>();
            var candidates=book.Scenes.Where(s=>s.Chapter>source.Chapter && s.Chapter<=voice.LastChapter &&
                SameRoute(source,s) && !s.Ending && s.ReplyReturn==null && s.People.Any(p=>p.Id==voice.ActorId && p.CanConverse))
                .OrderBy(s=>s.Chapter).Take(8).ToList();
            var original=spoken;
            var resolved=EditionPlaytest.Restore(repair);
            var control=before;
            foreach (var target in candidates)
            {
                token.ThrowIfCancellationRequested();
                Reading? Reach(Reading state)=>ApproachExpectation(state,target,before.Revision,token) is {} arrival &&
                    voice.RehearseArrival(book,EditionPlaytest.Restore(arrival)) is {} visit ? EditionPlaytest.Restore(visit) : null;
                var open=Reach(original);
                var apologised=Reach(resolved);
                var skipped=Reach(control);
                if (open==null || apologised==null || skipped==null) continue;
                string? reminder=null,answer=null;
                if (SocialDynamics.Transcript(open) is {ReminderFor:{} turn,Detail:{} wordsHeard} && turn==spoken.Revision)
                {
                    reminder=wordsHeard;
                    if (voice.Rehearse(book,open,"I'm sorry.",false) is {} response &&
                        SocialDynamics.Transcript(EditionPlaytest.Restore(response)) is {Exchange.Stage:"apology",Detail:{} reply})
                        answer=reply;
                }
                returns.Add(new(target.Chapter,reminder,answer,SocialDynamics.Transcript(apologised)?.ReminderFor==null,
                    SocialDynamics.Transcript(skipped)?.ReminderFor==null));
                original=open;
                resolved=apologised;
                control=skipped;
            }
            return new(voice.ListenerName ?? source.People.Single(p=>p.Id==voice.ActorId).Name,
                line,first.Tactic ?? first.Decision,insist,apology,returns,candidates.Count+1);
        }
        return null;
    }
}
