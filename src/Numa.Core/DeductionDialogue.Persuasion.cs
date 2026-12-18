namespace Numa.Core;

public sealed record PersuasionPolicy(string Request,string Refusal,IReadOnlyList<PersuasionPoint> Points)
{
    public int Caution { get; init; }
    public int Interest { get; init; }
    public string? Dispute { get; init; }
}

public sealed record PersuasionPoint(string Key,string Label,IReadOnlyList<string> Evidence,string Topic,
    string Conclusion,string Reply)
{
    public string? FindingKey { get; init; }
}

public static partial class DeductionDialogue
{
    private static void ValidatePolicy(BookEdition book,Scene scene,PersuasionPolicy policy)
    {
        static bool Text(string? s,int limit) => !string.IsNullOrWhiteSpace(s) && s.Length<=limit &&
            s.Trim()==s && CommunicationProfile.ValidSignal(s);
        if (book.FormatVersion<22 || policy.Points is not { Count: >=1 and <=8 } ||
            policy.Caution is <0 or >5 || policy.Interest is <0 or >5 ||
            !Text(policy.Request,300) || !Text(policy.Refusal,300) ||
            policy.Dispute!=null && !Text(policy.Dispute,300))
            throw new BookValidationException($"'{scene.Id}' needs a format 22 persuasion policy with up to eight arguments.");
        var keys=new HashSet<string>();
        var labels=new HashSet<string>();
        var topics=new HashSet<string>();
        var rules=scene.World!.Reality!;
        foreach (var point in policy.Points)
        {
            if (point==null || !Text(point.Key,80) || !keys.Add(point.Key) ||
                !Text(point.Label,80) || !labels.Add(StoryEngine.MatchText(point.Label)) ||
                !Text(point.Topic,80) || !topics.Add(StoryEngine.MatchText(point.Topic)) ||
                !Text(point.Conclusion,320) || !Text(point.Reply,300) ||
                point.Evidence is not { Count: >=1 and <=8 } || point.Evidence.Distinct().Count()!=point.Evidence.Count ||
                point.Evidence.Any(k=>!rules.Impressions.Any(c=>c.Key==k && c.ObserverId==scene.ViewpointId)) ||
                (point.FindingKey!=null)!=(point.Conclusion.Contains("{value}",StringComparison.Ordinal) ||
                    point.Reply.Contains("{value}",StringComparison.Ordinal)) ||
                point.FindingKey is { } finding && rules.Calculations?.Any(c=>c.Key==finding && c.ActorId==scene.ViewpointId)!=true)
                throw new BookValidationException($"'{scene.Id}' needs a unique argument, visible proof and a valid calculation.");
            BookValidator.Identifier(point.Key,"persuasion.key");
        }
    }

    public static string? Response(Reading state,string observer,string other,string topic) =>
        state.SocialHistory.FindLast(s=>s.Kind=="persuasion" && s.ActorId==observer && s.SubjectId==other &&
            s.Key==topic && s.Revision<=state.Revision && s.Minute<=state.Minute)?.Response;

    private static CharacterExperience[] Proof(Scene scene,Reading state,IEnumerable<string> keys) =>
        keys.Select(key=>CharacterReality.SourceReceipt(scene,state,scene.ViewpointId,key))
            .OfType<CharacterExperience>().Where(e=>e.Detail!=null).ToArray();

    private static string Quote(IEnumerable<CharacterExperience> proof) =>
        string.Join(" ",proof.Select(c=>c.Detail!).Distinct(StringComparer.Ordinal));

