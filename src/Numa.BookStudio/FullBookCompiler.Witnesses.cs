using Numa.Core;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

public static partial class FullBookCompiler
{
    // Both the requested routes and the additional cast routes used to consider the
    // whole source paragraph. A later arrival cannot justify a current response choice.
    private sealed class LocalWitnesses
    {
        private readonly SceneEvidenceIndex source;
        private readonly SpeechAttribution.SpeakerIndex names;
        private readonly Dictionary<string, ActorMatcher> actors = [];

        internal LocalWitnesses(List<CastProfile> cast, SceneEvidenceIndex source)
        {
            this.source = source;
            names = new(cast.Select(p => new SpeakerCandidate(p.Id, p.Name, p.Aliases)).ToArray());
            foreach (var person in cast.Where(c => c.Id != BaselineId))
            {
                var labels = person.Aliases.Append(person.Name).Where(n => names.Identify(n) == person.Id &&
                    n.Length >= 2 && !Honorifics.Contains(Fold(n))).ToArray();
                if (labels.Length != 0) actors.Add(person.Id, new(labels));
            }
        }

        internal IEnumerable<string> At(AdaptedScene scene, IReadOnlySet<string>? scope = null)
        {
            var context = source.Through(scene, DialogueAttribution.Lookback);
            if (context.LastOrDefault() is not { } focus || ParticipationImport.Nonlocal(focus.Narrative))
                yield break;
            var blocked = ParticipationImport.Absent(focus.Narrative, names).ToHashSet();
            var speaking = names.Attributed(focus.Text).Select(s => s.CharacterId).ToHashSet();
            var nearby = StandingNearby(scene);
            var ep = new SourceParagraph(focus.ParagraphId, 0, 0, focus.Text);
            var lines = SentenceBreak.Split(focus.Narrative).Select(s => new Line(ep, s, Fold(s))).ToArray();
            foreach (var turn in new DialogueAttribution(names).Ongoing(scene, context)) speaking.Add(turn.Actor!);
            var candidates = scope == null ? actors.Keys.AsEnumerable() : scope.Union(speaking);
            foreach (var id in candidates)
            {
                if (id == scene.Viewpoint || blocked.Contains(id) || !actors.TryGetValue(id, out var matcher)) continue;
                if (id == nearby || speaking.Contains(id) || lines.Any(line => matcher.Score(line) > 0 || matcher.DirectAddress(line)))
                    yield return id;
            }
        }

        // A shot and its immediate reverse can occupy two sentences. Use only a
        // stationary person in the same paragraph, never an arrival, speech or action.
        private string? StandingNearby(AdaptedScene scene)
        {
            if (scene.SourceContext is not { Length: > 0 and <= 2000 } text ||
                scene.Evidence.FirstOrDefault() is not { } cue || !cue.Quote.EndsWith('.') ||
                !source.Locate(cue, scene.Chapter, out var paragraph, out var end) || text != paragraph.Text) return null;
            var following = text[end..Math.Min(text.Length, end + 180)];
            var match = Nearby().Match(following);
            return match.Success ? names.Identify(match.Groups["actor"].Value) : null;
        }
    }

    [GeneratedRegex(@"^\s+(?<actor>\p{Lu}[\p{L}’'-]+(?: \p{Lu}[\p{L}’'-]+){0,2}) (?:smiled from|stood (?:at|beside|near)|sat (?:at|beside|near)|was (?:standing|sitting) (?:at|beside|near)) (?:the |a |an )?[\p{Ll}’'-]+(?: [\p{Ll}’'-]+){0,2}[.!]", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Nearby();

}
