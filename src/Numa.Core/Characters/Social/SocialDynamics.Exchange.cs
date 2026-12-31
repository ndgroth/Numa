using System.Text;

namespace Numa.Core;

public static partial class SocialDynamics
{
    internal static Reading Overhear(BookEdition book, Scene scene, Reading state, string topic,
        IReadOnlyList<ConversationBeat> beats) =>
        TryExchange(book,scene,state,new("interaction/" + state.Turns[^1].ActionId,topic,beats)) ?? state;

    // Resolve into local buffers. A later impossible speech turn invalidates the
    // exchange without leaving behind a belief, an attributed line or a reaction.
    private static Reading? TryExchange(BookEdition book,Scene scene,Reading state,ConversationRule rule,
        bool scheduled=false, bool travelling=false, bool report=false, bool recruitment=false)
    {
        var text = new StringBuilder();
        var speech = new List<SpokenSpan>();
        var memories = new List<CharacterMemory>();
        var changes = new List<SocialChange>();
        var people = scene.People.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var viewpoint = scene.ViewpointId;
        string? Name(string viewer,string id) => CharacterDialogue.MemoryName(scene,state,viewer,id,
            id == viewpoint ? scene.ViewpointName : scene.Canonical.People.First(p => p.Id == id).Name);
        bool Heard(string id) => WorldRules.CanSense(scene,id,"hearing");
        bool Saw(string id) => WorldRules.CanSense(scene,id,"sight");
        var informed = new HashSet<string>();
        var subtext = scheduled || scene.World?.Reality is not { Subtext.Count:>0 } reality ||
            scene.World.Social?.Conversations.Any(c=>ReferenceEquals(c,rule))!=true ? null :
            reality.Subtext.FirstOrDefault(s=>s.Conversation==rule.Key);
        var current=book.ScenesById[state.SceneId];
        bool present=!scheduled || !travelling && current.Id==scene.Id;
        var absent = present ? null : current.ViewpointId;
        var observed=new List<(string Speaker,string Listener,string Words)>();
        var cue=subtext!=null && Attention.NoticesCue(scene,state,rule.ActorId,subtext.Sense) &&
            PassageSafety.AllowsCue(book,scene,state,subtext) ? subtext : null;
        if (cue!=null) text.Append(cue.Cue);
        string? response = null;
        foreach (var beat in rule.Beats)
        {
            if (beat.IfResponse != null && beat.IfResponse != response) continue;
            var (speaker,listener) = (beat.SpeakerId,beat.ToId);
            if (!people.ContainsKey(speaker) || listener!=viewpoint && !people.ContainsKey(listener)) return null;
            if(scheduled && (speaker==current.ViewpointId || listener==current.ViewpointId ||
                listener==viewpoint || !people[speaker].CanConverse || !people[listener].CanConverse))return null;
            if (scheduled && !report && book.FormatVersion>=BookEdition.DeliberationFormat &&
                book.EventsById.GetValueOrDefault(rule.Key)?.Exchange!=null &&
                (!PeerDialogue.Available(book,scene,state,speaker) || !PeerDialogue.Available(book,scene,state,listener)))
                return null;
            if (informed.Count > 0 && !informed.Contains(speaker)) return null;
            int priorMemories = memories.Count;
            string? language = beat.Language;
            bool reaches = true;
            if (beat.Verbal)
            {
                if (!Heard(listener)) return null;
                if(scheduled)
                {
                    if(!CharacterDialogue.TryLanguage(scene,speaker,listener,out var actual,language) ||
                        language!=null && !language.Equals(actual,StringComparison.OrdinalIgnoreCase))return null;
                    reaches = Attention.Reaches(scene,state,speaker,listener,actual,beat.Text,beat.Form,memories);
                    if (!reaches && (!report || speaker == rule.Beats[0].SpeakerId)) return null;
                    language=actual;
                }
                else
                {
                    if (!Heard(viewpoint) || !CharacterDialogue.TryGroupLanguage(scene,speaker,listener,ref language))
                    {
                        // A bystander can see a cue during an exchange whose
                        // language or sound is unavailable to that observer.
                        if (subtext?.Observation==null || viewpoint==listener ||
                            !CharacterDialogue.TryLanguage(scene,speaker,listener,out var actual,language) ||
                            language!=null && !language.Equals(actual,StringComparison.OrdinalIgnoreCase)) return null;
                        language=actual;
                    }
                    reaches=Attention.Reaches(scene,state,speaker,listener,language,beat.Text,beat.Form,memories);
                }
            }
            else if (!Saw(viewpoint) || !Saw(listener) || !Attention.Sightline(scene,speaker,listener)) return null;

            // A present viewpoint can be an incidental observer too. Build the
            // displayed exchange only after resolving what this person received.
            memories.Add(new(speaker,listener,beat.Verbal ? "said-to" : "sent-signal",beat.Text,scene.Id,
                state.Revision,Name(speaker,listener)) { Language=language });
            informed.Clear();
            informed.Add(speaker);

            void Receive(string id,bool witness)
            {
                if(scheduled && id==current.ViewpointId && !PassageSafety.Allows(book,current,state,beat.Text))return;
                if (witness && (beat.Verbal
                    ? !Attention.Full(scene,state,speaker,id,language,beat.Text,beat.Form,Name(id,speaker),
                        state.Revision,memories)
                    : !Attention.Sees(scene,speaker,id))) return;
                if (beat.Verbal && !CharacterDialogue.Understands(scene,id,language))
                {
                    memories.Add(new(id,speaker,"unfamiliar-speech","",scene.Id,state.Revision,Name(id,speaker)));
                    return;
                }
                informed.Add(id);
                var kind = !beat.Verbal ? "observed-signal" : witness ? "overheard-speech" : "heard-from";
                var rememberedName = Name(id,speaker);
                memories.Add(new(id,speaker,kind,beat.Text,scene.Id,state.Revision,rememberedName)
                    { Language=language, BackgroundDelivery=scheduled && witness ? beat.Form : null });
                if (!witness && beat.Inference is { } inference)
                    changes.Add(Infer(scene,state,id,inference));
                if (!beat.Verbal) return;
                // A bystander can learn a public claim but a personal promise
                // or an attempt to influence another listener is not theirs.
                if (witness && beat.Intent is "support" or "betray" or "persuade" or "manipulate") return;
                var delivered=scheduled && !report && !witness && ReferenceEquals(rule.Beats[0],beat) &&
                    PeerDialogue.RepeatedPressure(book,scene,state,rule)
                    ? beat with { Resistance=Math.Min(10,beat.Resistance+1) } : beat;
                var outcome = Respond(scene,state,rule,delivered,id,witness,language,changes,memories,absent,rememberedName);
                if (book.FormatVersion >= 16 && beat.Intent is "deceive" or "inform" or "correct")
                    EvidenceHistory.RecordClaim(scene, state, changes, speaker, id, rule.Topic, beat.Text,
                        witness, beat.Intent == "deceive", beat.Intent == "correct",
                        interpretation: witness ? null : beat.MisunderstoodAs);
                if (!witness && beat.IfResponse==null) response = outcome;
            }
            if (recruitment || !reaches && beat.IfResponse==null) response = null;
            if (reaches) Receive(listener,false);
            // A scripted offer of help must not override a refused invitation.
            // Dropping the exchange here also discards all provisional effects.
            if (recruitment && response is not ("heard" or "accepted")) return null;
            // Repeating another person's words is not a new promise or acceptance.
            if(reaches && beat.Verbal && !report)observed.Add((speaker,listener,beat.Text));
            if (listener != viewpoint && present &&
                (beat.Verbal ? Heard(viewpoint) || scheduled && Attention.Sees(scene,speaker,viewpoint) : Saw(viewpoint)))
                Receive(viewpoint,true);
            foreach (var person in scene.People)
                if (person.Id != speaker && person.Id != listener &&
                    (present || person.Id!=current.ViewpointId) &&
                    (beat.Verbal ? Attention.ObservesSpeech(scene,speaker,person) : Attention.Sees(scene,speaker,person.Id)))
                    Receive(person.Id,true);

            if (scheduled) continue;
            var received = memories.Skip(priorMemories).FirstOrDefault(m => m.CharacterId == viewpoint &&
                m.SubjectId == speaker && m.Kind is "heard-from" or "overheard-speech" or "observed-signal" or
                    "speech-fragment" or "visible-exchange");
            if (received == null) continue;
            var line = Attention.Partial(received) ? IncidentalActions.MemoryDescription(received) :
                beat.Verbal ? $"“{beat.Text}”" : beat.Text;
            if (!PassageSafety.Allows(book,scene,state,Attention.Partial(received) ? line : beat.Text)) return null;
            if (received.Kind == "heard-from" && beat.ToId == viewpoint && beat.Text.TrimEnd().EndsWith('?'))
                changes.Add(AskPlayer(scene, state, rule, beat));
            if (text.Length != 0) text.Append("\n\n");
            if (beat.Verbal && !Attention.Partial(received))
                speech.Add(new(text.Length,line.Length,speaker)
                    { Delivery=beat.Form=="say" ? null : beat.Form });
            text.Append(line);
        }
        if (scheduled)
        {
            for (int i=0; i<memories.Count; i++)
                if (memories[i].ObservedAt == null) memories[i] = memories[i] with
                {
                    ObservedAt=state.Minute,
                    BackgroundDelivery=Attention.Partial(memories[i]) ? "partial" : memories[i].BackgroundDelivery
                };
            for (int i=0; i<changes.Count; i++) changes[i] = changes[i] with { Minute=state.Minute };
        }
        foreach(var line in observed)
            state=Negotiations.Hear(book,scene,state,line.Speaker,line.Listener,line.Words);
        if (cue?.Observation is {} key)
        {
            state=CharacterReality.ObserveSubtext(scene,state,key,out var interpretation);
            if (interpretation!=null && PassageSafety.Allows(book,scene,state,interpretation))
                text.Append("\n\n").Append(interpretation);
        }
        if(!scheduled && (text.Length != 0 || subtext?.Observation!=null &&
            memories.Any(m=>m.Kind is "heard-from" or "observed-signal")))
            changes.Add(new(state.Revision,scene.Id,rule.Key,rule.ActorId,viewpoint,"exchange")
                { Detail=text.Length==0 ? null : text.ToString(),Minute=state.Minute,Speech=speech.Count==0 ? null : speech });
        return state with { CharacterMemories=[..state.CharacterMemories,..memories], SocialHistory=[..state.SocialHistory,..changes] };
    }

