namespace Numa.Core;

internal static partial class SocialInteractions
{
    // A reply is a reaction to the words actually received by this one
    // person. It never schedules the requested act or supplies agreement.
    private sealed record ExchangePlan(ExchangeReceipt Receipt,string Words,string? Gesture,int TrustCost,
        ProfileReaction? Reaction);

    private static SocialChange? PriorExchange(BookEdition book,Scene scene,Reading state,string actor,
        bool pending=false)
    {
        int? recalled=SocialDynamics.Transcript(state) is {ReminderFor:{} source} call && call.ActorId==actor &&
            call.SubjectId==scene.ViewpointId && ExchangeReceipt.Received(state,call) ? source : null;
        HashSet<int>? closed=null;
        int candidates=0;
        foreach (var change in state.SocialHistory.TakeLast(4096).Reverse())
        {
            if (change.ActorId!=actor || change.SubjectId!=scene.ViewpointId ||
                recalled!=null && change.Revision!=recalled ||
                change.Exchange is not {} receipt ||
                pending && receipt.Intention==null && receipt.Stage is not ("withdraw" or "apology") ||
                book.FindScene(change.SceneId) is not {} origin ||
                origin.HistoryScope!=scene.HistoryScope || origin.Chapter>scene.Chapter) continue;
            if (++candidates>32) break;
            if (!receipt.Verified(book,state,change)) continue;
            if (state.ExperienceHistory.TakeLast(4096).Any(e=>e.Kind=="identity" &&
                e.ActorId==actor && e.SubjectId==scene.ViewpointId && e.State!="recognized" &&
                e.Revision>=change.Revision && e.Revision<=state.Revision)) return null;
            if (pending)
            {
                if (receipt.Stage is "withdraw" or "apology") (closed ??= []).Add(receipt.Opening);
                if (receipt.Intention==null || closed?.Contains(receipt.Opening)==true) continue;
            }
            return change;
        }
        return null;
    }

