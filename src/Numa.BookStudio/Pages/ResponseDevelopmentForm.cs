using Numa.Core;

namespace Numa.BookStudio.Pages;

public sealed class ResponseDevelopmentForm
{
    public bool Enabled { get; set; }
    public string? CounterTrait { get; set; }
    public int Shift { get; set; } = 1;
    public int Order { get; set; }
    public int Delay { get; set; } = 1;
    public string? Cue { get; set; }
    public string? Topic { get; set; }
    public string? Practice { get; set; }
    public int RecallOrder { get; set; }
    public string? RecallCue { get; set; }
    public ResponsePathForm Pursue { get; set; } = new();
    public ResponsePathForm Reconsider { get; set; } = new();
    public ResponsePathForm Compromise { get; set; } = new();
    public ResponsePathForm Tactic { get; set; } = new();
    public ResponsePathForm Reveal { get; set; } = new();
    public ResponsePathForm Divert { get; set; } = new();
    public ResponsePathForm Attend { get; set; } = new();
    public ResponsePathForm Redirect { get; set; } = new();
    public ResponsePathForm Practised { get; set; } = new();
    public ResponsePathForm Cope { get; set; } = new();
    public CharacterAdaptationForm Adaptation { get; set; } = new();
    public CharacterAttentionForm Attention { get; set; } = new();
    public AudienceForm Audience { get; set; } = new();
    public ConcealmentForm Concealment { get; set; } = new();
    public MotiveSourceForm Desire { get; set; } = new();
    public MotiveSourceForm Inhibition { get; set; } = new();
    public MotiveSourceForm Power { get; set; } = new();
    public bool UseCompromise { get; set; }
    public ExpectationForm Expectations { get; set; } = new();

    internal DevelopmentPlan? Plan(Func<int?,ResponseSite?>? choice=null)
    {
        if (!Enabled) return null;
        if (Order < 1 || RecallOrder <= Order)
            throw new InvalidDataException("Select the next encounter and a subsequent chapter for its consequence.");
        var cue = RecallCue?.Trim() ?? "";
        var context = new MotiveContext
        {
            Desire=Desire.Read(), Inhibition=Inhibition.Read(), Power=Power.Read()
        };
        var expectations=Expectations.Read(choice);
        if (UseCompromise && expectations==null && (context.Desire == null || context.Inhibition == null))
            throw new InvalidDataException("A mixed response needs a source of desire and a separate inhibition.");
        return new(CounterTrait?.Trim() ?? "", Shift, Topic?.Trim() ?? "", Order, Cue?.Trim() ?? "", Delay,
            Pursue.Path(RecallOrder,cue), Reconsider.Path(RecallOrder,cue))
        {
            Context = context == new MotiveContext() ? null : context,
            Expectations=expectations,
            Audience=Audience.Read(Reveal,Divert,RecallOrder,cue),
            Attention=Attention.Read(choice,Attend,Redirect,RecallOrder,cue),
            Adaptation=Adaptation.Read(choice,Practised,Cope,RecallOrder,cue),
            Concealment=Concealment.Read(choice,Tactic,RecallOrder,cue),
            Compromise = UseCompromise ? Compromise.Path(RecallOrder,cue) : null,
            Practice = string.IsNullOrWhiteSpace(Practice) ? null : Practice.Trim()
        };
    }
}

public sealed class AudienceForm
{
    public bool HoldByDefault { get; set; }
    public List<AudienceRow> Conditions { get; set; }=Enumerable.Range(0,AudienceCondition.Limit)
        .Select(_=>new AudienceRow()).ToList();

    internal AudiencePlan? Read(ResponsePathForm reveal,ResponsePathForm divert,int order,string cue)
    {
        var rules=Conditions.Where(row=>!row.Empty).Select(row=>row.Read()).ToList();
        if (rules.Count==0 && !HoldByDefault) return null;
        if (rules.Count is <1 or >AudienceCondition.Limit)
            throw new InvalidDataException("Choose one to four conditions at the later encounter.");
        return new(rules,HoldByDefault,rules.Any(r=>r.Tactic=="reveal") ? reveal.Path(order,cue) : null,
            rules.Any(r=>r.Tactic=="divert") ? divert.Path(order,cue) : null);
    }
}

public sealed class AudienceRow
{
    public string? ObserverId { get; set; }
    public string? Condition { get; set; }
    public string? Tactic { get; set; }
    public string? Cue { get; set; }
    internal bool Empty=>string.IsNullOrWhiteSpace(ObserverId) && string.IsNullOrWhiteSpace(Condition) &&
        string.IsNullOrWhiteSpace(Tactic) && string.IsNullOrWhiteSpace(Cue);
    internal AudienceCondition Read()
    {
        if (string.IsNullOrWhiteSpace(ObserverId) || string.IsNullOrWhiteSpace(Condition) ||
            string.IsNullOrWhiteSpace(Tactic) || string.IsNullOrWhiteSpace(Cue))
            throw new InvalidDataException("Complete each audience condition or leave the row blank.");
        return new(ObserverId,Condition,Tactic,Cue.Trim());
    }
}

public sealed class ConcealmentForm
{
    public bool Enabled { get; set; }
    public string? Aim { get; set; }
    public string? Impression { get; set; }
    public string? ObserverId { get; set; }
    public string? Tell { get; set; }
    public int? Probe { get; set; }
    public string? ProbeCue { get; set; }
    public string? Challenge { get; set; }
    public string? Ordinary { get; set; }
    public bool Misread { get; set; }
    public int? Correction { get; set; }
    public string? CorrectionCue { get; set; }
    public string? Acknowledgement { get; set; }
    public int WatchMinutes { get; set; }=60;

