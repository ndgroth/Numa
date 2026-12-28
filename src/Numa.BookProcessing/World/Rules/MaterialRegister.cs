using Numa.Core;

namespace Numa.BookStudio;

internal sealed record MaterialSignal(string Sense,string Cue);
internal sealed record MaterialEcho(string EarlierScene,string EarlierArticle,string EarlierEvidence,
    string Relation,string Reading,string Alternative);

// A recurring article is an editorial assertion. A single observed detail
// has no stable identity, even when another sentence uses the same noun.
internal static class MaterialRegister
{
    internal static void Validate(BookEdition book,IReadOnlyList<WardrobeReference> notes,CancellationToken token)
    {
        if (notes is not {Count:<=2048}) throw new InvalidDataException("Use up to 2,048 cited material observations.");
        var known=new Dictionary<string,WardrobeReference>(StringComparer.Ordinal);
        var seen=new HashSet<(string Scene,string Name,string Evidence)>();
        var anchors=new HashSet<(string Scene,string Article,string Evidence)>();
        foreach (var note in notes)
        {
            token.ThrowIfCancellationRequested();
            if (note is not {Article:{} article,SceneId.Length:>0} || !Wardrobe.Valid(article) ||
                note.Use is not ("worn" or "carried" or "heard" or "seen" or "recalled" or "stored" or "removed" or
                    "pictured" or "recorded" or "imagined" or "felt" or "tasted") ||
                !StudioSource.Short(note.Context,360) || !StudioSource.Short(note.Basis,180) ||
                note.ByClass && (note.Unlinked || article.Category==null) ||
                !seen.Add((note.SceneId,article.Name.ToUpperInvariant(),article.Evidence)) ||
                !anchors.Add((note.SceneId,article.Key,article.Evidence)) ||
                book.FindScene(note.SceneId) is not {} scene ||
                !scene.Passage.Contains(article.Evidence,StringComparison.Ordinal) ||
                !article.Evidence.Contains(article.Name,StringComparison.OrdinalIgnoreCase) ||
                article.ItemId!=null || article.WearerId!=null || article.Outfit!=null || article.Sound!=null ||
                article.Association!=null || article.Reminders!=null || article.Acoustics!=null ||
                article.Pictured || article.Sensations!=null)
                throw new InvalidDataException("Cite an exact local observation and leave gameplay rules out of the register.");
            if (note.Signal is { } signal && (!StudioSource.Short(signal.Sense,40) ||
                !StudioSource.Short(signal.Cue,200) || signal.Cue.Length<3 ||
                !article.Evidence.Contains(signal.Cue,StringComparison.Ordinal)))
                throw new InvalidDataException($"'{note.SceneId}' needs an exact sensory cue in the cited observation.");
            if (!known.TryAdd(article.Key,note) && (note.Unlinked || known[article.Key].Unlinked ||
                note.ByClass!=known[article.Key].ByClass ||
                !known[article.Key].Article.SameArticle(article)))
                throw new InvalidDataException($"Review the identity and material details for '{article.Key}' at '{note.SceneId}'.");
        }
        // The register can be in editorial order. Resolve both quotations
        // after validating every observation, independently of array position.
        foreach (var note in notes)
        {
            token.ThrowIfCancellationRequested();
            if (note.Echo is not {} link) continue;
            if (link.Relation is not ("recurrence" or "recognition" or "contrast" or "reinterpretation" or
                    "anticipation" or "absence" or "transfer") ||
                !anchors.Contains((link.EarlierScene,link.EarlierArticle,link.EarlierEvidence)) ||
                book.FindScene(link.EarlierScene)!.Chapter>=book.FindScene(note.SceneId)!.Chapter ||
                link.Relation is "recurrence" or "transfer" && (!note.Identified || note.Article.Key!=link.EarlierArticle) ||
                !StudioSource.Short(link.Reading,360) || !StudioSource.Short(link.Alternative,360) ||
                link.Reading.Equals(link.Alternative,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"'{note.SceneId}' needs an earlier, exact observation and two distinct readings.");
        }
    }

    internal static IEnumerable<(Scene Scene,Wearable Article)> Appearances(BookEdition book,CancellationToken token)
    {
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            foreach (var article in scene.World?.Body?.Wardrobe ?? []) yield return (scene,article);
        }
    }

    // A warning here is an editing question. Resolving one never changes a
    // reading, item state or the currently deployed artwork.
    internal static IEnumerable<string> Conflicts(BookEdition book,IReadOnlyList<WardrobeReference> notes,
        CancellationToken token)
    {
        var deployed=Appearances(book,token).ToLookup(t=>t.Article.Key);
        foreach (var entry in notes.Where(n=>n.Identified).GroupBy(n=>n.Article.Key))
        {
            token.ThrowIfCancellationRequested();
            var sample=entry.First().Article;
            if (deployed[entry.Key].FirstOrDefault().Article is { } actual &&
                !sample.SameArticle(actual with { ItemId=null }))
                yield return $"{sample.Name} · The compiled material, measurements or construction differ from the source register.";
            foreach (var note in entry.Where(n=>n.Use is "stored" or "removed" or "pictured" or "imagined" or "recorded"))
                if (deployed[entry.Key].Any(t=>t.Scene.Id==note.SceneId && !t.Article.Pictured && t.Article.Outfit==null &&
                    t.Article.ItemId==null))
                    yield return $"{sample.Name} · Check the unconditional appearance against the {note.Use} observation in chapter {book.FindScene(note.SceneId)!.Chapter}.";
        }
    }
}