    private static ExchangePlan? Appraise(BookEdition book,Scene scene,Reading before,ScenePerson person,
        string words,bool reported,ExchangeRule? trial)
    {
        var meaning=SpeechAppraisal.Interpret(words,reported);
        var prior=PriorExchange(book,scene,before,person.Id);
        var previous=prior?.Exchange;
        var voice=scene.VoiceFor(person.Id);
        bool reminder=AnsweringReminder(before,prior);
        var local=prior!=null && prior.SceneId==scene.Id && prior.Revision<=before.Revision &&
            before.Revision-prior.Revision<16 && before.Turns.TakeLast(before.Revision-prior.Revision)
                .All(t=>t.FromSceneId==scene.Id && t.SceneId==scene.Id);
        IReadOnlyList<ExchangeRule> rules=trial==null ? scene.Exchanges ?? [] : [trial];
        var text=StoryEngine.NormalizeWords(reported ? CharacterDialogue.ReportedBody(words) : words);
        bool Applies(ExchangeRule r)=>r.TargetId==person.Id &&
            SceneContinuity.Passage(scene,before).Contains(r.Cue,StringComparison.Ordinal);
        int index=0;
        ExchangeRule? rule=null;
        if (meaning is {Stage:not "opening"})
        {
            if (!local && !reminder || previous==null || previous.Stage is "withdraw" or "apology") return null;
            if (local && previous.Rule>0 && previous.Rule<=rules.Count && Applies(rules[previous.Rule-1]))
            {
                rule=rules[previous.Rule-1];
                index=previous.Rule;
            }
            meaning=meaning with { Topic=previous.Topic };
        }
        else
        {
            foreach (var (i,candidate) in rules.Index())
            {
                if (!Applies(candidate)) continue;
                if (candidate.Expression!=null && StoryEngine.NormalizeWords(candidate.Expression)==text &&
                    meaning?.Topic!="intimacy" && meaning?.Act!="threat")
                {
                    meaning=new(candidate.Act,"expression","opening");
                    rule=candidate;
                    index=i+1;
                    break;
                }
                if (candidate.Act==meaning?.Act && candidate.Topic==meaning.Topic)
                {
                    rule=candidate;
                    index=i+1;
                }
            }
            if (meaning==null) return null;
            // Keep general inquiries on the existing evidence, conversation
            // and negotiation paths unless the edition has reviewed a reply.
            if (rule==null && meaning.Topic=="general" && !reported &&
                meaning.Act is "request" or "proposition") return null;
            if (previous!=null && previous.Topic==meaning.Topic && previous.Decision=="decline" &&
                (meaning.Topic=="intimacy" || local && previous.Rule==index &&
                    (index>0 || before.CharacterMemories.TakeLast(256).Any(m=>m.Revision==prior!.Revision &&
                        m.CharacterId==person.Id && m.Kind=="heard-from" && m.Item==words))))
                meaning=meaning with { Stage="insist" };
        }

        bool company=trial?.TrialCompany==true || rule?.Address?.CompanyCue!=null ||
            KnowledgeHistory.InCompany(scene,before,person.Id,scene.ViewpointId) ||
            (rule?.Address!=null || rule?.Appraisal!=null || voice!=null) && !ConfrontationAccess.IsPrivate(scene,before,person.Id);
        bool follow=meaning.Stage!="opening" && local && previous?.Rule==index;
        var subject=meaning.Topic is "general" or "expression" ? text : meaning.Topic;
        var profile=CharacterDeliberation.Profile(book,scene,before,person.Id,scene.ViewpointId,subject,words);
        var stance=Stance(scene,before,person.Id,scene.ViewpointId);
        bool wary=stance is Response.Guarded or Response.Withdraw ||
            profile is { ConflictingMotives:true } || profile?.Aim=="distance" ||
            profile!=null && profile.Pressure>=profile.PressureLimit;
        bool refused=meaning.Topic=="intimacy" || meaning.Act is "threat" or "insult" || meaning.Stage=="insist" ||
            ResponseIndex.Stopped(book,scene,before,person.Id,meaning.Topic);
        var knownLimit=rule?.Appraisal is {Capability:{} means} appraisal && appraisal.Claimed(words) &&
            means.Evaluate(book,scene,before,person.Id).KnownBlocked;
        var choice=Consider(meaning,voice,profile,CharacterDeliberation.Policy(scene,person.Id,scene.ViewpointId),
            stance,company,refused,knownLimit,prior);
        ProfileReaction? reaction = null;
        if (rule == null && voice == null && profile?.Aim is null or "support" && !follow && !refused &&
            meaning.Framing != "leverage" &&
            meaning is { Stage: "opening", Topic: "general", Act: "demand" } && choice.Decision == "clarify")
        {
            var original = choice;
            choice = ProfileTimeline.Reply(book, before, person.Id, scene.ViewpointId, true, out reaction, words) switch
            {
                SocialDecision.Decline => new("decline", "rebuke", false),
                SocialDecision.Invite => new("clarify", "help", false),
                SocialDecision.WeighRisk or SocialDecision.AskForEvidence or SocialDecision.Probe =>
                    new("challenge", "verify", false),
                _ => choice
            };
            if (original == choice) reaction = null;
        }
        var decision=refused || meaning.Framing=="leverage" ? "decline" :
            follow || reminder && meaning.Stage!="opening" ? previous!.Decision : rule?.Decision ?? choice.Decision;
        if (rule!=null && decision=="decline" && rule.Decision!="decline" && !follow) rule=null;
        bool french=StoryEnvironment.French(book);
        var line=rule==null ? Vocabulary(voice,meaning,choice.Tactic,decision,french) ??
            DefaultLine(french,meaning,decision,company,wary) :
            meaning.Stage switch
            {
                "insist"=>rule.Insist,"withdraw"=>rule.Withdraw,"apology"=>rule.Apology,"explain"=>rule.Explain,
                _ when company=>rule.PublicReply,
                _=>rule.Reply
            };
        string? gesture=meaning.Stage=="opening" ? rule?.Gesture : null;
        if (rule==null && voice!=null && decision=="decline" && meaning.Stage=="opening" &&
            !before.SocialHistory.TakeLast(24).Any(c=>c.ActorId==person.Id &&
                c.Detail?.StartsWith(voice.Gesture,StringComparison.Ordinal)==true)) gesture=voice.Gesture;
        var mood=trial?.TrialMood ?? rule?.Appraisal?.Mood(before,person.Id);
        if (rule?.Appraisal is {} judgment && meaning.Stage=="opening")
            (line,gesture)=judgment.Choose(book,scene,before,rule,words,mood,company);
        if (meaning.Stage=="opening" && !company && rule?.Address is {PrivateReply:{} privateLine} address &&
            address.SharedInPrivate(scene,before,person.Id) && !DiscreetAddress.Restricted(scene,before,person.Id) &&
            mood==null && line==rule.Reply)
            line=privateLine;
        bool sensitive=meaning.Topic=="intimacy" && meaning.Act=="demand" || meaning.Act is "threat" or "insult" ||
            meaning.Framing=="leverage" || voice!=null && meaning.Act=="demand" && decision=="decline";
        int cost=meaning.Stage=="insist" ? (previous?.Stage=="insist" ? 0 : 1) :
            meaning.Stage!="opening" ? 0 : rule?.TrustCost ?? (sensitive ? 1 : 0);
        // A serious boundary can matter in an older book without any
        // scripted reply. Do not assign a physical plan or repeat a secret.
        string? intention=null;
        if (rule?.FollowThrough==null && trial==null)
        {
            if (follow && meaning.Stage=="explain") intention=previous?.Intention;
            else if (choice.Revisit) intention="revisit";
            else if (voice==null && rule==null && decision=="decline" && stance!=Response.Withdraw &&
                profile?.Aim!="distance" && meaning.Stage is "opening" or "insist" &&
                (meaning.Act=="threat" || meaning.Framing=="leverage" ||
                    meaning.Topic=="intimacy" && (meaning.Act=="demand" || meaning.Stage=="insist")))
                intention="reassert";
        }
        var receipt=new ExchangeReceipt(meaning.Act,meaning.Topic,decision,meaning.Stage,rule==null ? 0 : index,
            follow ? previous!.Opening : before.Revision+1, follow ? prior!.Revision : null)
        {
            Tactic=rule==null ? choice.Tactic : null,
            Intention=intention
        };
        return new(receipt,line,gesture,cost,reaction);
    }

