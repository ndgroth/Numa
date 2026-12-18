using System.Globalization;
using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed record PayPeriod(int PaidDaysPerWeek, string Evidence);

public enum ClaimRelation { Equivalent, Contradictory, Compatible, Unresolved }

// The topic identifies the proposition. Compare only what the words entail.
// An overlap, an omitted qualifier or a change of period cannot unlock an
// equality guard, and supplies no grounds to distrust the speaker.
public static partial class StatementMeaning
{
    public static bool Equivalent(string left, string right, int? paidDaysPerWeek = null) =>
        Compare(left, right, paidDaysPerWeek) == ClaimRelation.Equivalent;

    public static bool Contradicts(string left, string right, int? paidDaysPerWeek = null) =>
        Compare(left, right, paidDaysPerWeek) == ClaimRelation.Contradictory;

    internal static bool Disagree(CharacterMemory left, CharacterMemory right) =>
        Contradicts(left.Item, right.Item, SharedDays(left.PaidDaysPerWeek, right.PaidDaysPerWeek));

    internal static int? SharedDays(int? left, int? right) =>
        left != null && right != null && left != right ? null : left ?? right;

    public static ClaimRelation Compare(string left, string right, int? paidDaysPerWeek = null)
    {
        if (left == right) return ClaimRelation.Equivalent;
        if (left.Length > 1200 || right.Length > 1200) return ClaimRelation.Unresolved;
        var a = Describe(left, paidDaysPerWeek);
        var b = Describe(right, paidDaysPerWeek);
        if (a == b) return ClaimRelation.Equivalent;
        if (a.Scope != b.Scope || a.Qualified || b.Qualified) return ClaimRelation.Unresolved;
        if (a.Value != null && b.Value != null)
        {
            if (a.Unit != b.Unit || a.Period != b.Period) return ClaimRelation.Unresolved;
            if (a.Frame != b.Frame)
            {
                if (!Elaborates(a.Frame,b.Frame) && !Elaborates(b.Frame,a.Frame)) return ClaimRelation.Unresolved;
                if (a.Value == b.Value && a.Bound == b.Bound) return ClaimRelation.Compatible;
            }
            if (a.Bound == "!=" || b.Bound == "!=")
            {
                if (a.Value == b.Value && (a.Bound == "=" || b.Bound == "=")) return ClaimRelation.Contradictory;
                return ClaimRelation.Compatible;
            }
            if (a.Unit == "clock" && (a.AmbiguousHour || b.AmbiguousHour) &&
                a.Value % 720 == b.Value % 720) return ClaimRelation.Compatible;
            return a.Overlaps(b) ? ClaimRelation.Compatible : ClaimRelation.Contradictory;
        }
        if (a.Value != null || b.Value != null) return ClaimRelation.Unresolved;
        if (a.Frame == b.Frame && a.Bound != b.Bound) return ClaimRelation.Contradictory;
        if (Elaborates(a.Frame,b.Frame) || Elaborates(b.Frame,a.Frame)) return ClaimRelation.Compatible;
        // Topics have one answer, but merely mentioning the same topic
        // does not imply the same subject, assertion or tense.
        return ExclusiveAnswer(a.Frame,b.Frame) ? ClaimRelation.Contradictory : ClaimRelation.Unresolved;
    }

    private static bool Elaborates(string longer, string shorter)
    {
        if (shorter.Length == 0 || !longer.StartsWith(shorter + " ", StringComparison.Ordinal)) return false;
        return longer[(shorter.Length + 1)..].Split(' ', 2)[0] is
            "with" or "and" or "including" or "plus" or "along" or "avec" or "et" or "dont";
    }

