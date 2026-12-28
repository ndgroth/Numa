using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

// A blind manuscript check. This entry point never opens a cast register, a prior
// edition, Studio, a provider account or a publication. No source copy is written.
internal static class LiteraryAudit
{
    internal static async Task RunAsync(string path, string? sections = null, string? model = null, bool comparisonsOnly = false,
        string? answerKey = null)
    {
        ImportedBook source;
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            await using var text = File.OpenRead(path);
            source = await JsonSerializer.DeserializeAsync<ImportedBook>(text, JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("Supply an imported source.json.");
        }
        else source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(path),default,false);

        var selected = StudioSections.Select(source, sections ?? "");
        var manuscript = selected with { WorldHints=null, WorldFingerprints=null, RevisionReviewKeys=null };
        var paragraphs = manuscript.Chapters.SelectMany(c => c.Paragraphs).ToArray();
        var windows = StudioSource.Windows(manuscript).ToArray();
        var read = windows.SelectMany(w => w.Paragraphs).ToLookup(p => p.Id);
        Check.That(read.Count == paragraphs.Length &&
            paragraphs.All(p => string.Concat(read[p.Id].Select(s => s.Text)) == p.Text) &&
            windows.All(w => w.Paragraphs.Count <= 80 && w.Paragraphs.Sum(p => p.Text.Length) <= 8000),
            "bounded full reading reassembles every source paragraph exactly");
        var length = paragraphs.Sum(p => (long)p.Text.Length);
        var sample = manuscript.Chapters.SelectMany(StudioStoryThreads.Samples).Sum(s => (long)s.Text.Length);
        Console.WriteLine($"{source.FileName} · {manuscript.Chapters.Count} sections · {paragraphs.Length:N0} paragraphs · " +
            $"{windows.Length} windows · {length:N0}/{length:N0} characters · former thread sample {sample:N0} ({(double)sample/length:P1})");
        var pairs = RecurringPassages.Find(manuscript,default);
        Console.WriteLine($"Pairs proposed for review by recurring wording: {string.Join(", ",pairs.Select(p=>$"{p.First.Chapter}/{p.First.Evidence.ParagraphId}→{p.Last.Chapter}/{p.Last.Evidence.ParagraphId}"))}");
        if (model == null) return;

        using var http = LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        Console.WriteLine($"Local analysis with {installed.Name}, {installed.Digest}.");
        var provider = new LocalAnalysis(http,installed.Name);
        var temporary = Directory.CreateTempSubdirectory("numa-literary-audit-");
        try
        {
            var reading = comparisonsOnly
                ? new LiteraryReading(1,manuscript.Sha256,windows.Length,windows.Length,length,[]) { EmptyWindows=windows.Length }
                : (await ManuscriptCast.ReadAsync(manuscript,null,provider,temporary.FullName,readLiterature:true)).Literary!;
            if (comparisonsOnly) Console.WriteLine("Only the locally retrieved comparisons are sent for review.");
            else Check.That(reading.Characters == length && reading.ReviewedWindows == windows.Length,"complete source sent for literary reading");
            if (!comparisonsOnly)
            {
                reading = await CloseReading.AssessAsync(manuscript,reading,provider,temporary.FullName,null,null,default);
                if (reading.Assessment is {} assessment)
                {
                    Console.WriteLine($"{assessment.Passes} editorial passes, {assessment.Unverified} unverified, {assessment.PartialPasses} partially recovered, {assessment.RejectedFindings} invalid findings withheld.");
                    foreach (var item in assessment.Findings)
                        Console.WriteLine($"{item.Evidence.ParagraphId} · {item.Aspect} · {item.Basis} · {item.Interpretation}");
                }
            }
            Console.WriteLine($"{reading.Observations.Count} cited observations.");
            foreach (var o in reading.Observations.Where(o => o.Importance == 3).Take(24))
                Console.WriteLine($"{o.Chapter} {o.Evidence.ParagraphId} · {o.Basis} · {o.Kind} · {o.Observer} · {o.Summary}");
            var result = await LiteraryAnalysis.AnalyzeAsync(manuscript,reading,provider,temporary.FullName,null,default);
            Check.That(LiteraryAnalysis.Problems(result.Reading,manuscript).Count == 0 &&
                StudioStoryThreads.Problems(result.Threads,manuscript).Count == 0, "valid review records and playable thread inputs");
            foreach (var review in result.Reading.Reviews.Take(32))
                Console.WriteLine($"{review.Earlier.ParagraphId} → {review.Later.ParagraphId} · {review.Decision} · {review.Relation} · {review.Interpretation} · {review.Reason}");
            Console.WriteLine($"{result.Threads.Count} retained developments · {result.Threads.Count(t => t.Connection != null)} optional connections · {result.Reading.UnverifiedGroups} groups without a valid model review.");
            Console.WriteLine($"{result.Reading.PartialGroups} partially recovered groups · {result.Reading.RejectedLinks} invalid comparisons withheld.");
            if (answerKey!=null) await BlindEvaluation.ReportAsync(answerKey,manuscript,result.Reading);
        }
        finally { temporary.Delete(recursive:true); }
    }

    internal static HttpClient LocalClient() => new(new SocketsHttpHandler { AllowAutoRedirect=false, UseProxy=false })
    {
        BaseAddress=new("http://127.0.0.1:11434"), Timeout=TimeSpan.FromMinutes(4),
        MaxResponseContentBufferSize=256*1024
    };

    internal sealed class LocalAnalysis(HttpClient http,string model,bool quiet=false,bool editorial=false,
        int context=16384) : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default) => ReadAsync(task,instruction,input,
                input is JsonElement payload && WritingContract.Schema(task,payload) is { } schema ? schema : "json",
                maxTokens,cancellationToken);
        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default) =>
            ReadAsync(task,instruction,input,schema,maxTokens,cancellationToken);
        private async Task<JsonElement?> ReadAsync(StoryTask task,string instruction,object input,object format,
            int maxTokens,CancellationToken cancellationToken)
        {
            var json = JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            if (task is not (StoryTask.Reasoning or StoryTask.Prose) || Encoding.UTF8.GetByteCount(json) > 96*1024)
                throw new InvalidDataException("Unexpected local literary request.");
            if (!quiet)
            {
                Console.WriteLine($"Reading {instruction.Split('.')[0]} · {json.Length:N0} input characters.");
                if (instruction.Contains("Correct this validation failure",StringComparison.Ordinal))
                    Console.WriteLine(instruction.Split('\n')[^1]);
            }
            // Some local models penalize every repeated token by default.
            // A structured editorial reply must repeat keys and source IDs.
            object options = editorial
                ? new {temperature=0,seed=13,num_ctx=context,num_predict=maxTokens,presence_penalty=0,frequency_penalty=0,repeat_penalty=1}
                : new {temperature=0,seed=13,num_ctx=16384,num_predict=maxTokens};
            using var response = await http.PostAsJsonAsync("/api/chat",new
            {
                model,stream=false,think=false,format,
                messages=new[]{new {role="system",content=instruction},new {role="user",content=json}},
                options
            },cancellationToken);
            response.EnsureSuccessStatusCode();
            var value = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var reply = value.GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrEmpty(reply)) return null;
            try { return JsonSerializer.Deserialize<JsonElement>(reply); }
            catch (JsonException ex)
            {
                if (editorial && !quiet)
                    Console.WriteLine($"Invalid JSON near byte {ex.BytePositionInLine}, line {ex.LineNumber}. " +
                        $"Output length {reply.Length}, stop reason {value.GetProperty("done_reason")}.");
                return null;
            }
        }
    }
}
