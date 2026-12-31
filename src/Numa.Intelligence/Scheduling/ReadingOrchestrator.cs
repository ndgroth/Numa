using Numa.Core;
using System.Security.Cryptography;
using System.Text;
using Numa.Web.Services;

namespace Numa.Intelligence;

// Producers report what happened. They never directly invoke another model
// or authorize spending. The orchestrator intersects events with consent.
[Flags]
internal enum ArrivalWork { None=0, Memory=1, Exchange=2, Conduct=4, Journal=8 }

internal static class ReadingOrchestrator
{
    // Keep these wire names stable across hosts. A lease identifies an
    // attempt, never the message. The operation remains the conversation ID.
    internal static Guid DeliveryId(ReadingJob job,AgentRole recipient)
    {
        var stage=recipient switch
        {
            AgentRole.Social=>"social",
            AgentRole.Characters=>"assessment",
            AgentRole.Memory=>"memory",
            AgentRole.Journal=>"journal",
            _=>throw new ArgumentOutOfRangeException(nameof(recipient))
        };
        var key=FormattableString.Invariant(
            $"review/1/{job.ReadingId:N}/{job.Operation:N}/{job.Revision}/{stage}/{job.EditionDigest}");
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0,16));
    }

    internal static ArrivalWork Plan(GenerationSettings settings,ArrivalWork signals)
    {
        if (settings is not { Mode:GenerationMode.FullyDynamic,Model:not null } || !settings.Valid())
            return ArrivalWork.None;
        var work=ArrivalWork.None;
        if (settings.ReviewProfiles)
        {
            if (signals.HasFlag(ArrivalWork.Exchange)) work|=ArrivalWork.Exchange;
            else if (signals.HasFlag(ArrivalWork.Conduct)) work|=ArrivalWork.Conduct;
        }
        if (settings.ReviewMemories && signals.HasFlag(ArrivalWork.Memory)) work|=ArrivalWork.Memory;
        if (settings.CharacterJournal && signals.HasFlag(ArrivalWork.Journal)) work|=ArrivalWork.Journal;
        return work;
    }

    private sealed record TurnCommitted : IAgentNotice;
    private sealed record AssessInteraction : IAgentQuestion<Reading>;
    private sealed record Recall<T> : IAgentQuestion<T>;
    private sealed record ConnectionAccepted<T>(T Value) : IAgentNotice;
    private sealed record EntryAccepted(CharacterEntry Entry) : IAgentNotice;
    private sealed record AssessmentAccepted(Reading Value) : IAgentNotice;

    // Subscribe only the specialists needed for this receipt. Results return
    // through private one-way notifications to the merger. The memory agent
    // can also answer the journal directly, without commissioning a second pass.
    internal static async Task<(Reading State,T Memory,CharacterEntry? Journal)> ReviewAsync<T>(
        GenerationSettings settings,ArrivalWork signals,Reading current,T original,
        Func<Task<Reading>> assess,Func<Task<T>> recall,Func<T,Task<CharacterEntry?>> reflect,
        AgentRequest ask,Action<AgentBus> registerEvidence,int chapter,CancellationToken token,bool durable=false) where T:class
    {
        if (ReadingWork.Current is not { } scope || scope.Identity.ReadingId!=current.Id)
            throw new AgentDeclinedException("The saved turn is outside this reading.");
        var work=Plan(settings,signals);
        using var bus=scope.OpenAgents(token);
        void Bind<TMessage>(AgentRole recipient)
        {
            if (durable) bus.BindMessage<TMessage>(recipient,DeliveryId(scope.Identity,recipient));
        }
        var state=current;
        T memory=original;
        CharacterEntry? entry=null;
        if ((work & (ArrivalWork.Exchange|ArrivalWork.Conduct))!=0)
        {
            bus.Handle<AssessInteraction,Reading>(AgentDirectory.AssessInteraction,
                (_,_,_)=>new(assess()));
            bus.AllowInference<AssessInteraction>(1);
            Bind<AssessInteraction>(AgentRole.Characters);
            bus.Subscribe<AssessmentAccepted>(AgentDirectory.AssessmentAccepted,
                (_,message,_)=>{ state=message.Value; return ValueTask.CompletedTask; });
            bus.Subscribe<TurnCommitted>(AgentDirectory.TurnCommittedSocial, async (social,_,ct)=>
            {
                var result=await ReadingWork.OptionalAsync("social-reasoning",
                    ()=>social.AskAsync(new AssessInteraction(),ct).AsTask(),current,ct);
                if (!ReferenceEquals(current,result) && result.Id==current.Id && result.Revision==current.Revision)
                    await social.PublishAsync(new AssessmentAccepted(result),ct);
            });
            Bind<TurnCommitted>(AgentRole.Social);
        }

        bool journal=work.HasFlag(ArrivalWork.Journal);
        bool remember=work.HasFlag(ArrivalWork.Memory);
        if (remember)
        {
            bus.Subscribe<ConnectionAccepted<T>>(AgentDirectory.ConnectionAccepted,
                (_,message,_)=>{ memory=message.Value; return ValueTask.CompletedTask; });
            async ValueTask<T> RememberAsync(AgentContext context,CancellationToken ct)
            {
                var confirmed=await recall();
                if (!ReferenceEquals(original,confirmed))
                    await context.PublishAsync(new ConnectionAccepted<T>(confirmed),ct);
                return confirmed;
            }

            if (journal)
            {
                bus.Handle<Recall<T>,T>(AgentDirectory.RecallInteraction,
                    (context,_,ct)=>RememberAsync(context,ct));
                bus.AllowInference<Recall<T>>(2);
                Bind<Recall<T>>(AgentRole.Memory);
            }
            else
            {
                bus.Subscribe<TurnCommitted>(AgentDirectory.TurnCommittedMemory, async (context,_,ct)=>
                {
                    await ReadingWork.OptionalAsync("memory",()=>RememberAsync(context,ct).AsTask(),original,ct);
                });
                bus.AllowInference<TurnCommitted>(AgentRole.Memory,2);
                Bind<TurnCommitted>(AgentRole.Memory);
            }
        }

        if (journal)
        {
            registerEvidence(bus);
            JournalWriter.RegisterReviewer(bus,ask);
            bus.Subscribe<EntryAccepted>(AgentDirectory.EntryAccepted,
                (_,message,_)=>{ entry=message.Entry; return ValueTask.CompletedTask; });
            bus.Subscribe<TurnCommitted>(AgentDirectory.TurnCommittedJournal, async (writer,_,ct)=>
            {
                var question=new Recall<T>();
                var evidence=writer.CanAsk(question) ? await ReadingWork.OptionalAsync("memory",
                    ()=>writer.AskAsync(question,ct).AsTask(),original,ct) : original;
                var approved=await ReadingWork.OptionalAsync("journal",()=>reflect(evidence),null,ct);
                if (approved!=null && approved.Revision==current.Revision)
                    await writer.PublishAsync(new EntryAccepted(approved),ct);
            });
            bus.AllowInference<TurnCommitted>(AgentRole.Journal,1);
            Bind<TurnCommitted>(AgentRole.Journal);
        }
        await bus.PublishAsync(AgentRole.Orchestrator,new TurnCommitted(),token,chapter);
        token.ThrowIfCancellationRequested();
        return (state,memory,entry);
    }
}
