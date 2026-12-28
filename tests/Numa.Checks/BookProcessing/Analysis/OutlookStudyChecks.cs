using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class OutlookStudyChecks
{
    private sealed record Line(string Actor,string Text,string Topic,string Kind,string Cue,string? Other=null);
    private static readonly Line[] Crossing =
    [
        new("Romi","After a safe landing, Romi grew more confident steering the cedar skiff.","cedar skiff","confidence-rises","grew more confident"),
        new("Romi","The boatyard gave the cedar skiff a new sail while Romi watched.","cedar skiff","unknown",""),
        new("Romi","With three successful crossings, Romi felt even more confident steering the cedar skiff.","cedar skiff","confidence-rises","even more confident"),
        new("Romi","After the collision, Romi lost confidence in her ability to steer the cedar skiff.","cedar skiff","confidence-falls","lost confidence"),
        new("Romi","Romi regained her confidence at the helm of the cedar skiff after a week of practice.","cedar skiff","confidence-rises","regained her confidence")
    ];

    private static readonly Line[] Quarry =
    [
        new("Sal","After the cave-in, Sal grew more afraid of the quarry shaft.","quarry shaft","fear-rises","grew more afraid"),
        new("Sal","Sal was less willing to risk the night descent after a rope snapped.","night descent","risk-falls","less willing to risk"),
        new("Sal","Sal's fear of the quarry shaft eased after the rescue drills.","quarry shaft","fear-falls","fear of the quarry shaft eased"),
        new("Sal","Sal became more willing to take risks on the night descent.","night descent","risk-rises","more willing to take risks"),
        new("Sal","Sal took the night descent because the guard forced him to.","night descent","unknown","")
    ];

    private static readonly Line[] Council =
    [
        new("Bia","Bia told Leon she had grown more loyal to him since he defended the harbour pact.","harbour pact","loyalty-rises","grown more loyal","Leon"),
        new("Bia","Bia became more assertive at the winter council.","winter council","assertiveness-rises","became more assertive"),
        new("Bia","When Leon broke the harbour pact, Bia's loyalty to him weakened.","harbour pact","loyalty-falls","loyalty to him weakened","Leon"),
        new("Bia","Bia grew more reluctant to speak up at the winter council.","winter council","assertiveness-falls","more reluctant to speak up"),
        new("Leon","Leon said he now drew a firmer line against opening the sealed letters.","sealed letters","boundary-rises","drew a firmer line"),
        new("Leon","Leon grew even firmer in his refusal to read the sealed letters.","sealed letters","boundary-rises","even firmer in his refusal"),
        new("Leon","Leon opened the sealed letters at gunpoint.","sealed letters","unknown","")
    ];

    private static (ImportedBook Source,StudioDraft Draft) Book(Line[] lines)
    {
        var chapters = lines.Select((line,i) => new ImportedChapter(i+1,$"Day {i+1}",
            [new($"p{i+1}",i+1,i+1,line.Text)])).ToArray();
        var source = new ImportedBook("journey.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var names = lines.Select(l => l.Actor).Distinct().ToList();
        var draft = FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",names));
        var observations = lines.Select((l,i) => new LiteraryObservation(i+1,new($"p{i+1}",l.Text),
            "choice","source","Private evaluation.",l.Other == null ? [l.Actor] : [l.Actor,l.Other],l.Actor,3)).ToArray();
        var windows = StudioSource.Windows(source).Count();
        return (source,draft with
        {
            Literary = new(1,source.Sha256,windows,windows,lines.Sum(l => (long)l.Text.Length),observations)
        });
    }

    internal static async Task LocalAsync(string model,bool discover)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var local = new LiteraryAudit.LocalAnalysis(http,installed.Name);
        var options = discover ? new[] { Crossing } : new[] { Crossing,Quarry,Council };
        int found = 0, expected = 0, extras = 0, negatives = 0, incorrect = 0;
        foreach (var lines in options)
        {
            var (source,draft) = Book(lines);
            var folder = Directory.CreateTempSubdirectory("numa-outlook-local-");
            try
            {
                var reviewed = discover ? await PerspectiveEvaluation.DiscoverAsync(source,local,folder.FullName) :
                    await CharacterStudies.EnrichAsync(draft,source,new Reviewer(lines,local),folder.FullName,null,default);
                Check.That(CharacterStudies.Problems(reviewed,source).Count == 0,"valid evidence in local outlook review");
                var names = ManuscriptCast.UniqueNames(reviewed.Cast);
                string? Id(string? name) => name == null ? null : names.GetValueOrDefault(StudioSource.Key(name))?.Id;
                var study = reviewed.Literary!.Outlook;
                Console.WriteLine($"{lines[0].Actor} · source observations {reviewed.Literary.Observations.Count}, " +
                    $"character reviews {study?.Considered ?? 0}, incomplete {study?.Incomplete ?? 0}");
                if (discover)
                {
                    foreach (var o in reviewed.Literary.Observations)
                        Console.WriteLine($"Observed by {o.Observer ?? "unknown"} · {o.Chapter} · {o.Kind} · {o.Importance}");
                    foreach (var actor in reviewed.Cast.Where(c => c.Id != FullBookCompiler.BaselineId))
                        Console.WriteLine($"{actor.Name} · cast citations {actor.CastObservations.Count}, " +
                            $"character findings {actor.Study?.Findings.Count ?? 0}");
                }
                var all = (study?.Arcs ?? []).SelectMany(a => a.Points.Select(p => (Arc:a,Point:p))).ToArray();
                foreach (var (index,line) in lines.Index())
                {
                    var rows = all.Where(r => r.Point.Chapter == index+1).ToArray();
                    var match = rows.Any(r => r.Arc.ActorId == Id(line.Actor) && r.Arc.TowardId == Id(line.Other) &&
                        r.Arc.Dimension == PerspectiveEvidence.Lane(line.Kind) &&
                        r.Point.Delta == PerspectiveEvidence.OutlookDelta(line.Kind) &&
                        r.Arc.Topic.Contains(line.Topic,StringComparison.OrdinalIgnoreCase));
                    if (line.Kind == "unknown") { negatives++; if (rows.Length != 0) incorrect++; }
                    else { expected++; if (match) found++; }
                    extras += rows.Length - (match ? 1 : 0);
                    var actual = rows.Select(r => $"{r.Arc.Dimension} {r.Point.Delta:+0;-0} · {r.Arc.Topic}");
                    Console.WriteLine($"Chapter {index+1} expected {line.Kind}. Found {string.Join(", ",actual.DefaultIfEmpty("no conclusion"))}.");
                }
            }
            finally { folder.Delete(true); }
        }
        Console.WriteLine($"{installed.Name} · {(discover ? "text alone" : "supplied attributions")} · " +
            $"{found}/{expected} changes, {extras} other results, {incorrect}/{negatives} negative controls produced a claim.");
    }

    private sealed class Reviewer(Line[] lines,IStoryProvider? local=null,string? fault=null,CancellationTokenSource? cancel=null)
        : IStoryProvider
    {
        public bool Enabled => true;
        internal int Proposals,Reviews;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            object result = prompt.Contains("NUMA_CHARACTER_STUDIES") ? new { findings=Array.Empty<object>() } :
                prompt.Contains("NUMA_PERSPECTIVE_REREAD") ? new { rows=Array.Empty<object>() } :
                throw new InvalidOperationException("Unexpected review");
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
        }

        public async Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            if (!prompt.Contains("NUMA_CHARACTER_OUTLOOK") && !prompt.Contains("NUMA_OUTLOOK_REVIEW"))
                return await AskAsync(task,prompt,input,maxTokens,token);
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var check = prompt.Contains("NUMA_OUTLOOK_REVIEW");
            if (check)
            {
                Reviews++;
                cancel?.Cancel();
                token.ThrowIfCancellationRequested();
                if (fault == "invalid") return null;
            }
            else Proposals++;
            var passages = data.GetProperty("passages").EnumerateArray().ToArray();
            Check.That(passages.Length <= 8 && !data.ToString().Contains("Private evaluation") &&
                passages.All(p => !p.TryGetProperty("kind",out _) && !p.TryGetProperty("cue",out _)) &&
                schema.GetRawText().Contains("confidence-rises"),"bounded source-only reading and independent verification");
            if (local != null) return await local.AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
            var rows = passages.Select(p =>
            {
                int chapter = p.GetProperty("chapter").GetInt32();
                int number = p.GetProperty("number").GetInt32();
                var line = lines[chapter-1];
                var kind = check && fault == "opposite" && chapter == 3 ? "confidence-falls" : line.Kind;
                string cue = check && fault == "borrowed" && chapter == 1 ? lines[2].Cue : line.Cue;
                string? other = fault == "peer" ? "Wrong person" : line.Other;
                return check ? (object)new { number,kind,cue } : new { number,kind,cue,line.Topic,other };
            });
            return JsonSerializer.SerializeToElement(new { rows },JsonSerializerOptions.Web);
        }
    }
}
