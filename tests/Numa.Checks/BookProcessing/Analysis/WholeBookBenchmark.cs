using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

// A separate invocation with no model or generation path. Never make the
// label file available to either the writers or the reviewing provider.
internal static class WholeBookBenchmark
{
    internal sealed record Expectation(string Category,string Earlier,string Later,bool Supported);
    internal sealed record Key(int Version,string SourceHash,IReadOnlyList<Expectation> Expectations);
    internal sealed record Match(Expectation Expected,string Decision);
    internal sealed record Result(int Version,string SourceHash,int Direct,int Ambiguous,int Expected,
        int FalseLinks,int ContestedControls,int Controls,int Unlabelled,IReadOnlyList<Match> Matches);

    internal static Result Score(ImportedBook source,WholeBookReview review,Key key)
    {
        if (!WholeBookAnalysis.Valid(review,source) || key.Version != 1 ||
            !source.Sha256.Equals(key.SourceHash,StringComparison.OrdinalIgnoreCase) ||
            key.Expectations is not { Count: >= 2 and <= 512 } || !key.Expectations.Any(x => x is { Supported:true }) ||
            !key.Expectations.Any(x => x is { Supported:false }))
            throw new InvalidDataException("Provide a reviewed reading and a version 1 key for this source with positive and negative controls.");
        var order = source.Chapters.SelectMany(c => c.Paragraphs).Select((p,i) => (p.Id,i)).ToDictionary(x => x.Id,x => x.i);
        var actual = review.Findings.ToDictionary(f => (f.Category,f.Earlier.ParagraphId,f.Later.ParagraphId));
        var labels = new HashSet<(string,string,string)>();
        var matches = new List<Match>();
        foreach (var e in key.Expectations)
        {
            if (e == null || !WholeBookAnalysis.Categories.Contains(e.Category) || string.IsNullOrEmpty(e.Earlier) ||
                string.IsNullOrEmpty(e.Later) || !order.TryGetValue(e.Earlier,out var a) ||
                !order.TryGetValue(e.Later,out var b) || a >= b || !labels.Add((e.Category,e.Earlier,e.Later)))
                throw new InvalidDataException("Expected one known category per distinct ordered paragraph pair.");
            var decision = actual.GetValueOrDefault((e.Category,e.Earlier,e.Later))?.Decision ?? "missing";
            matches.Add(new(e,decision));
        }
        int Count(bool supported,string decision) =>
            matches.Count(m => m.Expected.Supported == supported && m.Decision == decision);
        var positives = matches.Count(m => m.Expected.Supported);
        return new(1,source.Sha256,Count(true,"supported"),Count(true,"ambiguous"),positives,Count(false,"supported"),
            Count(false,"ambiguous"),matches.Count-positives,actual.Keys.Except(labels).Count(),matches);
    }

    internal static async Task ReportAsync(string manuscript,string report,string labels)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(manuscript),default,false);
        await using var saved = File.OpenRead(report);
        if (saved.Length > 4*1024*1024) throw new InvalidDataException("Use an editorial trial report up to 4 MiB.");
        using var document = await JsonDocument.ParseAsync(saved);
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 1 || root.GetProperty("sha256").GetString() != source.Sha256 ||
            root.GetProperty("wholeBook").Deserialize<WholeBookReview>(StudioModelCalls.Options) is not {} review)
            throw new InvalidDataException("The saved editorial trial does not match this manuscript.");
        await using var answer = File.OpenRead(labels);
        if (answer.Length > 256*1024) throw new InvalidDataException("Use a key up to 256 KiB.");
        var key = await JsonSerializer.DeserializeAsync<Key>(answer,StudioModelCalls.Options)
            ?? throw new InvalidDataException("No editorial answer key.");
        var result = Score(source,review,key);
        Console.WriteLine(JsonSerializer.Serialize(result,JsonSerializerOptions.Web));
    }
}
