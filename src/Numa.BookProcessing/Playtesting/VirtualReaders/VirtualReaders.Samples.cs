using Numa.Core;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    // Large sweeps are an explicit local author operation. Keep only a small
    // set of replay cases, prioritizing the first example of each failure.
    public static async Task<VirtualSampleReport> SampleAsync(StoryPackage package, int readers, CancellationToken token=default)
    {
        if (readers is <1 or >10000) throw new ArgumentOutOfRangeException(nameof(readers),"Choose 1 to 10,000 virtual readers.");
        token.ThrowIfCancellationRequested();
        var edition = Edition(package);
        var plan = new Planner(edition);
        var starts = edition.Book.Scenarios.Take(10000).Select(s=>(string?)s.Id).Prepend(null).ToArray();
        var examples = new List<VirtualPath>();
        var scenes = new HashSet<string>();
        var errors = new Dictionary<string,int>(StringComparer.Ordinal);
        int commands=0, endings=0;
        for (var index=0;index<readers;index++)
        {
            token.ThrowIfCancellationRequested();
            var seed = index+1;
            var random = new Random(seed);
            var run = new Run(edition,plan,starts[index%starts.Length],"sample-"+seed) { Probed=true };
            run.Open(package);
            scenes.Add(run.StartScene);
            var tried = new HashSet<(string,string)>();
            while (!run.Finished && run.Steps.Count<ProbeLimit)
            {
                token.ThrowIfCancellationRequested();
                var scene = run.Scene;
                var choices = run.Save.Moments[^1].Menu ?? [];
                var eligible = choices.Where(c=>!tried.Contains((scene.Id,c.Label))).ToArray();
                var pool = eligible.Length>0 ? eligible : choices.ToArray();
                if (pool.Length==0) break;
                var choice = pool[random.Next(pool.Length)];
                tried.Add((scene.Id,choice.Label));
                var action = run.Options.Single(a=>a.Id==choice.Id);
                var prompt = action.Label.Length<=600 && (action.IsIncidental || random.Next(3)==0) &&
                    StoryEngine.ResolveCustom(edition.Book,run.Save.State,choice.Label)==choice.Id;
                var step = prompt ? new VirtualStep(scene.Id,"custom",choice.Label) : new(scene.Id,"choice",choice.Id);
                if (action.IsIncidental && !prompt && GuidInCommand(choice.Id))
                {
                    if (eligible.Length<=1) break;
                    continue;
                }
                await run.ExecuteAsync(step,token);
                scenes.Add(run.Save.State.SceneId);
            }
            commands+=run.Steps.Count;
            if (run.Failure is {} failure)
            {
                errors[failure.Code] = errors.GetValueOrDefault(failure.Code)+1;
                if (errors[failure.Code]==1 || examples.Count(p=>p.Failure!=null)<8)
                    examples.Insert(0,run.Report(ProbeLimit));
            }
            else
            {
                if (run.Scene.Ending) endings++;
                if (examples.Count<12) examples.Add(run.Report(ProbeLimit));
            }
            if (examples.Count>16) examples.RemoveAt(examples.Count-1);
        }
        return new(readers,commands,endings,scenes.Count,errors.Values.Sum(),errors,
            new(edition.Book.Id,edition.Book.Edition,edition.Digest,examples,[]));
    }

    private static bool GuidInCommand(string id) => id.Split('-').Any(s=>Guid.TryParseExact(s,"N",out _));
}
