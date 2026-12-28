using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using ParagraphPair = (int From, int To);

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    private sealed record CausalReport(int Version,string Sha256,string Model,string Digest,string? Critic,
        string? CriticDigest,string[] ParagraphIds,CausalStudy? Causality,int Reviews,
        EditorialRouting? Routing=null);
    private sealed record CausalKey(int Version,int[][] Causes,int[][] Unsupported,string? Notes=null);

    internal static Task CausalAsync(string file,string output,string model,string? critic=null,bool play=false,
        string? baseline=null) => RunCausalAsync(file,output,model,critic,play,baseline,discover:false);

    internal static Task DiscoverAsync(string file,string baseline,string output,bool play,string? assisted=null) =>
        RunCausalAsync(file,output,"--exchange",null,play,baseline=="--fresh" ? null : baseline,discover:true,assisted);

    // Let the compiler discover the cast. No prepared decisions, earlier interpretations or key.
    private static async Task RunCausalAsync(string file,string output,string model,string? critic,bool play,
        string? baseline,bool discover,string? assisted=null)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToArray();
        var windows = StudioSource.Windows(source).Count();
        var literary = new LiteraryReading(1,source.Sha256,windows,windows,paragraphs.Sum(p => (long)p.Text.Length),[])
            { EmptyWindows=windows };
        var request = new StudioRequest("Causal reading trial","Independent manuscript","",[]);
        var draft = FullBookCompiler.CreateDraft(source,request) with { Literary=literary };
        var roles = draft.Cast.Select(c => c.Id).Where(id => id!=FullBookCompiler.BaselineId).ToArray();
        Check.That(roles.Length>0 && EditionCompiler.Check(draft,source,roles).Count==0,
            "The original draft must have a playable character route before the causal trial.");

        var exchange = model=="--exchange";
        if (exchange && critic!=null) throw new InvalidDataException("The exchange handles both editorial roles.");
        using var http = exchange ? null : LiteraryAudit.LocalClient();
        var writer = http==null ? null : await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var reviewer = http==null || critic==null ? null : await OllamaStoryEmbeddings.InstalledAsync(http,critic);
        if (reviewer!=null && reviewer.Digest==writer?.Digest) throw new InvalidDataException("Choose a distinct critic.");
        var name = writer?.Name ?? "Independent editorial exchange";
        var digest = writer?.Digest ?? "causal-exchange-v1";
        var cacheKey = ManuscriptCast.Hash(new { protocol="causal-v1",digest,criticDigest=reviewer?.Digest });
        var root = Path.Combine(output,source.Sha256);
        var directory = Directory.CreateDirectory(discover ? root : Path.Combine(root,cacheKey)).FullName;
        var files = new ReviewExchange(directory,discover,requireReadings:discover && baseline!=null);
        TrialProvider Local(string id) => new(new LiteraryAudit.LocalAnalysis(http!,id,editorial:true));
        IStoryProvider provider = exchange ? files : Local(name);
        if (reviewer!=null) provider = new EditorialModels(provider,Local(reviewer.Name))
        {
            Specialist=baseline==null ? null : new(files,"independent-reassessment",0.10m,0.04m,StoryTask.Reasoning)
        };

        var temp = Directory.CreateTempSubdirectory("numa-causal-");
        try
        {
            // Only raw local checkpoints, never reports, specialist replies or answer keys.
            if (baseline!=null)
            {
                var previous=discover ? LocalReadings(baseline,source.Sha256) :
                    new DirectoryInfo(Path.Combine(baseline,source.Sha256,cacheKey,"causality-v1"));
                var targetCache=Directory.CreateDirectory(Path.Combine(temp.FullName,"causality-v1"));
                foreach (var item in previous.EnumerateFiles("*.json").Take(32))
                    if (item.Name.Length==69 && item.Name[..64].All(char.IsAsciiHexDigit) &&
                        item.Length<=256*1024 && !item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        item.CopyTo(Path.Combine(targetCache.FullName,item.Name));
                if (discover)
                {
                    name="Local readings with independent editorial exchange";
                    digest=previous.Parent!.Name;
                    if (assisted!=null)
                    {
                        var recorded=Path.Combine(assisted,source.Sha256,digest);
                        if (!Directory.Exists(recorded)) throw new InvalidDataException("A matching specialist review is required.");
                        name="Local readings with prior specialist and independent discovery";
                        provider=new EditorialModels(files,files)
                        {
                            Specialist=new(new ReviewExchange(recorded,replayOnly:true),"independent-reassessment",
                                0.10m,0.04m,StoryTask.Reasoning)
                        };
                    }
                }
            }
            // Pending replies must never become reusable editorial checkpoints.
            var prepared = await CausalReading.PrepareAsync(draft,source,provider,exchange || baseline!=null ? temp.FullName : directory,
                null,default,recoverMissing:true,discover:discover);
            if (discover && baseline!=null && prepared.Causality==null)
                throw new InvalidDataException("This manuscript has no matching causal reading to replay.");
            if (play && files.Pending==0)
                prepared=await AlternativeHistories.PrepareAsync(prepared,source,provider,temp.FullName,null,default);
            if (files.Pending>0)
            {
                var stage=files.PendingFirstReading ? "first reading" : "editorial";
                Console.WriteLine($"{files.Pending} {stage} requests pending in {directory}.");
                return;
            }
            var target = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(target,"causal-trial","1.0",request.Title,request.Author,prepared,source,roles);
            var package = StoryPackage.Load(target);
            if (play)
            {
                await SaveCausalPlayAsync(package,prepared,source,directory);
                if (!discover) return;
            }
            var result = new CausalReport(1,source.Sha256,name,digest,reviewer?.Name,reviewer?.Digest,
                paragraphs.Select(p => p.Id).ToArray(),prepared.Causality,CausalReading.Reviews(prepared).Count(),prepared.Routing);
            var path = Path.Combine(directory,"result.json");
            await File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(result,JsonSerializerOptions.Web));
            Console.WriteLine($"{source.FileName} · {name} · {roles.Length} viewpoints · {result.Reviews} private links. Report saved to {path}.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task SaveCausalPlayAsync(StoryPackage package,StudioDraft prepared,ImportedBook source,
        string directory)
    {
        var test=await EditionPlaytest.RunAsync(package,prepared,source:source);
        var histories=test.Histories ?? new HistoryPlaytestReport(1,0,0,0,0);
        var book=package.Book;
        var endings=book.Scenes.Where(s=>s.Ending && s.HistoryScope!=null).ToLookup(s=>s.HistoryScope!);
        var paths=(prepared.Histories?.Paths ?? []).Select(p=>new { p.Viewpoint,p.Chapter,p.LaterChapter,
            p.Story,p.RetainedEvent,activated=Activated(p),publishedEndings=endings[EditionCompiler.HistoryKey(p)].Count() });
        var data=new { version=1,source.Sha256,histories,publishedEndings=endings.Sum(g=>g.Count()),paths };
        await File.WriteAllBytesAsync(Path.Combine(directory,"play.json"),
            JsonSerializer.SerializeToUtf8Bytes(data,JsonSerializerOptions.Web));
        Console.WriteLine(JsonSerializer.Serialize(histories,JsonSerializerOptions.Web));

        // The playtest counts reachable commitments in aggregate. For a partial result,
        // follow ordinary visits to identify which ones the reader could actually take.
        bool Activated(AlternativeHistory path)
        {
            if (histories.Reached==0) return false;
            if (histories.Reached==histories.Proposed) return true;
            var topic=EditionCompiler.HistoryKey(path);
            var probe=new AgencyPlaytest(package);
            return book.Scenes.Where(s=>s.HistoryScope==null && s.ViewpointId==path.Viewpoint &&
                    s.Chapter==path.Chapter && s.Actions.Any(a=>a.Topic==topic))
                .SelectMany(s=>probe.HistoryVisits(s,default)).Any(state=>StoryEngine.Available(book,state)
                    .Any(a=>a.Topic==topic && a.To!=null && book.FindScene(a.To)?.HistoryScope==topic));
        }
    }

    private static DirectoryInfo LocalReadings(string baseline,string hash)
    {
        var folder=new DirectoryInfo(Path.Combine(baseline,hash));
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            folder.EnumerateDirectories().Where(d=>d.Name.Length==64 && d.Name.All(char.IsAsciiHexDigit) &&
                !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Select(d=>new DirectoryInfo(Path.Combine(d.FullName,"causality-v1")))
                .Where(d=>d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Take(2).ToArray() is not [var readings])
            throw new InvalidDataException("Choose a baseline with exactly one local causal cache for this manuscript.");
        return readings;
    }

    // This invocation has no provider. Open the key only after checking the saved source and citations.
    internal static async Task ScoreCausalAsync(string file,string report,string key)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToArray();
        await using var saved = File.OpenRead(Directory.Exists(report) ? Path.Combine(report,"result.json") : report);
        if (saved.Length>4*1024*1024) throw new InvalidDataException("Use a causal trial report up to 4 MiB.");
        var trial = await JsonSerializer.DeserializeAsync<CausalReport>(saved,StudioModelCalls.Options);
        if (trial is not { Version:1 } || trial.Sha256!=source.Sha256 ||
            !trial.ParagraphIds.SequenceEqual(paragraphs.Select(p => p.Id)) ||
            trial.Causality is {} study && (study.Version is not (1 or CausalReading.Version) || study.SourceHash!=source.Sha256))
            throw new InvalidDataException("The causal trial must match this manuscript and its paragraph order.");
        var (decisions,coverage) = CausalDecisions(trial.Causality,paragraphs);
        var supported = decisions.Where(entry => entry.Value.Contains("supported")).Select(entry => entry.Key).ToHashSet();

        await using var answer = File.OpenRead(key);
        if (answer.Length>256*1024) throw new InvalidDataException("Use a key up to 256 KiB.");
        var labels = await JsonSerializer.DeserializeAsync<CausalKey>(answer,StudioModelCalls.Options);
        if (labels is not { Version:1, Causes.Length:>0, Unsupported.Length:>0 })
            throw new InvalidDataException("Use a version 1 key with causes and negative controls.");
        var expected = Pairs(labels.Causes);
        var controls = Pairs(labels.Unsupported);
        if (expected.Overlaps(controls)) throw new InvalidDataException("A cause cannot also be a negative control.");

        var score = new
        {
            version=1, trial.Sha256, trial.Model, trial.Critic, trial.Reviews, coverage,
            found=expected.Count(supported.Contains), expected=expected.Count,
            recovered=Details(expected.Intersect(supported)),
            missed=Details(expected.Except(supported)),
            extra=Details(supported.Except(expected).Except(controls)),
            falseLinks=controls.Count(supported.Contains), controls=controls.Count,
            negatives=Details(controls)
        };
        Console.WriteLine(JsonSerializer.Serialize(score,JsonSerializerOptions.Web));

        HashSet<ParagraphPair> Pairs(int[][] rows)
        {
            var pairs = new HashSet<ParagraphPair>();
            foreach (var row in rows)
                if (row is not [var from,var to] || from<1 || from>=to || to>paragraphs.Length || !pairs.Add((from,to)))
                    throw new InvalidDataException("Use distinct earlier and later paragraph numbers starting at one.");
            return pairs;
        }

        // A missing proposal is different from an explicit rejection or a disputed claim.
        object Details(IEnumerable<ParagraphPair> pairs) => pairs.Order().Select(pair => new
        {
            pair.From,pair.To,decisions=decisions.TryGetValue(pair,out var values) ? values.Order().ToArray() : ["missing"]
        });
    }

    private static (Dictionary<ParagraphPair,HashSet<string>> Decisions,Dictionary<string,int[]> Coverage)
        CausalDecisions(CausalStudy? study,SourceParagraph[] paragraphs)
    {
        var numbers = paragraphs.Select((p,i) => (p.Id,Number:i+1)).ToDictionary(p => p.Id,p => p.Number);
        var decisions = new Dictionary<ParagraphPair,HashSet<string>>();
        var coverage = new Dictionary<string,int[]>();
        foreach (var view in study?.Perspectives ?? [])
        {
            // Each viewpoint numbers only its selected passages, possibly skipping source paragraphs.
            var local = new Dictionary<int,int>();
            foreach (var passage in view.Passages)
            {
                if (passage.Index<1 || !numbers.TryGetValue(passage.Evidence.ParagraphId,out var number) ||
                    string.IsNullOrWhiteSpace(passage.Evidence.Quote) ||
                    !paragraphs[number-1].Text.Contains(passage.Evidence.Quote,StringComparison.Ordinal) ||
                    !local.TryAdd(passage.Index,number))
                    throw new InvalidDataException("The saved viewpoint contains an invalid source passage.");
            }
            coverage.Add(view.Viewpoint,local.OrderBy(p => p.Key).Select(p => p.Value).ToArray());
            foreach (var finding in view.Findings)
            {
                if (!local.TryGetValue(finding.From,out var from) || !local.TryGetValue(finding.To,out var to) ||
                    from>=to || finding.Decision is not ("supported" or "unsupported" or "disputed" or "conflict" or "unverified"))
                    throw new InvalidDataException("The saved causal finding has invalid references or a decision outside the contract.");
                if (!decisions.TryGetValue((from,to),out var values))
                    decisions[(from,to)] = values = [];
                values.Add(finding.Decision);
            }
        }
        return (decisions,coverage);
    }
}