    private static bool ExclusiveAnswer(string a, string b)
    {
        var left = a.Split(' ');
        var right = b.Split(' ');
        if (left.Length == right.Length && left.Length >= 3 &&
            left.AsSpan(0,left.Length - 1).SequenceEqual(right.AsSpan(0,right.Length - 1))) return true;
        // “Only the red flag means open” excludes any other flag carrying
        // that meaning. Two flags can otherwise have the same meaning.
        if (left[0] != "only" && right[0] != "only") return false;
        var one = a.Split(" means ",StringSplitOptions.None);
        var two = b.Split(" means ",StringSplitOptions.None);
        return one.Length == 2 && two.Length == 2 && one[1] == two[1] &&
            one[0].Replace("only ","",StringComparison.Ordinal) != two[0].Replace("only ","",StringComparison.Ordinal);
    }

    private sealed record Proposition(string Frame, string Scope, bool Qualified, string Bound,
        decimal? Value, string Unit, string Period, bool AmbiguousHour)
    {
        private decimal? Low => Bound is "=" or ">" or ">=" ? Value : null;
        private decimal? High => Bound is "=" or "<" or "<=" ? Value : null;

        internal bool Overlaps(Proposition other) =>
            !(High < other.Low || other.High < Low ||
              High != null && High == other.Low && (Bound == "<" || other.Bound == ">") ||
              Low != null && Low == other.High && (Bound == ">" || other.Bound == "<"));
    }

    private static Proposition Describe(string line, int? paidDays)
    {
        var normalized = line.ToLowerInvariant().Replace('’', '\'').Replace("n't", " not", StringComparison.Ordinal);
        normalized = Money().Replace(normalized, "$1 dollars");
        normalized = Clock().Replace(normalized, match =>
        {
            if (match.Value is "noon" or "midi") return "720 clock";
            if (match.Value is "midnight" or "minuit") return "0 clock";
            var hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
            int.TryParse(match.Groups["minute"].Value, CultureInfo.InvariantCulture, out var minute);
            if (hour > 23 || minute > 59) return match.Value;
            if (match.Groups["ampm"].Success)
            {
                if (hour is < 1 or > 12) return match.Value;
                hour = hour % 12 + (match.Groups["ampm"].Value == "p" ? 12 : 0);
            }
            return (60 * hour + minute).ToString(CultureInfo.InvariantCulture) + " clock";
        });
        var words = Tokens().Matches(normalized).Select(m => m.Value).ToArray();
        var tokens = Numbers(words).ToList();
        string scope = string.Join(' ', Temporal().Matches(string.Join(' ', tokens)).Select(m => m.Value));
        bool qualified = line.Contains('?') || Uncertain().IsMatch(line);
        string bound = "=";
        var frame = new List<string>();
        string unit = "", period = "";
        bool ambiguous = false;
        decimal? value = null;
        for (int i = 0; i < tokens.Count; i++)
        {
            string token = tokens[i];
            if (token is "not" or "pas" or "never")
            {
                if (frame.LastOrDefault() is "do" or "ne") frame.RemoveAt(frame.Count - 1);
                bound = "!=";
                continue;
            }
            if (!decimal.TryParse(token, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var number))
            {
                frame.Add(token);
                continue;
            }
            if (value != null || number is < -1000000000000m or > 1000000000000m)
                return new(string.Join(' ', tokens), scope, true, "=", null, "", "", false);
            if (i >= 2 && bound == "=")
            {
                bound = (tokens[i - 2], tokens[i - 1]) switch
                {
                    ("at", "least") or ("au", "moins") => ">=",
                    ("at", "most") or ("au", "plus") => "<=",
                    ("more", "than") or ("plus", "de") => ">",
                    ("less", "than") or ("moins", "de") => "<",
                    _ => "="
                };
                if (bound != "=") frame.RemoveRange(frame.Count - 2, 2);
            }
            if (i + 1 < tokens.Count)
            {
                (unit, decimal scale) = tokens[i + 1] switch
                {
                    "clock" => ("clock", 1m),
                    "dollar" or "dollars" or "usd" => ("dollars", 1m),
                    "cent" or "cents" => ("dollars", 0.01m),
                    "minute" or "minutes" => ("minutes", 1m),
                    "hour" or "hours" or "heure" or "heures" => ("minutes", 60m),
                    "metre" or "metres" or "meter" or "meters" or "mètres" => ("metres", 1m),
                    "kilometre" or "kilometres" or "kilometer" or "kilometers" or "km" => ("metres", 1000m),
                    _ => ("", 1m)
                };
                if (unit.Length != 0) { number *= scale; i++; }
            }
            if (unit.Length == 0 && frame.LastOrDefault() is "at" or "à" &&
                number is >= 1 and <= 12 && decimal.Truncate(number) == number)
            {
                unit = "clock";
                number = number % 12 * 60;
                ambiguous = true;
            }
            if (unit == "dollars" && i + 2 < tokens.Count && tokens[i + 1] is "a" or "per" or "par")
            {
                period = tokens[i + 2] switch
                {
                    "day" or "jour" => "day",
                    "week" or "semaine" => "week",
                    _ => ""
                };
                if (period != "") i += 2;
                if (period == "day" && paidDays is >= 1 and <= 7)
                {
                    period = "week";
                    number *= paidDays.Value;
                }
            }
            value = number;
            frame.Add("#");
        }
        var predicate = string.Join(' ', frame);
        if (unit == "dollars")
            predicate = WagePhrase().Replace(predicate,"i earn #");
        return new(predicate, scope, qualified, bound, value, unit, period, ambiguous);
    }

