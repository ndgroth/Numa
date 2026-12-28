using Numa.Core;

namespace Numa.BookStudio;

internal static partial class InitiativeReview
{
    private static int RuleCount(IndependentGoal goal) => (goal.AlternateId == null ? 2 : 4) *
        (goal.Sharing == null ? 1 : goal.Sharing.RivalId != null || goal.Sharing.NextId != null ? 3 : 2) +
        (goal.Revisits?.Count ?? 0)*RevisitRuleCount;

    internal static int AvailableEventRules(StudioDraft draft) => RemainingRules(draft) -
        (draft.Initiatives?.Goals.Sum(RuleCount) ?? 0) -
        (draft.Histories?.Paths.Count(p=>p.Future?.Reaction!=null) ?? 0);

    // Reserve room for authored events, approved conversations, scene
    // plans and site routines before adding any optional decisions.
    private static int RemainingRules(StudioDraft draft) => BookEdition.EventRuleLimit -
        draft.EventRules.Count - (draft.ApprovedConversations?.Count ?? 0) -
        draft.Scenes.Sum(s => (s.World?.Plans?.Sum(p => p.Rule.Options.Count) ?? 0) +
            (s.SituationEvidence?.Count(m => m.Routine != null) ?? 0));

    private static List<Site> LocalSites(StudioDraft draft,ImportedBook source,CancellationToken token)
    {
        var index = new SceneEvidenceIndex(source);
        var cast = draft.Cast.ToDictionary(c => c.Id,StringComparer.Ordinal);
        var names = ManuscriptCast.UniqueNames(cast.Values);
        var priority = draft.Literary!.Observations.Where(o => o.Basis == "source" &&
            o.Kind is "choice" or "motive" or "belief" or "clue").Select(o => o.Evidence.ParagraphId).ToHashSet();
        var sites = new List<Site>();
        foreach (var scene in draft.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Viewpoint == FullBookCompiler.BaselineId || scene.Participants.Count < 2 ||
                scene.Present.Count < 2 || scene.World?.Plans is { Count:>0 }) continue;
            var through = index.Through(scene,DialogueAttribution.Lookback);
            var people = scene.Participants.Where(p => p.CanConverse && p.PersonId != scene.Viewpoint &&
                    scene.Present.Contains(p.PersonId) && p.Evidence.Any(e => through.Any(part =>
                        part.ParagraphId == e.ParagraphId && part.Text.Contains(e.Quote,StringComparison.Ordinal))) &&
                    !Masked(scene,p.PersonId) && cast.TryGetValue(p.PersonId,out var person) &&
                    names.GetValueOrDefault(StudioSource.Key(person.Name))?.Id == person.Id &&
                    BookProjectImporter.ContainsPhrase(scene.Passage,person.Name))
                .Select(p => new Contact(p.PersonId,cast[p.PersonId].Name)).DistinctBy(c => c.Id).Take(6).ToArray();
            if (people.Length < 2) continue;
            var excerpts = through.SelectMany(p => Visible(scene,p)).Distinct().TakeLast(6).ToArray();
            if (excerpts.Length == 0) continue;
            people = people.Where(p => excerpts.Any(e => BookProjectImporter.ContainsPhrase(e.Quote,p.Name))).ToArray();
            if (people.Length < 2) continue;
            // When several people could have different roles, present
            // them in narrative order instead of reverse dialogue order.
            if (people.Length > 2)
                people = people.OrderBy(p => scene.Passage.IndexOf(p.Name,StringComparison.OrdinalIgnoreCase)).ToArray();
            int rank = excerpts.Count(e => priority.Contains(e.ParagraphId)) + (people.Length >= 3 ? 1 : 0);
            sites.Add(new(scene,cast[scene.Viewpoint].Name,people,excerpts,rank));
        }
        return sites;
    }

    private static Site[] Candidates(List<Site> sites)
    {
        // Do not retell the same local incident in several roles. Preserve
        // earlier and later opportunities even in a very long book.
        var ranked = sites.OrderByDescending(s => s.Priority).ThenBy(s => s.Scene.Chapter)
            .ThenBy(s => s.Scene.Order).DistinctBy(s => s.Passages[^1].ParagraphId).ToArray();
        var turns = ranked.DistinctBy(s => s.Scene.Chapter).OrderBy(s => s.Scene.Chapter).ToArray();
        return StudioSource.Sample(turns,2).Concat(ranked)
            .DistinctBy(s => (s.Scene.Viewpoint,s.Scene.Order)).Take(Limit).ToArray();
    }

    // The attribution index may use a few earlier turns to identify a
    // speaker. Only material also on the local page goes to this review.
    private static IEnumerable<StudioEvidence> Visible(AdaptedScene scene,ParticipationPassage part)
    {
        var text = part.Narrative.Trim();
        if (text.Length < 8) yield break;
        if (scene.Passage.Contains(text,StringComparison.Ordinal))
            yield return new(part.ParagraphId,text);
        else if (text.Contains(scene.Passage,StringComparison.Ordinal))
            yield return new(part.ParagraphId,scene.Passage);
        else
            foreach (var e in scene.Evidence.Where(e => e.ParagraphId == part.ParagraphId &&
                e.Quote.Length >= 8 && text.Contains(e.Quote,StringComparison.Ordinal) &&
                scene.Passage.Contains(e.Quote,StringComparison.Ordinal))) yield return e;
    }

    private static bool Masked(AdaptedScene scene,string id) =>
        scene.World?.Reality?.Rule.Identities.Any(i => i.Mode != "recognized" &&
            (i.SubjectId == id || i.ObserverId == id)) == true;

    // A reader may omit the already named addressee or their title when
    // quoting a purpose. Restore only one complete source span containing
    // that contact. The independent reading sees the unabridged wording.
    private static string RestoreQualification(Site site,Proposal row)
    {
        var claim = row.Objective;
        if (!StudioSource.Short(claim,120) || !StudioSource.Short(row.Source,120) ||
            !StudioSource.Short(row.Topic,80) || site.Passages.Any(p => p.Quote.Contains(claim,StringComparison.Ordinal)))
            return claim;
        string? found = null;
        foreach (var passage in site.Passages)
        {
            string text = passage.Quote;
            int contact = text.IndexOf(row.Source,StringComparison.Ordinal);
            if (contact < 1 || text[contact-1] != ' ' || contact != text.LastIndexOf(row.Source,StringComparison.Ordinal))
                continue;
            int end = contact+row.Source.Length;
            if (end < text.Length && text[end] == ',')
            {
                int close = text.IndexOf(',',end+1);
                if (close < 0 || text[(end+1)..close].IndexOfAny(['.','!','?',';','\n']) >= 0) continue;
                end = close+1;
            }
            if (end >= text.Length || text[end] != ' ') continue;
            int split = claim.Contains(row.Source,StringComparison.Ordinal) ? contact+row.Source.Length : contact-1;
            var shortened = text.Remove(split,end-split);
            int start = shortened.IndexOf(claim,StringComparison.Ordinal);
            if (start < 0 || start != shortened.LastIndexOf(claim,StringComparison.Ordinal) ||
                start+3 > contact-1 || start+claim.Length <= split ||
                !BookProjectImporter.ContainsPhrase(claim[(split-start)..],row.Topic)) continue;
            int length = claim.Length+end-split;
            if (length > 120 || found != null) return claim;
            found = text.Substring(start,length);
        }
        return found ?? claim;
    }

    private static IndependentGoal? Bind(Site site,Proposal row)
    {
        string? Id(string? name) => site.People.FirstOrDefault(c => c.Name == name)?.Id;
        if (Id(row.Actor) is not { } actor || Id(row.Source) is not { } contact || actor == contact ||
            row.Delay is < 1 or > 60 || row.RetryAfter is < 1 or > 60 ||
            !StudioSource.Short(row.Topic,80) || row.Topic.Length < 3 || row.Topic.Trim() != row.Topic ||
            row.Topic.Any(char.IsControl) || !row.Topic.Any(char.IsLetter) ||
            !StudioSource.Short(row.Objective,120) || row.Objective.Length < 6 ||
            !StudioSource.Short(row.Observation,240) || row.Observation.Length < 8 ||
            row.Observation.Any(char.IsControl) || row.Observation.Trim() != row.Observation ||
            row.Objective == row.Topic || row.Observation == row.Topic ||
            !BookProjectImporter.ContainsPhrase(row.Observation,row.Topic)) return null;

        var scene = site.Scene;
        bool Question(string? text) => text != null && Inquiry.ValidQuestion(text) &&
            BookProjectImporter.ContainsPhrase(text,row.Topic) && !scene.Passage.Contains(text,StringComparison.Ordinal) &&
            !text.Contains(row.Observation,StringComparison.OrdinalIgnoreCase) &&
            !text.Contains(row.Objective,StringComparison.OrdinalIgnoreCase);
        if (!Question(row.Question)) return null;
        var alternate = Id(row.Alternate);
        if (!string.IsNullOrEmpty(row.Alternate) || !string.IsNullOrEmpty(row.AlternateQuestion))
        {
            if (alternate == null || alternate == actor || alternate == contact ||
                !Question(row.AlternateQuestion) || row.AlternateQuestion == row.Question) return null;
        }

        // Bind independently to the source before the focus and to the
        // published role passage. Never turn speech into a visible record.
        var goals = site.Passages.Where(e => PerspectiveEvidence.UniqueCue(e.Quote,row.Objective) &&
            BookProjectImporter.ContainsPhrase(e.Quote,row.Actor) &&
            BookProjectImporter.ContainsPhrase(e.Quote,row.Topic)).ToArray();
        var clues = site.Passages.Where(e => e.Quote.Contains(row.Observation,StringComparison.Ordinal) &&
            e.Quote.IndexOf(row.Observation,StringComparison.Ordinal) == e.Quote.LastIndexOf(row.Observation,StringComparison.Ordinal)).ToArray();
        if (goals is not [var goal] || clues is not [var clue] ||
            !LiteraryCue.Anchored(scene.Passage,row.Objective) || !LiteraryCue.Anchored(scene.Passage,row.Observation) ||
            row.Observation.Contains(row.Objective,StringComparison.Ordinal) ||
            row.Objective.Contains(row.Observation,StringComparison.Ordinal)) return null;
        return new(scene.Viewpoint,scene.Order,scene.Chapter,actor,contact,row.Topic,row.Objective,
            row.Question,row.Delay,row.RetryAfter,new(goal.ParagraphId,row.Objective),new(clue.ParagraphId,row.Observation),
            alternate,alternate == null ? null : row.AlternateQuestion);
    }

    private static string Digest(ImportedBook source,InitiativeStudy study,List<Site> sites)
    {
        var assessment=new { source.Sha256,study.Version,study.Considered,study.Incomplete,study.Goals };
        if (study.Version<3) return ManuscriptCast.Hash(assessment);
        // A changed context can reverse the meaning of an unchanged quotation.
        // Keep v1 and v2 hashes unchanged, and bind both reviewed sites in v3.
        var context=sites.Where(s=>study.Goals.Any(g=>g.Viewpoint==s.Scene.Viewpoint && g.Revisits!=null &&
                (s.Scene.Order==g.Order || g.Revisits.Any(v=>s.Scene.Order==v.Order))))
            .OrderBy(s=>s.Scene.Viewpoint,StringComparer.Ordinal).ThenBy(s=>s.Scene.Order)
            .Select(s=>new { s.Viewpoint,s.Scene.Order,s.Scene.Chapter,s.Scene.Passage,s.People,s.Passages });
        return ManuscriptCast.Hash(new { assessment,context });
    }

    internal static IReadOnlyList<string> Problems(StudioDraft draft,ImportedBook source)
    {
        if (draft.Initiatives is not { } study) return [];
        const string error = "Recheck the source, contacts and timing for independent goals.";
        if (!draft.IncludesCompleteSource || draft.Literary == null ||
            study.Version is not (1 or 2 or 3) || study.Considered is < 1 or > Limit || study.Incomplete < 0 ||
            study.Incomplete > study.Considered || study.Goals == null ||
            study.Goals.Count > study.Considered-study.Incomplete ||
            study.Goals.Any(g => g?.Evidence == null || g.Observation == null) ||
            study.Version == 1 && study.Goals.Any(g => g.Sharing != null) ||
            (study.Version==3)!=study.Goals.Any(g=>g.Revisits!=null) ||
            study.Goals.Any(g=>g.Revisits is {} rows && (rows.Count is <1 or >RevisitLimit || rows.Contains(null!) ||
                rows.DistinctBy(v=>v.Chapter).Count()!=rows.Count)) ||
            study.Goals.Sum(g=>g.Revisits?.Count ?? 0)>RevisitLimit ||
            study.Goals.DistinctBy(g => (g.Viewpoint,g.Order)).Count() != study.Goals.Count) return [error];
        var local=study.Goals.Count==0 ? [] : LocalSites(draft,source,default);
        if (study.EvidenceHash!=Digest(source,study,local)) return [error];
        if (study.Goals.Count == 0) return [];
        if (study.Goals.Sum(RuleCount) > RemainingRules(draft)) return [error];
        var candidates = Candidates(local);
        var revisits = RevisitSites(local,study.Goals);
        foreach (var (position,goal) in study.Goals.Index())
        {
            var site = candidates.FirstOrDefault(s => s.Scene.Order == goal.Order && s.Scene.Viewpoint == goal.Viewpoint);
            if (site == null) return [error];
            string? Name(string id) => site.People.FirstOrDefault(p => p.Id == id)?.Name;
            if (Name(goal.ActorId) is not { } actor || Name(goal.SourceId) is not { } contact ||
                Bind(site,new(actor,contact,goal.Topic,goal.Objective,goal.Question,goal.Delay,goal.RetryAfter,
                    goal.Observation.Quote,goal.AlternateId == null ? null : Name(goal.AlternateId),goal.AlternateQuestion))
                    != (goal with { Sharing=null,Revisits=null }) ||
                goal.Sharing != null && !ValidSharing(site,goal,goal.Sharing) ||
                goal.Revisits?.Any(v=>!ValidRevisit(revisits,position,goal,v))==true)
                return [error];
        }
        return [];
    }
}
