using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ProposedConfrontation(string Trigger,string Attempt,string Summons,string Location,
    int EvidenceChapter,string Evidence,string Constraint,string Resistance)
{
    internal bool Valid(BookEdition book,Scene scene)=>Trigger is "opening" or "insist" &&
        StudioSource.Short(Attempt,360) && StudioSource.Short(Summons,240) && StudioSource.Short(Location,240) &&
        StudioSource.Short(Constraint,480) && StudioSource.Short(Resistance,360) &&
        EvidenceChapter>0 && EvidenceChapter<scene.Chapter && StudioSource.Short(Evidence,240) &&
        Evidence.Length>=6 && book.Scenes.Any(s=>s.Chapter==EvidenceChapter && s.ViewpointId==scene.ViewpointId &&
            s.HistoryScope==scene.HistoryScope && s.Passage.Contains(Evidence,StringComparison.Ordinal));
}

// The transition itself may occur part way through a chapter. Only the
// intervening complete chapters are evidence for a continuous restriction.
internal sealed record PriorRestriction(int FromChapter,string Evidence,int ReleaseChapter,string ReleaseEvidence)
{
    internal bool Valid(BookEdition book,Scene scene) =>
        FromChapter>0 && ReleaseChapter>FromChapter+1 && ReleaseChapter<scene.Chapter &&
        StudioSource.Short(Evidence,240) && Evidence.Length>=6 && StudioSource.Short(ReleaseEvidence,240) &&
        ReleaseEvidence.Length>=6 && book.Scenes.Any(s=>s.Chapter==FromChapter && s.ViewpointId==scene.ViewpointId &&
            s.HistoryScope==scene.HistoryScope && s.Passage.Contains(Evidence,StringComparison.Ordinal)) &&
        book.Scenes.Any(s=>s.Chapter==ReleaseChapter && s.ViewpointId==FullBookCompiler.BaselineId &&
            s.Passage.Contains(ReleaseEvidence,StringComparison.Ordinal));
}

internal sealed record LimitTrial(int Chapter,bool Temporary,bool Permanent,bool Ongoing);

internal sealed record ProposedCapability(string Key,string Claim,int SourceChapter,string Evidence,string Duration,
    string Authority,string Knowledge,string Device,string Amused,string Laugh,string Angry,string Dismissal)
{
    public string? Disclosure { get; init; }
    public string? PublicAmused { get; init; }
    public string? PublicAngry { get; init; }
    public int? AppliesFrom { get; init; }
    public PriorRestriction? Earlier { get; init; }

    internal ClaimCapability? At(BookEdition book,Scene scene)
    {
        var limits=new List<CapabilityLimit>();
        string? Source(int chapter,string line)=>book.Scenes.Where(s=>s.Chapter==chapter &&
            s.ViewpointId==scene.ViewpointId && s.HistoryScope==scene.HistoryScope &&
            s.Passage.Contains(line,StringComparison.Ordinal)).Take(2).ToArray() is [var prior] ? prior.Id : null;
        if (scene.Chapter>=(AppliesFrom ?? SourceChapter))
        {
            if (Source(SourceChapter,Evidence) is not {} id) return null;
            limits.Add(new(Duration,Evidence,SourceScene:id));
        }
        if (Earlier is {} prior && scene.Chapter>prior.FromChapter && scene.Chapter<prior.ReleaseChapter)
        {
            if (Source(prior.FromChapter,prior.Evidence) is not {} id) return null;
            limits.Add(new("temporary",prior.Evidence,SourceScene:id));
        }
        var capability=new ClaimCapability(Key,limits);
        return capability.Valid(book,scene) ? capability : null;
    }

    internal SpeechJudgment? Bind(BookEdition book,Scene scene,ProposedExchange proposal)
    {
        if (SourceChapter>scene.Chapter || SourceChapter<1 ||
            !new[]{Authority,Knowledge,Device,Evidence}.All(s=>StudioSource.Short(s,480)) ||
            !new[]{Amused,Laugh,Angry,Dismissal,Claim}.All(s=>StudioSource.Short(s,180) && !s.Any(char.IsControl)) ||
            Disclosure!=null && (!StudioSource.Short(Disclosure,240) || Disclosure.Any(char.IsControl)) ||
            proposal.Request?.Contains(Claim,StringComparison.OrdinalIgnoreCase)!=true ||
            AppliesFrom<SourceChapter || AppliesFrom>scene.Chapter || Earlier?.Valid(book,scene)==false ||
            At(book,scene) is not {Limits:[var limit]} capability) return null;
        if (Disclosure!=null) capability=capability with
            {Limits=[limit with {Disclosure=new(proposal.TargetId,Disclosure,scene.Id)}]};
        var appraisal=new SpeechJudgment(null,null,Amused,Laugh,Angry,Dismissal,capability)
            {Claim=Claim,PublicAmused=PublicAmused,PublicAngry=PublicAngry};
        return capability.Valid(book,scene) && appraisal.ValidLines() ? appraisal : null;
    }
}

