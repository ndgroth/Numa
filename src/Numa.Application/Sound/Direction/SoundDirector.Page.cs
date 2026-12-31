using System.Text.Json;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private sealed record SelectCues : IAgentQuestion<ReadingSound>;
    private sealed record AudibleSources : IAgentQuestion<ReadingSound>;
    private sealed record Mix(ReadingSound Primary,JsonElement? Proposal = null) : IAgentQuestion<ReadingSound>;
    private sealed record Texture(SoundPlaylist Plan) : IAgentQuestion<IReadOnlyList<SoundTreatment>>;

    // The host has already clipped this frame to the reached page and the
    // listener's senses. No participant can ask for more of the reading.
    internal sealed class Page : IDisposable
    {
        private readonly SoundDirector director;
        private readonly SoundFrame frame;
        private readonly bool local;
        private readonly Func<IStoryProvider> provider;
        private readonly CancellationToken token;
        private readonly AgentBus? bus;
        private int? Chapter => frame.Chapter > 0 ? frame.Chapter : null;

        internal Page(SoundDirector director,SoundFrame frame,bool local,Func<IStoryProvider> provider,CancellationToken token)
        {
            this.director = director;
            this.frame = frame;
            this.local = local;
            this.provider = provider;
            this.token = token;
            token.ThrowIfCancellationRequested();
            if (frame.AtRest || frame.KeepExpositionQuiet || ReadingWork.Current is not { } work) return;

            bus = work.OpenAgents(token);
            bus.Handle<AudibleSources,ReadingSound>(AgentDirectory.AudibleSources,
                (_,_,_) => ValueTask.FromResult(Primary(frame)));
            bus.Handle<Mix,ReadingSound>(AgentDirectory.Mix,
                (_,request,_) => ValueTask.FromResult(Arrange(frame,request.Primary,request.Proposal)));
            bus.Handle<SelectCues,ReadingSound>(AgentDirectory.SelectCues, async (media,_,ct) =>
            {
                var sources = await media.AskAsync(new AudibleSources(),ct);
                var baseline = await media.AskAsync(new Mix(sources),ct);
                return local ? baseline : await director.ChooseAsync(frame,provider,baseline,media,ct);
            });
            if (local) return;
            bus.Handle<Texture,IReadOnlyList<SoundTreatment>>(AgentDirectory.Texture,
                async (_,request,ct) => await director.TexturesAsync(frame,request.Plan,provider,false,ct));
            bus.AllowInference<SelectCues>(1);
            bus.AllowInference<Texture>(1);
        }

        internal async ValueTask<ReadingSound> SelectAsync()
        {
            if (frame.AtRest || frame.KeepExpositionQuiet) return Quiet;
            if (bus == null)
            {
                var baseline = Local(frame);
                return local ? baseline : await director.ChooseAsync(frame,provider,baseline,null,token);
            }
            try { return await bus.AskAsync(AgentRole.Orchestrator,new SelectCues(),token,Chapter); }
            catch (AgentDeclinedException) { return Local(frame); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Local(frame); }
        }

        internal async ValueTask<IReadOnlyList<SoundTreatment>> TexturesAsync(SoundPlaylist plan)
        {
            token.ThrowIfCancellationRequested();
            if (local || frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentKind=="quiet") return [];
            if (bus == null) return await director.TexturesAsync(frame,plan,provider,false,token);
            try { return await bus.AskAsync(AgentRole.Orchestrator,new Texture(plan),token,Chapter); }
            catch (AgentDeclinedException) { return []; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return []; }
        }

        public void Dispose() => bus?.Dispose();
    }
}
