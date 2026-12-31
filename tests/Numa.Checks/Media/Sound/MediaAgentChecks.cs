using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MediaAgentChecks
{
    private const string Hidden = "The unsent letter lies beneath the brass key.";
    private const string Owner = "sound-reader";
    private const string Digest = "sound-fixture";

    private sealed class Model : IStoryProvider
    {
        internal readonly TaskCompletionSource Blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<Guid> Calls = [];
        internal bool Wait, Invalid;
        public bool Enabled => true;
        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var payload = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var caller = AgentBus.Current;
            Check.That(caller?.Role==AgentRole.Media && caller.Identity==ReadingWork.Current?.Identity &&
                task==StoryTask.ActionSelection && cancellationToken.CanBeCanceled &&
                !payload.GetRawText().Contains(Hidden,StringComparison.Ordinal),
                "Only the media director may request a cue, using the visible frame.");
            Calls.Add(caller!.Id);
            if (Wait)
            {
                Blocked.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan,cancellationToken);
            }
            if (payload.TryGetProperty("excerpt",out _)) return JsonSerializer.SerializeToElement(new { sounds=Array.Empty<object>() });
            return JsonSerializer.SerializeToElement(new { ambient=Invalid ? "unknown" : "birds",effect="silence" });
        }
    }

    internal static async Task RunAsync()
    {
        var executor = new AiCreditAccess(new ReadingGenerationChecks.Meter()).Executor;
        var id = Guid.NewGuid();
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(null!,enabled:false);
        var frame = new SoundFrame("Garden","At the gate","Rain fell on the garden path.",null,[],[],[],null,false)
        {
            Chapter=6, EnvironmentKind="rain", EnvironmentAmbient="rain", FocusScene=new() { Passage=Hidden }
        };
        var expected = await SoundPlayback.BaselineAsync(frame,director,library,default);
        var provider = new Model();
        ReadingWork Request(int revision) => new(new(Owner,id,revision,Digest,Guid.NewGuid()),executor:executor);
        AgentExchange[] Trace(int revision) => executor.Activity.Snapshot(Owner,id,Digest)
            .Where(item => item.Revision==revision).ToArray();
        static string Name(AgentRole role) => AgentNames.Display(role);
        using (Request(1))
        {
            var baseline = await SoundPlayback.BaselineAsync(frame,director,library,default);
            var trace = Trace(1);
            var media = trace.Single(item => item.Recipient==Name(AgentRole.Media));
            Check.That(JsonSerializer.Serialize(expected)==JsonSerializer.Serialize(baseline) &&
                baseline.Layers.Any(l => l.Key=="rain") && trace.Length==3 &&
                trace.All(e => e.Chapter==6 && e.Status==AgentExchangeStatus.Answered &&
                    e.Kind==AgentExchangeKind.Question && !e.Topic.Contains("garden",StringComparison.OrdinalIgnoreCase)) &&
                new[] { AgentRole.World,AgentRole.Continuity }.All(role => trace.Any(e =>
                    e.ParentId==media.Id && e.Sender==Name(AgentRole.Media) && e.Recipient==Name(role))) &&
                executor.Snapshot(Owner,id,Digest).Count==0,
                "The local mix changed, skipped a consultation or invoked a model.");
        }
        using (Request(2))
        {
            var plan = await SoundPlayback.ForPageAsync(frame,false,director,() => provider,library,default);
            var trace = Trace(2);
            var jobs = executor.Snapshot(Owner,id,Digest);
            Check.That(plan.Layers.Any(l => l.Key=="rain") && plan.Layers.All(l => l.Key!="birds") &&
                trace.Count(e => e.Recipient==Name(AgentRole.Continuity))==2 &&
                provider.Calls.Count==2 && jobs.Count==2 && jobs.All(job =>
                    job.Status==AiJobStatus.Completed && job.ExchangeId is { } exchange && provider.Calls.Contains(exchange) &&
                    trace.Any(e => e.Id==exchange && e.Recipient==Name(AgentRole.Media))) &&
                executor.Activity.Snapshot("another",id,Digest).Count==0,
                "Rain failed to mask a model suggestion, or a request escaped its scoped media consultation.");
            await SoundPlayback.ForPageAsync(frame,false,director,() => provider,library,default);
            Check.That(provider.Calls.Count==2,"A repeated media consultation bypassed the existing cache.");
        }
        using (Request(3))
        {
            provider.Invalid = true;
            var fallback = await director.ChooseAsync(frame with { Scene="Across the path" },() => provider,default);
            var quiet = await director.ChooseAsync(frame with { AtRest=true },() => provider,default);
            Check.That(provider.Calls.Count==3 && fallback.Ambient=="rain" && quiet.Ambient=="silence",
                "A malformed response lost the local fallback or a silent frame consulted the model.");
        }
        using (Request(4))
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
        {
            provider.Wait = true;
            var selection = director.ChooseAsync(frame with { Scene="A later page" },() => provider,stop.Token);
            await provider.Blocked.Task.WaitAsync(stop.Token);
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(() => selection,"A cancelled media request returned an old mix.");
            Check.That(Trace(4).Any(e => e.Recipient==Name(AgentRole.Media) && e.Status==AgentExchangeStatus.Cancelled) &&
                executor.Snapshot(Owner,id,Digest).Any(j => j.Status==AiJobStatus.Cancelled && j.ExchangeId==provider.Calls[^1]),
                "The cancelled media request and its model job diverged.");
        }
        Console.WriteLine("Passed scoped media consultations, local playback, weather masking, model limits and cancellation.");
    }
}
