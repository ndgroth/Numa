using System.Text.Json.Serialization;

namespace Numa.Core;

// The mapping and fact identifiers are private to the published story.
// The per-reader receipt contains only the text approved for that seat.
public sealed record SharedObservation(int Seat,string Fact,string Text);
public sealed record SharedObservationReceipt(int Section,int Minute,string Text);
public sealed record SharedResolution(int Minute,int RuleIndex,int[] Participants,string[] Added,string[] Removed);

public sealed partial record PairedStory
{
    private void ValidateWorld(SharedSection section,int index)
    {
        if (Version < 3)
        {
            if (section.DurationMinutes!=null || section.Rules?.Any(r=>r.Observations!=null)==true)
                throw new BookValidationException("Shared story time and observations require version 3.");
            return;
        }
        if (section.Ending ? section.DurationMinutes is not (null or 0) :
            section.DurationMinutes is not (>=0 and <=1440))
            throw new BookValidationException($"Invalid elapsed story time in shared section {index}.");
        foreach (var rule in section.Rules ?? [])
        {
            if (rule.Observations is not { } observations) continue;
            var seen=new HashSet<(int Seat,string Fact)>();
            if (observations.Length>Roles.Length*4 || observations.Any(o=>o==null ||
                (uint)o.Seat>=Roles.Length || !seen.Add((o.Seat,o.Fact)) ||
                !(rule.Add ?? []).Contains(o.Fact,StringComparer.Ordinal) &&
                !(rule.Remove ?? []).Contains(o.Fact,StringComparer.Ordinal) ||
                o.Text is not { Length:>0 and <=240 } || o.Text.Trim()!=o.Text || o.Text.Any(char.IsControl)))
                throw new BookValidationException($"Invalid audience, fact or wording in shared section {index}.");
        }
    }
}

public sealed partial record SharedReading
{
    [JsonInclude,JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    internal string? WorldFingerprint { get; init; }
    [JsonIgnore] public int Minute => Journal.LastOrDefault()?.Outcome?.Minute ?? 0;

    // Both live resolution and verification use the same first matching
    // rule. Re-adding an existing fact does not constitute a new observation.
    private static (SharedRule Rule,SharedResolution? Outcome) Resolve(SharedSection section,int?[] choices,
        int[]? unclaimed,HashSet<string> facts,int minute)
    {
        var rules=section.Rules!;
        int index=Array.FindIndex(rules,r=>r.Matches(choices,facts));
        if (index<0) throw new InvalidOperationException("The joint decision has no applicable outcome.");
        var rule=rules[index];
        SharedResolution? outcome=null;
        if (section.DurationMinutes is int elapsed)
        {
            var participants=Enumerable.Range(0,choices.Length)
                .Where(i=>choices[i]!=null && unclaimed?.Contains(i)!=true).ToArray();
            var added=(rule.Add ?? []).Where(id=>!facts.Contains(id)).Order(StringComparer.Ordinal).ToArray();
            var removed=(rule.Remove ?? []).Where(facts.Contains).Order(StringComparer.Ordinal).ToArray();
            outcome=new(checked(minute+elapsed),index,participants,added,removed);
        }
        facts.ExceptWith(rule.Remove ?? []);
        facts.UnionWith(rule.Add ?? []);
        return (rule,outcome);
    }

    public void RequireWorld(PairedStory story)
    {
        if (story.Version==3 ? !ReplayWorld(story,null,null) : WorldFingerprint!=null)
            throw new InvalidOperationException("The shared reading does not match the confirmed story.");
        CheckPreferences(story);
    }

    public IReadOnlyList<SharedObservationReceipt> ObservationsFor(PairedStory story,int seat)
    {
        if (story.Version!=3 || (uint)seat>=story.Roles.Length) return [];
        var observations=new List<SharedObservationReceipt>();
        return ReplayWorld(story,seat,observations) ? observations.AsReadOnly() : [];
    }

    // Shared sections form a strictly increasing journal of at most 255
    // transitions. Validate the entire chain before releasing any account.
    private bool ReplayWorld(PairedStory story,int? seat,List<SharedObservationReceipt>? observations)
    {
        int seats=story.Roles.Length;
        bool Roster(int[]? map) => map==null || map.Length==seats &&
            map.All(i=>(uint)i<seats) && map.Distinct().Count()==seats;
        if (string.IsNullOrEmpty(WorldFingerprint) || WorldFingerprint!=story.Fingerprint ||
            Journal==null || Journal.Length>=story.Sections.Length || Positions?.Length!=seats || !Roster(Readers))
            return false;
        int section=0,minute=0;
        var facts=new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Journal)
        {
            if (entry is not { First:0,Second:0,Choices:{ } choices,Outcome:{ } saved } ||
                entry.Section!=section || choices.Length!=seats || !Roster(entry.Readers)) return false;
            var opens=entry.UnclaimedSeats ?? [];
            var current=story.Sections[section];
            if (current.Ending || opens.Length>=seats || opens.Any(i=>(uint)i>=seats) ||
                !opens.SequenceEqual(opens.Distinct().Order())) return false;
            for (int i=0;i<seats;i++)
            {
                var view=current.Views[i];
                if (opens.Contains(i) ? choices[i]!=view.ResolveChoice(new(),true) :
                    view.Choices.Length==0 ? choices[i]!=null :
                    choices[i] is not int choice || (uint)choice>=view.Choices.Length) return false;
            }
            var (rule,expected)=Resolve(current,choices,opens,facts,minute);
            if (expected==null || saved.Minute!=expected.Minute || saved.RuleIndex!=expected.RuleIndex ||
                saved.Participants?.SequenceEqual(expected.Participants)!=true ||
                saved.Added?.SequenceEqual(expected.Added)!=true || saved.Removed?.SequenceEqual(expected.Removed)!=true)
                return false;
            minute=expected.Minute;
            // A later occupant, an open seat or the same reader playing a
            // different character cannot inherit an earlier private account.
            if (seat is int viewer && !opens.Contains(viewer) && entry.SeatFor(ReaderAt(viewer))==viewer)
                foreach (var observation in rule.Observations ?? [])
                    if (observation.Seat==viewer && (expected.Added.Contains(observation.Fact) ||
                        expected.Removed.Contains(observation.Fact)))
                        observations!.Add(new(section,minute,observation.Text));
            section=rule.To;
        }
        return section==Section && (Facts ?? []).SequenceEqual(facts.Order(StringComparer.Ordinal));
    }
}
