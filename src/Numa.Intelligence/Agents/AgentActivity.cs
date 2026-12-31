namespace Numa.Intelligence;

public enum AgentExchangeKind { Question, Notification }
public enum AgentExchangeStatus { Waiting, Answered, Delivered, Declined, Cancelled, Failed }

public sealed record AgentExchange(Guid Id,Guid? ParentId,string Sender,string Recipient,string Topic,
    AgentExchangeKind Kind,AgentExchangeStatus Status,int Revision,int? Chapter,
    DateTimeOffset StartedAt,DateTimeOffset? FinishedAt)
{
    public int Attempts { get; init; }=1;
    public DateTimeOffset Heartbeat { get; init; }=StartedAt;
    public bool TimedOut { get; init; }
    public int Progress { get; init; }
    internal long Sequence { get; init; }
    internal Guid Operation { get; init; }
    internal DateTimeOffset? FirstFailure { get; init; }
    internal AgentEstimate Estimate { get; init; }=AgentEstimate.Default(false);
}

internal enum AgentRole
{
    Orchestrator, ReaderInterpreter, Characters, Social, World, Memory,
    Continuity, Director, Prose, Reviewer, Journal, Media, Threads, Quality, Evaluation, Author, Optimizer,
    Opportunities, Omissions, Emotions, Planning, Irony, Divergence, LongForm, Ending, Chronology,
    Causality, PersonalEdition, Agency, Propagation, Relationships, Payoff, Intentions,
    Interpretation, Expectations, PeerDialogue, ParallelActivity, Resistance, Conversation,
    Simulation, Reflection, Series, SoundEstimator, PhotoEstimator, Geography
}

internal static class AgentNames
{
    internal static string Display(AgentRole role) => role switch
    {
        AgentRole.Orchestrator=>"Orchestrator",
        AgentRole.ReaderInterpreter=>"Reader interpreter",
        AgentRole.Characters=>"Character simulation",
        AgentRole.Social=>"Social reasoning",
        AgentRole.World=>"World simulation",
        AgentRole.Memory=>"Memory",
        AgentRole.Continuity=>"Continuity editor",
        AgentRole.Director=>"Literary director",
        AgentRole.Prose=>"Prose writer",
        AgentRole.Reviewer=>"Narrative reviewer",
        AgentRole.Journal=>"Character journal",
        AgentRole.Media=>"Media director",
        AgentRole.Threads=>"Narrative threads",
        AgentRole.Quality=>"Literary evaluator",
        AgentRole.Evaluation=>"Evaluation",
        AgentRole.Author=>"Authorial integrity",
        AgentRole.Optimizer=>"Performance optimizer",
        AgentRole.Opportunities=>"Narrative opportunities",
        AgentRole.Omissions=>"Omission review",
        AgentRole.Emotions=>"Emotional development",
        AgentRole.Planning=>"Personal plans",
        AgentRole.Irony=>"Dramatic irony",
        AgentRole.Divergence=>"Divergence manager",
        AgentRole.LongForm=>"Long-form editor",
        AgentRole.Ending=>"Ending and epilogue",
        AgentRole.Chronology=>"Chronology manager",
        AgentRole.Causality=>"Causal reasoning",
        AgentRole.PersonalEdition=>"Personal edition manager",
        AgentRole.Agency=>"Character agency manager",
        AgentRole.Propagation=>"Information propagation",
        AgentRole.Relationships=>"Relationship history",
        AgentRole.Payoff=>"Narrative payoff",
        AgentRole.Intentions=>"Reader intention manager",
        AgentRole.Interpretation=>"Actor interpretation",
        AgentRole.Expectations=>"Reader expectations",
        AgentRole.PeerDialogue=>"Peer dialogue",
        AgentRole.ParallelActivity=>"Parallel activity",
        AgentRole.Resistance=>"Request assessment",
        AgentRole.Conversation=>"Conversation state",
        AgentRole.Simulation=>"Consequence simulation",
        AgentRole.Reflection=>"Reader reflection",
        AgentRole.Series=>"Series continuity",
        AgentRole.SoundEstimator=>"Sound mixer",
        AgentRole.PhotoEstimator=>"Photo and inset estimator",
        AgentRole.Geography=>"Geography",
        _=>throw new ArgumentOutOfRangeException(nameof(role))
    };
}

