namespace Numa.Core;

internal static partial class SocialInteractions
{
    // Framing is evidence, not a diagnosis. The listener weighs a demand
    // against their own priorities, prior refusals, obligations and current
    // audience. Only the resulting conduct is stored in the reading.
    private sealed record AnswerChoice(string Decision,string Tactic,bool Revisit);

    private static AnswerChoice Consider(SpeechAppraisal heard,ConversationVoice? voice,
        CharacterPsychology? mind,ResponsePolicy? policy,Response stance,bool company,bool refused,
        bool blockedToListener,SocialChange? prior)
    {
        var aim=voice?.Aim ?? mind?.Aim ?? policy?.Aim;
        bool wary=stance is Response.Guarded or Response.Withdraw || aim=="distance" ||
            mind is {Outlook:SocialDecision.Decline} or {Influence:SocialDecision.Decline};
        bool invested=mind is {OwesDuty:true} or {OwedDuty:true} or {EmotionallySignificant:true} ||
            stance==Response.Open || aim=="support";
        bool pressure=mind!=null && mind.Pressure>=mind.PressureLimit ||
            prior?.Exchange is {Decision:"decline",Stage:"insist"};
        bool conflicted=mind is {ConflictingMotives:true} || invested && wary;
        bool danger=heard.Act=="threat" || heard.Framing=="leverage";
        bool confront=danger || heard.Act=="insult" || heard.Stage=="insist" || pressure;
        bool order=heard.Act=="demand";
        bool review=voice!=null && stance!=Response.Withdraw && aim!="distance" &&
            (order || confront) && heard.Stage is "opening" or "insist";
        if (refused || danger || wary || pressure || voice!=null && order && !invested)
        {
            if (confront) return new("decline","warn",review);
            // Familiarity or a known empty boast may invite deflection.
            // Neither diminishes the significance of an actual threat.
            if (!wary && !company && !conflicted && (blockedToListener || aim=="probe" ||
                heard.Framing is "dare" or "boast" || invested)) return new("decline","deflect",review);
            return new("decline","rebuke",review);
        }
        if (heard.Framing=="imagined") return new("acknowledge","listen",false);
        if (company && aim=="protect" || mind is {Outlook:SocialDecision.Defer} or {Influence:SocialDecision.Defer})
            return new("defer","discretion",review);
        if (conflicted || aim=="verify" || heard.Framing=="boast" || mind?.Approach() is SocialDecision.AskForEvidence)
            return new("challenge","verify",false);
        return heard.Act switch
        {
            "confession"=>new("acknowledge","listen",false),
            "bargain"=>new("defer","consider",false),
            "provocation"=>new("challenge","challenge",false),
            _=>new("clarify",invested ? "help" : "question",false)
        };
    }

    private static string? Vocabulary(ConversationVoice? style,SpeechAppraisal heard,string tactic,
        string decision,bool french)
    {
        string Line(string en,string fr)=>french ? fr : en;
        if (heard.Stage=="apology" && decision=="decline") return style?.Repair;
        if (heard.Stage=="insist") return style?.Warning;
        if (heard.Stage=="explain" && heard.Framing=="disclaimer" && decision=="decline")
            return Line("That doesn’t change what you said. My answer is no.","Ça ne change pas tes paroles. Ma réponse reste non.");
        if (heard.Stage!="opening") return null;
        if (decision=="decline" && style!=null)
            return tactic switch {"deflect"=>style.Deflect,"warn"=>style.Warning,_=>style.Rebuke};
        if (tactic=="verify") return Line("What makes you so sure?","Pourquoi cette certitude ?");
        if (tactic=="help") return Line("What do you need from me, exactly?","Qu’attendez-vous de moi, exactement ?");
        if (tactic=="discretion") return Line("We can talk about that in private.","Parlons-en en privé.");
        if (heard.Framing=="imagined" && decision=="acknowledge")
            return Line("I understand. You’re telling me what you imagine.","Je comprends. Tu me dis ce que tu imagines.");
        if (heard.Framing=="leverage") return Line("No. I don’t have to prove anything to you.","Non. Je n’ai rien à te prouver.");
        return null;
    }

    private static bool AnsweringReminder(Reading state,SocialChange? prior)=>
        prior!=null && SocialDynamics.Transcript(state) is {ReminderFor:{} source} call && source==prior.Revision &&
        call.ActorId==prior.ActorId && call.SubjectId==prior.SubjectId && ExchangeReceipt.Received(state,call);

