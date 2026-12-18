namespace Numa.Core;

// Public wording is authored per topic. A listener receives only the
// question or the evidence that the viewpoint elects to share.
public sealed record DeductionDiscussion(string Topic,string ListenerId,string Question,string Reply)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PersuasionPolicy? Persuasion { get; init; }
}

public static partial class DeductionDialogue
{
    internal static void Validate(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        static bool Text(string? s,int limit) => !string.IsNullOrWhiteSpace(s) && s.Length<=limit &&
            s.Trim()==s && CommunicationProfile.ValidSignal(s);
        foreach (var scene in scenes.Values)
        {
            if (scene.World?.Reality is not { } rules) continue;
            var topics = new HashSet<string>();
            foreach (var rule in rules.Deductions)
            {
                if (rule.Discussion is not { } d) continue;
                if (book.FormatVersion < 21 || rule.ActorId!=scene.ViewpointId ||
                    scene.Interventions.Count!=0 || scene.ViewpointId=="source-narrator" ||
                    !Text(d.Topic,80) || !topics.Add(StoryEngine.MatchText(d.Topic)) ||
                    !Text(d.Question,300) || !Text(d.Reply,500) ||
                    !scene.People.Any(p=>p.Id==d.ListenerId && p.CanConverse))
                    throw new BookValidationException($"'{scene.Id}' needs a local format 21 discussion, unique topic and present listener.");
                if (d.Persuasion is { } policy) ValidatePolicy(book,scene,policy);
            }
        }
    }

    private static CharacterExperience? Receipt(Scene scene,Reading state,string key,string? status=null) =>
        state.ExperienceHistory.FindLast(e=>e.ActorId==scene.ViewpointId && e.SceneId==scene.Id &&
            e.Kind=="deduction" && e.Key==key && e.Revision<=state.Revision &&
            e.Minute<=state.Minute && (status==null || e.State==status));

    // Reconstruct from the journal as it stood then. Later evidence must
    // neither justify nor invalidate an earlier account of one's reasons.
    public static IReadOnlyList<string> Basis(Scene scene,Reading state,string key,int? atRevision=null)
    {
        if (scene.Id!=state.SceneId || atRevision<0 || atRevision>state.Revision) return [];
        if (atRevision is int revision)
        {
            var when=state.ExperienceHistory.FindLast(e=>e.Revision==revision && e.ActorId==scene.ViewpointId);
            if (when==null) return [];
            state=state with { Revision=revision, Minute=when.Minute };
        }
        var keys=CharacterReality.EvidenceKeys(scene,state,scene.ViewpointId,key);
        var lines=new List<string>();
        foreach (var cue in keys)
        {
            var item=CharacterReality.SourceReceipt(scene,state,scene.ViewpointId,cue);
            if (item is { Detail: { } text }) lines.Add(text);
        }
        return lines.Distinct(StringComparer.Ordinal).Take(12).ToArray();
    }

    private static string? Reason(BookEdition book,Scene scene,Reading state,Deduction rule,bool history)
    {
        if (Receipt(scene,state,rule.Key,"confirmed") is not { } earlier) return null;
        var active = CharacterReality.Supported(scene,state,scene.ViewpointId,rule.Key);
        var then = history ? state.ExperienceHistory.First(e=>e.ActorId==scene.ViewpointId &&
            e.SceneId==scene.Id && e.Kind=="deduction" && e.State=="confirmed" && e.Key==rule.Key &&
            e.Revision<=earlier.Revision) : earlier;
        var sources = Basis(scene,state,rule.Key,history || !active ? then.Revision : null);
        if (sources.Count==0) return null;
        var lines = new List<string>();
        if (history || !active) lines.Add("Earlier evidence");
        lines.AddRange(sources);
        if (active && !history) lines.Add(rule.Conclusion);
        else
        {
            var changed = state.ExperienceHistory.Where(e=>e.ActorId==scene.ViewpointId && e.SceneId==scene.Id &&
                e.Kind=="deduction" && e.State=="refuted" && e.Detail!=null &&
                e.Revision>then.Revision && e.Revision<=state.Revision &&
                rule.Routes.SelectMany(route=>route).Contains(e.Key)).TakeLast(3);
            foreach (var update in changed)
            {
                lines.AddRange(Basis(scene,state,update.Key,update.Revision));
                lines.Add(update.Detail!);
            }
            if (active)
            {
                var current = Basis(scene,state,rule.Key);
                if (!sources.SequenceEqual(current)) lines.AddRange(current);
                lines.Add(rule.Conclusion);
            }
            else lines.Add("Those observations no longer establish the conclusion.");
        }
        var visible=lines.Distinct().Where(line=>PassageSafety.Allows(book,scene,state,line)).ToArray();
        if (!sources.Any(s=>visible.Contains(s))) return null;
        var answer=string.Join("\n\n",visible);
        return PassageSafety.Allows(book,scene,state,answer) ? answer : null;
    }

