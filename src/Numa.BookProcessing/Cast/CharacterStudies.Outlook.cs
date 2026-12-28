using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// Source-relative observations. The private arc describes the manuscript.
// No part of it is a starting personality level for a new reading.
public sealed record OutlookStudy(int Version,int Considered,int Incomplete,IReadOnlyList<OutlookArc> Arcs)
{
    public string EvidenceHash { get; init; } = "";
}
public sealed record OutlookArc(string ActorId,string? TowardId,string Topic,string Dimension,
    IReadOnlyList<OutlookPoint> Points);
public sealed record OutlookPoint(int Chapter,StudioEvidence Evidence,string Cue,int Delta);

internal static partial class CharacterStudies
{
    private const int OutlookActors = 16;
    private const int OutlookSources = 8;
    private sealed record OutlookPassage(int Chapter,StudioEvidence Evidence,Counterpart[] Others,int Weight);
    private sealed record OutlookPanel(Timeline Timeline,OutlookPassage[] Moments,int Priority);
    internal sealed record ShiftProposal(int Number,string Kind,string Topic,string Cue,string? Other=null);
    internal sealed record ShiftCheck(int Number,string Kind,string Cue);
    private sealed record ShiftReading([property:JsonConverter(typeof(LiteraryRows<ShiftProposal>))] List<ShiftProposal?> Rows);
    private sealed record ShiftReview([property:JsonConverter(typeof(LiteraryRows<ShiftCheck>))] List<ShiftCheck?> Rows);
    private sealed record ObservationShift(string Actor,string? Toward,string Topic,string Dimension,OutlookPoint Point);
    internal static IEnumerable<string> OutlookKinds => PerspectiveEvidence.OutlookDimensions
        .SelectMany(d => new[] { d+"-rises",d+"-falls" }).Append("unknown");

