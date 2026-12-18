using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class StoryEnvironment
{
    // One small consequence of the condition, selected for this encounter.
    // Avoid repeating a weather report between every two lines of dialogue.
    public static string? Consequence(BookEdition book,Scene origin,Scene scene,Reading state)
    {
        if (state.Environment is not { } condition || scene.Ending || scene.ViewpointId == "source-narrator" ||
            state.Revision <= condition.Revision) return null;
        var turn = state.Turns[^1];
        if (turn.ActionId == ConsequenceActions.MonitorId(condition)) return null;
        var step = state.Revision - condition.Revision;
        if (origin.Id == scene.Id && step > 1 && (turn.ActionId == "speak-to-character" || step % 3 != 0)) return null;
        var indoor = Sheltered(scene.Location);
        var past = Past(book,scene);
        // These generic additions assume sight and hearing. A restricted
        // viewpoint gets only the edition's eligible sense-specific cues.
        if (!WorldRules.CanSense(scene,scene.ViewpointId,"sight") ||
            !WorldRules.CanSense(scene,scene.ViewpointId,"hearing")) return null;
        if (French(book)) return condition.Kind switch
        {
            "storm" or "rain" => indoor ? "Dehors, la pluie assourdit les autres bruits." : "La pluie brouille les contours au loin.",
            "fog" => "Le brouillard réduit la visibilité.",
            "snow" => "La neige étouffe les bruits du dehors.",
            "wind" => "Le vent couvre les bruits les plus faibles.",
            _ => condition.Summary
        };
        if (condition.Ambient == "rain")
        {
            if (!indoor && Sheltered(origin.Location))
                return past ? "Out in the open, the rain was louder." : "Out in the open, the rain is louder.";
            if (!indoor && Walking().IsMatch(turn.Passage))
                return past ? "The rain softened the sound of each step." : "The rain softens the sound of each step.";
            if (indoor && DoorClosed().IsMatch(turn.Passage))
                return past ? "With the door shut, the rain was a faint tapping outside."
                    : "With the door shut, the rain is a faint tapping outside.";
        }
        var variant = origin.Id == scene.Id ? step / 3 % 3 : (step - 1) % 3;
        return (condition.Kind, indoor, variant) switch
        {
            ("storm", _, _) when condition.Ambient != "rain" => past
                ? "The low rumble took a long time to die away." : "The low rumble takes a long time to die away.",
            ("storm" or "rain", true, 0) => past
                ? "The steady patter of rain muffled the sounds outside." : "The steady patter of rain muffles the sounds outside.",
            ("storm" or "rain", true, 1) => past
                ? "There was a brief lull in the rain outside, then the patter thickened again."
                : "There is a brief lull in the rain outside, then the patter thickens again.",
            ("storm" or "rain", true, _) => past
                ? "The rain was still audible from inside." : "The rain is still audible from inside.",
            ("storm" or "rain", false, 0) => past
                ? "Rain blurred the outlines of everything in the distance." : "Rain blurs the outlines of everything in the distance.",
            ("storm" or "rain", false, 1) => past
                ? "Water was beginning to collect in shallow pools." : "Water is beginning to collect in shallow pools.",
            ("storm" or "rain", false, _) => past
                ? "The rain made it hard to pick out a sound more than a few steps away."
                : "The rain makes it hard to pick out a sound more than a few steps away.",
            ("fog", _, _) => past ? "Only the nearest shapes stood out in the fog." : "Only the nearest shapes stand out in the fog.",
            ("snow", _, _) => past ? "The new snow softened the sounds outside." : "The new snow softens the sounds outside.",
            ("wind", _, _) => past ? "The wind carried the quieter sounds away." : "The wind carries the quieter sounds away.",
            ("dark", _, _) => past ? "It took longer to make out even the nearest shapes in the dark."
                : "It takes longer to make out even the nearest shapes in the dark.",
            ("quiet", _, _) => past ? "In the stillness even a small sound carried." : "In the stillness even a small sound carries.",
            _ => condition.Summary
        };
    }

    // Only adapt short, literal physical descriptions in the playable text.
    // Quoted material, the complete source route and all source anchors stay intact.
    public static ResolvedOpening Adapt(Scene scene,ResolvedOpening opening,EnvironmentCondition? condition)
    {
        if (condition == null || scene.ViewpointId == "source-narrator" || scene.Interventions.Count != 0 ||
            scene.SourceEntryOffset != null || opening.Passage.Length > 24000) return opening;
        var source = opening.Passage;
        var edits = new List<(int Start,int Length,string Value)>();
        Range[]? quotes = null;
        foreach (Match match in WeatherClaim().Matches(source))
        {
            var value = Replacement(match,condition);
            if (value is null) continue;
            var start = Math.Max(0,match.Index-160);
            if (NotCurrent().IsMatch(source.AsSpan(start,match.Index-start))) continue;
            quotes ??= SpeechAttribution.QuotationRanges(source).ToArray();
            if (quotes.Any(q=>q.Start.Value<match.Index+match.Length && q.End.Value>match.Index) ||
                opening.Speech.Any(s=>s.Start<match.Index+match.Length && s.Start+s.Length>match.Index)) continue;
            if (char.IsUpper(match.Value[0])) value=char.ToUpperInvariant(value[0])+value[1..];
            edits.Add((match.Index,match.Length,value));
        }
        if (edits.Count == 0) return opening;
        var text = new StringBuilder(source);
        foreach (var e in edits.AsEnumerable().Reverse()) text.Remove(e.Start,e.Length).Insert(e.Start,e.Value);
        var adapted = opening with
        {
            Passage=text.ToString(),
            EnvironmentOffsets=edits.Select(e => (e.Start+e.Length,e.Value.Length-e.Length)).ToArray()
        };
        return adapted with { Speech=opening.Speech.Select(line => line with
        {
            Start = adapted.EnvironmentPosition(line.Start)
        }).ToArray() };
    }

    private static string? Replacement(Match match,EnvironmentCondition condition)
    {
        var wet = condition.Ambient == "rain";
        var obscured = wet || condition.Kind is "snow" or "dark" or "fog";
        if (match.Groups["birds"].Success && (obscured || condition.Kind is "storm" or "quiet"))
            return "the birds " + (match.Groups["past"].Success ? "fell" : "fall") + " silent";
        if (match.Groups["sky"].Success && obscured)
            return condition.Kind == "dark" ? "dark sky" : "clouded sky";
        if (match.Groups["sun"].Success && obscured)
            return condition.Kind == "dark" ? "faint light" : "grey light";
        if (match.Groups["dry"].Success && wet) return "wet " + match.Groups["surface"].Value;
        if (match.Groups["clear"].Success && obscured)
            return "the sky " + match.Groups["tense"].Value + (condition.Kind == "dark" ? " dark" : " overcast");
        return null;
    }

    [GeneratedRegex(@"\b(?:(?<birds>(?:the )?birds (?:(?<past>chirped|sang|twittered|were chirping)|chirp|sing|twitter|are chirping)(?: happily| cheerfully)?)|(?<sky>(?:clear blue|clear|blue|cloudless) sky)|(?<clear>the sky (?<tense>was|is) (?:clear(?: and blue)?|cloudless))|(?<sun>(?:bright |warm )?sunlight)|(?<dry>dry (?<surface>pavement|road|path|ground|grass|steps|sidewalk|street)))\b",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WeatherClaim();
    [GeneratedRegex(@"\b(?:remember\w*|imagined|dreamt|yesterday|once|earlier|last night|used to|if|unless|never|not|painting|picture|photograph|story of)\b[^.!?\n]*\z",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NotCurrent();
    [GeneratedRegex(@"\b(?:walks?|walked|stepped|footsteps|strides?|trots?|trotted)\b",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Walking();
    [GeneratedRegex(@"\b(?:(?:closed|closes|shut|shuts) the door|door (?:closed|shut|closes|shuts))\b",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DoorClosed();
}