    private static IEnumerable<StoryAction> SelectiveProof(BookEdition book,Scene scene,Reading state,
        DeductionDiscussion discussion,PersuasionPolicy policy,string prefix,ScenePerson partner,
        string? language,Func<string,bool> heard)
    {
        var viewer=scene.ViewpointId;
        foreach (var point in policy.Points)
        {
            var proof=Proof(scene,state,point.Evidence);
            // The first cue licenses the label. Later cues strengthen the case
            // without putting unseen observations in the reader's mouth.
            if (proof.Length==0 || proof[0].Key!=point.Evidence[0]) continue;
            var contents=Quote(proof);
            var label=$"Show {partner.Name} {point.Label}";
            if (contents.Length>600 || !CommunicationProfile.ValidSignal(contents) || !heard(contents) ||
                !PassageSafety.Allows(book,scene,state,label) || !PassageSafety.Allows(book,scene,state,contents)) continue;
            var line=$"“{contents}”";
            yield return new() { Id=prefix+"point:"+point.Key,Label=label,
                Passage=line,Speech=[new(0,line.Length,viewer)],CharacterReaction=true,IsReaderControl=true,
                Account=new(viewer,discussion.Topic,contents,"reported") { Language=language,HeardBy=[partner.Id],
                    Origin=new(viewer,viewer,"account-observed",contents,scene.Id,proof.Max(c=>c.Revision))
                    {
                        EvidenceSource="proof/"+viewer+"/"+discussion.Topic+"/"+point.Key,
                        ObservedAt=proof.Max(c=>c.Minute),ValidUntil=proof.Min(c=>c.Expires),Topic=discussion.Topic
                    } } };
        }
    }

    private static Reading? ReceiveProof(BookEdition book,Scene scene,Reading state,string actionId)
    {
        var rules=scene.World!.Reality!.Deductions;
        for (int i=0;i<rules.Count;i++)
        {
            if (rules[i].Discussion is not { Persuasion:{ } policy } discussion) continue;
            var prefix="evidence:"+i+":";
            if (!actionId.StartsWith(prefix,StringComparison.Ordinal)) continue;
            bool full=actionId==prefix+"show";
            var selected=policy.Points.FirstOrDefault(p=>actionId==prefix+"point:"+p.Key);
            if (!full && selected==null) continue;
            var delivered=state.CharacterMemories.FindLast(m=>m.Revision==state.Revision && m.Kind=="account-heard" &&
                m.CharacterId==discussion.ListenerId && m.ReportedBy==scene.ViewpointId && m.Topic==discussion.Topic);
            if (delivered==null || scene.People.Find(p=>p.Id==discussion.ListenerId && !p.Masked) is not { } partner)
                return null;
            var shown=Proof(scene,state,selected?.Evidence ??
                CharacterReality.EvidenceKeys(scene,state,scene.ViewpointId,rules[i].Key));
            if (delivered.Item!=Quote(shown)) return null;
            var statement=new CharacterMemory(scene.ViewpointId,partner.Id,"said-to",delivered.Item,
                scene.Id,state.Revision,partner.Name) { Language=delivered.Language };
            return Consider(book,scene,state with { CharacterMemories=[..state.CharacterMemories,statement] },
                discussion,policy,partner,shown,selected);
        }
        return null;
    }

