using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class ParticipantAnalysis
{
    private readonly Dictionary<string, (int Chapter, string Text)> paragraphs;
    private readonly Dictionary<string, string> patterns;

    private ParticipantAnalysis(ImportedBook source, IEnumerable<CastProfile> cast)
    {
        paragraphs = source.Chapters.SelectMany(c => c.Paragraphs.Select(p => (p.Id, c.Number, p.Text)))
            .ToDictionary(p => p.Id, p => (p.Number, p.Text), StringComparer.Ordinal);
        var names = cast.SelectMany(p => p.Aliases.Append(p.Name).Where(n => n.Length is >= 2 and <= 100)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(n => (Name: n, p.Id)));
        // A shared surname or a shared form of address cannot prove who was watching.
        patterns = names.GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
            .Select(g => g.First()).GroupBy(n => n.Id).ToDictionary(g => g.Key, g =>
                @"\b(?:" + string.Join("|", g.OrderByDescending(n => n.Name.Length).Select(n => Regex.Escape(n.Name))) + @")\b");
    }

    internal static bool IsAudible(string label) => PublicAction(label) is "asked a question" or "called out" or "knocked";

    internal static string? PublicAction(string label)
    {
        if (PrivateAction().IsMatch(label)) return null;
        var first = label.Split(' ', 2)[0].ToLowerInvariant();
        return first switch
        {
            "ask" => "asked a question",
            "shout" => "called out",
            "call" when label.StartsWith("call out", StringComparison.OrdinalIgnoreCase) => "called out",
            "wave" => "waved",
            "nod" => "nodded",
            "knock" => "knocked",
            _ => null
        };
    }

    internal static StudioDraft Enrich(StudioDraft draft, ImportedBook source)
    {
        var cast = draft.Cast.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var analysis = new ParticipantAnalysis(source, draft.Cast);
        var scenes = new List<AdaptedScene>(draft.Scenes.Count);
        foreach (var scene in draft.Scenes)
        {
            var participants = scene.Participants.ToList();
            if (scene.Viewpoint != FullBookCompiler.BaselineId)
                foreach (var id in scene.Present.Where(id => id != scene.Viewpoint))
                {
                    var index = participants.FindIndex(p => p.PersonId == id);
                    if (index >= 0 && (participants[index].ImportedRole == null || participants[index].Agency != null)) continue;
                    if (analysis.FromSource(scene, cast[scene.Viewpoint], cast[id]) is not { } grounded) continue;
                    if (index < 0) participants.Add(grounded);
                    // A newly recognized speaker can also have a pre-existing, independently
                    // grounded offer, refusal or interest in an item. Keep the two capabilities.
                    else if (grounded.Agency != null) participants[index] = participants[index] with { Agency = grounded.Agency };
                }
            scenes.Add(participants.SequenceEqual(scene.Participants) ? scene : scene with { Participants = participants });
        }
        return draft with { Scenes = scenes };
    }

    internal static ScenePerson Compile(AdaptedScene scene, CastProfile viewpoint, CastProfile person,
        CommunicationProfile? communication)
    {
        var response = scene.Participants.SingleOrDefault(p => p.PersonId == person.Id);
        return new ScenePerson { Id = person.Id, SubjectName = viewpoint.Name,
            ObservesActions = response?.ObservesActions == true, HearsSpeech = response?.HearsSpeech == true,
            CanConverse = response?.CanConverse == true || response?.HearsSpeech == true && communication?.Signal != null,
            SpeechCue = response?.SpeechCue, Agency = response?.Agency };
    }

    // Older drafts can establish attention or a deliberate response through a directly
    // attributed action. A mention, a quotation about someone or their later dossier
    // supplies no sightline here. An editor can add separately evidenced responses.
    private SceneParticipant? FromSource(AdaptedScene scene, CastProfile viewpoint, CastProfile person)
    {
        if (!patterns.TryGetValue(person.Id, out var actor) || !patterns.TryGetValue(viewpoint.Id, out var viewpointName) ||
            scene.Evidence.FirstOrDefault() is not { } focus || !paragraphs.TryGetValue(focus.ParagraphId, out var paragraph) ||
            paragraph.Chapter != scene.Chapter || string.IsNullOrEmpty(focus.Quote)) return null;
        var at = paragraph.Text.IndexOf(focus.Quote, StringComparison.Ordinal);
        if (at < 0) return null;
        var end = at + focus.Quote.Length;
        var start = Math.Max(0, Math.Max(end - 1000, at - 380));
        if (paragraph.Text.IndexOf(focus.Quote, end, StringComparison.Ordinal) >= 0) start = Math.Max(at, end - 1000);
        var window = paragraph.Text[start..end];
        var narrative = SceneEvidenceIndex.Narration(paragraph.Text, start, end);
        if (ParticipationImport.Nonlocal(narrative)) return null;
        var looking = Matches(narrative, actor + @"\s+(?:(?:stood|sat)\s+)?(?:watched|watches|observed|observes|looked at|looks at|looking at|kept (?:his|her|their) eyes on)\s+(?:the\s+)?" + viewpointName + @"(?!['’])")
            || Matches(narrative, viewpointName + @"\s+[^.!?;,“”""]{0,55},\s+and\s+" + actor + @"\s+(?:stood\s+)?(?:looking|looked)\s+after\s+(?:him|her|them)\b");
        const string speechTo = @"\s+(?:asked|told|spoke to|addressed|answered|replied to|said to)\s+(?:the\s+)?";
        var conversing = Matches(narrative, actor + speechTo + viewpointName);
        var addressed = Matches(narrative, viewpointName + speechTo + actor) || Matches(window, @"[""“](?:\s*(?:Help|Oh|Dear|Listen|Come|Hello|Look|Please)[,!]?\s+)?"+actor+@"\s*[,!?]")
            || Matches(narrative, viewpointName + @"\s+called to\s+(?:the\s+)?" + actor);
        if (addressed && Matches(narrative, actor + @"\s+(?:" + CastEvidence.ResponseVerb + @")\s+in\s+(?:reply|response)\b"))
            conversing = true;
        const string gestureTo = @"\s+(?:signalled|signaled|gestured|waved|signed|nodded)\s+(?:to|at)\s+(?:the\s+)?";
        var signaling = Matches(narrative, actor + gestureTo + viewpointName);
        looking |= signaling;
        if (Matches(narrative, actor + @"\s+(?:could not hear|did not hear)\b")) addressed = conversing = false;
        if (Matches(narrative, actor + @"\s+(?:fell asleep|was asleep|left the room|went away)\b"))
            looking = addressed = conversing = false;
        if (Matches(narrative, actor + @"\s+(?:closed (?:his|her|their) eyes|turned away|looked away)\b")) looking = false;
        var offered = Matches(narrative, actor + @"\s+(?:accepted|accepts|took|takes)\s+(?:the|his|her|their)\s+offer\b");
        var refused = Matches(narrative, actor + @"\s+(?:refused|refuses|declined|declines)\s+(?:the|his|her|their)\s+offer\b");
        var lent = Matches(narrative, actor + @"\s+(?:lent|lends)\s+");
        var wanted = Regex.Match(narrative, actor + @"(?:[’']s mouth watered for| (?:asked for|wanted|reached for))\s+(?:the|a|an)\s+(?<item>[\p{L}-]+)(?=\s*[,.;!?]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150));
        var agency = offered || refused || lent || wanted.Success ? new CharacterAgency(refused ? "decline" : "accept", lent ? "lend" : "decline",
            SoughtItems: wanted.Success ? [wanted.Groups["item"].Value] : null) : null;
        if (!looking && !addressed && !conversing && agency is null) return null;
        return new(person.Id, looking, agency, [new(focus.ParagraphId, window)]) { HearsSpeech = addressed, CanConverse = conversing || signaling && looking };
    }

    private static bool Matches(string text, string pattern) => Regex.IsMatch(text, pattern,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150));
    [GeneratedRegex(@"\b(?:myself|yourself|herself|himself|oneself|silently|secretly|privately|quietly|whisper|under (?:my|your|his|her) breath|in private)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrivateAction();
}