internal sealed record ProposedAddress(string PublicName,IReadOnlyList<string> Withheld,int RecognitionChapter,
    string RecognitionEvidence,int DisclosureChapter,string DisclosureEvidence,string Rule)
{
    public string? CompanyCue { get; init; }
    internal DiscreetAddress Bind()=>new(PublicName,Withheld){CompanyCue=CompanyCue};
    internal bool Valid(BookEdition book,Scene scene,ExchangeRule exchange)
    {
        bool Cited(int chapter,string line)=>StudioSource.Short(line,240) && line.Length>=6 &&
            book.Scenes.Any(s=>s.ViewpointId==FullBookCompiler.BaselineId && s.Chapter==chapter &&
                s.Passage.Contains(line,StringComparison.Ordinal));
        return RecognitionChapter>0 && RecognitionChapter<=scene.Chapter && DisclosureChapter>RecognitionChapter &&
            Cited(RecognitionChapter,RecognitionEvidence) && Cited(DisclosureChapter,DisclosureEvidence) &&
            StudioSource.Short(Rule,480) && Bind().Valid(book,scene,exchange);
    }
}

internal sealed record ProposedExchange(string TargetId,string Cue,string Appraisal,string Alternative,string Later,
    string Refusal,string Second,string Gesture,string Insist,string Apology,string Withdraw,string Explain,string PublicReply)
{
    public string? Request { get; init; }
    public ProposedConfrontation? FollowThrough { get; init; }
    public ProposedCapability? Capability { get; init; }
    public ProposedAddress? Address { get; init; }
    internal ExchangeRule Rule()=>new(TargetId,Cue,"demand","intimacy",Refusal,Second,Gesture,Insist,Apology,
        Withdraw,Explain,PublicReply);
    internal bool Valid(Scene scene)=>Rule().Valid(scene) && StudioSource.Short(Appraisal,480) &&
        StudioSource.Short(Alternative,480) && Appraisal!=Alternative && StudioSource.Short(Later,480) &&
        StudioSource.Short(Request,600);
}

internal sealed record ExchangeComparison(string Reply,string Pressed,string Apology,string Withdrawal,string Explained)
{
    internal JudgmentComparison? Judgment {get;init;}
    internal IReadOnlyList<LimitTrial> Timeline {get;init;}=[];
}
internal sealed record JudgmentComparison(bool Blocked,bool Known,string Amused,string Angry,
    string InCompany,string AngryInCompany,string? Informed,bool CanReach);
internal sealed record SpokenTrial(string Answer,bool Reported,bool? Blocked,bool? Known);

internal sealed partial class AgencyPlaytest
{
    private IReadOnlyList<LimitTrial> Timeline(Scene target,ProposedExchange proposal,CancellationToken token)
    {
        if (proposal.Capability is not {Earlier:{} prior} claim) return [];
        var trials=new List<LimitTrial>();
        foreach (var chapter in new[]{prior.FromChapter+1,claim.AppliesFrom ?? claim.SourceChapter,
            prior.ReleaseChapter-1,prior.ReleaseChapter+1,target.Chapter}.Distinct().Order())
        {
            token.ThrowIfCancellationRequested();
            // A chapter may also contain side conversations on this route.
            // Only a restored, reachable visit can establish a checkpoint.
            foreach (var scene in book.Scenes.Where(s=>s.Chapter==chapter && SameRoute(target,s) &&
                s.ReplyReturn==null && !s.Ending).OrderByDescending(s=>s.Id==target.Id).Take(4))
            {
                if (claim.At(book,scene) is not {} capability || Visits(scene,token).FirstOrDefault() is not {} visit)
                    continue;
                var result=capability.Evaluate(book,scene,EditionPlaytest.Restore(visit),proposal.TargetId);
                if (!result.Assessed) continue;
                trials.Add(new(chapter,result.Temporary,result.Permanent,result.Ongoing));
                break;
            }
        }
        return trials;
    }

