using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Numa.Core;

// Authors bind an operand to an observable clue or a preceding calculation.
// A quote disambiguates a value when the observation contains several.
public sealed record Operand(string Clue,string Unit,string? Quote=null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Range { get; init; }
}

public sealed record Calculation(string Key,string ActorId,string Operation,Operand Left,Operand Right,string Result)
{
    public IReadOnlyList<string> Requires { get; init; } = [];
    public IReadOnlyList<string> Queries { get; init; } = [];
}

public sealed record ClaimPart(string Key,string Text)
{
    public string? Calculation { get; init; }
    public string? Comparison { get; init; }
    public string? Threshold { get; init; }
    public IReadOnlyList<string> SupportedBy { get; init; } = [];
    public IReadOnlyList<string> ContradictedBy { get; init; } = [];
    public string? OmittedBy { get; init; }
}

public sealed record CompoundClaim(string Key,string ActorId,string Source,IReadOnlyList<ClaimPart> Assertions)
{
    public IReadOnlyList<string> Queries { get; init; } = [];
}

// Numeric receipts carry the exact magnitude. Formatted wording never
// becomes a second independent observation or a new numerical input.
public sealed record ReasoningFinding(string Key,string Kind,string State,string Text,IReadOnlyList<string> Sources,
    decimal? Value=null,string? Unit=null,int? Expires=null)
{
    public int Score { get; init; }
    public decimal? Minimum { get; init; }
    public decimal? Maximum { get; init; }
    public decimal? Estimate { get; init; }
}

internal readonly record struct Measured(decimal Value,string Unit)
{
    private const decimal Maximum=1_000_000_000_000m;

    internal static Measured? From(decimal value,string unit)
    {
        if (value is < -Maximum or > Maximum) return null;
        return unit switch
        {
            "hours" => new(value*60m,"minutes"),
            "days" => new(value*1440m,"minutes"),
            "cents" => new(value/100m,"dollars"),
            "kilometres" => new(value*1000m,"metres"),
            "centimetres" => new(value/100m,"metres"),
            "kilometres/hour" => new(value*1000m,"metres/hour"),
            "clock" when value>=0 && value<1440 && decimal.Truncate(value)==value => new(value,unit),
            "minutes" or "quantity" or "dollars" or "euros" or "metres" or "miles" or "dollars/hour" or
                "dollars/day" or "euros/hour" or "dollars/unit" or "euros/unit" or "metres/hour" or
                "metres/minute" or "miles/hour" or "units/hour" => new(value,unit),
            _ => null
        };
    }

    internal Measured? Apply(string operation,Measured other)
    {
        try
        {
            var answer=Calculate(operation,other);
            return answer?.Value is > Maximum or < -Maximum ? null : answer;
        }
        catch (OverflowException) { return null; }
    }

    private Measured? Calculate(string operation,Measured other)
    {
        var a=Value;
        var b=other.Value;
        if (operation is "add" or "subtract")
        {
            if (Unit==other.Unit && Unit=="clock")
                return operation=="subtract" ? new(a-b,"minutes") : null;
            if (Unit==other.Unit) return new(operation=="add" ? a+b : a-b,Unit);
            if (Unit=="clock" && other.Unit=="minutes" && decimal.Truncate(b)==b)
                return new(operation=="add" ? a+b : a-b,"clock");
            return null;
        }

        // Divide a span by a rate to find a duration, or multiply a rate by
        // a span to recover the quantity. Conversion precedes formatting.
        if (operation=="multiply" && other.Unit.Contains('/'))
            return Unit.Contains('/') ? null : other.Calculate(operation,this);
        if (operation=="multiply" && Unit.Contains('/'))
        {
            var rate=Unit.Split('/');
            if (rate[1]=="unit" ? other.Unit!="quantity" : other.Unit!="minutes") return null;
            decimal scale=rate[1] switch { "hour" => 60m,"day" => 1440m,_ => 1m };
            return new(a*b/scale,rate[0]=="units" ? "quantity" : rate[0]);
        }
        if (operation=="multiply" && Unit!="clock" && other.Unit!="clock" &&
            (Unit=="quantity" || other.Unit=="quantity"))
            return new(a*b,Unit=="quantity" ? other.Unit : Unit);
        if (operation!="divide" || b==0 || Unit=="clock" || other.Unit=="clock") return null;
        if (other.Unit.Contains('/'))
        {
            var rate=other.Unit.Split('/');
            if ((rate[0]=="units" ? "quantity" : rate[0])!=Unit) return null;
            decimal scale=rate[1] switch { "hour" => 60m,"day" => 1440m,_ => 1m };
            return new(a*scale/b,rate[1]=="unit" ? "quantity" : "minutes");
        }
        if (other.Unit=="quantity") return new(a/b,Unit);
        if (other.Unit==Unit) return new(a/b,"quantity");
        return null;
    }

    internal string Display()
    {
        if (Unit!="clock") return Value.ToString(Unit is "dollars" or "euros" ? "0.00" : "0.######",CultureInfo.InvariantCulture);
        int minute=(int)((Value%1440+1440)%1440);
        decimal days=decimal.Floor(Value/1440);
        string shift=days==0 ? "" : $" ({days:+0;-0}d)";
        return FormattableString.Invariant($"{minute/60:D2}:{minute%60:D2}{shift}");
    }

    internal bool Compare(string comparison,decimal target) => comparison switch
    {
        "by" or "at-most" => Value<=target, "at-least" => Value>=target, "before" or "less-than" => Value<target,
        "after" or "more-than" => Value>target, "equal" or "at" => Value==target, _ => false
    };
}