    internal static Reading? ScheduledExchange(BookEdition book,Scene site,Reading state,StoryEventRule rule,int minute,
        bool travelling=false, bool report=false)
    {
        if(rule.Exchange==null)return state;
        var conversation=new ConversationRule(rule.Id,rule.Topic!,rule.Exchange);
        var atTime = state with { Minute = minute };
        // Compare future plans without exposing a potential helper's private
        // opinion. Resolve that participant's choice only when the request runs.
        var helper = minute <= state.Minute ? rule.Strategy?.DelegateTo : null;
        if (helper != null && !StrategyStep.WillCooperate(atTime,helper,rule.ActorId)) return null;
        var after=TryExchange(book,site.At(atTime),atTime,conversation,scheduled:true,travelling:travelling,report:report,
            recruitment:helper != null);
        return after==null ? null : after with {Minute=state.Minute};
    }

    private static string Respond(Scene scene,Reading state,ConversationRule rule,ConversationBeat beat,
        string observer,bool witness,string? language,List<SocialChange> changes,List<CharacterMemory> memories,
        string? absent,string? rememberedName)
    {
        var speaker = beat.SpeakerId;
        SocialAttitude Toward(string subject) => BufferedAttitude(state,changes,observer,subject);
        var relation = Toward(speaker);
        var prior = memories.FindLast(m=>m.CharacterId==observer && m.Topic==rule.Topic) ??
            KnowledgeHistory.Preferred(state,observer,rule.Topic);
        if (prior != null && !KnowledgeHistory.Current(state, prior)) prior = null;
        var resistance = beat.Resistance;
        // A personal appeal can draw on loyalty. Public claims still stand on credibility.
        var standing = relation.Reputation + (beat.Intent is "persuade" or "manipulate"
            ? relation.Willingness : relation.Trust - relation.Suspicion);
        var rival = beat.Intent != "vouch" && beat.AboutId is { } subject && subject != observer && subject != speaker
            ? Toward(subject).Loyalty : 0;
        var interpretation = witness ? null : beat.MisunderstoodAs;
        var outcome = "heard";
        int trust = 0, suspicion = 0, loyalty = 0, resentment = 0;
        if (interpretation != null) outcome = "mistaken";
        else if (beat.Intent=="correct" && prior?.ReportedBy is { } source &&
            StatementMeaning.Contradicts(prior.Item, beat.Text,
                StatementMeaning.SharedDays(prior.PaidDaysPerWeek, scene.World?.Social?.PayPeriod?.PaidDaysPerWeek)))
        {
            // A correction can discredit an earlier account only for people who
            // received that account. The speaker's private intent is never revealed.
            if (source == speaker) { trust--; suspicion++; }
            else if (source != observer)
                Change(source,"disputed",Adjust(Toward(source),trust:-1,suspicion:1,reputation:-1));
            UpdateReputation(prior,0);
            outcome = "corrected";
        }
        else if (beat.Intent is "deceive" or "persuade" or "manipulate" or "vouch" or "accuse")
        {
            if (prior is { Kind:"account-observed" } && StatementMeaning.Contradicts(prior.Item, beat.Text,
                StatementMeaning.SharedDays(prior.PaidDaysPerWeek,scene.World?.Social?.PayPeriod?.PaidDaysPerWeek)))
            {
                outcome = "doubted";
                suspicion++;
            }
            else if (rival > 0 && standing < resistance + rival)
                outcome = "conflicted";
            else if (standing < resistance)
            {
                outcome = "refused";
                if (beat.Intent == "manipulate") { suspicion++; trust--; }
            }
            else outcome = "accepted";
        }
        else if (beat.Intent=="support") { trust++; loyalty++; suspicion--; resentment--; }
        else if (beat.Intent=="betray") { trust--; loyalty--; suspicion++; resentment++; }

        if (outcome is "accepted" or "mistaken" or "corrected" || beat.Intent is "inform" or "correct")
        {
            var origin = memories.FindLast(m=>m.CharacterId==speaker && m.Topic==rule.Topic) ??
                KnowledgeHistory.Preferred(state,speaker,rule.Topic);
            if (origin != null && !StatementMeaning.Equivalent(origin.Item,beat.Text,origin.PaidDaysPerWeek)) origin = null;
            memories.Add(new(observer,speaker,beat.Intent == "correct" && interpretation == null ? "account-correction" : "account-heard",
                interpretation ?? beat.Text,scene.Id,state.Revision,rememberedName)
                { Topic=rule.Topic, Language=language, ReportedBy=speaker,
                    InCompany=KnowledgeHistory.InCompany(scene,state,observer,speaker,beat.Form,absent),
                    EvidenceSource=origin == null ? "speaker/" + speaker : EvidenceLineage.SourceOf(origin),
                    EvidenceVersion=origin?.EvidenceVersion,
                    ObservedAt=origin == null ? state.Minute : KnowledgeHistory.ObservedMinute(state, origin),
                    ReceivedAt=state.Minute, ValidUntil=origin?.ValidUntil, LocationBound=origin?.LocationBound ?? false,
                    PaidDaysPerWeek=scene.World?.Social?.PayPeriod?.PaidDaysPerWeek });
            if (outcome=="accepted" && beat.AboutId is { } other && other != observer &&
                beat.Intent is "vouch" or "accuse")
                UpdateReputation(memories[^1],beat.Intent=="vouch" ? 1 : -1);
        }
        if (trust != 0 || loyalty != 0 || suspicion != 0 || beat.Intent != null ||
            interpretation != null || !witness && beat.Association != null)
            Change(speaker,outcome,Adjust(Toward(speaker),trust,suspicion,loyalty,resentment:resentment),
                witness ? null : beat.Association);
        if (interpretation != null)
            changes.Add(new(state.Revision,scene.Id,rule.Key,observer,speaker,"interpretation")
                { Minute=state.Minute,Detail=interpretation });
        return outcome;

        void Change(string target,string status,SocialAttitude value,string? detail=null) =>
            changes.Add(new(state.Revision,scene.Id,rule.Key,observer,target,"reaction")
                { Minute=state.Minute,Response=status,Attitude=value,Detail=detail });

        void UpdateReputation(CharacterMemory claim,int direction) =>
            WeighReputation(state,scene,rule.Key,rule.Topic,observer,beat.AboutId,claim,direction,changes);
    }

