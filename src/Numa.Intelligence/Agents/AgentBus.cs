namespace Numa.Intelligence;

internal interface IAgentQuestion<T> { }
internal interface IAgentNotice { }

internal sealed class AgentDeclinedException(string message) : InvalidOperationException(message);

// A capability for one handler invocation. Peers inherit the reading, sender,
// parent exchange and cancellation. They cannot select a different reading,
// impersonate a sender or keep the capability after the handler has returned.
internal sealed class AgentContext
{
    internal AgentBus Bus { get; }
    internal AgentContext? Parent { get; }
    internal AgentRole Role { get; }
    internal AgentRole Sender { get; }
    internal Guid Id { get; }
    internal bool ReadOnly { get; }
    private readonly AgentTicket? ticket;
    internal Type Message { get; }
    internal int? Chapter { get; }
    internal CancellationToken Token { get; }
    internal bool HasCallerCancellation { get; }
    internal ReadingJob Identity => Bus.Identity;
    private int remaining;
    private int withdrawn;
    private volatile bool closed;
    internal bool Withdrawn => Volatile.Read(ref withdrawn)!=0;

    internal void Withdraw() => Interlocked.Exchange(ref withdrawn,1);

    internal AgentContext(AgentBus bus,AgentContext? parent,AgentRole sender,AgentRole role,Type message,
        int? chapter,CancellationToken token,int modelCalls,bool hasCallerCancellation,Guid id,
        bool readOnly,AgentTicket? delivery)
    {
        Bus=bus;
        Id=id;
        ReadOnly=readOnly;
        ticket=delivery;
        Parent=parent;
        Sender=sender;
        Role=role;
        Message=message;
        Chapter=chapter;
        Token=token;
        HasCallerCancellation=hasCallerCancellation;
        remaining=modelCalls;
    }

    internal void Check()
    {
        Token.ThrowIfCancellationRequested();
        if (closed || AgentBus.Current!=this) throw new AgentDeclinedException("The consultation has ended.");
    }

    internal void TakeModelCall()
    {
        Check();
        Bus.CheckScope();
        if (!Bus.Unscoped && ReadingWork.Current?.Identity!=Identity)
            throw new AgentDeclinedException("A verified operation is required for inference.");
        if (Withdrawn || Interlocked.Decrement(ref remaining)<0)
            throw new AgentDeclinedException("This specialist cannot request further inference.");
        Bus.Spend();
        Progress();
    }

    internal void Close() => closed=true;

    // A real handoff or a reply is evidence of progress. Never manufacture
    // a heartbeat on a timer for a handler which may actually be blocked.
    internal void Progress()
    {
        if (!closed && !Token.IsCancellationRequested) Bus.Pulse(ticket);
    }

    internal ValueTask<T> AskAsync<T>(IAgentQuestion<T> question,CancellationToken token=default,int? chapter=null)
    {
        Check();
        return Bus.AskAsync(Role,question,token,chapter);
    }

    // Discovery is confined to this invocation. It does not activate a
    // specialist, consume the request budget or offer a model any authority.
    internal bool CanAsk<T>(IAgentQuestion<T> question)
    {
        Check();
        return !Withdrawn && Bus.CanAsk(this,question.GetType());
    }

    internal ValueTask PublishAsync<T>(T notice,CancellationToken token=default,int? chapter=null) where T:IAgentNotice
    {
        Check();
        return Bus.PublishAsync(Role,notice,token,chapter);
    }
}

// One immutable set of contracts per operation and viewpoint. Register handlers
// before delivery, so an incoming question can never expand its own permissions.
internal sealed class AgentBus : IDisposable
{
    private sealed record Route(AgentRole Recipient,string Topic,AgentRole[] Senders,
        Func<AgentContext,object,CancellationToken,ValueTask<object?>> Invoke,bool ReadOnly=false);

