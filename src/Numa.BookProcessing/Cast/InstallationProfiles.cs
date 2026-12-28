using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// These percentages describe an installation's observable output in a
// passage. They do not assign it a human body, feelings or intentions.
public static partial class InstallationProfiles
{
    public static IReadOnlyList<ProfileCharacteristic> Measures { get; } =
    [
        new("voiceShare", "Share of dialogue", "Communication",
            "Share of attributed lines in this passage spoken by the installation."),
        new("questionRate", "Questions", "Communication",
            "Share of the installation’s lines that contain a question."),
        new("instructionRate", "Instructions", "Communication",
            "Share of the installation’s lines with explicit directions or requirements."),
        new("monitoring", "Monitoring", "Operations",
            "Share of its statements and reported operations that concern observation or measurement."),
        new("recordKeeping", "Record keeping", "Operations",
            "Share of its statements and reported operations that concern storing or consulting records."),
        new("accessControl", "Access control", "Operations",
            "Share of its statements and reported operations that concern permission or restrictions.")
    ];

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\b(?:scan(?:s|ned|ning)?|observations?|monitor(?:s|ed|ing)?|measurements?|measured|readings?|assessments?|detected|comparison|i can (?:see|hear))\b", Options)]
    private static partial Regex Monitoring();

    [GeneratedRegex(@"\b(?:record(?:s|ed|ing)?|log(?:s|ged|ging)?|archived|stored|on file|saved|registered|database|data entry|authori[sz]ed entry)\b", Options)]
    private static partial Regex Records();

    [GeneratedRegex(@"\b(?:access|permission|clearance|authori[sz](?:ed|ation)|approved|prohibited|restricted|blocked|unavailable|not allowed|locked|unlocked|remained closed)\b", Options)]
    private static partial Regex Access();

    [GeneratedRegex(@"\b(?:please \p{L}+|you (?:must|have to|need to|are required to)|do not|you may not)\b", Options)]
    private static partial Regex Instructions();

    // Outside quoted dialogue, require the grammatical subject to resolve
    // unambiguously in this chapter. A bystander's conjecture is not evidence.
    private const string Name = @"[\p{L}\p{Nd}][\p{L}\p{Nd}’' .-]{0,95}?";
    [GeneratedRegex(@"^(?<actor>" + Name + @") (?:has |had )?(?<operation>scanned|monitored|measured|detected|recorded|logged|archived|stored|saved|registered|locked|unlocked|blocked|granted|denied|refused|revoked)\b", Options)]
    private static partial Regex ActiveOperation();

    [GeneratedRegex(@"^(?:(?<who>" + Name + @"), (?:your )?(?:access|clearance|permission|entry) (?:is |was |has been )?(?:denied|granted|revoked)|(?:denied|granted|refused|revoked) (?<who>" + Name + @") (?:entry|access|permission|clearance))[.!]?$", Options)]
    private static partial Regex Decision();

    private sealed record Observation(string Text, bool Spoken, string? Counterpart);

