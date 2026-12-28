using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    // One writer batch followed by one reviewer batch avoids loading two
    // models per passage. Originals and suggestions stay in memory.
    private sealed class WordingReader(LiteraryAudit.LocalAnalysis model) : IStoryProvider
    {
        internal readonly Dictionary<string,JsonElement?> Drafts=[];
        internal int Calls;
        internal bool Reading;
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Use the treatment contract.");
        public async Task<JsonElement?> AskTreatmentAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default)
        {
            var key=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            if (task==StoryTask.Prose && Reading) return Drafts[key];
            if (task==StoryTask.Reasoning && !Reading) return null;
            Calls++;
            var result=await model.AskStructuredAsync(task,instruction,input,schema,maxTokens,cancellationToken);
            if (task==StoryTask.Prose)
            {
                Drafts.Add(key,result);
            }
            return result;
        }
    }

    internal static async Task TreatmentsAsync(string writerId,string criticId)
    {
        using var http=LiteraryAudit.LocalClient();
        var writer=await OllamaStoryEmbeddings.InstalledAsync(http,writerId);
        var critic=await OllamaStoryEmbeddings.InstalledAsync(http,criticId);
        if (writer.Digest==critic.Digest) throw new InvalidDataException("Choose two distinct local models.");
        var author=new WordingReader(new(http,writer.Name,quiet:true,editorial:true,context:4096));
        var review=new WordingReader(new(http,critic.Name,quiet:true,editorial:true,context:4096));
        var rows=await File.ReadAllLinesAsync(Program.Fixture("specialist-readers","treatments.txt"));
        var cases=rows.Where(line=>line.Length>0).Select(line=>
        {
            if (line.Split('|') is not [var kind,var source,var cue,var preserve,var approved])
                throw new InvalidDataException("Check the literary test row.");
            var basis=new LiteraryTreatment(kind,2,cue,approved){MaximumWords=50,AllowRephrasing=true,Preserve=preserve};
            Check.That(basis.Valid(source),"fixture cue, treatment and protected words");
            return (source,basis);
        }).ToArray();
        Check.That(cases.Length==12 && cases.DistinctBy(c=>c.basis.Kind).Count()==12,"one case per tested area");
        var clock=System.Diagnostics.Stopwatch.StartNew();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        foreach (var (source,basis) in cases)
            await TreatmentWriting.ProposeAsync(author,review,source,basis,limit.Token);
        author.Reading=review.Reading=true;
        var accepted=0;
        foreach (var (source,basis) in cases)
        {
            int before=review.Calls;
            var text=await TreatmentWriting.ProposeAsync(author,review,source,basis,limit.Token);
            if (text!=null)
            {
                Check.That(basis.Fits(text) && review.Calls==before+1 && text!=basis.Paragraph,"verify the approved wording and reviewer");
                accepted++;
            }
            Console.WriteLine($"{basis.Kind} · "+(text!=null ? "accepted" : before==review.Calls ? "local fallback" : "review fallback"));
        }
        var reproduced=cases.Count(item=>author.Drafts.Values.Any(d=>d is {ValueKind:JsonValueKind.Object} obj &&
            obj.TryGetProperty("paragraph",out var p) && p.ValueKind==JsonValueKind.String &&
            LiteraryReview.CopyReason(p.GetString()!,item.basis.Paragraph)!=null));
        Console.WriteLine($"Literary trial · {author.Calls} drafts · {reproduced} repeats · {review.Calls} reviews · {accepted}/{cases.Length} accepted · {clock.Elapsed.TotalSeconds:F2}s.");
    }
}
