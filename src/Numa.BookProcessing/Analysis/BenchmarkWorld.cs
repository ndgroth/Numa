using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// A single-sentence arrival can contain another directly visible subject.
// The ordinary source pass checks the sentence's first subject. Recover
// the second observation only when the full clause is still on the page.
internal static class BenchmarkWorld
{
    private const int Limit=3;
    private static readonly string[] Boundaries=[", where ","; ",", and "];

    internal static Task<StudioDraft> RevisitAsync(StudioDraft draft,ImportedBook source,IStoryProvider provider,
        string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary?.SourceHash!=source.Sha256 ||
            draft.Scenes==null || draft.Cast==null || draft.Setting?.ExcludedTerms==null ||
            draft.Scenes.Any(s=>s?.Viewpoint==null || s.Choices==null || s.Details==null || s.Possessions==null) ||
            draft.Cast.Any(p=>p?.Id==null || p.Name==null || p.Aliases==null) ||
            draft.Cast.DistinctBy(c=>c.Id).Count()!=draft.Cast.Count) return Task.FromResult(draft);

        var cast=draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).ToDictionary(c=>c.Id);
        var names=ManuscriptCast.UniqueNames(cast.Values);
        var identity=new ParticipationImport(draft,source);
        var index=new SceneEvidenceIndex(source);
        var chapters=source.Chapters.ToDictionary(c=>c.Number);
        var ends=draft.Scenes.GroupBy(s=>s.Viewpoint).ToDictionary(g=>g.Key,g=>g.Max(s=>s.Order));
        var protectedSites=(draft.Histories?.Paths ?? []).Select(p=>(p.Viewpoint,p.OriginOrder)).ToHashSet();
        foreach (var plan in draft.Ambitions?.Plans ?? [])
        {
            protectedSites.Add((plan.Viewpoint,plan.Order));
            protectedSites.Add((plan.Viewpoint,plan.LaterOrder));
        }

        // Even a stationary object in one passage may be mobile elsewhere.
        // Never introduce a second, permanent account of an existing item.
        var claimed=draft.PhysicalItems.Select(p=>p.Name)
            .Concat(draft.Scenes.SelectMany(s=>s.Possessions.Select(p=>p.Name)))
            .Concat(draft.Scenes.SelectMany(s=>s.Details.Where(d=>d.Kind=="prop" || d.PlacedItemId!=null)
                .Select(d=>d.Name))).Select(Key).ToHashSet(StringComparer.Ordinal);

        var candidates=new List<(int Index,string Actor,int Chapter,SceneDetail Detail)>();
        foreach (var (position,scene) in draft.Scenes.Index())
        {
            token.ThrowIfCancellationRequested();
            if (!cast.TryGetValue(scene.Viewpoint,out var actor) ||
                protectedSites.Contains((scene.Viewpoint,scene.Order)) ||
                !Sparse(scene) || scene.Evidence is not [var evidence] ||
                evidence is not {ParagraphId:not null,Quote.Length:>=8 and <=190} ||
                !scene.Passage.Contains(evidence.Quote,StringComparison.Ordinal) ||
                !index.Locate(evidence,scene.Chapter,out var at,out _) || at.Text!=scene.SourceContext ||
                !CapabilityPreparation.DirectStatement(at.Text,evidence.Quote) ||
                !identity.Resolved(scene.Chapter,scene.Viewpoint) ||
                !LiteraryCue.Anchored(at.Text,evidence.Quote) || !LiteraryCue.Anchored(scene.Passage,evidence.Quote) ||
                Observe(evidence,scene,actor,names,identity) is not {} detail ||
                claimed.Contains(Key(detail.Name)) || names.ContainsKey(Key(detail.Name)) ||
                draft.Setting.ExcludedTerms.Any(t=>!string.IsNullOrWhiteSpace(t) &&
                    detail.Description.Contains(t,StringComparison.OrdinalIgnoreCase))) continue;

            var chapter=chapters[scene.Chapter];
            if (!scene.RoleEnriched)
            {
                // Strip only empty preparation metadata before comparing to
                // the compiler's defaults. Do not touch hand-written routes.
                var original=scene with { WorldPrepared=false,SituationEvidence=null,SocialNotes=null };
                if (!FullBookCompiler.IsAutomaticExcerpt(actor,chapter,chapter.Paragraphs[at.Index],original,
                    scene.Order==ends[scene.Viewpoint])) continue;
            }
            candidates.Add((position,actor.Id,scene.Chapter,detail));
        }
        if (candidates.Count==0) return Task.FromResult(draft);
        var ranked=candidates.OrderBy(c=>c.Chapter).ThenBy(c=>c.Index).ToArray();
        var chosen=ranked.DistinctBy(c=>c.Actor).Concat(ranked)
            .DistinctBy(c=>c.Detail.Evidence[0].ParagraphId).Take(Limit).ToArray();
        var scenes=draft.Scenes.ToList();
        foreach (var item in chosen)
        {
            token.ThrowIfCancellationRequested();
            scenes[item.Index]=scenes[item.Index] with {Details=[item.Detail]};
        }
        progress?.Report(new("Reviewing visible surroundings",chosen.Length,chosen.Length,
            $"Found {chosen.Length} additional source observations to test in play."));
        return Task.FromResult(draft with { Scenes=scenes });
    }

    private static bool Sparse(AdaptedScene scene) =>
        scene.Passage is {Length:>0 and <=1600} && scene.SourceContext is {Length:>0 and <=4096} &&
        scene.Location is {Length:>0} && scene.Location!=FullBookCompiler.UnspecifiedLocation &&
        scene.Details.Count==0 && scene.Possessions.Count==0 && scene.Present is {Count:0} &&
        scene.Participants is {Count:0} && scene.Speech is {Count:0} && scene.SocialNotes is not {Count:>0} &&
        scene.World==null && scene.Capabilities==null && scene.ItemUses is not {Count:>0} &&
        scene.SituationChanges is not {Count:>0} && scene.SituationEvidence is not {Count:>0} &&
        scene.LocationClaims is {Count:0} && scene.ReviewFindings is {Count:0} && scene.WorldPreparationNote==null &&
        scene.InterventionAfter==null && scene.InterventionQuote==null && scene.Exploration==null &&
        scene.AdditionalExploration==null && scene.Choices.Count is >0 and <=4 &&
        scene.Choices.All(c=>c!=null && !c.OptionalInteraction && !c.RecoveredFromReview &&
            c.AlternateEnding==null && c.CallbackTarget==null && c.Inspection==null);

    private static string Key(string value)=>StudioSource.Key(value.StartsWith("the ",StringComparison.OrdinalIgnoreCase)
        ? value[4..] : value);

    private static SceneDetail? Observe(StudioEvidence evidence,AdaptedScene scene,CastProfile actor,
        Dictionary<string,CastProfile> names,ParticipationImport identity)
    {
        var line=evidence.Quote;
        var boundary=Boundaries.FirstOrDefault(b=>line.Contains(b,StringComparison.Ordinal));
        if (boundary==null) return null;
        int split=line.IndexOf(boundary,StringComparison.Ordinal);
        if (split<=0 || !line.EndsWith('.') || line.EndsWith("...",StringComparison.Ordinal) ||
            line.Any(char.IsControl) || ParticipationImport.Nonlocal(line) ||
            SourcePhrases.Location(line)!=scene.Location || !FullBookCompiler.Sentences(scene.SourceContext!).Contains(line))
            return null;

        var prefix=line[..split];
        bool Arrival(string name)
        {
            if (!prefix.StartsWith(name+" ",StringComparison.Ordinal) ||
                names.GetValueOrDefault(StudioSource.Key(name))?.Id!=actor.Id ||
                identity.Speakers.At(scene.Chapter).Identify(name)!=actor.Id) return false;
            var action=prefix[(name.Length+1)..];
            return new[]{"entered","walked into","stepped into","stood in","sat in","waited in"}
                .Any(verb=>action.Equals(verb+" the "+scene.Location,StringComparison.OrdinalIgnoreCase));
        }
        if (!actor.Aliases.Prepend(actor.Name).Any(Arrival)) return null;

        var clause=line[(split+boundary.Length)..];
        if (SourcePhrases.Observation(clause,clause.Length) is not {} subject ||
            !clause.StartsWith(subject+" ",StringComparison.Ordinal) &&
            !clause.StartsWith("a "+subject+" ",StringComparison.Ordinal) &&
            !clause.StartsWith("an "+subject+" ",StringComparison.Ordinal)) return null;
        // Keep only an unqualified position on a concrete support. The
        // source parser already established the noun, verb and preposition.
        var position=clause[(clause.IndexOf(subject,StringComparison.Ordinal)+subject.Length+1)..^1];
        var words=position.Split(' ');
        if (words.Length is <4 or >7 || words[2] is not ("the" or "a" or "an") ||
            !SourceHandling.IsConcrete(string.Join(' ',words.Skip(3))) ||
            clause.Any(c=>!char.IsLower(c) && c is not (' ' or '-' or '.')) ||
            !scene.Passage.EndsWith(line,StringComparison.Ordinal) ||
            !CapabilityPreparation.DirectStatement(scene.Passage,line)) return null;
        if (scene.Choices.Any(c=>new[]{c.Label,c.CallbackLabel}.Concat(c.Phrasings?.Select(p=>p.Phrase) ?? [])
            .Any(s=>!string.IsNullOrWhiteSpace(s) && BookProjectImporter.ContainsPhrase(StudioSource.Key(s),Key(subject))))) return null;
        return new("object",subject,line,"source",[evidence]);
    }
}