    public static IReadOnlyList<ProfilePoint> Analyse(BookEdition book, ProfileCast cast, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var machines = cast.People.Where(p => p.Kind == "installation").Select(p => p.Id)
            .ToHashSet(StringComparer.Ordinal);
        if (machines.Count == 0) return [];
        var result = new Dictionary<(string Actor, string? Target, string Trait, int Chapter), ProfilePoint>();
        foreach (var scene in book.Scenes.OrderBy(s => s.Chapter)
            .ThenByDescending(s => s.ViewpointId == FullBookCompiler.BaselineId))
        {
            token.ThrowIfCancellationRequested();
            if (scene.Chapter <= 0 || scene.Passage.Length == 0) continue;
            var samples = new Dictionary<string, List<Observation>>(StringComparer.Ordinal);
            int total = 0;
            foreach (var span in scene.Speech)
            {
                if (span.Start < 0 || span.Length < 3 || span.Start > scene.Passage.Length - span.Length) continue;
                var line = scene.Passage.Substring(span.Start, span.Length);
                if (!SpeechAttribution.IsQuotedLine(line)) continue;
                total++;
                var id = cast.IdFor(span.CharacterId, scene.Chapter);
                if (machines.Contains(id)) Observe(id, line, true, line[1..^1]);
            }

            var viewpoint = cast.IdFor(scene.ViewpointId, scene.Chapter);
            using var reader = new StringReader(scene.Passage);
            while (reader.ReadLine() is { } paragraph)
            {
                token.ThrowIfCancellationRequested();
                if (paragraph.Length is < 6 or > 16_384 || paragraph.TrimStart().StartsWith('>')) continue;
                var narrative = SceneEvidenceIndex.Narration(paragraph, 0, paragraph.Length);
                foreach (var sentence in FullBookCompiler.Sentences(narrative))
                {
                    var text = sentence.Trim();
                    if (text.Length is < 6 or > 420 || !paragraph.Contains(text, StringComparison.Ordinal)) continue;
                    var match = ActiveOperation().Match(text);
                    if (match.Success)
                    {
                        var name = match.Groups["actor"].Value;
                        var subject = name == "I" ? viewpoint : cast.ResolveName(name, scene.Chapter);
                        if (subject != null && machines.Contains(subject))
                            Observe(subject, text, false, text[match.Groups["operation"].Index..]);
                    }
                    else if (machines.Contains(viewpoint) && (Monitoring().IsMatch(text) ||
                             Records().IsMatch(text) || Access().IsMatch(text)))
                    {
                        // Only the subject of its observations, never a
                        // power over another person inferred from a viewpoint.
                        Observe(viewpoint, text, false, null);
                    }
                }
            }

            foreach (var (actor, observations) in samples)
            {
                var speech = observations.Where(o => o.Spoken).ToArray();
                if (speech.Length > 0)
                {
                    Rate("voiceShare", speech, total, "attributed lines");
                    Rate("questionRate", speech.Where(o => o.Text.AsSpan().ContainsAny('?', '？', '؟')).ToArray(),
                        speech.Length, "spoken lines", speech[0]);
                    Rate("instructionRate", speech.Where(o => Instructions().IsMatch(o.Text)).ToArray(),
                        speech.Length, "spoken lines");
                }
                foreach (var (key, pattern) in new[] { ("monitoring", Monitoring()), ("recordKeeping", Records()), ("accessControl", Access()) })
                    Rate(key, observations.Where(o => pattern.IsMatch(o.Text)).ToArray(), observations.Count, "observations");
                foreach (var decision in observations.Where(o => o.Counterpart != null))
                    Add("authority", 75, $"Explicit access decision · {Excerpt(decision)}", decision.Counterpart);

                void Rate(string key, Observation[] hits, int denominator, string unit, Observation? zero = null)
                {
                    if ((hits.FirstOrDefault() ?? zero) is not { } example) return;
                    int score = (int)Math.Round(100d * hits.Length / denominator, MidpointRounding.AwayFromZero);
                    Add(key, score, $"{hits.Length} of {denominator} {unit} · {Excerpt(example)}");
                }

                void Add(string key, int score, string evidence, string? target = null)
                {
                    // Never pool two routes or count a replay of the same exchange twice.
                    result.TryAdd((actor, target, key, scene.Chapter), new(actor, target, key, scene.Chapter,
                        0, score, true, $"Chapter {scene.Chapter} · {evidence}",
                        scene.ViewpointId == FullBookCompiler.BaselineId ? null : scene.Id, scene.Chapter));
                }
            }

            void Observe(string id, string text, bool spoken, string? action)
            {
                string? target = action != null && Decision().Match(action) is { Success: true } decision
                    ? cast.ResolveName(decision.Groups["who"].Value, scene.Chapter) : null;
                if (!samples.TryGetValue(id, out var list)) samples[id] = list = [];
                list.Add(new(text, spoken, target == id ? null : target));
            }
        }
        return result.Values.ToArray();
    }

    private static string Excerpt(Observation sample) =>
        sample.Text.Length <= 420 ? sample.Text : sample.Text[..420] + "…";
}