    private static string DefaultLine(bool french,SpeechAppraisal act,string decision,bool company,bool wary)
    {
        string Line(string en,string fr)=>french ? fr : en;
        if (act.Stage=="insist") return Line("I said no. Drop it.","J’ai dit non. Ça suffit.");
        if (act.Stage=="apology") return decision=="decline" ?
            Line("I heard you. My answer is still no.","J’ai entendu. Ma réponse reste non.") :
            Line("I heard you.","J’ai entendu.");
        if (act.Stage=="withdraw") return Line("Then leave it there.","Alors restons-en là.");
        if (act.Stage=="explain") return decision=="decline" ?
            Line("I understood you. I said no.","J’ai compris. J’ai dit non.") :
            Line("Go on. What did you mean?","Continuez. Que vouliez-vous dire ?");
        if (decision=="decline")
        {
            if (act.Act=="threat") return Line("Don’t threaten me.","Ne me menacez pas.");
            if (act.Act=="insult") return Line("That’s enough.","Ça suffit.");
            if (act.Topic=="intimacy" && act.Act=="demand")
                return company ? Line("No. That’s enough.","Non. Ça suffit.") :
                    wary ? Line("No. Leave me alone.","Non. Laissez-moi tranquille.") :
                    Line("No. Don’t give me orders.","Non. Ne me donnez pas d’ordres.");
            return Line("No.","Non.");
        }
        return decision switch
        {
            "acknowledge"=>Line("I need a moment to think about that.","Il me faut un moment pour y réfléchir."),
            "defer"=>Line("I haven’t agreed to anything.","Je n’ai rien accepté."),
            "challenge"=>Line("Is that supposed to persuade me?","C’est censé me convaincre ?"),
            _=>Line("Why are you asking me to do that?","Pourquoi me demandez-vous ça ?")
        };
    }