    private static async Task<OutlookStudy?> OutlookAsync(IReadOnlyDictionary<string,CharacterStudy> studies,
        IReadOnlyList<Timeline> roles,IReadOnlySet<StudioEvidence> citations,
        IReadOnlySet<(string Actor,StudioEvidence Evidence)> declined,string hash,StudioModelCalls writer,
        StudioModelCalls critic,IProgress<StudioProgress>? progress,CancellationToken token,string depth)
    {
        var panels = roles.Select(t => SelectOutlook(t,studies.GetValueOrDefault(t.Actor.Id),citations,declined))
            .OfType<OutlookPanel>().OrderByDescending(p => p.Priority)
            .ThenBy(p => p.Timeline.Actor.Id,StringComparer.Ordinal).Take(WholeBookHierarchy.Budget(depth)).ToArray();
        if (panels.Length == 0) return null;
        var arcs = new List<OutlookArc>();
        int considered = 0, incomplete = 0;
        foreach (var panel in panels)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Reviewing character outlook",considered,panels.Length,
                "Comparing changes and reversals in one character’s experience."));
            try { arcs.AddRange(await ExamineOutlookAsync(panel,writer,critic,token)); }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { incomplete++; }
            catch (InvalidDataException) when (writer.CacheOnlyMode || critic.CacheOnlyMode) { continue; }
            considered++;
        }
        if (considered == 0) return null;
        var study = new OutlookStudy(1,considered,incomplete,arcs.ToArray());
        return study with { EvidenceHash=OutlookHash(hash,study) };
    }

    private static async Task<OutlookArc[]> ExamineOutlookAsync(OutlookPanel panel,StudioModelCalls writer,
        StudioModelCalls critic,CancellationToken token)
    {
        var actor = panel.Timeline.Actor;
        var topics = OutlookTopics(panel.Timeline,panel.Moments);
        var passages = panel.Moments.Select((m,i) => new
        {
            number=i+1,m.Chapter,m.Evidence.Quote,
            topics=topics[i],people=m.Others.Select(p => p.Name).ToArray()
        }).ToArray();
        var proposal = await writer.ReadAsync<ShiftReading>("character outlook",StoryTask.Reasoning,OutlookPrompt,
            new { actor=actor.Name,passages },r => StudioSource.Require(r.Rows is { Count:<=OutlookSources },
                "Return at most one observation per numbered passage."),token,maxTokens:1100,singleAttempt:true,structured:true);
        var candidates = new Dictionary<int,ObservationShift>();
        foreach (var group in proposal.Rows.OfType<ShiftProposal>().GroupBy(r => r.Number))
        {
            if (group.Key < 1 || group.Key > passages.Length || group.Count() != 1) continue;
            var row = group.First();
            var m = panel.Moments[row.Number-1];
            string? other = null;
            if (!string.IsNullOrEmpty(row.Other))
            {
                var people = m.Others.Where(p => p.Name == row.Other).ToArray();
                if (people is not [var person]) continue;
                other = person.Id;
            }
            if (BindShift(actor.Id,other,m,row.Topic,row.Kind,row.Cue) is { } shift)
                candidates.Add(row.Number,shift);
        }
        ResolveSharedTopics(candidates);
        var repeated = Arcs(candidates.Values).SelectMany(a => a.Points).Select(p => p.Evidence).ToHashSet();
        if (repeated.Count == 0) return [];
        candidates = candidates.Where(p => repeated.Contains(p.Value.Point.Evidence)).ToDictionary();

        // The second reader sees the subject and direction of the relationship,
        // never the first reader's dimension, sign, interpretation or selected words.
        var questions = candidates.OrderBy(p => p.Key).Select(p => new
        {
            number=p.Key,p.Value.Point.Chapter,p.Value.Point.Evidence.Quote,p.Value.Topic,
            other=panel.Moments[p.Key-1].Others.FirstOrDefault(o => o.Id == p.Value.Toward)?.Name
        }).ToArray();
        var verdict = await critic.ReadAsync<ShiftReview>("character outlook review",StoryTask.Reasoning,
            OutlookCheckPrompt,new { actor=actor.Name,passages=questions },r =>
                StudioSource.Require(r.Rows is { Count:<=OutlookSources } &&
                    r.Rows.All(v => v != null && candidates.ContainsKey(v.Number)) &&
                    r.Rows.DistinctBy(v => v!.Number).Count() == r.Rows.Count,
                    "Use each printed number at most once."),token,maxTokens:900,singleAttempt:true,structured:true);
        var approved = new List<ObservationShift>();
        foreach (var (number,shift) in candidates.OrderBy(p => p.Key))
        {
            var check = verdict.Rows.SingleOrDefault(r => r!.Number == number);
            if (check == null || BindShift(actor.Id,shift.Toward,panel.Moments[number-1],shift.Topic,check.Kind,check.Cue)
                is not { } second || second.Dimension != shift.Dimension || second.Point.Delta != shift.Point.Delta) continue;
            approved.Add(shift);
        }
        return Arcs(approved);
    }

    private const string OutlookTask = """
        Read only the named actor's OWN experience. Classify a strengthening or weakening explicitly
        shown in each numbered quote. Use these exact kinds:
        confidence-rises or confidence-falls = belief in one's own ability (not actual ability)
        fear-rises or fear-falls = growing alarm or easing fear
        loyalty-rises or loyalty-falls = stronger or weaker allegiance
        boundary-rises or boundary-falls = firmer or less rigid personal or moral limit, never consent
        risk-rises or risk-falls = greater or lesser willingness to take a risk
        assertiveness-rises or assertiveness-falls = growing or fading readiness to speak up.
        For increasing or decreasing emotional vulnerability, determination or internal conflict use
        vulnerability, resolve or conflict plus -rises or -falls. Only when another named person is
        explicitly the target, use affection, respect, dependence, suspicion, resentment, obligation,
        influence, rivalry, admiration, authority, desire, cooperation or opposition plus -rises or -falls.
        Desire requires an explicit change in the actor's own attraction toward that person.
        Keep it independent of affection, authority, dependence, compliance and consent. Dress,
        physical reactions and participation cannot by themselves establish desire or permission.
        Direction is always from actor toward other. Distinguish shared goals from affection, competing
        interests from personal resentment, formal status from influence. Never assume reciprocity.
        Require an actual change in the actor's stance, not a diagnosis or a guess based on a role.
        Use unknown for a static trait, an isolated emotion, pressure, coercion, a change in
        circumstances alone, a report about another person, or an uncertain change. Do not equate
        compliance with willingness. Keep reversals. Cite a short exact, continuous phrase from
        quote showing the change as cue. Preserve names and spelling. Use only printed numbers.
        """;
    private const string OutlookPrompt = """
        NUMA_CHARACTER_OUTLOOK. Track changes over time. Return JSON with an array named rows.
        Each row has number, kind, topic, cue, other. Use one row per passage in order. For topic
        copy the SAME short recurring subject verbatim from each relevant quote, preferably from
        topics. For a change directed at a person copy their name from people into other.
        Otherwise use null. Do not label the mere presence of another person as a relationship.
        """ + "\n" + OutlookTask;
    private const string OutlookCheckPrompt = """
        NUMA_OUTLOOK_REVIEW. Independently judge every numbered passage. Return JSON with an array
        named rows. Each row has number, kind, cue. Use unknown if the printed topic or other
        person is wrong, the words show only an event or the actor has no clear change here.
        Check each passage on its own evidence. Reject hindsight and unsupported interpretations.
        Confidence concerns ability. A firmer refusal concerns a boundary. A change in willingness
        to run a danger concerns risk even when the character's skills remain the same.
        For cue, copy one uninterrupted phrase exactly. Keep every intervening word, including
        the topic and names. Never insert an ellipsis. A single clear verb can suffice.
        """ + "\n" + OutlookTask;
}
