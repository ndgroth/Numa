namespace Numa.Core;

public static partial class CharacterReality
{
    internal static bool ExposesPrivate(Scene scene,Reading state,Func<string?,bool> mentions)
    {
        foreach(var rule in scene.World?.Narrative ?? [])
            foreach(var text in new[]{rule.Text,rule.OnExpiry}.OfType<string>())
                if(mentions(text) && !state.ExperienceHistory.Any(e=>e.ActorId==scene.ViewpointId && e.Key==rule.Key &&
                    e.Narrative is { } known && (known.Line==text || known.Title==text)))return true;
        if (scene.World?.Reality is not { } rules) return false;
        var viewer = scene.ViewpointId;
        bool Unknown(string actor,string key,string? words)
        {
            if (!mentions(words)) return false;
            var evidence = Latest(state,viewer,key);
            // A second document or witness may use identical words. A known
            // quotation is safe even if another copy remains out of sight.
            if (scene.EvidenceUsers!=null && words!=null &&
                rules.Impressions.Any(c=>c.ObserverId==viewer && c.Text==words &&
                    SourceReceipt(scene,state,viewer,c.Key)?.Detail==words)) return false;
            // A retelling can quote an exact fragment of a longer record
            // already observed by this person. Do not hide the full record.
            if (rules.Claims!=null && words!=null && actor==viewer &&
                rules.Claims.Any(claim=>claim.ActorId==viewer && claim.Assertions.Any(a=>a.OmittedBy==key) &&
                    KnownMeasurement(scene,state,viewer,claim.Source,out var original) &&
                    (" "+StoryEngine.MatchText(original!.Detail)+" ").Contains(" "+StoryEngine.MatchText(words)+" ",StringComparison.Ordinal)))
                return false;
            return actor!=viewer || !Current(state,evidence) || evidence?.Detail!=words;
        }
        foreach (var (actor,key,words) in scene.CalculationLabels ?? [])
            if (Unknown(actor,key,words)) return true;
        foreach (var question in rules.Investigations ?? [])
            if ((question.ActorId!=viewer || SourceReceipt(scene,state,viewer,question.Trigger)==null) &&
                question.Alternatives.Any(a=>mentions(a.Text) || mentions(a.Counterexample))) return true;
        foreach (var i in rules.Impressions)
            if (Unknown(i.ObserverId,i.Key,i.Text) || Unknown(i.ObserverId,i.Key,i.Interpretation)) return true;
        foreach (var d in rules.Deductions)
            if (Unknown(d.ActorId,d.Key,d.Hypothesis) || Unknown(d.ActorId,d.Key,d.Conclusion) ||
                Unknown(d.ActorId,d.Key,d.Refutation)) return true;
        foreach (var m in rules.Reasoning)
            if (m.ActorId!=viewer && (mentions(m.Approach) || mentions(m.FavouredHypothesis))) return true;
        foreach (var f in rules.Dispositions)
            if (Unknown(f.ActorId,f.Key,f.Quiet) || Unknown(f.ActorId,f.Key,f.Strong)) return true;
        foreach (var g in rules.Groups)
        {
            var decision = Latest(state,viewer,g.Key);
            if (mentions(g.Interest) && decision==null || mentions(g.Divided) && decision?.State!="divided" ||
                mentions(g.Agreed) && decision?.State!="agreed") return true;
        }
        foreach (var link in rules.Reports)
            if (Unknown(link.ToId,link.Key,link.Report)) return true;
        return rules.Subtext.Any(s=>mentions(s.Intention));
    }
}