    public static (StoryAction Action,Reading State)? Explain(BookEdition book,Reading state,string request)
    {
        if (book.FormatVersion < 21 || request.Length>220 ||
            book.FindScene(state.SceneId)?.At(state) is not { World.Reality: { } rules } scene ||
            !ReaderIntentions.Available(scene,state)) return null;
        var words = StoryEngine.MatchText(request);
        bool unqualified = words is "what changed my mind" or "why did i change my mind" or
            "which evidence supports that conclusion" or "what evidence supports that conclusion" or
            "why did i think that" or "what made me think that";
        var eligible = rules.Deductions.Where(r=>r.ActorId==scene.ViewpointId && r.Discussion!=null &&
            Receipt(scene,state,r.Key,"confirmed")!=null);
        bool Match(string topic)
        {
            var subject=StoryEngine.MatchText(topic);
            return words=="why did i doubt "+subject || words=="why do i doubt "+subject ||
                words=="why did i change my mind about "+subject || words=="what changed my mind about "+subject ||
                words=="which evidence supports "+subject || words=="what evidence supports "+subject;
        }
        var matches = eligible.Where(r=>unqualified || Match(r.Discussion!.Topic))
            .OrderByDescending(r=>Receipt(scene,state,r.Key)!.Revision).ToArray();
        if (unqualified && matches.Length>1 &&
            Receipt(scene,state,matches[0].Key)!.Revision==Receipt(scene,state,matches[1].Key)!.Revision)
            throw new ClarificationNeeded(matches.Take(4).Select(m=>$"Why did I doubt {m.Discussion!.Topic}?").ToArray(),
                "Which conclusion do you mean?");
        var rule = matches.FirstOrDefault();
        if (rule==null) return null;
        var history=words.Contains("did i",StringComparison.Ordinal) || words.Contains("my mind",StringComparison.Ordinal) ||
            words=="what made me think that";
        if (Reason(book,scene,state,rule,history) is not { } text) return null;
        var action=new StoryAction { Id=CharacterRecall.ActionId,Label="Review the evidence",Passage=text,IsReaderControl=true };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    public static IEnumerable<StoryAction> Actions(BookEdition book,Scene scene,Reading state,string? onlyKey=null)
    {
        if (book.FormatVersion < 21 || !ReaderIntentions.Available(scene,state) ||
            scene.World?.Reality is not { } rules) yield break;
        var viewer=scene.ViewpointId;
        var knownTopics=rules.Deductions.Where(r=>r.ActorId==viewer && r.Discussion!=null &&
            Receipt(scene,state,r.Key,"confirmed")!=null && PassageSafety.Allows(book,scene,state,r.Discussion.Topic)).ToArray();
        if (knownTopics.Length==0) yield break;
        for (int index=0;index<rules.Deductions.Count;index++)
        {
            var rule=rules.Deductions[index];
            if (onlyKey!=null && rule.Key!=onlyKey || !knownTopics.Contains(rule) || rule.Discussion is not { } d ||
                Receipt(scene,state,rule.Key,"confirmed") is not { } known) continue;
            var prefix="evidence:"+index+":";
            var last=state.Turns.FindLast(t=>t.FromSceneId==scene.Id && t.Revision>=known.Revision &&
                t.ActionId.StartsWith(prefix,StringComparison.Ordinal));
            var reason=Reason(book,scene,state,rule,false);
            if (reason!=null)
                yield return new() { Id=prefix+"review", Label="Reconsider "+d.Topic,
                    Aliases=knownTopics.Length==1 ? ["Reconsider the conclusion"] : [],
                    Passage=reason,IsReaderControl=true };
            bool supported=CharacterReality.Supported(scene,state,viewer,rule.Key);
            if (last?.ActionId==prefix+"keep" || !supported && d.Persuasion==null) continue;
            yield return new() { Id=prefix+"keep",Label="Keep my conclusion about "+d.Topic+" private",
                Aliases=knownTopics.Length==1 ? ["Keep the conclusion to myself","Withhold the evidence"] : [],
                Passage="The conclusion stays private for now.",
                IsReaderControl=true };
            if (CharacterDialogue.Partners(scene).FirstOrDefault(p=>p.Id==d.ListenerId && !p.Masked) is not { } partner ||
                CharacterReality.Masked(scene,state,partner.Id) || !CharacterReality.ActorPresent(scene,state,partner.Id) ||
                !CharacterDialogue.TryLanguage(scene,viewer,partner.Id,out var language)) continue;
            var name=partner.Name;
            bool one=knownTopics.Count(r=>r.Discussion!.ListenerId==partner.Id)==1;
            bool Heard(string words) => Attention.Full(scene,state,viewer,partner.Id,language,words,null,
                partner.SubjectName,state.Revision,[],namedListener:true);
            if (d.Persuasion is { } policy)
            {
                foreach (var choice in SelectiveProof(book,scene,state,d,policy,prefix,partner,language,Heard))
                    yield return choice;
            }
            if (!supported) continue;
            if (Heard(d.Question) && CharacterDialogue.CanConvey(scene,partner.Id,viewer) &&
                WorldRules.CanSense(scene,viewer,"hearing") && PassageSafety.Allows(book,scene,state,d.Question))
            {
                var quote=$"“{d.Question}”";
                var aliases=new List<string> { $"Ask {name} to explain the discrepancy in {d.Topic}" };
                if (one)
                {
                    aliases.Add($"Ask {name} to explain the discrepancy");
                    aliases.Add($"Ask {name} about the discrepancy");
                    aliases.Add($"Confront {name} about the discrepancy");
                    var shortTopic=StoryEngine.MatchText(d.Topic).Split(' ')[^1];
                    if (shortTopic.Length>=3) aliases.Add($"Ask {name} about the discrepancy in the {shortTopic}");
                }
                yield return new() { Id=prefix+"ask",Label=$"Ask {name} about the discrepancy in {d.Topic}",
                    Aliases=aliases,
                    Passage=quote,Speech=[new(0,quote.Length,viewer)], CharacterReaction=true, IsReaderControl=true };
            }
            var basis=Basis(scene,state,rule.Key);
            var contents=string.Join(" ",basis);
            if (basis.Count==0 || contents.Length>600 || !CommunicationProfile.ValidSignal(contents) ||
                !PassageSafety.Allows(book,scene,state,contents) || !Heard(contents)) continue;
            var line=$"“{contents}”";
            yield return new() { Id=prefix+"show",Label=$"Show {name} the evidence about {d.Topic}",
                Aliases=knownTopics.Length==1 ? [$"Show {name} the evidence","Show her the evidence","Show him the evidence",
                    $"Explain the evidence to {name}"] :
                    one ? [$"Show {name} the evidence"] : [],
                Passage=line,Speech=[new(0,line.Length,viewer)],CharacterReaction=true,IsReaderControl=true,
                Account=new(viewer,d.Topic,contents,"reported") { Language=language,HeardBy=[partner.Id],
                    Origin=new(viewer,viewer,"account-observed",contents,scene.Id,known.Revision)
                        { EvidenceSource="proof/"+viewer+"/"+rule.Key,ObservedAt=known.Minute,Topic=d.Topic } } };
        }
    }

    internal static Reading? Received(BookEdition book,Scene scene,Reading state,string? actionId,
        string? addressed,string? words)
    {
        if (book.FormatVersion < 21 || scene.World?.Reality is not { } rules ||
            actionId == null || CharacterReality.Interrupted(state)) return null;
        bool spoken=addressed!=null && words!=null && actionId=="speak-to-character";
        if (!spoken && !actionId.StartsWith("evidence:",StringComparison.Ordinal)) return null;
        if (!spoken && book.FormatVersion>=22 && ReceiveProof(book,scene,state,actionId) is { } response) return response;
        var askedAbout=rules.Deductions.Where((r,i)=>r.ActorId==scene.ViewpointId && r.Discussion is { } policy &&
            (spoken ? policy.ListenerId==addressed && StoryEngine.MatchText(policy.Question)==StoryEngine.MatchText(words) :
                actionId=="evidence:"+i+":ask")).Take(2).ToArray();
        if (askedAbout is not [var subject] || subject.Discussion is not { } d ||
            !CharacterReality.Supported(scene,state,scene.ViewpointId,subject.Key) ||
            scene.People.Find(p=>p.Id==d.ListenerId && !p.Masked) is not { } partner ||
            !CharacterDialogue.TryLanguage(scene,scene.ViewpointId,d.ListenerId,out var spokenLanguage)) return null;
        var memories=new List<CharacterMemory>(state.CharacterMemories);
        if (!spoken)
            CharacterDialogue.Remember(scene,partner,state.Revision,memories,d.Question,spokenLanguage,false,false,state);
        if (!memories.Exists(m=>m.Revision==state.Revision && m.Kind=="heard-from" &&
            m.CharacterId==d.ListenerId && m.SubjectId==scene.ViewpointId &&
            m.Item==(spoken ? words : d.Question))) return null;
        var asked=state with { CharacterMemories=memories };
        var reply=d.Persuasion==null ? d.Reply : state.SocialHistory.FindLast(s=>s.Kind=="persuasion" &&
            s.ActorId==scene.ViewpointId && s.SubjectId==d.ListenerId && s.Revision<=state.Revision &&
            d.Persuasion.Points.Any(p=>p.Topic==s.Key))?.Detail ?? d.Reply;
        return Reply(book,scene,asked,partner,d.Topic,reply);
    }

    private static Reading Reply(BookEdition book,Scene scene,Reading asked,ScenePerson partner,string topic,string reply)
    {
        if (!CharacterDialogue.CanReply(scene,asked,partner.Id,out var language) ||
            !PassageSafety.Allows(book,scene,asked,reply)) return asked;
        var memories=new List<CharacterMemory>(asked.CharacterMemories);
        CharacterDialogue.Remember(scene,partner,asked.Revision,memories,reply,language,false,true,asked);
        var line=$"“{reply}”";
        var exchange=new SocialChange(asked.Revision,scene.Id,topic,partner.Id,scene.ViewpointId,"exchange")
            { Minute=asked.Minute,Detail=line,Response="report",Speech=[new(0,line.Length,partner.Id)] };
        return asked with { CharacterMemories=memories,SocialHistory=[..asked.SocialHistory,exchange] };
    }
}