// History is private to the server and bounded both per reading and across
// readers. Only fixed routing metadata is retained, never message payloads.
internal sealed class AgentActivity(TimeProvider? time=null,Func<PredictionEngine>? predictions=null)
{
    private readonly record struct Audience(string Owner,Guid Reading,string Digest);
    private sealed class History
    {
        internal readonly Dictionary<Guid,AgentExchange> Items=[];
        internal DateTimeOffset Last;
    }

    private readonly TimeProvider clock=time ?? TimeProvider.System;
    private readonly Lock gate=new();
    private readonly Dictionary<Audience,History> readings=[];
    private const int ReadingLimit=512, ExchangeLimit=96;
    private static readonly TimeSpan Lifetime=TimeSpan.FromMinutes(30);

    internal TimeProvider Clock=>clock;
    private readonly AgentSupervisor supervisor=new(time??TimeProvider.System);
    private long sequence;

    internal AgentTicket? Start(ReadingJob job,Guid id,Guid? parent,AgentRole from,AgentRole to,
        string topic,AgentExchangeKind kind,int? chapter,bool isolated,bool model,bool sample)
    {
        var key=new Audience(job.Owner,job.ReadingId,job.EditionDigest);
        var now=clock.GetUtcNow();
        var resources=supervisor.Resources();
        var engine=ReadingWork.Current is {} work && work.Identity==job
            ? work.Predictions : predictions?.Invoke()??PredictionEngine.Disabled;
        var item=new AgentExchange(id,parent,AgentNames.Display(from),AgentNames.Display(to),
            topic,kind,AgentExchangeStatus.Waiting,job.Revision,chapter,now,null)
            {Operation=job.Operation,Sequence=Interlocked.Increment(ref sequence),Heartbeat=now};
        AgentExchange[] recent;
        int active;
        bool dependencyFailed;
        lock (gate)
        {
            if (!readings.TryGetValue(key,out var history))
            {
                if (readings.Count>=ReadingLimit)
                    readings.Remove(readings.MinBy(p=>p.Value.Last).Key);
                readings.Add(key,history=new());
            }
            if (history.Items.TryGetValue(id,out var prior) && prior.Heartbeat>=now-Lifetime)
            {
                // A durable operation can return under a new lease on this host.
                // Keep its logical ID, but fence all callbacks from the old attempt.
                if (prior.Recipient!=item.Recipient || prior.Topic!=topic || prior.Revision!=job.Revision ||
                    prior.Sender!=item.Sender || prior.Kind!=kind || prior.Operation!=job.Operation)
                    throw new AgentDeclinedException("Conflicting message identity.");
                if (prior.Status is AgentExchangeStatus.Failed or AgentExchangeStatus.Waiting)
                    item=item with {Attempts=prior.Attempts+1,StartedAt=prior.StartedAt,
                        FirstFailure=prior.FirstFailure??prior.FinishedAt??now};
                else if (prior.Status is AgentExchangeStatus.Answered or AgentExchangeStatus.Delivered)
                    engine=PredictionEngine.Disabled; // A restored checkpoint supplies no fresh evidence.
            }
            if (history.Items.Count>=ExchangeLimit && !history.Items.ContainsKey(id))
            {
                var oldest=history.Items.Values.Where(e=>e.FinishedAt!=null).MinBy(e=>e.StartedAt);
                if (oldest==null) return null;
                history.Items.Remove(oldest.Id);
            }
            recent=history.Items.Values.Where(e=>e.Recipient==item.Recipient && e.Heartbeat>=now-Lifetime).ToArray();
            active=recent.Count(e=>e.Status==AgentExchangeStatus.Waiting);
            dependencyFailed=history.Items.Values.Any(e=>e.Sender==item.Recipient &&
                e.Status==AgentExchangeStatus.Failed && e.Heartbeat>=now-TimeSpan.FromMinutes(2));
            history.Last=now;
            history.Items[id]=item;
        }
        // Model scoring and telemetry run outside the shared history lock.
        var ticket=AgentSupervisor.Plan(id,item.Sequence,to,item,isolated,model,active,dependencyFailed,recent,
            resources,engine,sample);
        lock (gate)
        {
            if (readings.TryGetValue(key,out var history) && history.Items.TryGetValue(id,out var entry) &&
                entry.Sequence==ticket.Sequence) history.Items[id]=entry with {Estimate=ticket.Estimate};
        }
        return ticket;
    }

