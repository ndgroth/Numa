namespace Numa.Core;

public sealed record ConversationState(int Since,int Latest,int Exchanges,string Stage,string Channel,
    string Resistance,bool CanContinue);

internal static partial class SocialInteractions
{
    // Keep the speaker and listener tied to their actual deliveries. A
    // reaction in a different relationship, or hearing only fragments,
    // cannot open a continuation. A silence supplies no words to repeat.
    private static string? Channel(Reading state,SocialChange row)
    {
        if (row.Revision<=0 || row.Revision>state.Revision || row.Minute>state.Minute ||
            state.Turns[row.Revision-1] is not {} turn || turn.Revision!=row.Revision ||
            turn.SceneId!=row.SceneId || turn.Minute!=row.Minute || turn.Participation!=null) return null;
        if (row.Speech!=null) return ExchangeReceipt.Received(state,row) ? "speech" : null;
        if (row.Response is "silent" or "reviewed-silence")
            return state.CharacterMemories.TakeLast(256).Any(m=>m.Revision==row.Revision && m.SceneId==row.SceneId &&
                m.Kind=="heard-from" && m.CharacterId==row.ActorId && m.SubjectId==row.SubjectId &&
                !m.Confidential && !m.ReportedSpeech && !Attention.Partial(m) &&
                ExchangeReceipt.DirectDelivery(state.CharacterMemories,row.Revision,row.SceneId,row.Minute,
                    row.SubjectId,row.ActorId,m.Item)) ? "silence" : null;
        if (row.Response is not ("signal" or "reviewed-signal")) return null;
        var sender=state.CharacterMemories.TakeLast(256).FirstOrDefault(m=>m.Revision==row.Revision &&
            m.SceneId==row.SceneId && m.Kind=="sent-signal" && m.CharacterId==row.ActorId &&
            m.SubjectId==row.SubjectId && !m.Confidential);
        return sender!=null && state.CharacterMemories.TakeLast(256).Any(m=>m.Revision==row.Revision &&
            m.SceneId==row.SceneId && m.Kind=="observed-signal" && m.CharacterId==row.SubjectId &&
            m.SubjectId==row.ActorId && m.Item==sender.Item && !m.Confidential) ? "signal" : null;
    }

    internal static ConversationState? Conversation(BookEdition book,Scene scene,Reading state,string partner)
    {
        if (state.Revision<1 || state.Revision!=state.Turns.Count || state.SceneId!=scene.Id ||
            state.BookId!=book.Id || state.Edition!=book.Edition || state.Branch!=null ||
            scene.People.Find(p=>p.Id==partner) is not {} person || !Identified(scene,state,person) ||
            !AuthorialIntegrity.CanConverse(book,scene,partner) || DiscreetAddress.Restricted(scene,state,partner)) return null;
        var identity=book.ProfileIdentities.At(partner,scene.ViewpointId,scene.Chapter);
        var after=state.ExperienceHistory.TakeLast(4096).LastOrDefault(e=>e.Kind=="identity" &&
            e.State!="recognized" && e.Minute<=state.Minute && e.Revision<=state.Revision &&
            (e.ActorId==partner && e.SubjectId==scene.ViewpointId ||
             e.ActorId==scene.ViewpointId && e.SubjectId==partner))?.Revision ?? -1;
        var entries=state.SocialHistory.TakeLast(128).Reverse().Where(row=>row.Kind=="exchange" &&
            row.Revision>after && row.ActorId==partner && row.SubjectId==scene.ViewpointId &&
            book.FindScene(row.SceneId) is {} source && source.ViewpointId==scene.ViewpointId &&
            source.HistoryScope==scene.HistoryScope && source.Chapter<=scene.Chapter &&
            book.ProfileIdentities.At(partner,scene.ViewpointId,source.Chapter)==identity &&
            AuthorialIntegrity.CanConverse(book,source,partner)).Take(12)
            .Select(row=>(row,channel:Channel(state,row))).Where(x=>x.channel!=null).ToArray();
        if (entries.Length==0) return null;
        var (latest,channel)=entries[0];
        var stage=latest.Exchange?.Stage switch
        {
            "withdraw"=>"withdrawn","apology"=>"apology","insist"=>"renewed pressure","explain"=>"explanation",
            _=>latest.Response switch
            {
                "decline" or "refused"=>"refused","defer" or "deferred"=>"deferred","clarifying" or "Ask"=>"clarifying",
                "inviting" or "Open"=>"invitation","signal" or "reviewed-signal"=>"signal",
                "silent" or "reviewed-silence"=>"silence",_=>"response"
            }
        };
        bool continuing=stage is "clarifying" or "invitation" && latest.Exchange==null &&
            latest.Revision==state.Revision && latest.SceneId==scene.Id &&
            SocialDynamics.Transcript(state)==latest && Continuation(book,scene,state,person,stage)!=null;
        return new(entries[^1].row.Revision,latest.Revision,entries.Length,stage,channel!,
            stage switch { "refused" or "renewed pressure"=>"firm", "deferred" or "silence"=>"reserved",
                "clarifying"=>"seeking detail",_=>"undetermined" },continuing);
    }

    private static StoryAction? Continuation(BookEdition book,Scene scene,Reading state,ScenePerson person,string stage)
    {
        if (book.FormatVersion<BookEdition.DeliberationFormat || scene.Ending || scene.Interventions.Count!=0 ||
            scene.ReplyReturn!=null || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free || CharacterReality.Interrupted(state) ||
            CharacterDeliberation.Withdrawn(book,state,person.Id,scene.ViewpointId) ||
            !Attention.SoundReaches(scene,state,scene.ViewpointId,person.Id) ||
            !Attention.SoundReaches(scene,state,person.Id,scene.ViewpointId) ||
            CharacterDialogue.Modes(scene,person.Id).FirstOrDefault(m=>!m.Signal && m.SpokenReply) is not {} mode)
            return null;
        int index=scene.Canonical.People.FindIndex(p=>p.Id==person.Id);
        var id=$"continue-dialogue.{index}";
        if (index<0 || state.Turns.TakeLast(8).Any(t=>t.FromSceneId==scene.Id && t.ActionId==id)) return null;
        bool fr=StoryEnvironment.French(book);
        var words=stage=="invitation" ? fr ? "Par quoi devrions-nous commencer ?" : "Where should we start?" :
            fr ? "Que voulez-vous que je précise ?" : "What would you like me to clarify?";
        if (scene.VoiceFor(person.Id)?.Permits(words)==false ||
            scene.Exchanges?.Any(r=>r.TargetId==person.Id && r.Address?.Permits(words)==false)==true ||
            !PassageSafety.AllowsSupplement(book,scene,state,words)) return null;
        return new()
        {
            Id=id,Label=fr ? $"À {person.Name} — « {words} »" : $"To {person.Name} — “{words}”",
            Passage=$"“{words}”",FollowUp=FollowUpKind.Dialogue,Speech=[new(0,words.Length+2,scene.ViewpointId)],
            Interaction=new(person.Id,words,mode,false)
        };
    }

    private static bool OfferContinuation(BookEdition book,Scene scene,Reading state,List<StoryAction> pool)
    {
        if (book.FormatVersion<BookEdition.DeliberationFormat || SocialDynamics.Transcript(state) is not
            {Exchange:null,Speech:[_]} row || scene.People.Find(p=>p.Id==row.ActorId) is not {} partner ||
            Conversation(book,scene,state,partner.Id) is not {CanContinue:true} discussion) return false;
        return ConsequenceActions.TryOffer(book,scene,state,pool,Continuation(book,scene,state,partner,discussion.Stage));
    }
}