    internal ConcealmentPlan? Read(Func<int?,ResponseSite?>? choice,ResponsePathForm tactic,int order,string cue)
    {
        if (!Enabled) return null;
        if (Probe==null || Correction==null || choice?.Invoke(Probe) is not {} probe ||
            choice(Correction) is not {} correction || string.IsNullOrWhiteSpace(ObserverId))
            throw new InvalidDataException("Select the observer and two later choices that can prompt a visible reaction.");
        return new(Aim?.Trim() ?? "",Impression?.Trim() ?? "",ObserverId,Tell?.Trim() ?? "",
            probe,ProbeCue?.Trim() ?? "",Challenge?.Trim() ?? "",Ordinary?.Trim() ?? "",Misread,
            correction,CorrectionCue?.Trim() ?? "",Acknowledgement?.Trim() ?? "",WatchMinutes,tactic.Path(order,cue));
    }
}

public sealed class ExpectationForm
{
    public string? Hope { get; set; }
    public string? Concern { get; set; }
    public int FadeMinutes { get; set; }=1440;
    public List<ExpectationRow> Evidence { get; set; }=Enumerable.Range(0,8).Select(_=>new ExpectationRow()).ToList();

    internal ExpectationPlan? Read(Func<int?,ResponseSite?>? choice)
    {
        if (string.IsNullOrWhiteSpace(Hope) && string.IsNullOrWhiteSpace(Concern) &&
            Evidence.All(item=>item.Empty)) return null;
        if (Evidence.Count>8) throw new InvalidDataException("Use at most eight encounters.");
        var observations=new List<ExpectationEvidence>();
        var earlier=new Dictionary<int,int>();
        foreach (var (index,item) in Evidence.Index())
        {
            if (item.Empty) continue;
            if (item.Site==null || choice?.Invoke(item.Site) is not {} site || string.IsNullOrWhiteSpace(item.Cue) ||
                string.IsNullOrWhiteSpace(item.Effect) || item.EarlierRow is int row && !earlier.ContainsKey(row))
                throw new InvalidDataException("Choose a witnessed action, an effect and an exact cue. A correction needs an earlier row.");
            observations.Add(new(site,item.Effect,item.Cue.Trim(),item.Weight,
                item.EarlierRow is int address ? earlier[address] : null));
            earlier.Add(index+1,site.Order);
        }
        return new(Hope?.Trim() ?? "",Concern?.Trim() ?? "",FadeMinutes,observations);
    }
}

public sealed class ExpectationRow
{
    public int? Site { get; set; }
    public string? Cue { get; set; }
    public string? Effect { get; set; }
    public int Weight { get; set; }=1;
    public int? EarlierRow { get; set; }
    internal bool Empty => Site==null && string.IsNullOrWhiteSpace(Cue) &&
        string.IsNullOrWhiteSpace(Effect) && EarlierRow==null && Weight==1;
}

public sealed class MotiveSourceForm
{
    internal static string Name(string source) => source switch
    {
        "office" => "Institutional authority · known fact",
        "resources" => "Resources or dependence · situation",
        "custody" => "Physical control · held object",
        "knowledge" => "Information · current subject",
        "audience" => "Social exposure · witness",
        "role" => "Negotiated role · partner’s title",
        "practice" => "Experience · personal development track",
        "obligation" => "Obligation · accepted undertaking",
        _ => source
    };

    public string? Source { get; set; }
    public string? Reference { get; set; }
    public string? Cue { get; set; }
    public int Weight { get; set; } = 1;
    public decimal? Minimum { get; set; }

    internal MotiveEvidence? Read()
    {
        if (string.IsNullOrWhiteSpace(Source) && string.IsNullOrWhiteSpace(Reference) &&
            string.IsNullOrWhiteSpace(Cue) && Minimum==null) return null;
        if (Source==null || !MotiveEvidence.Sources.Contains(Source) || string.IsNullOrWhiteSpace(Reference) ||
            string.IsNullOrWhiteSpace(Cue) || Weight is <1 or >3 || (Source=="resources")!=(Minimum!=null))
            throw new InvalidDataException("Select the source, its reference and a citation. Only resources require a minimum.");
        return new(Source,Reference.Trim(),Cue.Trim()) {Weight=Weight, Minimum=Minimum};
    }
}

public sealed class ResponsePathForm
{
    public string? Action { get; set; }
    public int Cost { get; set; }
    public int Trust { get; set; }
    public int AfterShift { get; set; }
    public string? Label { get; set; }
    public string? Outcome { get; set; }
    public int Minutes { get; set; }
    public string? Account { get; set; }
    public decimal? Amount { get; set; }
    public string? Witness { get; set; }
    public int Reputation { get; set; }
    public int? RecoveryMinutes { get; set; }
    public int Retained { get; set; }

    internal DevelopmentOption Path(int order,string cue)
    {
        if (string.IsNullOrWhiteSpace(Account) != (Amount == null) || Amount <= 0 ||
            string.IsNullOrWhiteSpace(Witness) && Reputation!=0 || RecoveryMinutes==null && Retained!=0)
            throw new InvalidDataException("Match each expense, reputation change and remaining effect to its source.");
        var effects=new RelationshipEffects
        {
            Expense = Amount is decimal amount ? new(Account!.Trim(),amount) : null,
            Observer = string.IsNullOrWhiteSpace(Witness) ? null : new(Witness.Trim(),Reputation),
            Recovery = RecoveryMinutes is int minutes ? new(minutes,Retained) : null
        };
        return new(Action?.Trim() ?? "", Cost, Trust, new(order,cue,Label?.Trim() ?? "",Outcome?.Trim() ?? "",Minutes))
            { AfterShift=AfterShift, Effects=effects==new RelationshipEffects() ? null : effects };
    }
}
