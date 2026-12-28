using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Private editorial evidence. The new encounter is an opportunity to
// reconsider an earlier question, never proof that the actor learned anything.
public sealed record GoalRevisit(int Order,int Chapter,string ContactId,string Question,string Purpose,
    int Delay,int MaxAgeMinutes,StudioEvidence Evidence,StudioEvidence Observation);

internal static partial class InitiativeReview
{
    private const int RevisitRuleCount=4;
    private const int RevisitLimit=2;
    private sealed record RevisitSite(int Index,Site Site,Contact Actor,Contact[] Contacts);
    private sealed record NextQuestion(string Contact,string Question,string Purpose,int Delay,int MaxAgeMinutes,
        string Evidence,string Observation);
    private sealed record LaterProposal(NextQuestion? Revisit);
    private sealed record LaterVerdict(string Actor,string Contact,string Aim,string Caution,string Visible,
        bool Persistent,bool Independent,bool Authorized,bool Private,bool Timing,bool Approved);

    private static RevisitSite[] RevisitSites(List<Site> sites,IReadOnlyList<IndependentGoal> goals)
    {
        if (goals.Count==0) return [];
        var selected=new List<RevisitSite>();
        foreach (var (index,goal) in goals.Index())
        {
            foreach (var site in sites)
            {
                if (site.Scene.Viewpoint!=goal.Viewpoint || site.Scene.Chapter<=goal.Chapter ||
                    site.Scene.Order<=goal.Order ||
                    site.People.FirstOrDefault(c=>c.Id==goal.ActorId) is not {} actor) continue;
                var existing=goals.FirstOrDefault(g=>g.Viewpoint==goal.Viewpoint &&
                    g.Order==site.Scene.Order && g.ActorId==goal.ActorId);
                if (existing!=null && existing.Topic!=goal.Topic) continue;
                // The actor, interlocutor and subject must occur together
                // in actual local narration. No earlier motive or answer is
                // passed to the later authoring request.
                var contacts=site.People.Where(c=>c.Id!=goal.ActorId && (existing==null || existing.SourceId==c.Id) &&
                    site.Passages.Any(p=>About(p.Quote,actor.Name,c.Name,goal.Topic))).ToArray();
                if (contacts.Length!=0) selected.Add(new(index,site,actor,contacts));
            }
        }
        return selected.OrderByDescending(s=>s.Site.Priority).ThenBy(s=>s.Site.Scene.Chapter)
            .ThenBy(s=>s.Site.Scene.Order).ThenBy(s=>goals[s.Index].Chapter)
            .DistinctBy(s=>(s.Site.Scene.Viewpoint,s.Site.Scene.Chapter,s.Actor.Id)).Take(RevisitLimit).ToArray();
    }

    private static bool About(string text,string actor,string contact,string topic) =>
        BookProjectImporter.ContainsPhrase(text,actor) && BookProjectImporter.ContainsPhrase(text,contact) &&
        BookProjectImporter.ContainsPhrase(text,topic);

    private static GoalRevisit? BindRevisit(RevisitSite later,IndependentGoal goal,NextQuestion row)
    {
        var site=later.Site;
        static bool Text(string? value,int limit) => value is { Length:>=6 } && value.Length<=limit &&
            value==value.Trim() && value.Any(char.IsLetter) && !value.Any(char.IsControl);
        if (later.Contacts.FirstOrDefault(p=>p.Name==row.Contact) is not {} contact ||
            row.Delay is <1 or >1440 || row.MaxAgeMinutes is <1 or >525600 || row.MaxAgeMinutes<row.Delay ||
            !Text(row.Purpose,240) || !Text(row.Evidence,240) || !Text(row.Observation,240) ||
            !About(row.Evidence,later.Actor.Name,contact.Name,goal.Topic) ||
            !BookProjectImporter.ContainsPhrase(row.Observation,goal.Topic) ||
            !Inquiry.ValidQuestion(row.Question) || !BookProjectImporter.ContainsPhrase(row.Question,goal.Topic) ||
            StoryEngine.MatchText(row.Question)==StoryEngine.MatchText(goal.Question) ||
            goal.AlternateQuestion!=null && StoryEngine.MatchText(row.Question)==StoryEngine.MatchText(goal.AlternateQuestion) ||
            site.Scene.Passage.Contains(row.Question,StringComparison.Ordinal) ||
            row.Evidence.Contains(row.Observation,StringComparison.Ordinal) ||
            row.Observation.Contains(row.Evidence,StringComparison.Ordinal) ||
            row.Observation.Contains(row.Purpose,StringComparison.OrdinalIgnoreCase) ||
            row.Observation.Contains(goal.Objective,StringComparison.OrdinalIgnoreCase) ||
            new[] { row.Purpose,row.Evidence,row.Observation,goal.Objective,goal.Observation.Quote }
                .Any(text=>row.Question.Contains(text,StringComparison.OrdinalIgnoreCase))) return null;

        StudioEvidence? Exact(string text)
        {
            if (!LiteraryCue.Anchored(site.Scene.Passage,text)) return null;
            var hits=site.Passages.Where(p=>LiteraryCue.Anchored(p.Quote,text)).Take(2).ToArray();
            return hits is [var match] ? new(match.ParagraphId,text) : null;
        }
        if (Exact(row.Evidence) is not {} evidence || Exact(row.Observation) is not {} clue) return null;
        return new(site.Scene.Order,site.Scene.Chapter,contact.Id,row.Question,row.Purpose,
            row.Delay,row.MaxAgeMinutes,evidence,clue);
    }