    internal static Reading? RespondToAddress(BookEdition book,Scene scene,Reading before,Reading next,
        ScenePerson partner,string words,ExchangeRule? trial=null)
    {
        if (scene.Ending || scene.ReplyReturn!=null || scene.Interventions.Count!=0 ||
            before.Branch!=null || ReadingWorld.Position(before)>=0 || next.SceneId!=scene.Id ||
            next.Turns[^1].Participation!=null || CharacterReality.Interrupted(next) ||
            SocialDynamics.Transcript(next)!=null || !CharacterDialogue.CanReply(scene,next,partner.Id,out _) ||
            !next.CharacterMemories.TakeLast(128).Any(m=>m.Revision==next.Revision &&
                m.CharacterId==partner.Id && m.SubjectId==scene.ViewpointId && m.Kind=="heard-from" && m.Item==words))
            return null;
        if (!Recognized(scene,before,partner)) return null;
        var plan=Appraise(book,scene,before,partner,words,next.Turns[^1].ReportedSpeech,trial);
        if (plan==null) return null;
        var gesture=plan.Gesture is {} sign && Attention.Sees(scene,partner.Id,scene.ViewpointId) &&
            PassageSafety.AllowsSupplement(book,scene,before,sign) ? sign : null;
        if (!PassageSafety.AllowsSupplement(book,scene,next,plan.Words))
        {
            var fallback=StoryEnvironment.French(book) ? "Non." : "No.";
            if (!PassageSafety.AllowsSupplement(book,scene,next,fallback)) return Silence(book,scene,next,partner,deliberate:true);
            plan=plan with { Words=fallback,Reaction=null,Receipt=plan.Receipt with {Decision="decline",Rule=0,Intention=null} };
            gesture=null;
        }
        if (trial==null && plan.Receipt.Rule>0 && scene.Exchanges?[plan.Receipt.Rule-1].FollowThrough is {} follow &&
            (scene.Exchanges[plan.Receipt.Rule-1].Appraisal is not {RequireAngerForPursuit:true} mood ||
                mood.Mood(before,partner.Id)=="angry") &&
            follow.Trigger==plan.Receipt.Stage && !before.SocialHistory.TakeLast(4096).Any(c=>
                c.SceneId==scene.Id && c.ActorId==partner.Id && c.Exchange is {Pursuit:not null} prior &&
                prior.Rule==plan.Receipt.Rule))
        {
            bool attempt=follow.CanStart(book,scene,next,partner.Id);
            plan=plan with {Receipt=plan.Receipt with {Pursuit=attempt ? "attempt" : "pending"}};
            if (attempt) gesture=follow.Attempt;
        }
        var delivered=Record(book,scene,next,partner,plan.Words,plan.Receipt.Decision,deliberate:true,reaction:plan.Reaction);
        if (ReferenceEquals(delivered,next)) return Silence(book,scene,next,partner,deliberate:true);
        var transcript=delivered.SocialHistory[^1];
        var attitude=SocialDynamics.Attitude(before,partner.Id,scene.ViewpointId);
        var prefix=gesture==null ? "" : gesture+"\n\n";
        delivered.SocialHistory[^1]=transcript with
        {
            Exchange=plan.Receipt,Detail=prefix+transcript.Detail,
            Speech=transcript.Speech?.Select(s=>s with {Start=s.Start+prefix.Length}).ToList(),
            Attitude=plan.TrustCost==0 ? null : SocialDynamics.Adjust(attitude,trust:-plan.TrustCost,
                suspicion:1,resentment:1)
        };
        return delivered;
    }

    internal static IReadOnlyList<string> ExchangeLines(BookEdition book,Scene scene,Reading state,ScenePerson partner)
    {
        if (SocialDynamics.Transcript(state) is not {Exchange:{Stage:"opening",Rule:>0} receipt,Speech:[var span],
                Detail:{} text} transcript || transcript.ActorId!=partner.Id ||
            !receipt.Verified(book,state,transcript) || scene.Exchanges is not {} rules || rules.Count<receipt.Rule ||
            rules[receipt.Rule-1] is not {AllowWording:true} rule || rule.TargetId!=partner.Id ||
            rule.Decision!=receipt.Decision || rule.Appraisal!=null || rule.Address!=null || receipt.Pursuit!=null ||
            text.Substring(span.Start,span.Length)!=$"“{rule.Reply}”" ||
            KnowledgeHistory.InCompany(scene,state,partner.Id,scene.ViewpointId) ||
            DiscreetAddress.Restricted(scene,state,partner.Id) ||
            !PassageSafety.AllowsSupplement(book,scene,state,rule.Second)) return [];
        return [rule.Reply,rule.Second];
    }

