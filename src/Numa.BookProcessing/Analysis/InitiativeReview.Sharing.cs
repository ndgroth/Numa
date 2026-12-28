using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

internal static partial class InitiativeReview
{
    internal sealed record SharingAnswer(int Number,string Mode,string Recipient,string Evidence,
        string? Other=null,string? Additional=null);
    private sealed record SharingReading(
        [property:JsonConverter(typeof(LiteraryRows<SharingAnswer>))] List<SharingAnswer?> Rows);
    internal static readonly string[] SharingModes = ["single","chain","rivals","none"];

    private static Contact[] Recipients(Site site,IndependentGoal goal) =>
        site.People.Where(c => c.Id != goal.ActorId && c.Id != goal.SourceId && c.Id != goal.AlternateId).ToArray();

    // A name alone is not an instruction to tell someone. Both readers
    // must independently attribute the same direction to the local text.
    private static SharingPlan? BindSharing(Site site,IndependentGoal goal,SharingAnswer row)
    {
        if (row.Mode is not ("single" or "chain" or "rivals")) return null;
        var contacts = Recipients(site,goal);
        var first = contacts.SingleOrDefault(p => p.Name == row.Recipient);
        if (first == null) return null;
        var actor = site.People.Single(p => p.Id == goal.ActorId);
        StudioEvidence? Citation(string? phrase,Contact from,Contact to)
        {
            if (phrase is not { Length: >= 6 and <= 240 } || phrase == to.Name ||
                !BookProjectImporter.ContainsPhrase(phrase,to.Name) ||
                !LiteraryCue.Anchored(site.Scene.Passage,phrase)) return null;
            var located = site.Passages.Where(e => LiteraryCue.Anchored(e.Quote,phrase) &&
                BookProjectImporter.ContainsPhrase(e.Quote,from.Name) &&
                BookProjectImporter.ContainsPhrase(e.Quote,goal.Topic)).ToArray();
            return located is [var match] ? new(match.ParagraphId,phrase) : null;
        }
        var evidence = Citation(row.Evidence,actor,first);
        if (evidence == null) return null;
        var plan = new SharingPlan(first.Id,goal.RetryAfter,evidence);
        if (row.Mode == "single") return string.IsNullOrEmpty(row.Other) &&
            string.IsNullOrEmpty(row.Additional) ? plan : null;
        var other = contacts.SingleOrDefault(p => p.Name == row.Other);
        if (other == null || other.Id == first.Id) return null;
        // A single statement may explicitly name both sides. A name alone
        // cannot establish a second link in a chain.
        var quote = row.Mode == "rivals" && (string.IsNullOrEmpty(row.Additional) || row.Additional == other.Name) &&
            BookProjectImporter.ContainsPhrase(evidence.Quote,other.Name) ? evidence.Quote : row.Additional;
        if (Citation(quote,row.Mode == "chain" ? first : actor,other) is not { } additional) return null;
        return row.Mode == "chain" ?
            plan with { NextId=other.Id,NextEvidence=additional,NextDelay=goal.RetryAfter } :
            plan with { RivalId=other.Id,RivalEvidence=additional };
    }

    private static bool ValidSharing(Site site,IndependentGoal goal,SharingPlan plan)
    {
        string? Name(string? id) => site.People.FirstOrDefault(c => c.Id == id)?.Name;
        if (plan.Evidence == null || Name(plan.RecipientId) is not { } recipient) return false;
        var mode = plan.NextId != null ? "chain" : plan.RivalId != null ? "rivals" : "single";
        var row = new SharingAnswer(1,mode,recipient,plan.Evidence.Quote,Name(plan.NextId ?? plan.RivalId),
            (plan.NextEvidence ?? plan.RivalEvidence)?.Quote);
        return BindSharing(site,goal,row) == plan;
    }

