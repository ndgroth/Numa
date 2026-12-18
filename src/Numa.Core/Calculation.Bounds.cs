using System.Text.RegularExpressions;

namespace Numa.Core;

// A verbal estimate carries a centre but no invented margin of error. Only
// explicit bounds or a precise value can prove that a deadline was met.
internal readonly record struct MeasuredBounds(Measured Low,Measured High,bool Approximate=false)
{
    internal string Unit => Low.Unit;
    internal bool Exact => !Approximate && Low==High;
    internal string Display()
    {
        if (Approximate) return "about "+Low.Display();
        if (Exact) return Low.Display();
        // A rounded endpoint must still contain the underlying value.
        int digits=Unit is "dollars" or "euros" ? 2 : 6;
        var lower=Low with { Value=decimal.Round(Low.Value,digits,MidpointRounding.ToNegativeInfinity) };
        var upper=High with { Value=decimal.Round(High.Value,digits,MidpointRounding.ToPositiveInfinity) };
        return lower.Display()+"–"+upper.Display();
    }

    internal static MeasuredBounds? From(ReasoningFinding finding)
    {
        if (finding.Unit is not { } unit) return null;
        if (finding.Value is { } exact) return new(new(exact,unit),new(exact,unit));
        if (finding.Estimate is { } estimate) return new(new(estimate,unit),new(estimate,unit),true);
        return finding.Minimum is { } low && finding.Maximum is { } high ? new(new(low,unit),new(high,unit)) : null;
    }

    internal MeasuredBounds? Apply(string operation,MeasuredBounds other)
    {
        if (operation=="divide" && (other.Approximate || other.Low.Value<=0 && other.High.Value>=0)) return null;
        if (Low.Apply(operation,other.Low) is not { } first) return null;
        if (Low==High && other.Low==other.High) return new(first,first,Approximate || other.Approximate);
        // A verbal estimate mixed with an interval has no justified finite bounds.
        if (Approximate || other.Approximate ||
            Low.Apply(operation,other.High) is not { } second || High.Apply(operation,other.Low) is not { } third ||
            High.Apply(operation,other.High) is not { } fourth) return null;
        var low=Math.Min(Math.Min(first.Value,second.Value),Math.Min(third.Value,fourth.Value));
        var high=Math.Max(Math.Max(first.Value,second.Value),Math.Max(third.Value,fourth.Value));
        return new(new(low,first.Unit),new(high,first.Unit));
    }

    internal bool? Compare(string comparison,decimal target)
    {
        if (Approximate) return null;
        if (comparison is "at" or "equal" && !Exact)
            return target<Low.Value || target>High.Value ? false : null;
        bool lower=Low.Compare(comparison,target);
        return lower==High.Compare(comparison,target) ? lower : null;
    }
}

public static partial class StatementMeaning
{
    [GeneratedRegex(@"\b(?:about|approximately|roughly|around|environ)\b",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex EstimateWords();

    [GeneratedRegex(@"\b(?:at least|at most|more than|less than|up to|no fewer than|no later than)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex OneSidedBound();

    [GeneratedRegex(@"(?<left>.+?)(?<joint>\s+to\s+|\s+and\s+|\s+give or take\s+|±|\+/-|–|—|\b-)(?<right>.+)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Endpoints();

    internal static MeasuredBounds? Bounds(string source,Operand operand)
    {
        var unit=operand.Unit;
        if (!operand.Range)
            return Measurement(source,unit,operand.Quote) is { } exact ? new(exact,exact) : null;
        if (operand.Quote!=null && !WholeExcerpt(source,operand.Quote)) return null;
        string line=(operand.Quote ?? source).Trim().ToLowerInvariant();
        if (line.Contains('?') || OneSidedBound().IsMatch(line)) return null;
        bool estimate=EstimateWords().IsMatch(line);
        if (estimate) line=EstimateWords().Replace(line," ");
        if (Uncertain().IsMatch(line)) return null;
        if (Measurement(line,unit) is { } single) return new(single,single,estimate);
        if (Endpoints().Match(line) is not { Success:true } match) return null;
        var joint=match.Groups["joint"].Value.Trim();
        if (joint=="and" && !line.Contains("between ",StringComparison.Ordinal)) return null;
        var left=match.Groups["left"].Value;
        var right=match.Groups["right"].Value;
        if (Measurement(left,unit) is not { } lo || Measurement(right,unit) is not { } hi) return null;
        if (joint is "±" or "+/-" or "give or take")
        {
            if (hi.Value<0 || lo.Apply("subtract",hi) is not { } lower ||
                lo.Apply("add",hi) is not { } upper) return null;
            return new(lower,upper);
        }
        return lo.Value<=hi.Value && !estimate ? new(lo,hi) : null;
    }
}