    private static readonly AsyncLocal<AgentContext?> Flow=new();
    internal static AgentContext? Current => Flow.Value;
    internal ReadingJob Identity { get; }
    private readonly Dictionary<Type,Route> questions=[];
    private readonly Dictionary<Type,List<Route>> subscribers=[];
    private readonly Dictionary<(Type,AgentRole),int> inference=[];
    private readonly Dictionary<(Type,AgentRole),Guid> bindings=[];
    private readonly HashSet<Guid> delivered=[];
    private readonly AgentActivity? activity;
    private readonly CancellationTokenSource lifetime;
    private readonly CancellationToken stop;
    private readonly bool hasCallerCancellation;
    internal bool Unscoped { get; private init; }
    private readonly Lock gate=new();
    private readonly int[] sent=new int[Enum.GetValues<AgentRole>().Length];
    private int exchanges;
    private int requests;
    private bool sealedRoutes;
    private volatile bool disposed;
    private const int MaximumExchanges=96, MaximumPerSender=64, MaximumDepth=6;
    private const int MaximumRequests=8;

    internal AgentBus(ReadingJob job,AgentActivity? activity=null,CancellationToken token=default)
    {
        if (string.IsNullOrWhiteSpace(job.Owner) || string.IsNullOrWhiteSpace(job.EditionDigest) ||
            job.ReadingId==Guid.Empty || job.Operation==Guid.Empty || job.Revision<0)
            throw new ArgumentException("Consultations require a complete reading identity.");
        Identity=job;
        this.activity=activity;
        hasCallerCancellation=token.CanBeCanceled;
        lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(3));
        stop=lifetime.Token;
    }

    internal static AgentBus Offline(CancellationToken token=default) =>
        new(new("offline",Guid.NewGuid(),0,"offline",Guid.NewGuid()),token:token) { Unscoped=true };

    private void Configurable()
    {
        if (sealedRoutes || disposed) throw new InvalidOperationException("The agent routes are closed.");
    }

    // Recovery may re-establish stable IDs on a new bus for the same
    // operation. A binding cannot add a route or reset its permission budget.
    internal void BindMessage<TMessage>(AgentRole recipient,Guid id)
    {
        lock (gate)
        {
            Configurable();
            if (id==Guid.Empty || !Enum.IsDefined(recipient) || bindings.Count>=MaximumExchanges ||
                bindings.ContainsValue(id) || !bindings.TryAdd((typeof(TMessage),recipient),id))
                throw new ArgumentException("Expected a distinct message ID and recipient.");
        }
    }

    internal void Pulse(AgentTicket? ticket)=>activity?.Pulse(Identity,ticket);

    internal static void Validate(AgentRole role,string topic,AgentRole[] senders)
    {
        if (!Enum.IsDefined(role) || senders.Length==0 || senders.Any(s=>!Enum.IsDefined(s) || s==role) ||
            string.IsNullOrWhiteSpace(topic) || topic.Length>96 || topic.Any(char.IsControl))
            throw new ArgumentException("Use a named specialist, fixed topic and explicit sending roles.");
    }

    internal void Handle<TQuestion,TReply>(AgentRoute rule,
        Func<AgentContext,TQuestion,CancellationToken,ValueTask<TReply>> handler)
        where TQuestion:IAgentQuestion<TReply>
    {
        if (rule.Kind!=AgentExchangeKind.Question) throw new ArgumentException("Expected a question route.");
        RegisterQuestion(rule.Recipient,rule.Topic,handler,[..rule.Senders],rule.ReadOnly);
    }

    internal void Subscribe<TNotice>(AgentRoute rule,Func<AgentContext,TNotice,CancellationToken,ValueTask> handler)
        where TNotice:IAgentNotice
    {
        if (rule.Kind!=AgentExchangeKind.Notification) throw new ArgumentException("Expected a notification route.");
        Subscribe(rule.Recipient,rule.Topic,handler,[..rule.Senders]);
    }

    internal void Handle<TQuestion,TReply>(AgentRole recipient,string topic,
        Func<AgentContext,TQuestion,CancellationToken,ValueTask<TReply>> handler,params AgentRole[] allowedSenders)
        where TQuestion:IAgentQuestion<TReply> => RegisterQuestion(recipient,topic,handler,allowedSenders,false);

    private void RegisterQuestion<TQuestion,TReply>(AgentRole recipient,string topic,
        Func<AgentContext,TQuestion,CancellationToken,ValueTask<TReply>> handler,AgentRole[] allowedSenders,bool readOnly)
        where TQuestion:IAgentQuestion<TReply>
    {
        lock (gate)
        {
            Configurable();
            Validate(recipient,topic,allowedSenders);
            questions.Add(typeof(TQuestion),new(recipient,topic,[..allowedSenders],
                async (ctx,message,ct)=>await handler(ctx,(TQuestion)message,ct).ConfigureAwait(false),readOnly));
        }
    }

    internal void Subscribe<TNotice>(AgentRole recipient,string topic,
        Func<AgentContext,TNotice,CancellationToken,ValueTask> handler,params AgentRole[] allowedSenders)
        where TNotice:IAgentNotice
    {
        lock (gate)
        {
            Configurable();
            Validate(recipient,topic,allowedSenders);
            if (!subscribers.TryGetValue(typeof(TNotice),out var list)) subscribers[typeof(TNotice)]=list=[];
            if (list.Any(r=>r.Recipient==recipient)) throw new InvalidOperationException("Duplicate subscriber.");
            list.Add(new(recipient,topic,[..allowedSenders],async (ctx,message,ct)=>
            {
                await handler(ctx,(TNotice)message,ct).ConfigureAwait(false);
                return null;
            }));
        }
    }

    // All handlers are deterministic by default. Only the trusted composition
    // root can grant a bounded number of requests within the existing allowance.
    internal void AllowInference<TMessage>(int maxCalls)
    {
        lock (gate)
        {
            Configurable();
            var type=typeof(TMessage);
            if (questions.TryGetValue(type,out var question)) AllowInference<TMessage>(question.Recipient,maxCalls);
            else if (subscribers.GetValueOrDefault(type) is [var listener])
                AllowInference<TMessage>(listener.Recipient,maxCalls);
            else throw new ArgumentException("Grant inference to one registered specialist.");
        }
    }

    internal void AllowInference<TMessage>(AgentRole recipient,int maxCalls)
    {
        lock (gate)
        {
            Configurable();
            var type=typeof(TMessage);
            if (maxCalls is <1 or >8 || questions.GetValueOrDefault(type)?.Recipient!=recipient &&
                subscribers.GetValueOrDefault(type)?.Any(s=>s.Recipient==recipient)!=true)
                throw new ArgumentException("Expected a registered specialist and a bounded inference limit.");
            inference.Add((type,recipient),maxCalls);
        }
    }

    internal void CheckScope()
    {
        stop.ThrowIfCancellationRequested();
        if (disposed || ReadingWork.Current is { } scope && scope.Identity!=Identity)
            throw new AgentDeclinedException("The active reading does not own this conversation.");
    }

    internal void Spend()
    {
        // This bound is in addition to the route grant and to the reader's
        // existing provider and per-turn spending limits.
        if (Interlocked.Increment(ref requests)>MaximumRequests)
            throw new AgentDeclinedException("The conversation exhausted its model request allowance.");
    }

    private AgentContext? Begin(AgentRole sender,CancellationToken token)
    {
        CheckScope();
        token.ThrowIfCancellationRequested();
        var parent=Flow.Value;
        if (parent!=null)
        {
            parent.Check();
            if (parent.Bus!=this || parent.Role!=sender || parent.ReadOnly)
                throw new AgentDeclinedException("Another agent owns this request.");
            parent.Progress();
        }
        lock (gate) sealedRoutes=true;
        return parent;
    }

    private bool Permitted(AgentRole sender,Type type,out Route route) =>
        questions.TryGetValue(type,out route!) && route.Senders.Contains(sender);

    private static bool WithinDepth(AgentContext? parent,Type message)
    {
        int depth=1;
        for (var cursor=parent;cursor!=null;cursor=cursor.Parent)
            if (cursor.Message==message || ++depth>MaximumDepth) return false;
        return true;
    }

    internal bool CanAsk(AgentContext caller,Type type)
    {
        CheckScope();
        if (caller!=Current || caller.Bus!=this || caller.ReadOnly || !WithinDepth(caller,type) ||
            !Permitted(caller.Role,type,out _)) return false;
        lock (gate) return exchanges<MaximumExchanges && sent[(int)caller.Role]<MaximumPerSender;
    }

    internal async ValueTask<T> AskAsync<T>(AgentRole sender,IAgentQuestion<T> question,
        CancellationToken token=default,int? chapter=null)
    {
        var type=question.GetType();
        var parent=Begin(sender,token);
        if (!Permitted(sender,type,out var route))
            throw new AgentDeclinedException("No permitted recipient for this question.");
        var answer=await DeliverAsync(route,question,type,AgentExchangeKind.Question,sender,parent,token,chapter)
            .ConfigureAwait(false);
        return (T)answer!;
    }

    internal async ValueTask PublishAsync<T>(AgentRole sender,T notice,CancellationToken token=default,int? chapter=null)
        where T:IAgentNotice
    {
        var type=notice.GetType();
        var parent=Begin(sender,token);
        if (!subscribers.TryGetValue(type,out var list)) return;
        var recipients=list.Where(r=>r.Senders.Contains(sender)).ToArray();
        if (recipients.Length==0) throw new AgentDeclinedException("This agent cannot publish that update.");
        var tasks=recipients.Select(route=>DeliverAsync(route,notice,type,AgentExchangeKind.Notification,
            sender,parent,token,chapter).AsTask()).ToArray();
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    // Spend the normal sender and conversation budgets on every invocation,
    // including the one permitted recovery attempt.
    private int Admit(AgentRole sender)
    {
        lock (gate)
        {
            if (exchanges>=MaximumExchanges || sent[(int)sender]>=MaximumPerSender)
                throw new AgentDeclinedException("Reading consultation budget exhausted.");
            sent[(int)sender]++;
            return ++exchanges;
        }
    }

    private Guid MessageId(Type type,AgentRole recipient)
    {
        lock (gate)
        {
            if (!bindings.TryGetValue((type,recipient),out var id)) return Guid.NewGuid();
            if (!delivered.Add(id)) throw new AgentDeclinedException("This message has already been dispatched.");
            return id;
        }
    }

    private static bool Transient(Exception error)=>error is
        TimeoutException or System.Net.Sockets.SocketException or
        IOException and not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException) or
        HttpRequestException { StatusCode:null or System.Net.HttpStatusCode.RequestTimeout or
            System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable or
            System.Net.HttpStatusCode.GatewayTimeout };

    private static async Task ObserveLateAsync(Task task)
    {
        // Never deliver an answer or start another attempt while an
        // uncooperative read is finishing. Observe its eventual exception.
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    private async ValueTask<object?> DeliverAsync(Route route,object message,Type type,AgentExchangeKind kind,
        AgentRole sender,AgentContext? parent,CancellationToken token,int? chapter)
    {
        var parentToken=parent?.Token ?? stop;
        using var link=token.CanBeCanceled && token!=parentToken
            ? CancellationTokenSource.CreateLinkedTokenSource(parentToken,token) : null;
        var cancellation=link?.Token ?? parentToken;
        bool callerCancellation=hasCallerCancellation || parent?.HasCallerCancellation==true ||
            token.CanBeCanceled && token!=parentToken;
        var grants=inference.GetValueOrDefault((type,route.Recipient));
        var isolated=route.ReadOnly && grants==0 && kind==AgentExchangeKind.Question;
        var id=MessageId(type,route.Recipient);
        var state=AgentExchangeStatus.Failed;
        bool timedOut=false;
        AgentTicket? ticket=null;
        try
        {
            if (!WithinDepth(parent,type))
                throw new AgentDeclinedException("Consultation cycle or depth limit.");
            int number=Admit(sender);
            cancellation.ThrowIfCancellationRequested();
            // The first sixteen deliveries are a bounded, outcome-independent
            // training window. Every delivery still gets health monitoring.
            ticket=activity?.Start(Identity,id,parent?.Id,sender,route.Recipient,route.Topic,kind,
                chapter??parent?.Chapter,isolated,grants>0,number<=16);
            var estimate=ticket?.Estimate??AgentEstimate.Default(isolated);
            for (int attempt=1;;attempt++)
            {
                if (attempt>1)
                {
                    Admit(sender);
                    activity?.Pulse(Identity,ticket,retry:true);
                    // A weak retry forecast can increase backoff but never grant
                    // a previously disallowed call or bypass a hard deadline.
                    int pause=estimate.Retry is <.35 || estimate.PressureRisk is >=.75 ? 120 : 25;
                    await Task.Delay(pause,cancellation).ConfigureAwait(false);
                    CheckScope();
                }
                using var deadline=isolated ? new CancellationTokenSource(
                    TimeSpan.FromMilliseconds(estimate.TimeoutMs),activity?.Clock??TimeProvider.System) : null;
                using var bounded=deadline==null ? null :
                    CancellationTokenSource.CreateLinkedTokenSource(cancellation,deadline.Token);
                var ct=bounded?.Token??cancellation;
                var context=new AgentContext(this,parent,sender,route.Recipient,type,chapter??parent?.Chapter,
                    ct,grants,callerCancellation,id,isolated,ticket);
                Task<object?>? pending=null;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    Flow.Value=context;
                    var invocation=route.Invoke(context,message,ct);
                    object? result;
                    if (isolated && !invocation.IsCompleted)
                    {
                        pending=invocation.AsTask();
                        result=await pending.WaitAsync(ct).ConfigureAwait(false);
                    }
                    else result=await invocation.ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    CheckScope();
                    if (ticket!=null && activity!.Superseded(Identity,ticket))
                        throw new AgentDeclinedException("A later delivery has replaced this reply.");
                    state=context.Withdrawn ? AgentExchangeStatus.Cancelled :
                        kind==AgentExchangeKind.Question ? AgentExchangeStatus.Answered : AgentExchangeStatus.Delivered;
                    return result;
                }
                catch (Exception ex) when (isolated && ex is not OutOfMemoryException)
                {
                    bool running=pending is {IsCompleted:false};
                    if (running) _=ObserveLateAsync(pending!);
                    cancellation.ThrowIfCancellationRequested();
                    bool expired=deadline!.IsCancellationRequested && ex is OperationCanceledException;
                    timedOut|=expired || ex is TimeoutException;
                    if (attempt>1 || running || context.Withdrawn || !expired && !Transient(ex))
                    {
                        if (expired) throw new TimeoutException("The read-only agent did not respond before its deadline.");
                        throw;
                    }
                }
                finally
                {
                    context.Close();
                    Flow.Value=parent;
                }
            }
        }
        catch (Exception ex) when (ex is AgentDeclinedException or Numa.Web.Services.AiCreditsException or
            UnauthorizedAccessException or HttpRequestException {StatusCode:System.Net.HttpStatusCode.Forbidden
                or System.Net.HttpStatusCode.Unauthorized})
        {
            state=AgentExchangeStatus.Declined;
            throw;
        }
        catch (OperationCanceledException) { state=AgentExchangeStatus.Cancelled; throw; }
        catch (Exception ex) when (cancellation.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            state=AgentExchangeStatus.Cancelled;
            throw;
        }
        catch (TimeoutException) { timedOut=true; throw; }
        finally
        {
            activity?.Finish(Identity,ticket,state,timedOut);
            parent?.Progress();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
