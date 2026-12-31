using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class ProfileAnalysis
{
    // The catalogue describes a role at its introduction. Neither an undated
    // private psychology paragraph nor another role's introduction can place
    // that person earlier in the book.
    private static void Introductions(BookEdition book, IReadOnlyDictionary<string, CharacterIntro>? introductions,
        Roles roles, List<ProfilePoint> points, CancellationToken token)
    {
        var first = new Dictionary<string, int>();
        foreach (var scene in book.Scenes.Where(s => s.Chapter >= 0))
        {
            Register(scene.ViewpointId, scene.Chapter);
            foreach (var person in scene.People) Register(person.Id, scene.Chapter);
        }
        foreach (var role in book.Characters)
        {
            token.ThrowIfCancellationRequested();
            if (!first.TryGetValue(role.Id, out int chapter) || roles.ForRole(role.Id, chapter) is not { } primary) continue;
            foreach (var note in role.ViewpointTraits.Take(16))
                foreach (var label in Labels(note)) Add(label, note);
            var texts = new[] { introductions?.GetValueOrDefault(role.Id)?.Description, role.PublicDescription };
            foreach (var intro in texts.OfType<string>().Where(t => t.Length is > 0 and <= 600).Distinct())
            foreach (var (index, sentence) in FullBookCompiler.Sentences(intro).Take(4).Index())
            {
                if (sentence.Length > 200 || sentence.EndsWith('?') || Uncertain().IsMatch(sentence) ||
                    Forecast().IsMatch(sentence) || SpeechAttribution.QuotationRanges(sentence).Any()) continue;
                var text = sentence.TrimEnd('.', '!');
                if ((Read(text) ?? Observation(text)) is { } direct &&
                    roles.Resolve(direct.Match.Groups["actor"].Value, chapter) == primary)
                {
                    if (!direct.Match.Groups["target"].Success) Add(direct.Finding, sentence);
                    else if (roles.Resolve(direct.Match.Groups["target"].Value, chapter) is { } other &&
                        other != primary && first.GetValueOrDefault(other, int.MaxValue) <= chapter)
                        Add(direct.Finding, sentence, other);
                }
                else if (index == 0)
                {
                    // Introductory fragments may omit the subject's name.
                    if (IntroAdjective().Match(text) is { Success: true } match && Affect(match) is { } value)
                        Add(value, sentence);
                    if (IntroPace().IsMatch(text)) Add(new("mobility", 50), sentence);
                    if (IntroDelight().IsMatch(text)) Add(new("happiness", 75), sentence);
                }
            }

            void Add(Finding value, string evidence, string? target = null)
            {
                if (points.Count < PointLimit)
                    points.Add(new(primary, target, value.Trait, chapter, 0, value.Value, true,
                        "Introduction estimate · " + evidence, ThroughChapter: chapter) { IsObservation = true });
            }
        }

        void Register(string id, int chapter) => first[id] = Math.Min(chapter, first.GetValueOrDefault(id, int.MaxValue));
    }

    // Short, authored viewpoint labels often pair two independent states.
    // Do not mine fragments of prose or turn a social adjective into a score
    // toward an arbitrary person who happens to share the scene.
    [GeneratedRegex(@"(?:, (?:and )?| and | but | yet | then )", Options)]
    private static partial Regex LabelSeparator();

    [GeneratedRegex(@"^" + Degree + @"(?<state>[\p{L}-]+)$", Options)]
    private static partial Regex Label();

    private static IEnumerable<Finding> Labels(string note)
    {
        if (note.Length is < 2 or > 80 || Uncertain().IsMatch(note)) yield break;
        var parts = LabelSeparator().Split(note.TrimEnd('.'));
        if (parts.Length > 4 || parts.Any(part => !Label().IsMatch(part))) yield break;
        foreach (var part in parts)
        {
            if (Affect(Label().Match(part)) is not { } signal) continue;
            if (signal.Temporary || ProfileCharacteristic.Find(signal.Trait) is { Directed: false }) yield return signal;
        }
    }

    [GeneratedRegex(@"\b(?:eventually|later|afterward|afterwards|will|shall|becomes|destined|chapter|years? from now)\b", Options)]
    private static partial Regex Forecast();

    [GeneratedRegex(@"^(?:a |an |(?:he|she) is |they are )" + Degree +
        @"(?<state>confident|beautiful|handsome|charming|charismatic|impatient|intelligent|honest|wise|careless|quick-tempered|" +
        @"brave|courageous|determined|resolute|resilient|self-controlled|resourceful|observant|inquisitive|skeptical|sceptical|" +
        @"imaginative|mischievous|ambitious|greedy|avaricious|reckless|foolhardy|dutiful|honou?rable|proud|vain|secretive|remorseful|hopeful)\b", Options)]
    private static partial Regex IntroAdjective();

    [GeneratedRegex(@"^(?:he|she|they|the [\p{L}’' -]{1,48}) (?:arrives? at a run|enters? .{1,60} at a (?:\w+, )?\w+ pace)\b", Options)]
    private static partial Regex IntroPace();

    [GeneratedRegex(@"^(?:a|an|the) [\p{L}’' -]{1,48} whose face (?:lights up|brightens)\b", Options)]
    private static partial Regex IntroDelight();

    // A cited assessment can explicitly report a measurement for the subject.
    // It may not assign the assessor's own traits to that person. Keep each
    // observation within the independently validated chapter and role binding.
    private const string Measure = @"(?<trait>strength|stamina|endurance|energy|mobility)";
    [GeneratedRegex(@"^(?:his|her|their|the) (?:own )?(?:tests|results|readings|measurements|records) " +
        @"(?:tell (?:her|him|them)|show(?:ed)?|confirm(?:ed)?|demonstrate(?:d)?) (?:" +
        @"how little " + Measure + @" (?<actor>" + Name + @") (?:has|had)(?: left)?|" +
        @"(?:that )?(?<actor>" + Name + @")[’']s " + Measure + @" (?:is|was) (?<amount>high|moderate|low))$", Options, 100)]
    private static partial Regex CastMeasurement();

    private static void DatedObservations(CastRelationship record, int[] applicable, string subject,
        Roles roles, List<ProfilePoint> points)
    {
        if (record.MotiveAndLimits is not { Length: > 0 and <= 4096 }) return;
        foreach (var sentence in FullBookCompiler.Sentences(record.MotiveAndLimits).Take(16))
        {
            if (sentence.Length > 200 || sentence.EndsWith('?')) continue;
            var match = CastMeasurement().Match(sentence.TrimEnd('.'));
            if (!match.Success) continue;
            var name = match.Groups["actor"].Value;
            var trait = match.Groups["trait"].Value.ToLowerInvariant();
            if (trait == "stamina") trait = "endurance";
            int amount = match.Groups["amount"].Value.ToLowerInvariant() switch { "high" => 75, "moderate" => 50, _ => 25 };
            foreach (var chapter in record.CitedChapters.Intersect(applicable))
            {
                if (points.Count >= PointLimit) return;
                if (roles.Resolve(name, chapter) != subject) continue;
                points.Add(new(subject, null, trait, chapter, 0, amount, true,
                    $"Cast estimate · {record.Actor} · Chapter {chapter} · {sentence}", ThroughChapter: chapter) { IsObservation = true });
            }
        }
    }
}