    // Reconsider a previously expressed concern on a later visit. The next
    // opportunity need not be named by the author. A more urgent authored
    // exchange, lack of privacy or a broken channel can postpone it.
    internal static Reading RecallWhenPossible(BookEdition book,Scene scene,Reading state)
    {
        if (scene is {Ending:true} or {ReplyReturn:not null} || scene.Interventions.Count!=0 ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            state.Turns.LastOrDefault() is not {Participation:null} last || last.SceneId!=scene.Id ||
            state.Revision!=state.Turns.Count || SocialDynamics.Transcript(state)!=null ||
            !ReaderIntentions.Available(scene,state) || CharacterReality.Interrupted(state) ||
            ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free) return state;

        if (!state.SocialHistory.TakeLast(4096).Any(c=>c.SubjectId==scene.ViewpointId && c.Exchange?.Intention!=null))
            return state;
        var options=new List<(string Line,SocialChange Start)>();
        foreach (var actor in scene.People.Where(p=>p.CanConverse).Take(16))
        {
            var id=actor.Id;
            if (book.AuthorPolicy!=null && !AuthorialIntegrity.CanInitiate(book,scene,id)) continue;
            var voice=scene.VoiceFor(id);
            var aim=voice?.Aim ?? CharacterDeliberation.Policy(scene,id,scene.ViewpointId)?.Aim;
            if (PriorExchange(book,scene,state,id,pending:true) is not { Exchange:{Intention:not null,Pursuit:null} receipt } prior ||
                (voice==null ? receipt.Intention!="reassert" || receipt.Rule!=0 || receipt.Decision!="decline" :
                    receipt.Intention!="revisit") ||
                prior.Revision>=state.Revision || prior.SceneId==scene.Id ||
                book.FindScene(prior.SceneId) is not {} origin || origin.Chapter<voice?.FirstChapter ||
                origin.Chapter>scene.Chapter || origin.ViewpointId!=scene.ViewpointId ||
                voice?.RetentionMinutes is int horizon && state.Minute-prior.Minute>=horizon ||
                state.SocialHistory.TakeLast(4096).Any(c=>c.ReminderFor==prior.Revision && c.ActorId==id &&
                    c.SubjectId==scene.ViewpointId && c.Revision>prior.Revision && ExchangeReceipt.Received(state,c)) ||
                aim=="distance" || Stance(scene,state,id,scene.ViewpointId)==Response.Withdraw ||
                !ConfrontationAccess.Free(book,state,id) ||
                !ConfrontationAccess.CanSummon(book,scene,state,id,voice?.PrivateReminder==true || aim=="protect")) continue;
            var line=voice?.Recall ?? (StoryEnvironment.French(book) ? "Je n’ai pas oublié tes paroles. Ma réponse reste non."
                : "I remember what you said. My answer is still no.");
            if (scene.Exchanges?.Any(r=>r.TargetId==id && r.Address?.Permits(line)==false)!=true)
                options.Add((line,prior));
        }
        foreach (var (line,start) in options.OrderByDescending(c=>c.Start.Exchange?.Tactic=="warn")
            .ThenByDescending(c=>c.Start.Revision))
        {
            if (InitiateLine(book,scene,state,start.ActorId,line,start.Revision,false) is {} result)
                return result;
        }
        return state;
    }

    // This actor speaks first. A reply instead requires a received utterance
    // in the current turn. Keep the same attribution and observer checks.
    internal static Reading? InitiateLine(BookEdition book,Scene scene,Reading state,string actor,
        string line,int cause,bool summons,ProfileReaction? initiative=null)
    {
        if (SocialDynamics.Transcript(state)!=null ||
            !CharacterDialogue.TryLanguage(scene,actor,scene.ViewpointId,out var language) ||
            !PassageSafety.AllowsSupplement(book,scene,state,line)) return null;
        var person=scene.People.Single(p=>p.Id==actor);
        var text=$"“{line}”";
        var memories=state.CharacterMemories.ToList();
        CharacterDialogue.Remember(scene,person,state.Revision,memories,line,language,false,true,state);
        var kind=initiative != null ? "initiative" : summons ? "summons" : "reminder";
        var call=new SocialChange(state.Revision,scene.Id,kind,actor,scene.ViewpointId,"exchange")
        {
            Minute=state.Minute,Detail=text,Speech=[new(0,text.Length,actor)],Response=kind,
            DeliberateReply=true,SummonsFor=summons ? cause : null,ReminderFor=summons || initiative != null ? null : cause,
            ProfileReaction=initiative
        };
        return state with {SocialHistory=[..state.SocialHistory,call],CharacterMemories=memories};
    }
}
