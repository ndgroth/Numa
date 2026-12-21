using System.Text.RegularExpressions;

namespace Numa.BookStudio;

public static partial class FullRoleEnrichment
{
    // A proposition must be a complete attributed event. Names and noun phrases come
    // from the manuscript. A bare mention, a reported question or a guess is insufficient.
    private const string Person = @"\p{Lu}[\p{L}’'-]+(?: \p{Lu}[\p{L}’'-]+)?";
    private const string Subject = @"\p{Ll}[\p{Ll}’'-]+(?: \p{Ll}[\p{Ll}’'-]+){0,3}";
    private static readonly Regex DirectEncounter = new(
        @"\A(?<actor>" + Person + @") (?:" +
        @"(?<verb>asked|showed) (?<other>" + Person + @") (?:about )?(?<item>the " + Subject + @")|" +
        @"(?<verb>interrogea|questionna) (?<other>" + Person + @") sur (?<item>(?:la |le |les |l[’'])" + Subject + @")|" +
        @"(?<verb>montra) (?<item>(?:la |le |les |l[’'])" + Subject + @") à (?<other>" + Person + @"))\.\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly HashSet<string> ClauseWords = new(
        "and or with under from but if is was were when who which that for at to in on not et ou sans mais qui que quand si dans avec ne pas".Split(' '));

    internal static void ProposeEncounters(List<AdaptedScene> scenes, IReadOnlyList<CastProfile> cast,
        IReadOnlySet<(string Viewpoint, int Order)> reviewed, CancellationToken token)
    {
        VisitEncounters(scenes, cast, token, scene => reviewed.Contains((scene.Viewpoint, scene.Order)), (scene, proposal, contact) =>
        {
            if (contact is { } person)
            {
                if (!scene.Present.Contains(person.Id)) scene.Present.Add(person.Id);
                // Replace only the compiler's generic pause. Keep the route forward
                // and all independently earned observation or object actions.
                scene.Choices.RemoveAll(c => c.Outcome == "There is a pause before the encounter continues." ||
                    c.Label.StartsWith("Let ", StringComparison.Ordinal) && c.Label.EndsWith(" respond first", StringComparison.Ordinal) ||
                    c.Label == $"Acknowledge {person.Actor}");
            }
            scene.Choices.Add(proposal);
        });
    }

    internal static void VisitEncounters(List<AdaptedScene> scenes, IReadOnlyList<CastProfile> cast, CancellationToken token,
        Predicate<AdaptedScene> skip, Action<AdaptedScene, SceneChoice, (string Id, string Actor)?> visit)
    {
        var names = cast.SelectMany(c => c.Aliases.Append(c.Name).Select(name => (name, c.Id)))
            .GroupBy(p => p.name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(x => x.Id).Distinct().Take(2).Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        foreach (var group in scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId).GroupBy(s => s.Viewpoint))
        {
            var route = group.OrderBy(s => s.Order).ToArray();
            for (int i = 0; i < route.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var scene = route[i];
                if (skip(scene) || scene.RoleEnriched ||
                    scene.SourceContext is null ||
                    scene.Evidence.FirstOrDefault(e => scene.Passage.StartsWith(e.Quote, StringComparison.Ordinal)) is not { } proof ||
                    !scene.SourceContext.Contains(proof.Quote, StringComparison.Ordinal)) continue;
                var following = route.AsSpan(i + 1, Math.Min(16, route.Length - i - 1));
                if (AttributedChoice(scene, proof, following, names) is { } speech)
                {
                    visit(scene, speech, null);
                    continue;
                }
                if (scene.Passage != proof.Quote || proof.Quote.Length > 185) continue;
                var match = DirectEncounter.Match(proof.Quote);
                if (!match.Success) continue;
                var actor = match.Groups["actor"].Value;
                var other = match.Groups["other"].Value;
                var verb = match.Groups["verb"].Value;
                var item = match.Groups["item"].Value;
                if (!names.TryGetValue(actor, out var speaker) || !names.TryGetValue(other, out var listener) ||
                    speaker == listener || scene.Viewpoint != speaker && scene.Viewpoint != listener ||
                    item.Split(' ').Any(ClauseWords.Contains) ||
                    (verb == "asked") != proof.Quote.Contains(" about ", StringComparison.Ordinal)) continue;

                // Look only at subsequent cited focal passages on this route. Never
                // give a reader an answer or even a hint of how the item returns.
                SceneCallbackTarget? target = null;
                foreach (var later in following)
                {
                    if (later.Evidence.FirstOrDefault(e => e.Quote == later.Passage && Mentions(e.Quote, item)) is not { } next) continue;
                    target = new(later.Order, next);
                    break;
                }
                var initiating = scene.Viewpoint == speaker;
                var contact = initiating ? listener : speaker;
                var proposal = EncounterChoice(actor, other, verb, item, initiating, proof, target);
                visit(scene, proposal, (contact, actor));
            }
        }
    }

    private static bool Mentions(string text, string item)
    {
        var start = text.IndexOf(item, StringComparison.OrdinalIgnoreCase);
        var end = start + item.Length;
        return start >= 0 && (start == 0 || !char.IsLetterOrDigit(text[start - 1])) &&
            (end == text.Length || !char.IsLetterOrDigit(text[end]) && text[end] != '-');
    }

    private static SceneChoice EncounterChoice(string actor, string other, string verb, string item,
        bool initiating, StudioEvidence proof, SceneCallbackTarget? target)
    {
        var question = verb is "asked" or "interrogea" or "questionna";
        var french = verb is "interrogea" or "questionna" or "montra";
        var (label, outcome) = (french, question, initiating) switch
        {
            (false, true, true) => ($"Wait for {other} to answer about {item}", $"{actor} left the question as it stood. Another word might suggest an answer."),
            (false, true, false) => ($"Weigh {actor}’s question about {item}", $"{other} went over the question once before answering. Why ask about {item} now?"),
            (false, false, true) => ($"Watch {other} for a reaction to {item}", $"{actor} looked up from {item} to study {other}’s face."),
            (false, false, false) => ($"Study {item} before looking back at {actor}", $"{other} took a moment to look closely. What did {actor} want noticed?"),
            (true, true, true) => ($"Attendre la réponse de {other} sur {item}", $"{actor} se tut. Un mot de plus risquait de suggérer la réponse."),
            (true, true, false) => ($"Peser la question de {actor} sur {item}", $"{other} reprit mentalement la question. Pourquoi parler de cela maintenant ?"),
            (true, false, true) => ($"Observer la réaction de {other} devant {item}", $"{actor} leva les yeux pour scruter le visage de {other}."),
            _ => ($"Examiner {item} avant de regarder {actor}", $"{other} prit le temps de regarder. Quel détail fallait-il remarquer ?")
        };
        var later = (french, question) switch
        {
            (false, true) => $"Reconsider the question put to {other} about {item}",
            (false, false) => $"Compare {item} with what {actor} showed {other}",
            (true, true) => $"Revenir sur la question posée à {other} sur {item}",
            _ => $"Comparer {item} avec ce que {actor} montra à {other}"
        };
        return new(label, outcome, proof.Quote, null, null, target == null ? "" : later, target == null ? "" : proof.Quote)
            { ChoiceEvidence = proof, CallbackTarget = target };
    }
}