    // Use a fresh route on each submission. A custom line never changes the
    // approved text, company, exposure history or the saved example.
    internal SpokenTrial? TrySpeech(ThemeAnnotation entry,string words,string? mood,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (words is not {Length:>=1 and <=600} || words.Any(char.IsControl) ||
            entry.Exchange is not {} proposal || !entry.Valid(book) ||
            mood is not (null or "angry" or "amused") || mood!=null && proposal.Capability==null)
            return null;
        var scene=book.FindScene(entry.Site.SceneId)!;
        var rule=proposal.Rule() with
        {Appraisal=proposal.Capability?.Bind(book,scene,proposal),Address=proposal.Address?.Bind()};
        bool reported=CharacterDialogue.IsCommandReport(words);
        if (!reported && CharacterDialogue.IsDirectUtterance(words))
        {
            try
            {
                if (CharacterDialogue.NaturalRequest(scene,words) is not {} direct || direct.Target!=rule.TargetId ||
                    direct.Mode!=null) return null;
                words=direct.Words;
            }
            catch (InvalidOperationException) { return null; }
        }
        var decision=scene.Actions.Single(a=>a.Id==entry.Site.ActionId);
        foreach (var before in DecisionVisits(scene,decision,token).Take(4))
        {
            token.ThrowIfCancellationRequested();
            var result=rule.Rehearse(book,EditionPlaytest.Restore(before),words,reported,mood);
            if (result==null || result.Turns[^1].Participation!=null ||
                SocialDynamics.Transcript(EditionPlaytest.Restore(result)) is not
                    {Exchange:{Stage:"opening",Decision:"decline"},Detail:{} answer}) continue;
            CapabilityFinding? finding=rule.Appraisal is {Capability:{} means} appraisal && appraisal.Claimed(words)
                ? means.Evaluate(book,scene,before,rule.TargetId) : null;
            return new(answer,reported,finding?.Blocked,finding?.KnownBlocked);
        }
        return null;
    }

    internal ExchangeComparison? CompareExchange(ThemeAnnotation entry,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (entry.Exchange is not {} proposal || !entry.Valid(book)) return null;
        var scene=book.FindScene(entry.Site.SceneId)!;
        var rule=proposal.Rule() with
        {Appraisal=proposal.Capability?.Bind(book,scene,proposal),Address=proposal.Address?.Bind()};
        var decision=scene.Actions.Single(a=>a.Id==entry.Site.ActionId);
        foreach (var before in DecisionVisits(scene,decision,token).Take(4))
        {
            token.ThrowIfCancellationRequested();
            var initial=rule.Rehearse(book,EditionPlaytest.Restore(before),proposal.Request!,true);
            if (initial==null || initial.Turns[^1].Participation!=null) continue;
            var restored=EditionPlaytest.Restore(initial);
            if (SocialDynamics.Transcript(restored) is not {Exchange:{Stage:"opening",Decision:"decline"},Detail:{} answer})
                continue;
            string? Try(string words,string stage)
            {
                if (rule.Rehearse(book,restored,words,false) is not {} after ||
                    after.Revision!=restored.Revision+1 || after.Turns[^1].Participation!=null ||
                    SocialDynamics.Transcript(EditionPlaytest.Restore(after)) is not {Exchange:{} receipt,Detail:{} line} ||
                    receipt.Stage!=stage || receipt.Previous!=initial.Revision) return null;
                return line;
            }
            JudgmentComparison? comparison=null;
            if (rule.Appraisal?.Capability is {} capability)
            {
                // Compare a hypothetical conversation alone with the cited
                // encounter. A real observer or channel restriction still wins.
                var alone=rule.Address?.CompanyCue==null ? rule :
                    rule with {Address=rule.Address with {CompanyCue=null}};
                string? Alternative(Reading visit,string mood,bool company=false)
                {
                    var variant=company ? rule : alone;
                    if (variant.Rehearse(book,visit,proposal.Request!,true,mood,company) is not {} branch ||
                        branch.Turns[^1].Participation!=null || SocialDynamics.Transcript(EditionPlaytest.Restore(branch)) is not
                        {Exchange.Decision:"decline",Detail:{} heard}) return null;
                    return heard;
                }
                var finding=capability.Evaluate(book,scene,before,rule.TargetId);
                var amused=Alternative(before,"amused");
                var angry=Alternative(before,"angry");
                var publicLine=Alternative(before,"amused",true);
                var stern=Alternative(before,"angry",true);
                if (amused==null || angry==null || angry==amused || publicLine==null || stern==null ||
                    rule.Address?.CompanyCue!=null && !answer.Contains(rule.PublicReply,StringComparison.Ordinal)) continue;
                string? informed=null;
                if (proposal.Capability?.Disclosure is {} disclosure)
                {
                    var told=EditionPlaytest.Restore(CharacterDialogue.Speak(book,before,rule.TargetId,disclosure,null).State);
                    if (!capability.Evaluate(book,scene,told,rule.TargetId).KnownBlocked ||
                        Alternative(told,"amused") is not {} response || response==amused ||
                        Alternative(told,"amused",true)!=publicLine || Alternative(told,"angry",true)!=stern) continue;
                    informed=response;
                }
                comparison=new(finding.Blocked,finding.KnownBlocked,amused,angry,publicLine,stern,informed,
                    ConfrontationAccess.CanContact(book,scene,before,rule.TargetId));
            }
            if (Try("I insist.","insist") is {} pressure && Try("I'm sorry.","apology") is {} regret &&
                Try("I take it back.","withdraw") is {} withdraw && Try("Let me explain.","explain") is {} explain)
                return new(answer,pressure,regret,withdraw,explain){Judgment=comparison,Timeline=Timeline(scene,proposal,token)};
        }
        return null;
    }
}
