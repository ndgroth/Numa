using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class ProfileAnalysis
{
    // A small offline reader of direct statements. No pronoun guessing, reported
    // speech, inferred motives, or diagnosis from the name of a procedure.
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Name = @"[\p{L}][\p{L}.’'\-]*(?: [\p{L}][\p{L}.’'\-]*){0,4}?";
    private const string Subject = @"^(?<actor>" + Name + @") ";
    private const string Toward = @"(?: (?:to|towards?|of|for|with|at|over|against|on) (?<target>" + Name + @"))?";
    private const string Event = @"(?:after|following) (?:the |her |his |their )?(?:surgery|operation|injury|accident|fall|crash|attack)";
    private const string After = @"(?: (?<event>" + Event + "))?";

    [GeneratedRegex(@"^(?:(?<number>\d{1,4}|an?|one|two|three|four|five|six|seven|eight|nine|ten|twelve|fifteen|twenty|thirty|sixty) " +
        @"(?<unit>minute|hour|day)s? later|by the end of the (?<end>hour|day|week)),? ", Options)]
    private static partial Regex ElapsedTime();

    [GeneratedRegex(@"^(?:immediately |just )?" + Event + @",? ", Options)]
    private static partial Regex AfterEvent();

    [GeneratedRegex(Subject + @"(?:(?<event>underwent surgery|had (?:surgery|an operation)) and )?" +
        @"(?:(?<change>suddenly|gradually|slowly) )?(?:(?:is|was|felt|feels|became|grew|remained) |(?=could|had |needed |lost |regained ))" +
        Degree + @"(?<state>[\p{L}'’\-]+(?: [\p{L}'’\-]+){0,7}?)" + After + "$", Options, 100)]
    private static partial Regex Description();

    [GeneratedRegex(Subject + @"(?<verb>despised|despises|trusted|trusts|respected|respects|feared|fears|loved|loves|" +
        @"felt contempt for|showed contempt for|had contempt for|had authority over|showed affection for|felt affection for|" +
        @"admired|admires|distrusted|distrusts|resented|resents|suspected|suspects|adored|adores|was fond of|is fond of)" +
        @" (?<target>" + Name + @")$", Options)]
    private static partial Regex Relationship();

    [GeneratedRegex(Subject + @"(?:is|was|felt|feels|became|grew|remained) " +
        @"(?<state>kind|cruel|sadistic|haughty|contemptuous|dismissive|affectionate|afraid|angry|submissive|respectful|loyal|suspicious|jealous|resentful)" +
        @" (?:to|towards?|of|for|with|at) (?<target>" + Name + @")$", Options)]
    private static partial Regex DirectedState();

    [GeneratedRegex(@"^could walk to the [\p{L}\-]+ and back$", Options)]
    private static partial Regex RoundTrip();

    // Match a whole label before treating "of" or "for" as the start of a name.
    private static readonly Regex Measurement = new(@"^(?<actor>" + Name + @")[’']s (?<trait>" +
        string.Join('|', ProfileCharacteristic.Defaults.Where(t => t.Label.Contains(' ')).Select(t => Regex.Escape(t.Label))) +
        @"|[\p{L}\-]+(?: [\p{L}]+)??)" + Toward +
        @" (?:(?<pace>suddenly|gradually|slowly) )?(?<change>was|is|stood at|rose to|fell to|dropped to|returned to|recovered to|reached) (?<rating>\d{1,3}%|low|moderate|high|extreme)" +
        After + "$", Options, TimeSpan.FromMilliseconds(100));

    private readonly record struct Finding(string Trait, int Value, bool Gradual = false, bool Local = false)
    {
        internal bool Temporary => Local || ProfileCharacteristic.IsMomentary(Trait);
    }

    private static void AddPassage(Scene scene, Roles roles, List<ProfilePoint> points, CancellationToken token)
    {
        string? route = scene.ViewpointId == FullBookCompiler.BaselineId ? null : scene.Id;
        AddReports(scene, roles, points, route);
        if (route != null)
            foreach (var note in scene.ViewpointTraits.Take(32))
                foreach (var known in Labels(note))
                    if (points.Count < PointLimit && roles.ForRole(scene.ViewpointId, scene.Chapter) is { } viewpoint)
                        points.Add(new(viewpoint, null, known.Trait, scene.Chapter, 0, known.Value, true,
                            "Viewpoint estimate · " + note, route, scene.Chapter));
        var first = points.Count;

        int minute = 0;
        using var lines = new StringReader(scene.Passage);
        while (lines.ReadLine() is { } paragraph && points.Count < PointLimit)
        {
            token.ThrowIfCancellationRequested();
            if (paragraph.Length is < 6 or > 16_384 || paragraph.TrimStart().StartsWith('>')) continue;
            var narration = SceneEvidenceIndex.Narration(paragraph, 0, paragraph.Length);
            foreach (var sentence in FullBookCompiler.Sentences(narration))
            {
                var quote = sentence.Trim();
                if (quote.Length is < 6 or > 200 || quote.EndsWith('?') || !paragraph.Contains(quote, StringComparison.Ordinal)) continue;
                var text = quote.TrimEnd('.', '!');
                var time = ElapsedTime().Match(text);
                if (time.Success)
                {
                    minute = Offset(time, minute);
                    text = text[time.Length..];
                }
                var after = AfterEvent().Match(text);
                if (after.Success) text = text[after.Length..];
                if ((Read(text) ?? Observation(text)) is not { } reading) continue;
                var name = reading.Match.Groups["actor"].Value;
                if (roles.Resolve(name, scene.Chapter) is not { } actor) continue;
                var target = reading.Match.Groups["target"];
                var to = target.Success ? roles.Resolve(target.Value, scene.Chapter) : null;
                if (target.Success && to == null || actor == to) continue;
                bool acute = after.Success || reading.Match.Groups["event"].Success;
                bool ordered = !time.Success && acute && points.Count > first && points[^1].Minute == minute;
                if (ordered) minute++;
                if (minute >= ProfileTimeline.MinutesPerChapter) continue;
                if (points.Count >= PointLimit) return;
                var finding = reading.Finding;
                var evidence = (reading.Exact ? "Stated value" : "Passage estimate") +
                    (ordered ? " · estimated timing" : "") + " · " + quote;
                points.Add(new(actor, to, finding.Trait, scene.Chapter, minute, finding.Value,
                    acute || !finding.Gradual, evidence, route, finding.Temporary ? scene.Chapter : null)
                {
                    IsObservation = (finding.Local || finding.Gradual) && !acute &&
                        !reading.Match.Groups["change"].Value.Equals("suddenly", StringComparison.OrdinalIgnoreCase)
                });
            }
        }
    }

    private static int Offset(Match time, int minute)
    {
        int end = time.Groups["end"].Value.ToLowerInvariant() switch
        {
            "hour" => 60, "day" => 1440, "week" => ProfileTimeline.MinutesPerChapter, _ => 0
        };
        if (end != 0) return Math.Max(minute, end - 1);
        int units = time.Groups["unit"].Value.ToLowerInvariant() switch { "hour" => 60, "day" => 1440, _ => 1 };
        int count = time.Groups["number"].Value.ToLowerInvariant() switch
        {
            "one" or "a" or "an" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6,
            "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10, "twelve" => 12, "fifteen" => 15,
            "twenty" => 20, "thirty" => 30, "sixty" => 60, var n => int.TryParse(n, out int value) ? value : 0
        };
        return Math.Min(ProfileTimeline.MinutesPerChapter, minute + units * count);
    }

    private static (Match Match, Finding Finding, bool Exact)? Read(string text)
    {
        if (text.AsSpan().IndexOfAny('’', '\'') >= 0 && Measurement.Match(text) is { Success: true } mark)
        {
            var rating = mark.Groups["rating"].Value;
            if (MeasurementKey(mark.Groups["trait"].Value, mark.Groups["target"].Success) is not { } key) return null;
            // Ordinary measurements are samples of a continuous quantity. A
            // sudden change, acute event or explicit drop breaks that segment.
            var pace = mark.Groups["pace"].Value.ToLowerInvariant();
            bool gradual = pace is "gradually" or "slowly" || pace != "suddenly" &&
                !mark.Groups["change"].Value.Equals("dropped to", StringComparison.OrdinalIgnoreCase);
            return Rating(char.ToUpperInvariant(rating[0]) + rating[1..].ToLowerInvariant()) is { } score
                ? (mark, new(key, score, gradual), rating.EndsWith('%')) : null;
        }
        if (Relationship().Match(text) is { Success: true } relation)
        {
            var key = relation.Groups["verb"].Value.ToLowerInvariant() switch
            {
                "trusts" or "trusted" => "trust", "respected" or "respects" or "admired" or "admires" => "respect",
                "distrusts" or "distrusted" or "suspects" or "suspected" => "suspicion",
                "resents" or "resented" => "resentment", "feared" or "fears" => "fear",
                "loved" or "loves" or "felt affection for" or "showed affection for" or "adored" or "adores" or
                    "was fond of" or "is fond of" => "affection",
                "had authority over" => "authority", _ => "contempt"
            };
            return (relation, new(key, 75), false);
        }
        var directed = DirectedState().Match(text);
        if (directed.Success && State(directed.Groups["state"].Value.ToLowerInvariant()) is { } attitude)
            return (directed, attitude, false);
        if (NamedAttitude.Match(text) is { Success: true } named)
            return (named, new(Attitudes[named.Groups["phrase"].Value], 75, Local: true), false);
        var description = Description().Match(text);
        if (!description.Success || Affect(description) is not { } found) return null;
        var change = description.Groups["change"].Value.ToLowerInvariant();
        return (description, found with { Gradual = change is "gradually" or "slowly" || found.Gradual && change != "suddenly" }, false);
    }

    private static Finding? State(string statement)
    {
        var key = statement switch
        {
            "beautiful" or "handsome" or "pretty" => "beauty", "strong" or "physically strong" => "strength",
            "wise" => "wisdom", "charismatic" or "charming" => "charisma", "kind" => "kindness", "cruel" => "cruelty",
            "sadistic" => "sadism", "haughty" => "haughtiness", "dismissive" => "dismissiveness",
            "contemptuous" => "contempt", "respectful" => "respect", "affectionate" => "affection",
            "feminine" => "femininity", "seductive" => "seductiveness", "angry" or "indignant" or "exasperated" => "anger",
            "quick-tempered" or "short-tempered" => "quickTemper", "promiscuous" => "promiscuity",
            "authoritative" => "authority", "careless" => "carelessness", "submissive" => "submissiveness",
            "coercive" => "coerciveness",
            "confident" or "self-assured" or "self-possessed" => "confidence", "intelligent" or "clever" => "intelligence",
            "patient" => "patience", "honest" or "truthful" => "honesty",
            "jealous" => "jealousy", "resentful" => "resentment", "suspicious" => "suspicion", "loyal" => "loyalty",
            "afraid" or "frightened" or "scared" or "alarmed" => "fear",
            "happy" or "delighted" or "joyful" or "cheerful" or "elated" => "happiness", "amused" => "amusement",
            "alert" or "watchful" or "attentive" or "observant" => "attention",
            "anxious" or "worried" or "apprehensive" or "uneasy" or "nervous" => "anxiety",
            "ashamed" => "shame", "grieving" or "grief-stricken" => "grief", "embarrassed" => "embarrassment",
            "excited" or "exhilarated" or "exuberant" => "excitement", "relieved" => "relief",
            "energetic" => "energy", "had great stamina" or "had great endurance" => "endurance",
            _ => Disposition(statement)
        };
        if (key != null) return new(key, 75);
        return statement switch
        {
            "weak" or "physically weak" or "lost most of her strength" or "lost most of his strength" or
                "lost most of their strength" => new("strength", 25),
            "regained her strength" or "regained his strength" or "regained their strength" => new("strength", 75, true),
            "had little stamina" or "had little endurance" => new("endurance", 25),
            "exhausted" or "drained" => new("energy", 25), "tired" or "weary" or "fatigued" => new("energy", 50),
            "impatient" => new("patience", 25), "irritated" or "annoyed" => new("anger", 50),
            "unhappy" or "miserable" => new("happiness", 25), "dishonest" => new("honesty", 25),
            "timid" or "self-conscious" or "insecure" => new("confidence", 25), "fearless" => new("fear", 25),
            "distracted" or "inattentive" => new("attention", 25), "methodical" => new("organisation", 75, Local: true),
            "terrified" or "horrified" => new("fear", 100), "furious" or "enraged" => new("anger", 100),
            "in pain" => new("pain", 50), "in severe pain" or "in great pain" => new("pain", 75),
            "in agony" => new("pain", 100), "pain-free" or "free of pain" => new("pain", 0),
            "unable to walk" or "could not walk" or "couldn't walk" or "couldn’t walk" => new("mobility", 0),
            "could barely walk" or "could barely stand" or "needed help walking" or
                "could not walk unaided" => new("mobility", 25),
            "could walk a short distance" or "could walk short distances" => new("mobility", 50),
            _ when RoundTrip().IsMatch(statement) => new("mobility", 50, true),
            "could walk again" or "could walk unaided" or "could walk unaided again" or
                "could walk without help" or "walking unaided again" => new("mobility", 75, true),
            "regained full mobility" or "could walk normally again" => new("mobility", 100, true),
            _ => null
        };
    }
}
