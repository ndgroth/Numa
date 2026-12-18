using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

// Legacy packages often lack the original authoring dossier. A matched sentence
// is a question for the editor, never a new law or an instruction to the model.
public static class EditionRuleReview
{
    private sealed record Proposal(string Scene,int Chapter,string Kind,int Start,int Length);

    public static async Task<int> WriteAsync(StoryPackage package,string path,CancellationToken token=default)
    {
        if (!Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a new JSON file for the rule review.");
        var rows = new List<Proposal>();
        var total = 0;
        foreach (var scene in package.Book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            var citations = scene.SourceSituations.Select(s=>s.Quote)
                .Concat(scene.SituationClaims.Select(s=>s.Quote))
                .Concat(scene.LocationClaims.Select(c=>c.Quote))
                .Concat(scene.SourceHandoffs.Select(t=>t.Quote))
                .Concat((scene.World?.Laws ?? []).Select(l=>l.Principle)
                    .Where(p=>scene.Passage.Contains(p,StringComparison.Ordinal)))
                .ToHashSet(StringComparer.Ordinal);
            var count = 0;
            foreach (var (kind,offset,quote) in RuleCoverage.Missing(scene.Passage,citations))
            {
                total++;
                if (++count<=32 && rows.Count<4096) rows.Add(new(scene.Id,scene.Chapter,kind,offset,quote.Length));
            }
        }
        var report = new
        {
            version=1, bookId=package.Book.Id, package.Book.Edition,
            bookSha256=Convert.ToHexString(package.BookDigest.Span), worldDigest=Convert.ToHexString(package.WorldDigest.Span),
            basis="proposal", total, omitted=total-rows.Count, proposals=rows
        };
        token.ThrowIfCancellationRequested();
        await using var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        await JsonSerializer.SerializeAsync(stream,report,JsonSerializerOptions.Web,token);
        return total;
    }
}
