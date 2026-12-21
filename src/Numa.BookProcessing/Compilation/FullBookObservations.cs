namespace Numa.BookStudio;

public static partial class FullBookCompiler
{
    // Add only missing chapter anchors. Reviewed encounters and exclusions are
    // applied afterwards, so the model cannot override an editor's decision.
    private static void AddObservedRoles(List<Section> sections, List<CastProfile> cast,
        List<AdaptedScene> scenes, ManuscriptCast analysis, IReadOnlyList<SourceCastIdentity> identities,
        IReadOnlySet<string> ignored, IReadOnlySet<string> scoped, Func<string,string> castId)
    {
        if (analysis.Anchors.Count == 0) return;
        var source = sections.SelectMany(section => section.Chapter.Paragraphs.Select(p => (section,p)))
            .ToDictionary(item => item.p.Id);
        var occupied = scenes.Select(s => (s.Viewpoint, s.Chapter)).ToHashSet();
        var generic = analysis.Anchors.Where(a => a.Person.Name.StartsWith("the ",StringComparison.OrdinalIgnoreCase))
            .GroupBy(a => Fold(a.Person.Name)).Where(g => g.Select(x => x.Chapter).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet();
        foreach (var hit in analysis.Anchors)
        {
            var name = hit.Person.Name;
            var key = Fold(name);
            if (ignored.Contains(key)) continue;
            var reviewed = identities.FirstOrDefault(c => c.Aliases.Append(c.Name).Any(n => Fold(n) == key) ||
                c.AliasesByChapter.Any(a => Fold(a.Key) == key && a.Value.Contains(hit.Chapter)));
            if (reviewed == null && (scoped.Contains(key) || generic.Contains(key))) continue;
            var canonical = reviewed?.Name ?? name;
            var id = castId(canonical);
            var matches = cast.Where(c => c.Id != BaselineId && (c.Id == id ||
                c.Aliases.Append(c.Name).Any(a => Fold(a) == Fold(canonical)))).ToArray();
            if (matches.Length > 1) continue;
            var actor = matches.SingleOrDefault();
            if (actor == null && !key.Contains(' ') && reviewed == null)
            {
                var possible = cast.Where(c => c.Id != BaselineId && Personal(c.Name).Split(' ').Contains(key)).ToArray();
                if (possible.Length > 1) continue;
                actor = possible.SingleOrDefault();
            }
            if (actor == null)
            {
                actor = new(id,canonical,reviewed?.Aliases ?? [],hit.Person.Description,"",
                    "An attributed source moment: " + hit.Evidence.Quote,[hit.Evidence]);
                cast.Add(actor);
            }
            else if (!scoped.Contains(key) && !actor.Aliases.Append(actor.Name).Any(a => Fold(a) == key))
            {
                var index = cast.IndexOf(actor);
                cast[index] = actor = actor with { Aliases = [..actor.Aliases,name] };
            }
            if (!occupied.Add((actor.Id,hit.Chapter))) continue;
            var (section,paragraph) = source[hit.Evidence.ParagraphId];
            var line = new Line(paragraph,hit.Evidence.Quote,Fold(hit.Evidence.Quote));
            scenes.Add(CharacterScene(actor.Id,actor.Name,new(hit.Chapter,line,1),section) with { Evidence = [hit.Evidence] });
        }
    }
}
