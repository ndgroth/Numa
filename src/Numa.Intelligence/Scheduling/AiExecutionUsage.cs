namespace Numa.Intelligence;

// Provider adapters report measured usage and settled charges. No request,
// prompt, answer or credentials enter the monitoring history.
public static class AiExecutionUsage
{
    // Transport failures may be converted to authored fallback deep in a
    // provider. Keep a separate, operation-scoped signal for durable local
    // work. Invalid literary output is not a reason to run another request.
    private static readonly AsyncLocal<Outcome?> Attempts=new();
    public sealed class Outcome : IDisposable
    {
        private readonly Outcome? prior=Attempts.Value;
        private int transient;
        public Outcome()=>Attempts.Value=this;
        public bool Transient=>Volatile.Read(ref transient)!=0;
        internal void Fail()=>Interlocked.Exchange(ref transient,1);
        public void Dispose()=>Attempts.Value=prior;
    }
    public static void Unavailable()
    {
        Attempts.Value?.Fail();
        if (Current.Value is {} usage) usage.Unavailable=true;
    }
    private static readonly AsyncLocal<Measurement?> Current = new();
    public static void Record(int? inputTokens,int? outputTokens,int? costCents) =>
        Current.Value?.Add(inputTokens,outputTokens,costCents);

    public static void RecordRetention(int seconds)=>Measurement.RecordRetention(seconds);

    // Both names come from a server-side allowlist in the provider. This
    // callback may only compare routes and has no access to the request.
    public static bool PreferAutomatic(string original,string candidate,bool fast=false,int reservationReduction=0)
    {
        var usage=Current.Value;
        if (reservationReduction<0 || usage?.Prefer?.Invoke(original,candidate,fast) is not bool change)
            return false;
        usage.ComparedModel=change ? candidate : original;
        usage.ChangedRoute=change;
        usage.ReservationReduction=change ? reservationReduction : 0;
        return change;
    }

    // Compare the same measured token counts at the two configured rates.
    // These estimates must never affect reservations, settlement or billing.
    public static void RateDifference(decimal inputPerMillion,decimal outputPerMillion)
    {
        if (Current.Value is {ChangedRoute:true} usage && inputPerMillion is >=0 and <=1000 &&
            outputPerMillion is >=0 and <=1000)
            usage.Rates=(inputPerMillion,outputPerMillion);
    }

    public static void Dispatched(string model)
    {
        if (Current.Value is {} usage && model.Length is >0 and <=200 &&
            !model.Contains("://",StringComparison.Ordinal) &&
            model.All(c=>char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '-' or '.' or ':'))
            usage.Dispatch(model);
    }

    public static void Replayed()
    {
        if (Current.Value is {} usage) usage.IsReplay=true;
    }

    internal static Measurement Capture() => new();

    internal sealed class Measurement : IDisposable
    {
        private readonly Measurement? previous=Current.Value;
        private readonly Lock gate=new();
        private bool disposed;
        internal int? InputTokens { get; private set; }
        internal int? OutputTokens { get; private set; }
        internal int? CostCents { get; private set; }
        internal int? StartupMs { get; private set; }
        internal bool Unavailable { get; set; }
        internal bool IsReplay { get; set; }
        internal Func<string,string,bool,bool?>? Prefer { get; set; }
        internal string? ComparedModel { get; set; }
        internal bool ChangedRoute { get; set; }
        internal int ReservationReduction { get; set; }
        internal (decimal Input,decimal Output)? Rates { get; set; }
        internal decimal? AvoidedUsd => Rates is {} rates && InputTokens is int input && OutputTokens is int output
            ? (input*rates.Input+output*rates.Output)/1_000_000m : null;
        internal int? KeepWarmSeconds { get; set; }
        internal int? AppliedKeepWarmSeconds { get; set; }
        internal static int? RequestedRetention => Current.Value?.KeepWarmSeconds;
        internal static void RecordRetention(int seconds)
        {
            if (Current.Value is {} usage && seconds is >=0 and <=300)
                usage.AppliedKeepWarmSeconds=seconds;
        }
        internal Action<string>? Route { get; set; }
        internal string? SingleModel { get; private set; }
        private int attempts;

        internal void Dispatch(string model)
        {
            lock (gate)
            {
                if (disposed) return;
                SingleModel=++attempts==1 ? model : null;
            }
            if (SingleModel!=null) Route?.Invoke(model);
        }

        internal static void RecordColdStart(int ms)
        {
            if (Current.Value is {} sample && ms is >=0 and <=180000) sample.StartupMs=ms;
        }

        internal Measurement() => Current.Value=this;

        private static int? Total(int? current,int? delta) => delta is >=0
            ? (int)Math.Min(int.MaxValue,(long)(current ?? 0)+delta.Value) : current;

        internal void Add(int? input,int? output,int? cost)
        {
            lock (gate)
            {
                if (disposed) return;
                InputTokens=Total(InputTokens,input);
                OutputTokens=Total(OutputTokens,output);
                CostCents=Total(CostCents,cost);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed=true;
                Prefer=null;
                Route=null;
                Current.Value=previous;
            }
        }
    }
}