    private static Reading Consider(BookEdition book,Scene scene,Reading state,DeductionDiscussion discussion,
        PersuasionPolicy policy,ScenePerson partner,CharacterExperience[] shown,PersuasionPoint? selected)
    {
        var listener=partner.Id;
        var viewer=scene.ViewpointId;
        var own=new List<SocialChange>();
        var spoken=new List<SocialChange>();
        var memories=new List<CharacterMemory>(state.CharacterMemories);
        foreach (var point in policy.Points)
        {
            if (selected!=null && selected!=point) continue;
            var proof=shown.Where(c=>point.Evidence.Contains(c.Key)).ToArray();
            if (proof.Length==0) continue;
            bool sufficient=proof.Length==point.Evidence.Count;
            var conclusion=point.Conclusion;
            var answer=point.Reply;
            if (point.FindingKey is { } key)
            {
                var finding=CharacterReality.ReasoningFindings(scene,state,viewer).FirstOrDefault(f=>f.Key==key);
                if (finding is not { State:"confirmed",Value: { } amount,Unit: { } unit } ||
                    !CharacterReality.EvidenceKeys(scene,state,viewer,key).All(k=>proof.Any(c=>c.Key==k))) sufficient=false;
                else
                {
                    var value=new Measured(amount,unit).Display();
                    conclusion=conclusion.Replace("{value}",value,StringComparison.Ordinal);
                    answer=answer.Replace("{value}",value,StringComparison.Ordinal);
                }
            }
            var result=Decide(scene,state,policy,listener,point.Topic,conclusion,proof,sufficient);
            var words=result switch
            {
                "accepted"=>answer,
                "disputed"=>policy.Dispute ?? policy.Refusal,
                "requested"=>policy.Request,
                _=>policy.Refusal
            };
            if (result is "accepted" or "concealed")
                memories.Add(new(listener,listener,"account-inferred",conclusion,scene.Id,state.Revision)
                {
                    Topic=point.Topic,ObservedAt=proof.Max(c=>c.Minute),ValidUntil=proof.Min(c=>c.Expires),
                    EvidenceSource="argument/"+viewer+"/"+point.Key,EvidenceVersion=0
                });
            own.Add(new(state.Revision,scene.Id,point.Topic,listener,viewer,"persuasion")
                { Minute=state.Minute,Response=result,Detail=Quote(proof) });
            spoken.Add(new(state.Revision,scene.Id,point.Topic,viewer,listener,"persuasion")
                { Minute=state.Minute,Response=result=="concealed" ? "refused" : result,Detail=words });
        }
        if (own.Count==0) return state;
        var considered=state with { SocialHistory=[..state.SocialHistory,..own],CharacterMemories=memories };
        var line=string.Join(" ",spoken.Select(s=>s.Detail!).Distinct(StringComparer.Ordinal));
        if (line.Length>600) return considered;
        var heard=considered with { SocialHistory=[..considered.SocialHistory,..spoken] };
        var replied=Reply(book,scene,heard,partner,discussion.Topic,line);
        return ReferenceEquals(replied,heard) ? considered : replied;
    }

    private static string Decide(Scene scene,Reading state,PersuasionPolicy policy,string listener,string topic,
        string conclusion,CharacterExperience[] proof,bool sufficient)
    {
        var viewer=scene.ViewpointId;
        var relationship=SocialDynamics.Attitude(state,listener,viewer);
        var trust=relationship.Trust+relationship.Reputation+relationship.Loyalty-
            relationship.Suspicion-relationship.Resentment+
            KnowledgeHistory.Reliability(state,listener,viewer,topic,KnowledgeHistory.InCompany(scene,state,listener,viewer));
        var prior=state.SocialHistory.FindLast(s=>s.Kind=="persuasion" && s.ActorId==listener &&
            s.SubjectId==viewer && s.Revision<=state.Revision && s.Minute<=state.Minute && s.Key!=topic &&
            policy.Points.Any(p=>p.Topic==s.Key));
        trust+=prior?.Response switch { "accepted"=>1, "disputed"=>-1, _=>0 };
        if (!sufficient) return trust<=-3 ? "refused" : "requested";
        if (KnowledgeHistory.Preferred(state,listener,topic) is { } own &&
            KnowledgeHistory.Direct(own) && StatementMeaning.Contradicts(own.Item,conclusion,own.PaidDaysPerWeek))
            return "disputed";
        var caution=policy.Caution+(scene.World?.Reality?.Reasoning.FirstOrDefault(r=>r.ActorId==listener)?.Caution ?? 0);
        var independent=proof.DistinctBy(c=>c.OriginId ?? c.OriginKey ?? StoryEngine.MatchText(c.Detail!)).Count();
        if (independent+Math.Clamp(trust,-3,2)<caution) return trust<0 ? "disputed" : "requested";
        // A self-interested listener can privately change their mind while
        // refusing to concede the point to this particular speaker.
        return policy.Interest-Math.Clamp(trust,-2,2)>=3 ? "concealed" : "accepted";
    }
}
