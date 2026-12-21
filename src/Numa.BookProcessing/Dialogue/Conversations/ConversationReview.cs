using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ConversationContext(int Chapter, StudioEvidence Evidence, string Disposition,
    string? Objective, string? Intention, string? Boundary, string? Commitment);
internal sealed record ConversationSpeaker(string Id, string Name, StudioEvidence Evidence, ConversationContext? Context);
internal sealed record SourceExchange(string Opening, string Reply, string Excerpt);
internal sealed record ConversationSite(string SceneId, AdaptedScene Scene, StudioEvidence Anchor,
    ConversationSpeaker First, ConversationSpeaker Second, SourceExchange? Lines, bool AlreadyVisible, string SourceHash)
{
    internal string Id => PairId(Scene, First.Id, Second.Id);
    internal static string PairId(AdaptedScene scene, string a, string b) =>
        "talk-" + ManuscriptCast.Hash(new { scene.Viewpoint, scene.Order,
            Speakers = new[] { a, b }.Order(StringComparer.Ordinal) })[..24];
    internal string Fingerprint => ManuscriptCast.Hash(new { SourceHash, Scene.Viewpoint, Scene.Order, Scene.Chapter,
        Scene.Title, Scene.Location, Scene.Passage, Scene.Present, Anchor, First, Second, Lines, AlreadyVisible });
    internal int ProfileCount => (First.Context == null ? 0 : 1) + (Second.Context == null ? 0 : 1);
    internal IReadOnlyList<string> Hints => ConversationReview.Hints(Lines?.Opening, Lines?.Reply);
}

internal sealed record SpeakerSuggestion(string Actor, StudioEvidence Evidence);
internal sealed record ConversationGap(AdaptedScene Scene, string Reason, IReadOnlyList<string>? Unconfirmed = null,
    IReadOnlyList<StudioEvidence>? Context = null, SpeakerSuggestion? Suggestion = null)
{
    internal string Id => ManuscriptCast.Hash(new { Scene.Viewpoint, Scene.Order, Scene.Chapter, Context, Unconfirmed, Suggestion });
}
internal sealed record ConversationScan(IReadOnlyList<ConversationSite> Sites, IReadOnlyList<ConversationGap> Gaps);

internal sealed partial class ConversationReview
{
    private readonly SceneEvidenceIndex evidenceIndex;
    private readonly string sourceHash;

    internal ConversationReview(ImportedBook source)
    {
        sourceHash = source.Sha256;
        evidenceIndex = new(source);
    }

