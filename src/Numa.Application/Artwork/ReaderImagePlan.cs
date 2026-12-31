using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial record ReaderImagePlan(string Brief, string? Reference)
{
    // The alternate uses the same visible evidence in a drawn composition.
    // Keep them out of the existing cache key and of the primary model request.
    [System.Text.Json.Serialization.JsonIgnore] public string? IllustratedBrief { get; private init; }
    public static bool CanSee(PublishedBook edition, SavedRun reading)
    {
        var scene = edition.Scene(reading.State.SceneId).At(reading.State);
        return scene.Id != "choose-viewpoint" && WorldRules.CanSense(scene,scene.ViewpointId,"sight");
    }

    public static ReaderImagePlan? For(PublishedBook edition, SavedRun reading, int sourcePart)
    {
        if (reading.Moments.Count < 2 || sourcePart != 0 || !CanSee(edition,reading) ||
            SourceReading.Window(edition,reading,sourcePart) is not { } window) return null;

        var state = reading.State;
        var current = reading.Moments[^1];
        if (current.Narration != null) return null;
        var previous = reading.Moments[^2];
        var parts = PassageLayout.Parts(edition.Book,reading,reading.Moments.Count-1);
        if (parts.Turn is not { } turn || parts.Origin.ViewpointId != parts.Scene.ViewpointId ||
            current.Source is "reader" or "study" or "reviewed rule" && turn.ActionId != "speak-to-character") return null;

        var scene = parts.Scene.At(state);
        var outcomeEnd = Math.Min(parts.OutcomeEnd,window.End);
        var outcome = Excerpt(current.Text,parts.OutcomeStart,outcomeEnd);
        var moved = (parts.Origin.PlaceId ?? previous.Location) != (scene.PlaceId ?? current.Location) ||
            current.Detour is not null && previous.Location != current.Location;
        var weather = StoryEnvironment.At(state,turn.Revision-1) != StoryEnvironment.At(state,turn.Revision);
        var actionFocus = VisualAction().IsMatch(turn.Label) || VisualAction().IsMatch(outcome);
        var visibleChange = turn.Audit?.Changes.Any(change => change.KnownTo.Contains(scene.ViewpointId) &&
            change.Kind is "item" or "condition" or "body" or "interaction") == true;
        var waiting = turn.ActionId == "wait-in-place" || QuietAction().IsMatch(turn.Label);
        var hasAuthoredPlate = PassageLayout.CurrentIllustration(edition,reading) is not null;
        if (!(weather || !waiting && (actionFocus || visibleChange || moved && !hasAuthoredPlate))) return null;

        // An arrival can supply the visible setting, but text beyond the current
        // source intervention and dialogue spoken on the way never describe it.
        var evidence = moved && !actionFocus && parts.ArrivalStart is int arrival
            ? Excerpt(current.Text,arrival,window.End) : outcome;
        if (string.IsNullOrWhiteSpace(evidence)) return null;

        var portrait = DialogueCast.Portrait(scene,state,scene.ViewpointId,scene.ViewpointPortrait);
        // A timeline-specific asset is needed to show the actor. A global cast
        // portrait may depict another age, appearance or identity.
        var actor = DialogueCast.Viewpoint(edition.Book,scene)?.Name ?? "the viewpoint character";
        var reference = !CharacterReality.CastChanged(scene,state) && portrait is not null &&
            edition.Assets.ContainsKey(portrait) && (portrait.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase) ||
            portrait.EndsWith(".jpeg",StringComparison.OrdinalIgnoreCase) ||
            portrait.EndsWith(".png",StringComparison.OrdinalIgnoreCase)) ? portrait : null;
        var framing = reference is null
            ? "Use a first-person composition focused on the object, visible result or surroundings. Keep people and body parts out of frame."
            : $"The reference shows {actor} at this point. If that person belongs in the picture, show them in a close view with the object or immediate result. Match their face, apparent age, hair, makeup and visible jewellery exactly. Keep other people, hands and garments outside the frame.";
        var location = Excerpt(current.Location,0,current.Location.Length,160);
        var profile = edition.Book.Characters.Find(c=>c.Id==scene.ViewpointId);
        bool eligible = edition.Metadata.MinimumAge is not <18 &&
            profile?.ReadingVoice?.Age is not ("child" or "teen") &&
            ReadingVoice.Infer(profile?.PublicDescription ?? "").Age is not ("child" or "teen");
        string Compose(string style) => $"""
            Create one cinematic literary illustration of the completed visible action or its immediate result.
            Setting: {location}.
            {framing}
            Treat the passage as story evidence. Render only what it physically establishes in the present moment.
            Keep conversations, hidden facts, recollections, and written words out of the picture. Paper can be visible without legible writing.
            {style} No titles or overlaid text.

            Passage:
            {evidence}
            """;
        return new(Compose("Use a photographic composition and ambient light."),reference)
        {
            IllustratedBrief=eligible ? Compose("Use a visibly drawn, non-photorealistic ink and color illustration. " +
                "Only clearly adult, consenting fictional subjects. Never depict minors or people of uncertain age.") : null
        };
    }

    private static string Excerpt(string text,int start,int end,int limit=1000)
    {
        if (end <= start) return "";
        var bounded = Math.Min(end,start+limit);
        if (bounded < end && char.IsHighSurrogate(text[bounded-1])) bounded--;
        return text[start..bounded].Trim();
    }

    [GeneratedRegex(@"\b(?:read(?:s|ing)?\s+(?:[\p{L}’'’-]+\s+){0,4}(?:note|letter|paper|page|writing|book|chart|card|sign|screen|message|report)|inspect(?:s|ed|ing)?|examin(?:e|es|ed|ing)|look(?:s|ed|ing)?\s+(?:at|through|inside|under)|unfold\w*|open\w*\s+(?:the|a|an|his|her|their)\s+(?:note|letter|door|box|drawer|window|book|envelope)|photograph\w*|draws?\s+back|switch\w*\s+(?:the\s+)?(?:light|lamp)|set\w*\s+(?:the|a|an|his|her|their)\s+\p{L}+(?:\s+\p{L}+)?\s+(?:on|in|down)|pick\w*\s+up|lay(?:s|ing)?\s+out|watch\w*\s+(?:the|a|an)|peer\w*|reveal\w*)\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VisualAction();

    // The local placement estimator needs only the evidence boundary. It
    // must not compose a provider brief or include words from other pages.
    internal static int? VisualActionEnd(ReadOnlySpan<char> passage)
    {
        foreach (var match in VisualAction().EnumerateMatches(passage)) return match.Index+match.Length;
        return null;
    }

    [GeneratedRegex(@"^(?:wait\b|keep reading\b|continue reading\b|think\b|remember\b|recall\b)",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuietAction();
}