    private static bool ValidRevisit(RevisitSite[] sites,int index,IndependentGoal goal,GoalRevisit visit)
    {
        var later=sites.FirstOrDefault(s=>s.Index==index && s.Site.Scene.Viewpoint==goal.Viewpoint &&
            s.Site.Scene.Order==visit.Order && s.Actor.Id==goal.ActorId);
        return later!=null && later.Contacts.FirstOrDefault(c=>c.Id==visit.ContactId) is {} contact &&
            visit.Evidence!=null && visit.Observation!=null &&
            BindRevisit(later,goal,new(contact.Name,visit.Question,visit.Purpose,visit.Delay,
                visit.MaxAgeMinutes,visit.Evidence.Quote,visit.Observation.Quote))==visit;
    }

    private static async Task ReviewRevisitsAsync(List<Site> sites,List<IndependentGoal> goals,int room,
        StudioModelCalls writer,StudioModelCalls critic,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        if (room<RevisitRuleCount) return;
        var candidates=RevisitSites(sites,goals);
        foreach (var (position,later) in candidates.Index())
        {
            token.ThrowIfCancellationRequested();
            if (room<RevisitRuleCount) break;
            var goal=goals[later.Index];
            var site=later.Site;
            var input=new { site.Viewpoint,actor=later.Actor.Name,goal.Topic,
                contacts=later.Contacts.Select(c=>c.Name),passages=site.Passages.Select(e=>e.Quote) };
            progress?.Report(new("Checking later encounters",position,candidates.Length,
                $"Reviewing an earlier question in section {site.Scene.Chapter}."));
            try
            {
                var response=await writer.ReadAsync<LaterProposal>("later goal",StoryTask.Reasoning,RevisitPrompt,
                    input,r=>StudioSource.Require(r.Revisit==null || BindRevisit(later,goal,r.Revisit)!=null,
                        "Use a cited conflict, a separate local clue and an eligible contact."),
                    token,maxTokens:720,singleAttempt:true,structured:true);
                if (response.Revisit is not {} proposal || BindRevisit(later,goal,proposal) is not {} visit) continue;
                var verdict=await critic.ReadAsync<LaterVerdict>("later goal review",StoryTask.Reasoning,RevisitReview,
                    new { input,proposal },_=>{},token,maxTokens:450,singleAttempt:true,structured:true);
                if (verdict is not { Approved:true,Persistent:true,Independent:true,Authorized:true,Private:true,Timing:true } ||
                    verdict.Actor!=later.Actor.Name || verdict.Contact!=proposal.Contact ||
                    !PerspectiveEvidence.SupportsCue(visit.Evidence.Quote,goal.Topic,verdict.Aim) ||
                    !PerspectiveEvidence.SupportsCue(visit.Evidence.Quote,goal.Topic,verdict.Caution) ||
                    !PerspectiveEvidence.SupportsCue(visit.Observation.Quote,goal.Topic,verdict.Visible) ||
                    !PerspectiveEvidence.UniqueCue(visit.Evidence.Quote,verdict.Aim) ||
                    !PerspectiveEvidence.UniqueCue(visit.Evidence.Quote,verdict.Caution) ||
                    !PerspectiveEvidence.UniqueCue(visit.Observation.Quote,verdict.Visible)) continue;
                int aim=visit.Evidence.Quote.IndexOf(verdict.Aim,StringComparison.Ordinal);
                int caution=visit.Evidence.Quote.IndexOf(verdict.Caution,StringComparison.Ordinal);
                if (aim<caution+verdict.Caution.Length && caution<aim+verdict.Aim.Length) continue;
                goals[later.Index]=goal with { Revisits=[..goal.Revisits ?? [],visit] };
                room-=RevisitRuleCount;
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                writer.CacheOnlyMode || critic.CacheOnlyMode)
            {
                // Incomplete attribution never removes a previously approved inquiry.
            }
        }
    }

    private const string RevisitPrompt="""
        NUMA_REVISIT_GOAL. The named actor previously sought information about topic. The viewpoint is
        a separate observer. Read the current passages alone to decide if that continuing purpose is at
        stake now. Can the actor ask a listed contact or investigate, and if they already know, plausibly
        share a permitted answer with that same person or withhold it? Require a competing reason for caution.
        Do not assume the actor found the answer. Reject prior dialogue, mere presence or an unrelated mention.
        Return {"revisit":null} if uncertain. Otherwise supply revisit with these fields:
        contact is the exact name of a listed person. In question write a short direct question containing
        the topic and no answer, claims or private motives. Purpose is a private interpretation of the
        conflicting aims supported here. Evidence must be one verbatim local narrative clause or sentence
        naming actor, contact, topic, purpose and caution. Observation must be a separate verbatim physical
        clue containing the topic, never a thought, speech or report. Propose delay in story minutes
        from 1 to 1440 and maxAgeMinutes, the credible lifetime of the earlier goal in minutes, at least
        delay and at most 525600. Use the book's language and at most 240 characters per text field.
        """;
    private const string RevisitReview="""
        NUMA_REVISIT_GOAL_REVIEW. Read the supplied passages independently before testing the proposal.
        Return actor and contact with their exact names. Copy two different non-overlapping exact phrases
        of 3 to 120 characters from evidence into aim and caution. They must show why this actor would
        continue seeking the topic and why they might choose discretion. In visible quote a distinct
        physical detail from observation. Never use just the topic or a name as proof.
        Judge each boolean separately. Persistent requires a current reason to revisit the same matter.
        Independent requires the actor can choose to ask this contact or visibly check the cited clue.
        Authorized requires that it is plausible to volunteer an authorized report about this topic to
        this contact if one is ever obtained, or to stay silent. Private requires no disclosure of a
        confidence, hidden reason, unseen event or assumed answer. Timing requires credible delays and
        lifetime without forced cooperation, invented travel, imposed promises or decisions by the reader.
        Approved requires all of these and natural new wording. Mark uncertainty false.
        """;
}
