using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;

namespace Numa.BookStudio;

// Only aggregate counts go into the existing authoring report. Source
// excerpts for review are resolved from the matching compiled revision.
public sealed record ManuscriptCoverage(int Version,IReadOnlyList<CoverageSignal> Signals,int Suggestions)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EditorialCoverage>? Dimensions { get; init; }
}
internal sealed record DependencyEvidence(string Key,PassageDependency Link,string SourceTitle,string DestinationTitle,
    string Viewpoint,int SourceChapter,int DestinationChapter,string Choice,string Outcome,string Reason,int Confidence);

internal static class ManuscriptIntelligence
{
    internal static ManuscriptCoverage Compile(BookEdition book,StudioDraft draft,CancellationToken token)
    {
        var metrics=EditionCoverage.Analyze(book,token).ToList();
        var seeds=new List<(string Actor,string? Scope,string Key,int Chapter)>();
        var payoff=new Dictionary<(string Actor,string? Scope,string Key),int>();
        var guarded=new HashSet<string>(StringComparer.Ordinal);
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            foreach (var rule in scene.World?.Narrative ?? [])
            {
                var key=(scene.ViewpointId,scene.HistoryScope,rule.Key);
                if (rule.Kind=="seed") seeds.Add((key.ViewpointId,key.HistoryScope,key.Key,scene.Chapter));
                if (rule.Kind is "resolve" or "abandon" or "ending")
                    payoff[key]=Math.Max(payoff.GetValueOrDefault(key),scene.Chapter);
            }
            foreach (var action in scene.Actions)
            {
                guarded.UnionWith(action.Requires);
                guarded.UnionWith(action.Forbids);
            }
            foreach (var arrival in scene.Arrivals) guarded.UnionWith(arrival.Requires);
        }
        foreach (var rule in book.AuthorPolicy?.ClosingRules ?? [])
        {
            guarded.UnionWith(rule.Requires);
            guarded.UnionWith(rule.Forbids);
        }
        guarded.UnionWith(book.AuthorPolicy?.EpiloguePassages.Keys ?? []);
        var permanent=book.EventRules.Where(r=>r.Permanent).SelectMany(r=>r.Add).Distinct().ToArray();
        var routes=draft.PairedRoutes.Where(p=>p.Approved).Select(p=>p.Story).ToArray();
        var groupChanges=routes.Where(s=>s.Version==3).SelectMany(s=>s.Sections)
            .SelectMany(s=>s.Rules ?? []).Where(r=>r.Add is {Length:>0} || r.Remove is {Length:>0}).ToArray();
        metrics.Add(new("Setups and payoffs",seeds.Count(seed=>
            payoff.GetValueOrDefault((seed.Actor,seed.Scope,seed.Key))>seed.Chapter),seeds.Count,
            "Setups with a later resolution, abandonment or ending rule in the same viewpoint and history."));
        metrics.Add(new("Irreversible effects",permanent.Count(guarded.Contains),permanent.Length,
            "Facts established by permanent events and tested by choices, openings or conditional endings."));
        metrics.Add(new("Shared material",routes.Length,draft.PairedRoutes.Count,
            "Shared routes approved for this edition out of all proposed routes."));
        metrics.Add(new("Shared observations",groupChanges.Count(r=>r.Observations is {Length:>0}),groupChanges.Length,
            "Shared fact changes with an approved observation for at least one role in a version 3 route."));
        var atlas=ManuscriptAtlas.For(book,token);
        return new(1,metrics.AsReadOnly(),atlas.Proposals.Count) {Dimensions=atlas.Coverage};
    }

    internal static IReadOnlyList<DependencyEvidence> Evidence(BookEdition book,string revision,CancellationToken token)
    {
        var result=new List<DependencyEvidence>();
        foreach (var candidate in ManuscriptAtlas.For(book,token).Proposals)
        {
            token.ThrowIfCancellationRequested();
            var link=candidate.Link;
            if (book.FindScene(link.Origin) is not {} from || book.FindScene(link.Destination) is not {} to ||
                from.Actions.Find(a=>a.Id==link.Action) is not {} action) continue;
            var excerpt=action.Passage;
            if (excerpt.Length>360) excerpt=excerpt[..(char.IsHighSurrogate(excerpt[359]) ? 359 : 360)]+"…";
            var key=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new {revision,book.Id,book.Edition,link,action.Label,action.Passage})));
            result.Add(new(key,link,from.Title,to.Title,from.ViewpointName ?? from.ViewpointId,from.Chapter,
                to.Chapter,action.Label,excerpt,candidate.Reason,candidate.Confidence));
        }
        return result.AsReadOnly();
    }

    internal static AuthorPolicy Approve(BookEdition book,string revision,AuthorPolicy edited,
        IReadOnlyList<string> keys,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (keys.Count==0) return edited;
        if (keys.Count>128 || keys.Distinct(StringComparer.Ordinal).Count()!=keys.Count)
            throw new InvalidDataException("Review each suggested connection only once.");
        var available=Evidence(book,revision,token).ToDictionary(e=>e.Key,StringComparer.Ordinal);
        var links=(edited.PassageDependencies ?? []).ToList();
        foreach (var key in keys)
        {
            if (key is not {Length:64} || !available.TryGetValue(key,out var item))
                throw new InvalidDataException("A suggested connection has changed. Reopen this draft and review its evidence.");
            if (!links.Contains(item.Link)) links.Add(item.Link);
        }
        var result=edited with {PassageDependencies=links.AsReadOnly()};
        AuthorialIntegrity.ValidateReferences(book,result);
        return result;
    }
}