    private static readonly Dictionary<string,int> Cardinal = new(StringComparer.Ordinal)
    {
        ["zero"]=0, ["one"]=1, ["two"]=2, ["three"]=3, ["four"]=4, ["five"]=5, ["six"]=6,
        ["seven"]=7, ["eight"]=8, ["nine"]=9, ["ten"]=10, ["eleven"]=11, ["twelve"]=12,
        ["thirteen"]=13, ["fourteen"]=14, ["fifteen"]=15, ["sixteen"]=16, ["seventeen"]=17,
        ["eighteen"]=18, ["nineteen"]=19, ["twenty"]=20, ["thirty"]=30, ["forty"]=40,
        ["fifty"]=50, ["sixty"]=60, ["seventy"]=70, ["eighty"]=80, ["ninety"]=90
    };

    internal static IEnumerable<string> Numbers(string[] words)
    {
        for (int index = 0; index < words.Length; index++)
        {
            if (!Cardinal.TryGetValue(words[index], out int value))
            {
                yield return words[index];
                continue;
            }
            if (value is > 0 and < 10 && index + 1 < words.Length && words[index + 1] == "hundred")
            {
                value *= 100;
                index++;
                int next = index + 1;
                if (next < words.Length && words[next] == "and") next++;
                if (next < words.Length && Cardinal.TryGetValue(words[next], out var rest))
                {
                    index = next;
                    value += rest;
                }
            }
            if (value % 100 >= 20 && value % 10 == 0 && index + 1 < words.Length &&
                Cardinal.TryGetValue(words[index + 1], out var digit) && digit is > 0 and < 10)
            {
                value += digit;
                index++;
            }
            yield return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    [GeneratedRegex(@"^(?:they pay me|i get paid|i am paid) #", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex WagePhrase();
    [GeneratedRegex(@"[\p{L}]+|[-+]?[0-9]+(?:\.[0-9]+)?", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Tokens();
    [GeneratedRegex(@"\$\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Money();
    [GeneratedRegex(@"\b(?:noon|midnight|midi|minuit|(?<hour>[0-9]{1,2})(?::(?<minute>[0-9]{2}))?\s*(?<ampm>[ap])\.?m\b|(?<hour>[0-9]{1,2}):(?<minute>[0-9]{2})\b)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Clock();
    [GeneratedRegex(@"\b(?:today|yesterday|tomorrow|now|formerly|previously|currently|last (?:week|year|month)|next (?:week|year|month)|monday|tuesday|wednesday|thursday|friday|saturday|sunday|hier|demain|aujourd hui|maintenant)\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Temporal();
    [GeneratedRegex(@"\b(?:maybe|perhaps|probably|possibly|unless|if|might|could|sometimes|usually|around|approximately|about|before|after|almost|nearly|roughly|environ|presque|peut-être|avant|après|si)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Uncertain();
}