    private static async Task ReviewSharingAsync(Site[] sites,List<IndependentGoal> goals,int room,
        StudioModelCalls writer,StudioModelCalls critic,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        var selected = goals.Index().Where(p => RuleCount(p.Item) <= room)
            .Select(p => (p.Index,Goal:p.Item,Site:sites.Single(s =>
                s.Scene.Order == p.Item.Order && s.Scene.Viewpoint == p.Item.Viewpoint)))
            .Where(item => Recipients(item.Site,item.Goal).Length > 0).ToArray();
        if (selected.Length == 0) return;
        progress?.Report(new("Checking who might pass on news",0,selected.Length,
            "Looking for a stated reason to tell another person and checking competing loyalties."));
        var exchanges = selected.Select((s,i) =>
        {
            var recipients = Recipients(s.Site,s.Goal).Select(c => c.Name).ToArray();
            var passages = s.Site.Passages.SelectMany(p => FullBookCompiler.Sentences(p.Quote))
                .Where(sentence => recipients.Any(name => BookProjectImporter.ContainsPhrase(sentence,name))).ToArray();
            // An earlier question may concern only the investigator and
            // source. Include it here only when it also names a beneficiary.
            var aim = s.Goal.Evidence.Quote;
            return new
            {
                number=i+1,actor=s.Site.People.Single(c => c.Id == s.Goal.ActorId).Name,s.Goal.Topic,
                statedAim=recipients.Any(name => BookProjectImporter.ContainsPhrase(aim,name)) ? aim : null,
                recipients,passages
            };
        }).ToArray();

        async Task<Dictionary<int,SharingPlan>> ReadAsync(StudioModelCalls calls,string stage,string prompt)
        {
            var reading = await calls.ReadAsync<SharingReading>(stage,StoryTask.Reasoning,prompt,new { exchanges },
                v => StudioSource.Require(v.Rows is { Count: <= Limit },"Use one row per exchange."),
                token,maxTokens:950,singleAttempt:true,structured:true);
            var results = new Dictionary<int,SharingPlan>();
            foreach (var group in reading.Rows.OfType<SharingAnswer>().GroupBy(r => r.Number))
            {
                if (group.Key <= 0 || group.Key > selected.Length || group.Count() != 1) continue;
                var s = selected[group.Key-1];
                if (BindSharing(s.Site,s.Goal,group.First()) is { } plan) results[s.Index] = plan;
            }
            return results;
        }

        try
        {
            var proposed = await ReadAsync(writer,"report recipients",SharingPrompt);
            if (proposed.Count == 0) return;
            var checkedPlans = await ReadAsync(critic,"report recipient review",SharingCheck);
            foreach (var (index,plan) in proposed.OrderBy(p => p.Key))
            {
                if (!checkedPlans.TryGetValue(index,out var check)) continue;
                // The order of two competing beneficiaries is immaterial.
                bool agrees = plan.RecipientId == check.RecipientId && plan.NextId == check.NextId &&
                    plan.RivalId == check.RivalId || plan.RivalId == check.RecipientId && plan.RecipientId == check.RivalId;
                if (!agrees) continue;
                var goal = goals[index];
                var extended = goal with { Sharing=plan };
                var extra = RuleCount(extended)-RuleCount(goal);
                if (extra > room) continue;
                goals[index] = extended;
                room -= extra;
            }
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex) ||
            writer.CacheOnlyMode || critic.CacheOnlyMode)
        {
            // An unsupported transfer cannot erase the original approved inquiry.
        }
    }

    private const string SharingTask = """
        For each numbered exchange decide whether the actor would have a reason to pass
        on a future answer about topic to one of the eligible recipients. A reason can be
        a promise, a stated plan to inform someone, or an explicit choice between two people.
        Read the full stated aim. If the actor plans to ask someone and then tell a third
        person the answer, identify the third person as recipient, never the source.
        Only use names from recipients. Mere presence, a job, curiosity, asking for information
        or being mentioned is insufficient. Omit private information and completed exchanges.
        Use mode single for an explicit intention to tell one recipient. Use chain only if
        the first recipient also intends to pass the news to a second named recipient.
        Use rivals when the actor can help either of two named people by sharing but cannot
        help both. Neither person needs to have been chosen yet. The future decision is open.
        For evidence copy a continuous exact clause from passages containing the first
        recipient's name. Do not copy the stated aim unless it also names that recipient.
        For chain or rivals copy the other name into other and a separate exact clause
        containing that person's name into additional. A single clause naming both rivals can
        be copied for both fields. Otherwise other and additional are null.
        Return one JSON object with an array named rows. Each row has number, mode, recipient,
        evidence, other and additional. If no sharing is supported return {"rows":[]}.
        Never invent words.
        """;
    private const string SharingPrompt = "NUMA_REPORT_RECIPIENTS. Read for explicit commitments.\n"+SharingTask;
    private const string SharingCheck = """
        NUMA_REPORT_REVIEW. Independently identify who would receive news from whom. Reject
        uncertain names, hypothetical bystanders, confidential disclosures and the wrong direction.
        """+"\n"+SharingTask;
}
