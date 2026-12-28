namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private enum InfluenceRole { Speaker, Recipient, Other }
    private sealed record FollowUp(Witness Entry,InfluenceRole Role,bool Contact,bool Subject,int Distance)
    {
        internal LiteraryObservation Observation => Entry.Moment.Observation;
    }

    // A reviewed connection can locate a later passage even after the
    // vocabulary changes. It never grants anyone a perspective or a verdict.
    private static Dictionary<StudioEvidence,int> ReviewDistances(StudioEvidence origin,LiteraryReading reading)
    {
        var links = (reading.Reviews ?? []).Take(LiteraryAnalysis.ReviewLimit)
            .Where(r => r is { Decision:"accept" or "arc", Earlier:not null, Later:not null })
            .ToLookup(r => r.Earlier,r => r.Later);
        var distances = new Dictionary<StudioEvidence,int> { [origin]=0 };
        var pending = new Queue<StudioEvidence>();
        pending.Enqueue(origin);
        while (pending.TryDequeue(out var earlier))
            foreach (var later in links[earlier])
                if (distances.TryAdd(later,distances[earlier]+1)) pending.Enqueue(later);
        return distances;
    }

    private static Witness[] FollowUps(Attempt attempt,Witness[] history,LiteraryReading reading)
    {
        var actor = attempt.Actor.Actor.Id;
        var recipient = attempt.Recipient.Actor.Id;
        var topic = attempt.Finding.Perspective?.Topic;
        var distances = ReviewDistances(attempt.Finding.Evidence,reading);
        var eligible = new List<FollowUp>();
        foreach (var entry in history)
        {
            var moment = entry.Moment;
            if (moment.Observation.Basis != "source" || !Follows(moment,attempt.Origin)) continue;
            var role = entry.Actor.Id == actor ? InfluenceRole.Speaker :
                entry.Actor.Id == recipient ? InfluenceRole.Recipient : InfluenceRole.Other;
            bool contact = moment.Others.Any(p => p.Id == actor || p.Id == recipient);
            if (role == InfluenceRole.Other ? !contact : !moment.Observed) continue;
            var evidence = moment.Observation.Evidence;
            bool subject = topic != null && evidence.Quote.Contains(topic,StringComparison.OrdinalIgnoreCase);
            int distance = distances.GetValueOrDefault(evidence,int.MaxValue);
            if (contact || subject || distance != int.MaxValue)
                eligible.Add(new(entry,role,contact,subject,distance));
        }

        // A named bystander cannot displace an actual observer. For an
        // unattributed event, never choose between possible beneficiaries.
        var ordered = eligible.GroupBy(c => c.Observation.Evidence)
            .Select(g => g.FirstOrDefault(c => c.Entry.Moment.Observed) ?? (g.Count() == 1 ? g.First() : null))
            .OfType<FollowUp>().OrderBy(c => c.Entry.Moment.Order).ThenBy(c => c.Entry.Moment.Offset).ToArray();
        if (!ordered.Any(c => c.Role != InfluenceRole.Other)) return [];
        if (ordered.Length <= InfluenceSources) return ordered.Select(c => c.Entry).ToArray();

        // Reserve evidence of a reversal at either end of the relationship,
        // including a late suspicion followed by a change in conduct. Leave
        // space for the middle of a long exchange and for other participants.
        var ranked = ordered.OrderBy(c => c.Distance).ThenByDescending(c => c.Subject)
            .ThenByDescending(c => c.Contact).ThenByDescending(c => c.Observation.Importance).ToArray();
        var principals = ordered.Where(c => c.Role != InfluenceRole.Other).ToArray();
        var endpoints = principals.GroupBy(c => c.Role).SelectMany(g => StudioSource.Sample(g.ToArray(),2));
        var trust = principals.Where(c => c.Role == InfluenceRole.Recipient && c.Contact &&
            c.Observation.Kind == "relationship").ToArray();
        var beliefs = principals.Where(c => c.Observation.Kind is "belief" or "revelation").ToArray();
        // A report and the listener's first judgment may be separate.
        // Keep both before looking for a subsequent reversal.
        var uptake = beliefs.Where(c => c.Role == InfluenceRole.Recipient).Take(2);
        var changes = beliefs.GroupBy(c => c.Role).Select(g => g.Last());
        var chapters = ordered.DistinctBy(c => c.Observation.Chapter).ToArray();
        var selected = ranked.Where(c => c.Distance != int.MaxValue).Take(4)
            .Concat(ranked.DistinctBy(c => c.Role)).Concat(endpoints)
            .Concat(StudioSource.Sample(trust,2)).Concat(changes).Concat(uptake)
            .Concat(StudioSource.Sample(chapters,5)).Concat(ranked)
            .Select(c => c.Observation.Evidence).Distinct().Take(InfluenceSources).ToHashSet();
        return ordered.Where(c => selected.Contains(c.Observation.Evidence)).Select(c => c.Entry).ToArray();
    }
}
