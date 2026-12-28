using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AmbitionReview
{
    private static bool Named(string text,string name) => text.Contains(name,StringComparison.Ordinal) &&
        BookProjectImporter.ContainsPhrase(text,name);

    private static bool Text(string? text,int max=240) => text is { Length:>0 } && text.Length<=max &&
        text==text.Trim() && text.Any(char.IsLetterOrDigit) && !text.Any(char.IsControl) &&
        !SpeechAttribution.QuotationRanges(text).Any();

    private static StudioEvidence? Exact(AdaptedScene scene,StudioEvidence[] citations,string quote)
    {
        if (!Text(quote) || !LiteraryCue.Anchored(scene.Passage,quote)) return null;
        var ids=citations.Where(c=>LiteraryCue.Anchored(c.Quote,quote)).Select(c=>c.ParagraphId).Distinct().Take(2).ToArray();
        return ids is [var id] ? new(id,quote) : null;
    }

    private static bool Overlap(AmbitionPlan prior,AmbitionPlan next) =>
        prior.First.ActorId==next.First.ActorId || prior.First.ActorId==next.Second.ActorId ||
        prior.Second.ActorId==next.First.ActorId || prior.Second.ActorId==next.Second.ActorId ||
        StudioSource.Key(prior.Resource)==StudioSource.Key(next.Resource) ||
        prior.Viewpoint==next.Viewpoint && prior.Order==next.Order;

    private static bool Commands(AdaptedScene scene,PreparedTurn first,PreparedTurn second)
    {
        var pair=new PreparedExploration(first,second);
        if (!pair.IsValid || !pair.Phrases().All(p=>Text(p,110)) ||
            !Text(first.Passage) || !Text(second.Passage)) return false;
        var used=scene.Choices.SelectMany(c=>new[]{c.Label,c.CallbackLabel}
            .Concat((c.Phrasings ?? []).Select(p=>p.Phrase))).Concat(scene.Exploration?.Phrases() ?? [])
            .Concat(scene.AdditionalExploration?.Phrases() ?? []).Select(StoryEngine.MatchText)
            .ToHashSet(StringComparer.Ordinal);
        return pair.Phrases().All(phrase=>StoryEngine.MatchText(phrase) is {Length:>0} key && used.Add(key));
    }

    private static IEnumerable<string> VisibleWords(AmbitionSide side)
    {
        yield return side.Claim;
        yield return side.Assist;
        yield return side.Withdraw;
        yield return side.Trace;
        yield return side.Encourage.Passage;
        yield return side.Followup.Passage;
        foreach (var phrase in new PreparedExploration(side.Encourage,side.Followup).Phrases())
            yield return phrase;
    }

    private static bool PrivateReadings(AmbitionPlan earlier,AmbitionPlan later,IReadOnlyList<string> readings)
    {
        AmbitionSide[] actors=[earlier.First,earlier.Second,later.First,later.Second];
        var aims=actors.Select(s=>s.Aim).DistinctBy(StudioSource.Key);
        var privateText=readings.Concat(aims).Select(s=>" "+StudioSource.Key(s)+" ").ToArray();
        return privateText.Distinct(StringComparer.Ordinal).Count()==privateText.Length &&
            actors.SelectMany(VisibleWords).Select(text=>" "+StudioSource.Key(text)+" ")
                .All(text=>!privateText.Any(reason=>text.Contains(reason,StringComparison.Ordinal)));
    }

    private static AmbitionPlan? Resolve(Site site,Plan idea,StudioDraft draft)
    {
        if (idea is not {Delay:>=1 and <=60,First:{} a,Second:{} b} || !Text(idea.Resource,64) ||
            idea.Resource.Length<3 || Exact(site.Origin,site.Opening,idea.Scarcity) is not {} resource ||
            Exact(site.Later,site.Remaining,idea.Return) is not {} later ||
            !BookProjectImporter.ContainsPhrase(idea.Scarcity,idea.Resource) ||
            !BookProjectImporter.ContainsPhrase(idea.Return,idea.Resource) ||
            StudioSource.Key(idea.Scarcity)==StudioSource.Key(idea.Return) ||
            !Text(a.Actor,120) || !Text(b.Actor,120) || a.Actor==b.Actor ||
            !Commands(site.Origin,a.Encourage,b.Encourage) ||
            !Commands(site.Later,a.Followup,b.Followup)) return null;

        AmbitionSide? Side(Suggestion side,Suggestion other)
        {
            if (site.People.FirstOrDefault(p=>p.Name==side.Actor) is not {} actor ||
                Exact(site.Origin,site.Opening,side.Evidence) is not {} proof || !Named(side.Evidence,actor.Name) ||
                !Text(side.Aim) || !Text(side.Claim) || !Text(side.Assist) || !Text(side.Withdraw) || !Text(side.Trace) ||
                !Named(side.Encourage.Label,actor.Name) || !Named(side.Encourage.Passage,actor.Name) ||
                !Named(side.Claim,actor.Name) || !Named(side.Assist,actor.Name) || !Named(side.Assist,other.Actor) ||
                !Named(side.Withdraw,actor.Name)) return null;
            return new(actor.Id,proof,side.Aim,side.Encourage,side.Claim,side.Assist,side.Withdraw,side.Trace,side.Followup);
        }
        if (Side(a,b) is not {} left || Side(b,a) is not {} right ||
            StudioSource.Key(a.Aim)==StudioSource.Key(b.Aim) || StudioSource.Key(a.Evidence)==StudioSource.Key(b.Evidence))
            return null;

        var words=VisibleWords(left).Concat(VisibleWords(right)).Select(StudioSource.Key).ToArray();
        var profiles=draft.Cast.Where(p=>p.Id==site.Origin.Viewpoint || p.Id==left.ActorId || p.Id==right.ActorId)
            .SelectMany(p=>new[] {p.Motivation,p.PrivateProfile}).Where(text=>text is { Length:>=12 and <=240 });
        var reserved=new[] {a.Aim,b.Aim,a.Evidence,b.Evidence,idea.Return,idea.Scarcity}
            .Concat(profiles).Concat(draft.Setting.ExcludedTerms)
            .Where(s=>!string.IsNullOrWhiteSpace(s)).Select(s=>" "+StudioSource.Key(s)+" ").ToArray();
        var all=words.Select(w=>" "+w+" ").ToArray();
        if (words.Distinct(StringComparer.Ordinal).Count()!=words.Length ||
            reserved.Any(s=>all.Any(w=>w.Contains(s,StringComparison.Ordinal))) ||
            site.Origin.Passage.Contains(a.Trace,StringComparison.Ordinal) ||
            site.Origin.Passage.Contains(b.Trace,StringComparison.Ordinal) ||
            site.Later.Passage.Contains(a.Trace,StringComparison.Ordinal) ||
            site.Later.Passage.Contains(b.Trace,StringComparison.Ordinal)) return null;

        static object Context(AdaptedScene scene) => new
        {
            scene.Order,scene.Chapter,scene.Viewpoint,scene.Location,scene.PlaceId,scene.Passage,
            scene.Present,scene.Participants,scene.Evidence,scene.Choices,scene.Exploration,scene.AdditionalExploration
        };
        return new(site.Origin.Viewpoint,site.Origin.Order,site.Origin.Chapter,site.Later.Order,site.Later.Chapter,
            idea.Resource,resource,later,left,right,idea.Delay)
        {
            SiteHash=ManuscriptCast.Hash(new {site.Viewpoint,site.People,site.Opening,site.Remaining,
                origin=Context(site.Origin),later=Context(site.Later)})
        };
    }

    internal static IReadOnlyList<string> Problems(StudioDraft draft,ImportedBook source)
    {
        if (draft.Ambitions is not {} study) return [];
        const string invalid="Recheck the competing aims, participants, visible outcomes and later choices against the current source.";
        if (!Ready(draft,source) || study.SourceHash!=source.Sha256 ||
            study.Plans is not {Count:>0 and <=SegmentLimit*Limit}) return [invalid];
        var parts=Segments(study);
        if (parts.Count is <1 or >SegmentLimit ||
            parts.Any(s=>s==null || s.Segments!=null || s.Plans is not { Count:>0 and <=Limit } ||
                s.Development!=null && s.Circle!=null || s.SourceHash!=source.Sha256) ||
            parts.Sum(RuleCount)>InitiativeReview.AvailableEventRules(draft)) return [invalid];
        var sites=Sites(draft,source,default);
        Site[]? originalSites=null;
        foreach (var part in parts)
            if (!ValidSegment(part,draft,source,sites,ref originalSites)) return [invalid];
        if (study.Segments!=null)
        {
            if (study.Version!=NetworkVersion || parts.Count<2 || study.Circle!=null || study.Development!=null ||
                parts.Zip(parts.Skip(1)).Any(p=>p.First.Plans[0].Chapter>p.Second.Plans[0].Chapter))
                return [invalid];
            var bound=Combine(source,parts);
            if (bound.Fingerprint!=study.Fingerprint ||
                ManuscriptCast.Hash(bound.Plans)!=ManuscriptCast.Hash(study.Plans)) return [invalid];
            var occupied=new HashSet<string>(StringComparer.Ordinal);
            var positions=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var plan in study.Plans)
            {
                if (positions.TryGetValue(plan.Viewpoint,out int end) && end>=plan.Order) return [invalid];
                positions[plan.Viewpoint]=plan.LaterOrder;
                var site=FindSite(sites,plan)!;
                foreach (var paragraph in site.Opening.Concat(site.Remaining).Select(e=>e.ParagraphId).Distinct())
                    if (!occupied.Add(paragraph)) return [invalid];
            }
        }
        return [];
    }

    private static bool ValidSegment(AmbitionStudy study,StudioDraft draft,ImportedBook source,Site[] sites,
        ref Site[]? originalSites)
    {
        var bound=Bind(source,study.Plans,study.Development,study.Circle);
        if (bound.Version!=study.Version || bound.Fingerprint!=study.Fingerprint) return false;
        foreach (var (position,plan) in study.Plans.Index())
        {
            if (plan is not { First.Evidence:not null,Second.Evidence:not null,Scarcity:not null,Return:not null } ||
                !Text(plan.Resource,64) ||
                study.Version==Version && study.Plans.Take(position).Any(prior=>Overlap(prior,plan)) ||
                FindSite(sites,plan) is not {} site)
                return false;
            Suggestion? From(AmbitionSide side) =>
                site.People.FirstOrDefault(p=>p.Id==side.ActorId) is {} actor
                    ? new(actor.Name,side.Evidence.Quote,side.Aim,side.Encourage,side.Claim,side.Assist,
                        side.Withdraw,side.Trace,side.Followup) : null;
            if (From(plan.First) is not {} first || From(plan.Second) is not {} second) return false;
            var proposal=new Plan(plan.Resource,plan.Scarcity.Quote,plan.Return.Quote,first,second,plan.Delay);
            if (Resolve(site,proposal,draft)==plan) continue;
            // Version 1 studies may bind a shorter, pre-existing citation.
            if (study.Version!=Version ||
                FindSite(originalSites??=Sites(draft,source,default,complete:false),plan) is not {} original ||
                Resolve(original,proposal,draft)!=plan) return false;
        }
        if (study.Development is {} change && (study.Plans is not [var earlier,var later] ||
            !CanDevelop(earlier,later) || !ValidDevelopment(earlier,later,FindSite(sites,later)!,change))) return false;
        if (study.Circle is {} circle && (study.Plans is not [var opening,var next] ||
            FindCircle(sites,opening,next) is not {} context || !ValidCircle(context,circle))) return false;
        return true;
    }
}