public static partial class StatementMeaning
{
    [GeneratedRegex(@"\b(?<h>[0-9]{1,2})[.:](?<m>[0-9]{2})\b(?:\s*(?<ampm>[ap]\.?m\.?))?",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ClockMentions();

    private static bool CompatibleMeasure(string unit,string[] words,string line)
    {
        // A binding can identify an unlabeled count or an explicitly
        // quoted number. It cannot change a stated currency or scale.
        string? Measure(string token) => token switch
        {
            "cents" or "cent" => "cents",
            "euro" or "euros" => "euros",
            "dollar" or "dollars" or "usd" => "dollars",
            "metre" or "metres" or "meter" or "meters" or "mètres" => "metres",
            "kilometre" or "kilometres" or "kilometer" or "kilometers" or "km" => "kilometres",
            "centimetre" or "centimetres" or "centimeter" or "centimeters" or "cm" => "centimetres",
            "mile" or "miles" => "miles",
            "minute" or "minutes" or "min" => "minutes",
            "hours" or "hour" or "heure" or "heures" => "hours",
            "day" or "days" or "jour" or "jours" => "days",
            _ => null
        };
        var units=unit.Split('/');
        if (line.Contains('$') && units[0]!="dollars" || line.Contains('€') && units[0]!="euros") return false;
        var stated=words.Select(Measure).OfType<string>().ToArray();
        if (units.Length==1) return stated.All(s=>s==unit);
        return stated.All(s=>s==units[0] || s==units[1]+"s");
    }

    private static bool WholeExcerpt(string source,string quote)
    {
        int at=source.IndexOf(quote,StringComparison.Ordinal);
        int end=at+quote.Length;
        bool Inside(int i) => i>=0 && i<source.Length && char.IsLetterOrDigit(source[i]);
        return !(at<0 || quote.Length==0 || Inside(at-1) || Inside(end) ||
            at>0 && source[at-1] is '-' or '+' ||
            at>1 && source[at-1] is ':' or '.' && Inside(at-2) ||
            end+1<source.Length && source[end] is ':' or '.' && Inside(end+1));
    }

    internal static Measured? Measurement(string source,string unit,string? quote=null)
    {
        if (quote!=null && !WholeExcerpt(source,quote)) return null;
        var line=(quote ?? source).Trim().ToLowerInvariant();
        if (line.Contains('?')) return null;
        if (unit=="clock")
        {
            var matches=ClockMentions().Matches(line);
            if (matches.Count!=1 || line.Contains('$') || line.Contains('€') ||
                matches[0] is not { Success:true } match ||
                !int.TryParse(match.Groups["h"].Value,out int hour) || hour>23 ||
                !int.TryParse(match.Groups["m"].Value,out int minute) || minute>59) return null;
            if (match.Groups["ampm"].Success)
            {
                if (hour is <1 or >12) return null;
                hour=hour%12 + (match.Groups["ampm"].Value.StartsWith('p') ? 12 : 0);
            }
            return Measured.From(hour*60+minute,unit);
        }
        if (line.Contains(':') || Uncertain().IsMatch(line)) return null;
        var words=Numbers(Tokens().Matches(line).Select(m=>m.Value).ToArray()).ToArray();
        if (!CompatibleMeasure(unit,words,line)) return null;
        decimal? value=null;
        foreach (var token in words)
        {
            if (!token.Any(char.IsDigit)) continue;
            if (value!=null || !decimal.TryParse(token,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,out var number)) return null;
            value=number;
        }
        return value is { } amount ? Measured.From(amount,unit) : null;
    }
}