    // Only the approved audible variant may change. Rebuild the listener and
    // overhearer receipts from the same original turn, without replaying it.
    internal static Reading SelectExchangeLine(BookEdition book,Scene scene,Reading state,ScenePerson partner,string? line)
    {
        if (line==null || ExchangeLines(book,scene,state,partner) is not [_,var alternative] ||
            line!=alternative || SocialDynamics.Transcript(state) is not {Detail:{} text,Speech:[var span]} transcript ||
            state.SocialHistory[^1]!=transcript) return state;
        var index=state.CharacterMemories.FindLastIndex(m=>m.Revision==state.Revision &&
            m.CharacterId==partner.Id && m.SubjectId==scene.ViewpointId && m.Kind=="said-to");
        if (index<0 || text.Substring(span.Start,span.Length)!=$"“{state.CharacterMemories[index].Item}”") return state;
        var memories=state.CharacterMemories.GetRange(0,index);
        CharacterDialogue.Remember(scene,partner,state.Revision,memories,line,state.CharacterMemories[index].Language,
            signal:false,answer:true,state);
        var changed=transcript with { Detail=text[..span.Start]+$"“{line}”", Speech=[span with {Length=line.Length+2}] };
        return state with {CharacterMemories=memories,SocialHistory=[..state.SocialHistory.SkipLast(1),changed]};
    }

    private static void OfferExchangeFollowUps(BookEdition book,Scene scene,Reading state,List<StoryAction> pool)
    {
        if (state.SocialHistory.Count==0 || scene.Interventions.Count!=0 ||
            SocialDynamics.Transcript(state) is not {} change) return;
        var source=change.ReminderFor!=null ? PriorExchange(book,scene,state,change.ActorId) : change;
        if (source?.Exchange is not {} receipt ||
            change.ReminderFor!=null && !AnsweringReminder(state,source) ||
            receipt.Stage is "withdraw" or "apology" || !receipt.Verified(book,state,source) ||
            scene.People.Find(p=>p.Id==change.ActorId) is not {} partner || !Identified(scene,state,partner) ||
            !Attention.SoundReaches(scene,state,scene.ViewpointId,partner.Id) ||
            !Attention.SoundReaches(scene,state,partner.Id,scene.ViewpointId) ||
            CharacterDialogue.Modes(scene,partner.Id).FirstOrDefault(m=>!m.Signal && m.SpokenReply) is not {} mode)
            return;
        bool fr=StoryEnvironment.French(book);
        void Add(string kind,string label,string words)
        {
            var action=new StoryAction
            {
                Id="continue-exchange."+kind,Label=label,Passage=$"“{words}”",
                FollowUp=FollowUpKind.Dialogue,Speech=[new(0,words.Length+2,scene.ViewpointId)],
                Interaction=new(partner.Id,words,mode,false){ExchangeFollowUp=true}
            };
            if (pool.All(a=>a.Id!=action.Id && a.Label!=label) && PassageSafety.Allows(book,scene,state,words))
                ConsequenceActions.TryOffer(book,scene,state,pool,action);
        }
        Add("withdraw",fr ? "Retirer ma demande" : "Take it back",fr ? "Je retire ma demande." : "I take it back.");
        Add("apology",fr ? $"Présenter mes excuses à {partner.Name}" : $"Apologise to {partner.Name}",
            fr ? "Je vous présente mes excuses." : "I'm sorry.");
        if (receipt.Stage=="opening")
            Add("explain",fr ? "Expliquer ce que je voulais dire" : "Explain what I meant",
                fr ? "Laissez-moi expliquer." : "Let me explain.");
    }
}
