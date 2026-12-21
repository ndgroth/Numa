using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public static partial class ManuscriptLighting
{
    [GeneratedRegex(@"[0-9]|\b(?:noon|midnight|midi|minuit|min|minutes?|hours?|heures?|days?|weeks?|jours?|semaines?|in the (?:morning|afternoon|evening))\b", Options)]
    private static partial Regex TimeHint();

    [GeneratedRegex(@"\b(?:appointment|meeting|reservation|deadline|rendez-vous|réunion|réservation)\b", Options)]
    private static partial Regex Appointment();

    // Keep both the meridiem and a trailing qualifier such as "tomorrow"
    // in the same clause, without changing offsets in the original prose.
    private static int TimedClauseEnd(string text, int start)
    {
        var end = text.IndexOfAny(Boundaries, start);
        while (end > start && end + 1 < text.Length && text[end] == '.' &&
            text[end - 1] is 'p' or 'P' or 'a' or 'A' && text[end + 1] is 'm' or 'M' &&
            (end + 2 == text.Length || !char.IsLetter(text[end + 2])))
        {
            end += 2;
            if (end < text.Length && text[end] == '.')
            {
                var next = end + 1;
                while (next < text.Length && text[next] == ' ') next++;
                if (next == text.Length || char.IsUpper(text[next]) || text[next] == '\n') return end;
                end++;
            }
            end = text.IndexOfAny(Boundaries, end);
        }
        return end;
    }

    // Only trust an introductory time or an observation of the current
    // clock. A train ticket, an appointment or a bare timestamp is not one.
    private const string ClockLead = @"(?:\A(?:at|by|à)|it (?:is|was)(?: now| already)?|it['’]s|the time (?:is|was)|" +
        @"(?:clock|watch) (?:read|reads|showed|shows|said|says|struck)|il (?:est|était)|" +
        @"(?:horloge|montre) (?:indiquait|indique|affichait|affiche)) ";
    private const string Period = @" *(?<period>[ap])\.?m";
    private const string ClockValue = @"(?<noon>noon|midi)|(?<midnight>midnight|minuit)|" +
        @"(?<hour>[0-9]{1,2}|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)(?::(?<minute>[0-9]{2}))?" +
        @" in the (?:(?<am>morning)|(?<pm>afternoon|evening))|" +
        @"(?<hour>[0-9]{1,2}|une|deux|trois|quatre|cinq|six|sept|huit|neuf|dix|onze|douze) (?<fr>heures?) du " +
        @"(?:(?<am>matin)|(?<pm>soir))|" +
        @"(?<hour>[0-9]{1,2})(?::(?<minute>[0-9]{2})(?:" + Period + @")?|" +
        Period + @"| *h(?: *(?<minute>[0-9]{2}))?)";
    // Locate complete intervals before handing them to the same parser as
    // timed waits. A bare "4h" can mean either a duration or a clock reading.
    private const string Quantity = @"(?:[0-9]{1,4}|[a-z]{1,12}(?:[ -][a-z]{1,12}){0,3}?)";
    private const string Duration = @"(?<duration>[0-9]{1,2} ?h(?: ?[0-9]{2}(?: ?min)?| ?[0-9] ?min)?|[0-9]{1,4}min|" +
        @"half an hour|a half hour|une demi[ -]heure|(?:a quarter|three quarters) of an hour|(?:un quart|trois quarts) d['’]heure|" +
        @"(?<count>" + Quantity + @") (?:(?<days>days?|weeks?|jours?|semaines?)|minutes?|min|and a half hours|" +
        @"(?:hours?|heures?)(?: and a half| et (?:demie|(?:un )?quart|trois quarts)| (?:(?:and|et) " + Quantity + @"|[0-9]{1,2}) (?:minutes?|min))?))";

    private const string Completed = @"(?:wasted|spent|slept|waited|searched|worked|walked|drove|stayed|talked|argued|travelled|traveled|" +
        @"lasted|took(?: (?:him|her|them|us|me|you))?|" +
        @"(?<fr>perdit|perdirent|perdu|passa|passèrent|passé|dormit|dormirent|dormi|attendit|attendirent|attendu|chercha|cherchèrent|cherché|" +
        @"travailla|travaillé|marcha|marché|resta|resté|dura|duré|fallut|prit|pris)) (?:for |pendant |durant )?";

    [GeneratedRegex(@"\b(?:" + ClockLead + "(?:" + ClockValue + @")|" +
        @"\A" + Duration + @" (?:later|passed|had passed|elapsed|went by|(?<fr>plus tard|passa|passèrent|s['’]écoula|s['’]écoulèrent))|" +
        @"(?:\A(?:after|(?<fr>après)) |" + Completed + ")" + Duration + @")\b", Options)]
    private static partial Regex NarratedTime();

    private static bool CompletedInterval(ReadOnlySpan<char> before, ReadOnlySpan<char> after) =>
        !Habit().IsMatch(before) && !Habit().IsMatch(after) && !Retrospective().IsMatch(before) && !Rate().IsMatch(after);

    [GeneratedRegex(@"\b(?:usually|normally|always|often|regularly|habitually|whenever|every|each|daily|weekly|routinely|" +
        @"chaque|tous les|toutes les|d['’]habitude|souvent|toujours|habituellement)\b", Options)]
    private static partial Regex Habit();

    [GeneratedRegex(@"\b(?:said|reported|described|claimed|expliqua|raconta|avait|avaient|avions|aviez|avais|had)\b|['’]d\b", Options)]
    private static partial Regex Retrospective();

    [GeneratedRegex(@"^ (?:(?:a|per) (?:day|night|week|month|year)|at a time|par (?:jour|nuit|semaine|mois|an)|or|ou)\b", Options)]
    private static partial Regex Rate();

    private static (int? ClockMinute, int? ElapsedMinutes) ReadTime(Match time)
    {
        var groups = time.Groups;
        if (groups["noon"].Success) return (720, null);
        if (groups["midnight"].Success) return (0, null);
        if (groups["hour"].Success)
        {
            var hour = PhysicalItems.TimeCount(groups["hour"].Value, groups["fr"].Success);
            var minute = groups["minute"].Success ? int.Parse(groups["minute"].ValueSpan) : 0;
            if (groups["period"].Success || groups["am"].Success || groups["pm"].Success)
            {
                if (hour is < 1 or > 12) return default;
                var afternoon = groups["pm"].Success || groups["period"].ValueSpan is ['p' or 'P'];
                hour = hour % 12 + (afternoon ? 12 : 0);
            }
            return hour < 24 && minute < 60 ? (hour * 60 + minute, null) : default;
        }

        var french = groups["fr"].Success;
        if (groups["days"].Success)
        {
            // A chapter can skip whole weeks, independently of the one-day
            // limit on a reader's wait. Bound these cues to one year.
            var days = PhysicalItems.TimeCount(groups["count"].Value, french);
            if (groups["days"].ValueSpan[0] is 'w' or 'W' or 's' or 'S') days *= 7;
            return days is > 0 and <= 366 ? (null, days * 1440) : default;
        }
        return (null, PhysicalItems.DurationMinutes(groups["duration"].Value, french));
    }
}
