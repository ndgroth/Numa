using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Intelligence;

public sealed record CoverageSignal(string Name,int Covered,int Total,string Detail)
{
    public int Score=>Total==0 ? 0 : (int)Math.Round(100d*Covered/Total);
}
public sealed record DependencyCandidate(PassageDependency Link,string Reason,int Confidence);

// Counts describe authored evidence, not the quality of the writing or
// permission to use a feature. Each validated edition has its own index.
public static class EditionCoverage
{
    private sealed class Cache
    {
        internal readonly Lock Gate=new();
        internal CoverageSignal[]? Metrics;
        internal DependencyCandidate[]? Links;
    }
    private static readonly ConditionalWeakTable<BookEdition,Cache> Editions=new();

    public static IReadOnlyList<CoverageSignal> Analyze(BookEdition book,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var cache=Editions.GetOrCreateValue(book);
        lock (cache.Gate) return cache.Metrics ??= Measure(book,token);
    }

    private static CoverageSignal[] Measure(BookEdition book,CancellationToken token)
    {
        int playable=0,branching=0,guards=0,physical=0,contacts=0,dialogues=0,decisions=0,changes=0,
            protectedSites=0,explicitSites=0;
        var references=(book.AuthorPolicy?.PassageDependencies ?? []).Select(x=>x.Destination).ToHashSet();
        var events=book.EventRules.Where(r=>r.Trigger!=null).Select(r=>r.Trigger!).ToHashSet();
        var outcomes=new HashSet<string>();
        var dependencies=new HashSet<string>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.People.Count>0) contacts++;
            if (scene.People.Any(p=>p.CanConverse)) dialogues++;
            if (scene.Arrivals.Count+scene.LocationClaims.Count+scene.SituationClaims.Count>0) physical++;
            if (references.Contains(scene.Id)) explicitSites++;
            if (!AuthorialIntegrity.CanRewrite(book,scene)) protectedSites++;
            foreach (var arrival in scene.Arrivals) dependencies.UnionWith(arrival.Requires);
            int options=0;
            foreach (var a in scene.Actions)
            {
                if (a.IsReaderControl || ReadingControls.Utility(a)) continue;
                options++;
                decisions++;
                dependencies.UnionWith(a.Requires);
                dependencies.UnionWith(a.Forbids);
                outcomes.UnionWith(a.Add);
                outcomes.UnionWith(a.Remove);
                if (a.Held!=null || a.SituationRequires.Count>0 || a.Requires.Count+a.Forbids.Count>0 ||
                    a.ArcRequires.Count>0) guards++;
                if (a.Handoff!=null || a.Add.Count+a.Remove.Count>0 || a.SituationChanges.Count>0 ||
                    a.ArcChanges.Count>0 || events.Contains(new(scene.Id,a.Id))) changes++;
            }
            if (options!=0) playable++;
            if (options>=2) branching++;
        }
        foreach (var beat in book.Arcs.SelectMany(a=>a.Beats))
        {
            dependencies.UnionWith(beat.Requires);
            dependencies.UnionWith(beat.Forbids);
        }
        var rules=book.EventRules;
        var social=book.Facts.Where(f=>f.Relationship!=null).ToArray();
        return [
            new("Alternatives",branching,playable,"Decision scenes with two or more authored options before eligibility checks."),
            new("Decision effects",changes,decisions,"Scene decisions with a transfer, state change, arc change or scheduled event."),
            new("Prerequisites",guards,decisions,"Scene decisions that require evidence, an object or a condition."),
            new("Reused facts",outcomes.Count(dependencies.Contains),outcomes.Count,"Changed facts also tested by a decision, opening or arc."),
            new("Physical continuity",physical,book.Scenes.Count,"Scenes with opening alternatives, object locations or situation claims."),
            new("Explicit dependencies",explicitSites,book.Scenes.Count,"Scenes with an approved link from an earlier decision."),
            new("Character encounters",dialogues,contacts,"Scenes with people who can converse."),
            new("Relationship changes",social.Count(f=>outcomes.Contains(f.Id)),social.Length,"Relationship facts affected by a scene decision."),
            new("Autonomous work",rules.Count(r=>r.Strategy!=null || r.Initiative!=null || r.Routine!=null),
                rules.Count,"Events with a strategy, initiative or routine."),
            new("Information exchange",rules.Count(r=>r.Exchange!=null || r.Initiative?.Relay!=null ||
                r.Initiative?.Inquiry!=null),rules.Count,"Events with an exchange, relay or inquiry."),
            new("Long arcs",book.Arcs.Count(a=>a.Beats.Count>1),book.Arcs.Count,"Arcs with more than one beat."),
            new("Protected material",protectedSites,book.Scenes.Count,"Sites where automatic rewriting is restricted."),
            new("Conditional closure",book.AuthorPolicy is { Epilogue:true } p &&
                (p.EpiloguePassages.Count>0 || p.ClosingRules?.Count>0) ? 1 : 0,
                book.Scenes.Any(s=>s.Ending) ? 1 : 0,"The edition has approved conditional ending material.")
        ];
    }

    public static IReadOnlyList<DependencyCandidate> Suggestions(BookEdition book,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var cache=Editions.GetOrCreateValue(book);
        lock (cache.Gate) return cache.Links ??= Find(book,token).DistinctBy(x=>x.Link)
            .Take(128).OrderByDescending(x=>x.Confidence).ThenBy(x=>x.Link.Origin,StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<DependencyCandidate> Find(BookEdition book,CancellationToken token)
    {
        var old=(book.AuthorPolicy?.PassageDependencies ?? []).ToHashSet();
        var sources=new Dictionary<(string Kind,string Id),List<(Scene Scene,string Id)>>();
        foreach (var site in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (!ChapterPlan.Supported(book,site)) continue;
            foreach (var action in site.Actions)
            {
                if (action.IsReaderControl || ReadingControls.Utility(action)) continue;
                void Record(string kind,string value)
                {
                    if (!sources.TryGetValue((kind,value),out var list)) sources[(kind,value)]=list=[];
                    if (list.Count<16) list.Add((site,action.Id));
                }
                foreach (var id in action.Add.Concat(action.Remove))
                    if (book.FactsById.TryGetValue(id,out var f) && f.ReaderVisible) Record("fact",id);
                foreach (var change in action.SituationChanges.Where(s=>!s.Observe)) Record("condition",change.SituationId);
                if (action.Handoff is {} item) Record("custody",item.ItemId);
            }
        }
        foreach (var target in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (!ChapterPlan.Supported(book,target) || target.Passage.Length>131072) continue;
            IEnumerable<(string Kind,string Id,int? Offset)> Triggers()
            {
                foreach (var claim in target.Claims)
                    if (claim is LocationClaim p) yield return ("custody",p.ItemId,p.Start);
                    else if (claim is SituationClaim s) yield return ("condition",s.SituationId,s.Start);
                foreach (var a in target.Actions)
                {
                    if (a.Held!=null) yield return ("custody",a.Held.ItemId,null);
                    foreach (var id in a.Requires.Concat(a.Forbids)) yield return ("fact",id,null);
                    foreach (var s in a.SituationRequires) yield return ("condition",s.SituationId,null);
                }
            }
            var triggers=Triggers().Distinct().Where(k=>sources.ContainsKey((k.Kind,k.Id))).Take(64).ToArray();
            if (triggers.Length==0) continue;
            var lines=ReasoningQuestions.Sentences(target.Passage).Take(256).ToArray();
            var terms=new Lazy<(string Text,HashSet<string> Terms)[]>(()=>lines.Where(x=>
                x.Words.Length is >=4 and <=240 && !x.Words.Any(char.IsControl)).Select(x=>
                (x.Words,Keywords(x.Words))).ToArray());
            static HashSet<string> Keywords(string text)=>CharacterRecall.SignificantWords(text)
                .Where(w=>w.Length>=5 && !SceneObservation.FunctionWord(w)).Take(64).ToHashSet(StringComparer.Ordinal);
            foreach (var (kind,id,at) in triggers)
            {
                if (kind=="fact" && (!FactVisibility.ForViewpoint(book.FactsById[id],target) ||
                    book.AuthorPolicy?.ProtectedFacts.Contains(id)==true)) continue;
                var label=kind=="fact" ? book.FactsById[id].Label :
                    kind=="condition" ? book.SituationsById.GetValueOrDefault(id)?.Label : null;
                var line=lines.FirstOrDefault(x=>at is int offset ? x.Start<=offset && offset<x.Start+x.Words.Length :
                    label is {Length:>=4} && WorldStudy.FindPhrase(x.Words,label.TrimEnd('.'),StringComparison.OrdinalIgnoreCase)>=0);
                foreach (var (origin,action) in sources[(kind,id)])
                {
                    if (origin.Chapter>=target.Chapter || origin.ViewpointId!=target.ViewpointId ||
                        origin.HistoryScope!=target.HistoryScope ||
                        book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter)!=
                        book.ProfileIdentities.At(target.ViewpointId,null,target.Chapter)) continue;
                    var quote=line.Words;
                    // The shared guard already proves a rule dependency. If the
                    // author used other words, nominate a sentence only when it
                    // also shares distinctive language with the source action.
                    if (quote==null && at==null)
                    {
                        var source=origin.Actions.First(a=>a.Id==action);
                        var words=Keywords(source.Passage+" "+source.Label);
                        words.ExceptWith(Keywords(origin.ViewpointName ?? ""));
                        if (words.Count<2) continue;
                        quote=terms.Value.Select(x=>(x.Text,Matches:words.Count(x.Terms.Contains)))
                            .Where(x=>x.Matches>=2 && x.Text!=source.Passage)
                            .OrderByDescending(x=>x.Matches).Select(x=>x.Text).FirstOrDefault();
                    }
                    if (quote is not {Length:>=4 and <=240} || quote.Any(char.IsControl) ||
                        target.Passage.IndexOf(quote,StringComparison.Ordinal)!=target.Passage.LastIndexOf(quote,StringComparison.Ordinal)) continue;
                    var link=new PassageDependency(origin.Id,action,target.Id,quote);
                    if (!old.Contains(link)) yield return new(link,
                        $"An earlier decision changes {kind} evidence used by a later {(at==null ? "choice" : "claim")}. Verify the connection.",
                        at!=null ? 95 : line.Words!=null ? 75 : 55);
                }
            }
        }
    }
}