    private static SocialAttitude BufferedAttitude(Reading state,List<SocialChange> changes,string observer,string subject) =>
        changes.FindLast(c=>c.ActorId==observer && c.SubjectId==subject &&
            c.Attitude!=null)?.Attitude ?? Attitude(state,observer,subject);

    internal static void WeighReputation(Reading state,Scene scene,string key,string topic,string observer,string? aboutId,
        CharacterMemory claim,int direction,List<SocialChange> changes)
    {
        // A relay carries the original source's vote. Include changes buffered
        // by earlier beats, but never receipts outside this listener's timeline.
        var origin = EvidenceLineage.SourceOf(claim);
        if (origin=="speaker/"+observer) return;
        bool Matches(SocialChange entry) => entry.ActorId==observer && entry.Reputation?.Topic==topic &&
            entry.EvidenceSource==origin && (aboutId==null || entry.SubjectId==aboutId) &&
            entry.Revision<=state.Revision && entry.Minute<=state.Minute;
        var previous = changes.FindLast(Matches) ?? state.SocialHistory.FindLast(Matches);
        var target = aboutId ?? previous?.SubjectId;
        if (target==null) return;
        var effect = previous?.Reputation;
        bool same = effect!=null && previous?.EvidenceVersion==claim.EvidenceVersion &&
            StatementMeaning.Equivalent(effect.Statement,claim.Item,claim.PaidDaysPerWeek);
        if (direction==0)
        {
            // A correction disputes only the accepted account it contradicts.
            // Older saves without a recorded effect retain their existing opinion.
            if (!same || effect?.Direction==0) return;
        }
        else
        {
            if (same && (effect?.Direction==direction || effect?.Direction==0)) return;
            if ((previous?.EvidenceVersion ?? 0) > (claim.EvidenceVersion ?? 0) ||
                CorrectionHistory.Superseded(state,claim)) return;
        }
        var current = BufferedAttitude(state,changes,observer,target);
        // Keep unrelated gains or losses, including changes made since the
        // original report. Never undo a point that was clipped at the limit.
        var baseline = Adjust(current,reputation:-(effect?.Applied ?? 0));
        var adjusted = direction!=0 && effect?.Direction==direction
            ? current : Adjust(baseline,reputation:direction);
        changes.Add(new(state.Revision,scene.Id,key,observer,target,"reaction")
        {
            Minute=state.Minute,Response="reputation",Attitude=adjusted,
            EvidenceSource=origin,EvidenceVersion=claim.EvidenceVersion,
            Reputation=new(topic,claim.Item,direction,adjusted.Reputation-baseline.Reputation)
        });
    }

    internal static SocialAttitude Adjust(SocialAttitude prior,int trust=0,int suspicion=0,int loyalty=0,int reputation=0,
        int resentment=0) =>
        new(Math.Clamp(prior.Trust+trust,-10,10),Math.Clamp(prior.Suspicion+suspicion,0,10),
            Math.Clamp(prior.Loyalty+loyalty,0,10),Math.Clamp(prior.Reputation+reputation,-10,10))
            { Resentment=Math.Clamp(prior.Resentment+resentment,0,10) };
}
