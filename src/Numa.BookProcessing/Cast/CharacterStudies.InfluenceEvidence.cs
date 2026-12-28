using Numa.Core;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private static IEnumerable<Attempt> Attempts(IReadOnlyDictionary<string,CharacterStudy> studies,
        IReadOnlyDictionary<string,Timeline> timelines,IEnumerable<Timeline> roles,IReadOnlySet<StudioEvidence> citations)
    {
        var result = new List<Attempt>();
        foreach (var actor in roles)
        {
            if (!studies.TryGetValue(actor.Actor.Id,out var study) || study.Version < PolicyVersion) continue;
            foreach (var finding in UsableFindings(study))
            {
                if (finding is not { ActorObserved:true,Basis:"source",Aspect:"deceive" or "manipulate",Toward:{ } peer } ||
                    !timelines.TryGetValue(peer,out var recipient) || !citations.Contains(finding.Evidence)) continue;
                var origin = actor.Moments.FirstOrDefault(m => m.Observation.Evidence == finding.Evidence);
                if (origin is { Observed:true, Observation.Basis:"source" } && origin.Others.Any(p => p.Id == peer))
                    result.Add(new(actor,recipient,finding,origin));
            }
        }
        // Prefer a distinct interaction over repeated displays to the same person.
        return result.OrderByDescending(a => a.Finding.Perspective?.Kind == "pretends")
            .ThenByDescending(a => a.Finding.Perspective != null)
            .ThenByDescending(a => a.Origin.Observation.Importance)
            .ThenBy(a => a.Origin.Order).ThenBy(a => a.Origin.Offset)
            .DistinctBy(a => (a.Actor.Actor.Id,a.Recipient.Actor.Id,a.Finding.Perspective?.Topic));
    }

    private static Witness[] Witnesses(IReadOnlyDictionary<string,Timeline> timelines,
        IReadOnlyDictionary<string,CharacterStudy> studies,IReadOnlySet<StudioEvidence> citations,bool includeNarration)
    {
        var result = new List<Witness>();
        foreach (var (id,timeline) in timelines)
        {
            var blocked = studies.TryGetValue(id,out var study)
                ? study.Findings.Index().Where(p => p.Item.Basis == "hypothesis" || !Usable(study,p.Index))
                    .Select(p => p.Item.Evidence).ToHashSet() : [];
            foreach (var m in includeNarration ? timeline.Witnessed.Concat(timeline.Narrated) : timeline.Witnessed)
                if (citations.Contains(m.Observation.Evidence) && !blocked.Contains(m.Observation.Evidence))
                    result.Add(new(timeline.Actor,m));
        }
        return result.OrderBy(w => w.Moment.Order).ThenBy(w => w.Moment.Offset).ToArray();
    }

    private static bool Follows(Moment later,Moment earlier) =>
        later.Order > earlier.Order || later.Order == earlier.Order &&
        later.Offset >= earlier.Offset + earlier.Observation.Evidence.Quote.Length;

    private static Witness[] Related(Attempt attempt,Witness[] history)
    {
        var actor = attempt.Actor.Actor.Id;
        var recipient = attempt.Recipient.Actor.Id;
        var first = attempt.Origin;
        var topic = attempt.Finding.Perspective?.Topic;
        var eligible = new List<(Witness Entry,int Rank)>();
        foreach (var entry in history)
        {
            var m = entry.Moment;
            if (!Follows(m,first)) continue;
            bool pair = entry.Actor.Id == actor || entry.Actor.Id == recipient;
            bool contact = m.Others.Any(p => p.Id == actor || p.Id == recipient);
            bool subject = topic != null && m.Observation.Evidence.Quote.Contains(topic,StringComparison.OrdinalIgnoreCase);
            if (!contact && !(pair && subject)) continue;
            eligible.Add((entry,(pair ? 4 : 0)+(subject ? 6 : 0)+(contact ? 3 : 0)+m.Observation.Importance));
        }
        if (!eligible.Any(p => p.Entry.Actor.Id == actor || p.Entry.Actor.Id == recipient)) return [];
        // Reserve room for each principal and an explicitly involved third
        // party, even on a long route dominated by one character.
        int Role(Witness w) => w.Actor.Id == actor ? 0 : w.Actor.Id == recipient ? 1 : 2;
        var ranked = eligible.OrderByDescending(p => p.Rank).Select(p => p.Entry).ToArray();
        return ranked.GroupBy(Role).SelectMany(g => g.Take(3)).Concat(ranked)
            .DistinctBy(w => w.Moment.Observation.Evidence).Take(InfluenceSources)
            .OrderBy(w => w.Moment.Order).ThenBy(w => w.Moment.Offset).ToArray();
    }

    // A proposed belief may splice a report and a narrator's description
    // together. Only consider a complete, separately quoted clause if it
    // closes before the pretense and the recipient repeats it verbatim.
    private static string RepeatedClaim(Attempt target,Witness[] later,string belief,string cue,string subject)
    {
        var quote = target.Finding.Evidence.Quote;
        if (belief.Length is < 8 or > 240 || !PerspectiveEvidence.UniqueCue(quote,cue) ||
            !PerspectiveEvidence.UniqueCue(quote,subject) || !belief.StartsWith(subject,StringComparison.Ordinal)) return belief;
        int at = quote.IndexOf(cue,StringComparison.Ordinal);
        int end = quote[..at].LastIndexOfAny([',',';','—','，','；']);
        int start = quote.IndexOf(subject,StringComparison.Ordinal);
        if (end <= start || !string.IsNullOrWhiteSpace(quote[(end+1)..at])) return belief;
        var words = quote[start..end].TrimEnd();
        if (words == subject || !belief.StartsWith(words,StringComparison.Ordinal) ||
            !PerspectiveEvidence.UniqueCue(quote,words)) return belief;
        return later.Any(w => w.Actor.Id == target.Recipient.Actor.Id &&
            w.Moment.Others.Any(p => p.Id == target.Actor.Actor.Id) &&
            PerspectiveEvidence.UniqueCue(w.Moment.Observation.Evidence.Quote,words)) ? words : belief;
    }

    private static InfluenceEpisode? BindAttempt(Attempt target,string belief,string? topic,string? cue)
    {
        var f = target.Finding;
        if (topic == null || cue == null || !PerspectiveEvidence.Valid("pretends",topic,f.Evidence.Quote) ||
            !PerspectiveEvidence.UniqueCue(f.Evidence.Quote,cue) ||
            !PerspectiveEvidence.UniqueCue(f.Evidence.Quote,belief) ||
            belief == cue || belief == topic ||
            f.Perspective is { } p && (p.Topic != topic || p.Cue != cue)) return null;
        // A quotation can include both the proposed belief and the narrator's
        // description of the deception. Only an unambiguous literal clause
        // without that cue can go forward for independent approval.
        if (belief.Contains(cue,StringComparison.Ordinal))
        {
            var clauses = belief.Split([',',';','—','，','；'],StringSplitOptions.TrimEntries)
                .Where(c => c.Contains(topic,StringComparison.Ordinal) && !c.Contains(cue,StringComparison.Ordinal)).ToArray();
            if (clauses is not [var clause] || clause == topic ||
                !PerspectiveEvidence.UniqueCue(f.Evidence.Quote,clause)) return null;
            belief = clause;
        }
        return new(target.Actor.Actor.Id,target.Recipient.Actor.Id,topic,belief,new(f.Chapter,f.Evidence,cue),[]);
    }

    private static InfluenceStep? BindStep(InfluenceEpisode episode,Witness entry,string kind,string value,string cue)
    {
        var moment = entry.Moment;
        var observer = entry.Actor.Id;
        bool With(string id) => moment.Others.Any(p => p.Id == id);
        if (kind == null || !InfluenceCodes.TryGetValue(kind,out var values) || !values.Contains(value)) return null;
        bool supported = kind switch
        {
            "response" => observer == episode.RecipientId && (value != "heard" || With(episode.ActorId)),
            "trust" => observer == episode.RecipientId && With(episode.ActorId),
            "benefit" => true,
            "awareness" or "adaptation" => observer == episode.ActorId && With(episode.RecipientId),
            _ => false
        };
        var source = moment.Observation;
        return supported && PerspectiveEvidence.UniqueCue(source.Evidence.Quote,cue)
            ? new(kind,observer,value,new(source.Chapter,source.Evidence,cue)) : null;
    }

    private static string InfluenceHash(string sourceHash,InfluenceStudy study) =>
        study.Version == 1
            ? ManuscriptCast.Hash(new { sourceHash,study.Version,study.Considered,study.Incomplete,study.Episodes })
            : ManuscriptCast.Hash(new { sourceHash,study.Version,study.Considered,study.Incomplete,study.Episodes,study.FollowUp });

    private static bool ValidInfluence(InfluenceStudy review,string hash,IReadOnlyDictionary<string,Timeline> timelines,
        IReadOnlySet<StudioEvidence> citations,LiteraryReading reading)
    {
        if (review.Version is not (1 or 2) || review.Considered is <1 or >InfluenceLimit || review.Incomplete < 0 ||
            review.Incomplete > review.Considered || review.Episodes == null ||
            review.Episodes.Count > review.Considered-review.Incomplete ||
            review.FollowUp is { } count && (review.Version == 1 || count.Selected is < 1 or > ConsequenceLimit ||
                count.Compared > count.Selected || count.Added < 0 || count.Added > count.Compared) ||
            review.EvidenceHash != InfluenceHash(hash,review)) return false;
        var studies = timelines.Values.Where(t => t.Actor.Study != null).ToDictionary(t => t.Actor.Id,t => t.Actor.Study!);
        var attempts = Attempts(studies,timelines,timelines.Values,citations).ToArray();
        var history = Witnesses(timelines,studies,citations,includeNarration:review.Version == 2);
        var seen = new HashSet<(string,string,StudioEvidence)>();
        foreach (var episode in review.Episodes)
        {
            if (episode?.Attempt?.Evidence == null || episode.Steps is not { Count:<=InfluenceSteps } ||
                !seen.Add((episode.ActorId,episode.RecipientId,episode.Attempt.Evidence))) return false;
            var target = attempts.FirstOrDefault(t => t.Actor.Actor.Id == episode.ActorId &&
                t.Recipient.Actor.Id == episode.RecipientId && t.Finding.Evidence == episode.Attempt.Evidence);
            if (target == null || BindAttempt(target,episode.IntendedBelief,episode.Topic,episode.Attempt.Cue) is not { } bound ||
                bound.Attempt != episode.Attempt || bound.IntendedBelief != episode.IntendedBelief)
                return false;
            var later = review.Version == 1 ? Related(target,history) : FollowUps(target,history,reading);
            if (episode.Steps.Any(s => s?.Witness != null))
            {
                if (review.Version < 2 || episode.Steps.Any(s => s?.Citation?.Evidence == null)) return false;
                var allowed = Consequences(0,episode,target,later).ToArray();
                foreach (var step in episode.Steps.Where(s => s.Witness != null))
                    if (!allowed.Any(c => c.Source.Evidence == step.Citation.Evidence &&
                        step.ActorId == c.Person.Actor.Id && (step.Witness,step.Kind) switch
                        {
                            ("narrated","benefit") => !c.Person.Moment.Observed,
                            ("conduct","trust") => c.Person.Moment.Observed && step.ActorId == episode.RecipientId,
                            _ => false
                        })) return false;
            }
            int previous = -1;
            Moment? awareness = null;
            var kinds = new HashSet<(int,string)>();
            foreach (var step in episode.Steps)
            {
                if (step?.Citation?.Evidence == null) return false;
                int at = Array.FindIndex(later,w => w.Moment.Observation.Evidence == step.Citation.Evidence);
                if (at < 0 || at < previous || !kinds.Add((at,step.Kind)) ||
                    step.Kind == "adaptation" && (awareness == null || !Follows(later[at].Moment,awareness)) ||
                    !later[at].Moment.Observed && step.Witness != "narrated" ||
                    BindStep(episode,later[at],step.Kind,step.Value,step.Citation.Cue) != (step with { Witness=null }))
                    return false;
                if (step.Kind == "awareness") awareness ??= later[at].Moment;
                previous = at;
            }
        }
        return true;
    }
}