    internal bool Superseded(ReadingJob job,AgentTicket ticket)
    {
        lock (gate) return readings.TryGetValue(new(job.Owner,job.ReadingId,job.EditionDigest),out var history) &&
            history.Items.TryGetValue(ticket.Id,out var item) && item.Sequence!=ticket.Sequence;
    }

    internal void Pulse(ReadingJob job,AgentTicket? ticket,bool retry=false)
    {
        if (ticket==null) return;
        lock(gate)
        {
            if (!readings.TryGetValue(new(job.Owner,job.ReadingId,job.EditionDigest),out var history) ||
                !history.Items.TryGetValue(ticket.Id,out var item) || item.Sequence!=ticket.Sequence ||
                item.Status!=AgentExchangeStatus.Waiting) return;
            history.Last=clock.GetUtcNow();
            history.Items[ticket.Id]=item with
            {
                Heartbeat=history.Last,Progress=item.Progress+1,
                Attempts=item.Attempts+(retry?1:0),FirstFailure=item.FirstFailure??(retry?history.Last:null)
            };
        }
    }

    internal void Finish(ReadingJob job,AgentTicket? ticket,AgentExchangeStatus status,bool timedOut)
    {
        if (ticket==null) return;
        AgentExchange finished;
        lock (gate)
        {
            if (!readings.TryGetValue(new(job.Owner,job.ReadingId,job.EditionDigest),out var history) ||
                !history.Items.TryGetValue(ticket.Id,out var item) || item.Sequence!=ticket.Sequence) return;
            history.Last=clock.GetUtcNow();
            history.Items[ticket.Id]=finished=item with { Status=status,FinishedAt=history.Last,
                Heartbeat=history.Last,TimedOut=timedOut };
        }
        AgentSupervisor.Record(ticket,finished,supervisor.Resources());
    }

    internal IReadOnlyList<AgentHealth> Health(string owner,Guid reading,string digest)
    {
        var exchanges=Snapshot(owner,reading,digest);
        return exchanges.Count==0 ? [] : AgentSupervisor.Describe(exchanges,supervisor.Resources(),clock.GetUtcNow());
    }

    internal IReadOnlyList<AgentExchange> Snapshot(string owner,Guid reading,string digest)
    {
        lock (gate)
        {
            var key=new Audience(owner,reading,digest);
            if (!readings.TryGetValue(key,out var history)) return [];
            var cutoff=clock.GetUtcNow()-Lifetime;
            if (history.Last<cutoff)
            {
                readings.Remove(key);
                return [];
            }
            return history.Items.Values.Where(e=>(e.FinishedAt ?? e.StartedAt)>=cutoff)
                .OrderByDescending(e=>e.StartedAt).ToArray();
        }
    }

    internal int RemoveExpired()
    {
        lock (gate)
        {
            var cutoff=clock.GetUtcNow()-Lifetime;
            int count=0;
            foreach (var (key,history) in readings.ToArray())
            {
                foreach (var item in history.Items.Values.Where(e=>(e.FinishedAt ?? e.StartedAt)<cutoff).ToArray())
                    if (history.Items.Remove(item.Id)) count++;
                if (history.Items.Count==0) readings.Remove(key);
            }
            return count;
        }
    }

    internal void Forget(string owner,Guid reading)
    {
        lock (gate)
            foreach (var key in readings.Keys.Where(k=>k.Owner==owner && k.Reading==reading).ToArray())
                readings.Remove(key);
    }
}
