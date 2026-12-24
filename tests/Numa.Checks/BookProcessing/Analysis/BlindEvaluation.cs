using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

// The answer key is opened only after all authoring calls finish. It cannot
// influence passage selection, the judge, role attribution or scene ranking.
internal static class BlindEvaluation
{
    internal sealed record Expectation(string Earlier, string Later, string Relation, bool Supported);
    internal sealed record Key(int Version, string SourceHash, IReadOnlyList<Expectation> Expectations);
    internal sealed record Result(int Found,int Expected,int FalseLinks,int NegativeControls,int Unlabelled);

    internal static async Task ReportAsync(string path, ImportedBook source, LiteraryReading reading)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length>256*1024) throw new InvalidDataException("Use an answer key up to 256 KiB.");
        var key = await JsonSerializer.DeserializeAsync<Key>(stream,StudioModelCalls.Options)
            ?? throw new InvalidDataException("Empty answer key.");
        var result=Score(source,reading,key);
        Console.WriteLine($"Blind comparison · {result.Found}/{result.Expected} expected links recovered · " +
            $"{result.FalseLinks}/{result.NegativeControls} negative controls linked · {result.Unlabelled} other links unscored.");
    }

    internal static Result Score(ImportedBook source, LiteraryReading reading,Key key)
    {
        if (key.Version!=1 || !string.Equals(key.SourceHash,source.Sha256,StringComparison.OrdinalIgnoreCase) ||
            reading.SourceHash!=source.Sha256 || key.Expectations is not { Count: >0 and <=512 })
            throw new InvalidDataException("Use a version 1 answer key for the evaluated manuscript.");
        var order = source.Chapters.SelectMany(c=>c.Paragraphs).Select((p,i)=>(p.Id,i)).ToDictionary(p=>p.Id,p=>p.i);
        var labels = new HashSet<(string,string,string)>();
        var actual = reading.Reviews.Where(r=>r.Decision is "arc" or "accept" or "compare")
            .Select(r=>(r.Earlier.ParagraphId,r.Later.ParagraphId,r.Relation)).ToHashSet();
        int expected=0,found=0,falseLinks=0;
        foreach (var e in key.Expectations)
        {
            if (e?.Earlier==null || e.Later==null || !LiteraryAnalysis.Relation(e.Relation) ||
                !order.TryGetValue(e.Earlier,out var a) || !order.TryGetValue(e.Later,out var b) || a>=b ||
                !labels.Add((e.Earlier,e.Later,e.Relation)))
                throw new InvalidDataException("Give distinct, ordered paragraph references in the evaluated sections and a supported relation.");
            var hit = actual.Contains((e.Earlier,e.Later,e.Relation));
            if (e.Supported) { expected++; if (hit) found++; }
            else if (hit) falseLinks++;
        }
        return new(found,expected,falseLinks,labels.Count-expected,actual.Except(labels).Count());
    }
}