    internal ConversationScan Scan(StudioDraft draft, bool includeGaps = true)
    {
        var cast = draft.Cast.ToDictionary(c => c.Id, StringComparer.Ordinal);
        // Include absent names in disambiguation. Two people may share a surname or alias.
        var dialogueCast = new DialogueIdentityIndex(draft);
        var sites = new List<ConversationSite>();
        var gaps = new List<ConversationGap>();
        foreach (var route in draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId).GroupBy(s => s.Viewpoint))
        foreach (var (index, scene) in route.OrderBy(s => s.Order).Index())
        {
            var present = scene.Present.Where(id => id != scene.Viewpoint && cast.ContainsKey(id)).ToHashSet();
            if (present.Count < 2) continue;
            var names = dialogueCast.At(scene.Chapter);
            var anchor = scene.Evidence.FirstOrDefault();
            if (anchor == null || !evidenceIndex.Locate(anchor, scene.Chapter, out var focus, out var end) ||
                anchor.Quote.Length is < 3 or > 500 || !scene.Passage.Contains(anchor.Quote, StringComparison.Ordinal))
            {
                if (includeGaps) gaps.Add(new(scene, "The scene needs an exact opening citation shared by the passage and its source."));
                continue;
            }
            var speakers = new List<ConversationSpeaker>();
            foreach (var p in scene.Participants.Where(p => p.CanConverse && present.Contains(p.PersonId)))
            {
                var evidence = p.Evidence.FirstOrDefault(e => evidenceIndex.Locate(e, scene.Chapter, out var at, out var until) &&
                    (at.Index < focus.Index || at.Index == focus.Index && until <= end));
                if (evidence != null) speakers.Add(new(p.PersonId, cast[p.PersonId].Name, evidence,
                    Context(cast[p.PersonId], focus, end)));
            }
            if (speakers.Count < 2)
            {
                if (!includeGaps) continue;
                var missing = present.Except(speakers.Select(s => s.Id)).ToArray();
                var context = evidenceIndex.Context(focus, end);
                gaps.Add(new(scene, "Fewer than two other characters have a cited speaking role by this point.",
                    missing, context, Suggest(context, missing, names)));
                continue;
            }
            var window = Window(scene, speakers);
            var exchanges = Exchanges(window, names).ToArray();
            var sceneId = EditionCompiler.RouteSceneId(scene.Viewpoint, index);
            var visible = StudioSource.Key(scene.Passage);
            for (var i = 0; i < speakers.Count; i++)
            for (var j = i + 1; j < speakers.Count; j++)
            {
                var (a, b) = (speakers[i], speakers[j]);
                var repeated = false;
                SourceExchange? found = null;
                foreach (var (from, to, lines) in exchanges)
                {
                    if (!(from == a.Id && to == b.Id || from == b.Id && to == a.Id)) continue;
                    if (Repeated(visible, lines.Opening) || Repeated(visible, lines.Reply))
                    {
                        repeated = true;
                        continue;
                    }
                    if (from != a.Id) (a, b) = (b, a);
                    found = lines;
                    break;
                }
                sites.Add(new(sceneId, scene, anchor, a, b, found, repeated && found == null, sourceHash));
            }
        }
        return new(sites.OrderByDescending(s => s.Lines != null).ThenBy(s => s.AlreadyVisible)
            .ThenByDescending(s => s.ProfileCount).ThenBy(s => s.Scene.Chapter)
            .ThenBy(s => s.SceneId, StringComparer.Ordinal).ThenBy(s => s.First.Id, StringComparer.Ordinal)
            .ThenBy(s => s.Second.Id, StringComparer.Ordinal).ToArray(),
            gaps.OrderByDescending(g => g.Suggestion != null).ThenBy(g => g.Scene.Chapter).ToArray());
    }

    // Surface the nearest explicit attribution for a missing role. Only an editor can establish
    // that the line is spoken here, rather than quoted, remembered or read aloud by somebody else.
    private static SpeakerSuggestion? Suggest(IReadOnlyList<StudioEvidence> context, string[] missing, SpeechAttribution.SpeakerIndex names)
    {
        foreach (var excerpt in context.AsEnumerable().Reverse())
        {
            var text = excerpt.Quote;
            foreach (var line in names.Attributed(text).Reverse())
            {
                if (!missing.Contains(line.CharacterId) || line.Length > 300) continue;
                var start = Math.Max(0, line.Start - 90);
                var end = Math.Min(text.Length, line.Start + line.Length + 90);
                if (char.IsLowSurrogate(text[start])) start++;
                if (char.IsHighSurrogate(text[end - 1])) end--;
                var quote = text[start..end].Trim();
                if (context.Count(p => p.Quote.Contains(quote, StringComparison.Ordinal)) != 1 ||
                    !names.Attributed(quote).Any(s => s.CharacterId == line.CharacterId)) continue;
                return new(line.CharacterId, new(excerpt.ParagraphId, quote));
            }
        }
        return null;
    }

    // Two incompatible readings attached to the same words need a decision from the editor.
    // Never use the full-book motivation as a substitute for an established phase.
    private ConversationContext? Context(CastProfile person, SourcePosition focus, int end)
    {
        var latest = (Chapter: -1, Index: -1, End: -1);
        ConversationContext? context = null;
        foreach (var phase in person.Phases)
        {
            if (phase.Chapter > focus.Chapter || !evidenceIndex.Locate(phase.Evidence, phase.Chapter, out var at, out var until) ||
                at.Chapter == focus.Chapter && (at.Index > focus.Index || at.Index == focus.Index && until > end)) continue;
            var position = (at.Chapter, at.Index, until);
            if (position.CompareTo(latest) < 0) continue;
            var outlook = phase.Outlook;
            var next = new ConversationContext(phase.Chapter, phase.Evidence, phase.Disposition,
                outlook?.Objective, outlook?.Intention, outlook?.Boundary, outlook?.Commitment);
            context = position == latest && context != next ? null : next;
            latest = position;
        }
        return context;
    }

    // Hints only. The editor decides how, if at all, a line affects the relationship.
    internal static IReadOnlyList<string> Hints(string? opening, string? reply)
    {
        var lines = new[] { opening, reply }.OfType<string>().Select(StudioSource.Key).ToArray();
        bool Starts(params string[] cues) => lines.Any(line => cues.Any(cue =>
            line == cue || line.StartsWith(cue + " ", StringComparison.Ordinal)));
        var hints = new List<string>();
        if (opening?.TrimEnd().EndsWith('?') == true) hints.Add("Question and reply");
        if (Starts("i promise", "we promise", "i swear", "you have my word", "i give you my word"))
            hints.Add("Possible promise");
        if (Starts("i refuse", "i won t", "we won t", "i will not", "we will not", "i disagree",
            "that s false", "that is false", "that s not true", "you re wrong", "you are wrong"))
            hints.Add("Possible refusal or disagreement");
        return hints;
    }

    // Never read beyond the focal citation. Cross a paragraph break only with a contiguous local citation.
    private string Window(AdaptedScene scene, List<ConversationSpeaker> speakers)
    {
        var cited = scene.Evidence.Concat(speakers.Select(s => s.Evidence))
            .Concat(scene.Participants.Where(p => p.ImportedRole?.FromExchange == true).SelectMany(p => p.Evidence))
            .Select(e => e.ParagraphId).ToHashSet(StringComparer.Ordinal);
        return string.Join("\n", evidenceIndex.Through(scene, DialogueAttribution.Lookback).Reverse().TakeWhile(p => cited.Contains(p.ParagraphId))
            .Reverse().Select(p => p.Text));
    }

    private static IEnumerable<(string From, string To, SourceExchange Lines)> Exchanges(string text, SpeechAttribution.SpeakerIndex names)
    {
        if (text.Contains(':'))
        {
            // Screenplays often put each turn in its own paragraph. Require explicit labels
            // on adjacent lines and never bridge an unassigned line or a stage direction.
            (string Id, string Words)? previous = null;
            foreach (var row in text.Split('\n'))
            {
                var heading = row.IndexOf(':');
                if (heading <= 0 || names.Identify(row[..heading].Trim()) is not { } speaker ||
                    names.Attributed(row) is not [var speech] || speech.CharacterId != speaker ||
                    speech.Start <= heading || speech.Length > 300)
                {
                    previous = null;
                    continue;
                }
                var words = row.Substring(speech.Start, speech.Length).Trim();
                if (SpeechAttribution.IsQuotedLine(words)) words = words[1..^1].Trim();
                if (previous is { } prior && prior.Id != speaker)
                    yield return (prior.Id, speaker, new(prior.Words, words, text));
                previous = (speaker, words);
            }
        }
        var quotes = SpeechAttribution.QuotationRanges(text).ToArray();
        if (quotes.Length < 2) yield break;
        var tags = names.Attributed(text).ToDictionary(s => s.Start);
        SpokenSpan? last = null;
        foreach (var range in quotes)
        {
            var current = tags.GetValueOrDefault(range.Start.Value);
            if (current != null && last != null && last.CharacterId != current.CharacterId &&
                current.Start - (last.Start + last.Length) <= 120)
            {
                var opening = text.Substring(last.Start + 1, last.Length - 2).Trim();
                var reply = text.Substring(current.Start + 1, current.Length - 2).Trim();
                if (opening.Length is > 0 and <= 300 && reply.Length is > 0 and <= 300)
                    yield return (last.CharacterId, current.CharacterId, new(opening, reply, text));
            }
            last = current;
        }
    }

    internal static bool Repeated(string normalizedPassage, string words) =>
        $" {normalizedPassage} ".Contains($" {StudioSource.Key(words)} ", StringComparison.Ordinal);
}
