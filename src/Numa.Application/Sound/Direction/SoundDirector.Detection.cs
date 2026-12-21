using System.Collections.Frozen;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private static readonly Lazy<ManuscriptRules> InstalledRules = new(() => ManuscriptRules.Load());
    private static ManuscriptRules Detection => InstalledRules.Value;
    private static (string Id, Regex Match)[] AmbientClues => Detection.Ambient;
    private static (string Id, Regex Match)[] EffectClues => Detection.Effects;

    // Native cue ids are part of the book format. A new sound uses a validated
    // custom design, which can also describe an anchor in an existing edition.
    internal sealed class ManuscriptRules
    {
        [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
        private sealed record FileData(int Version, Rule[] Rules, string[]? SuppressedIntents = null);
        [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
        private sealed record Rule(string? Cue = null, string? Pattern = null, bool Compiled = false,
            DescribedSound? Design = null, Request? Need = null);
        [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
        private sealed record Request(string Source, string? Prompt = null, int? Seconds = null, string? Style = null,
            string? Material = null, bool CanGenerate = false, double Gain = .65);

        internal (string Id, Regex Match)[] Ambient { get; }
        internal (string Id, Regex Match)[] Effects { get; }
        private readonly (DescribedSound Design, Regex Pattern)[] objects;
        private readonly FrozenDictionary<string, FoleyNeed> requests;
        private readonly ILookup<string, (string Cue, Regex Pattern, FoleyNeed Need)> intents;
        private readonly Regex[] suppressedIntents;

        internal static ManuscriptRules Load(string? extensionDirectory = null) => new(extensionDirectory is null
            ? SoundData.Read<FileData>("detection") : SoundData.Read<FileData>("detection", extensionDirectory));

        private ManuscriptRules(IReadOnlyList<FileData> files)
        {
            var ambient = new List<(string, Regex)>();
            var effects = new List<(string, Regex)>();
            var events = new List<(DescribedSound, Regex)>();
            var needs = new Dictionary<string, FoleyNeed>(StringComparer.Ordinal);
            var anchored = new List<(string Cue, Regex Pattern, FoleyNeed Need)>();
            var suppress = new List<Regex>();
            var seen = new HashSet<(string?, string?)>();
            foreach (var file in files)
            {
                if (file.SuppressedIntents is { } exclusions)
                {
                    if (suppress.Count + exclusions.Length > 32) throw new InvalidDataException("Too many sound exclusions.");
                    suppress.AddRange(exclusions.Select(Compile));
                }
                if (file.Rules is not { Length: > 0 } || file.Rules.Length > 256 - seen.Count)
                    throw new InvalidDataException("Provide at least one detection rule per file and at most 256 in total.");
                foreach (var rule in file.Rules)
                {
                    if (rule is null || !seen.Add((rule.Cue ?? rule.Design?.Description, rule.Pattern)))
                        throw new InvalidDataException("Invalid or duplicate sound detection rule.");
                    if (rule.Cue is { } cue)
                    {
                        if (!StorySound.IsAudibleCue(cue) || rule.Design != null)
                            throw new InvalidDataException($"Invalid native sound detection rule for {cue}.");
                        var pattern = rule.Compiled ? BuiltIn(rule) : Compile(rule.Pattern);
                        // With a request, refine an existing anchor only. A matching
                        // verb by itself must never add a new cue to the manuscript.
                        if (rule.Need is { } intent)
                        {
                            if (rule.Compiled || intent.Prompt is null || intent.CanGenerate)
                                throw new InvalidDataException("A native sound refinement requires a fixed local description.");
                            var mode = StorySound.Ambiences.Contains(cue) ? "continuous" : "once";
                            anchored.Add((cue, pattern, Template(new(intent.Prompt, mode), intent)));
                            continue;
                        }
                        (StorySound.Ambiences.Contains(cue) ? ambient : effects).Add((cue, pattern));
                        continue;
                    }
                    if (rule.Design is not { IsValid: true } design || rule.Compiled ||
                        rule.Pattern is null && rule.Need is null)
                        throw new InvalidDataException("A custom sound requires a valid design and a pattern or a request.");
                    if (rule.Pattern != null) events.Add((design, Compile(rule.Pattern)));
                    if (rule.Need is { } request && !needs.TryAdd(design.Description, Template(design, request)))
                        throw new InvalidDataException($"Duplicate sound request for {design.Description}.");
                }
            }
            Ambient = [..ambient];
            Effects = [..effects];
            objects = [..events];
            requests = needs.ToFrozenDictionary(StringComparer.Ordinal);
            intents = anchored.ToLookup(r => r.Cue, StringComparer.Ordinal);
            suppressedIntents = [..suppress];
        }

        // These generated expressions need lookahead or case-sensitive actor
        // attribution. Keep their place in the vocabulary's matching order.
        private static Regex BuiltIn(Rule rule) => (rule.Cue, rule.Pattern) switch
        {
            ("clock", null) => ClockCue(),
            ("inhale", null) => BreathIn(),
            ("sigh", null) => BreathOut(),
            ("swallow", null) => Swallow(),
            ("pipes", null) => PipeCue(),
            ("refrigerator", null) => RefrigeratorCue(),
            ("footsteps", null) => FootstepCue(),
            _ => throw new InvalidDataException($"Invalid compiled detection rule for {rule.Cue}.")
        };

        private static Regex Compile(string? pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 1024)
                throw new InvalidDataException("Provide a sound pattern of up to 1,024 characters.");
            try
            {
                var match = Clue(pattern);
                if (match.IsMatch("")) throw new InvalidDataException("Empty matches are not audible evidence.");
                return match;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                throw new InvalidDataException("Use a non-backtracking sound detection pattern.", ex);
            }
        }

        private static FoleyNeed Template(DescribedSound design, Request request)
        {
            var loop = design.Mode == "continuous";
            var seconds = request.Seconds ?? design.Seconds ?? (loop ? 10 : 2);
            var prompt = request.Prompt ?? design.Description;
            if (!FoleyLibraryIndex.IsLabel(request.Source) || request.Style != null && !FoleyLibraryIndex.IsLabel(request.Style) ||
                request.Material != null && !FoleyLibraryIndex.IsLabel(request.Material) || request.Gain is not (>= .1 and <= 1) ||
                seconds is < 1 or > StoryRecording.MaximumCatalogueSeconds || !loop && seconds > 30 ||
                !(design with { Description = prompt }).IsValid)
                throw new InvalidDataException($"Invalid sound request for {design.Description}.");
            return new("", "", request.Source, prompt, seconds, loop, Style: request.Style,
                Material: request.Material, CanGenerate: request.CanGenerate, Gain: request.Gain);
        }

        internal FoleyNeed? Describe(string scene, string key, string? description) =>
            description != null && requests.TryGetValue(description, out var request)
                ? request with { SceneId = scene, Key = key } : null;

        internal FoleyNeed? Refine(string scene, string key, PassageSound sound, string span, string context, string audible)
        {
            if (sound.Design != null || !intents.Contains(sound.Cue) || suppressedIntents.Any(r => r.IsMatch(context)))
                return null;
            foreach (var (_, pattern, need) in intents[sound.Cue])
            {
                var match = pattern.Match(span);
                if (match.Success && AudibleOccurrence(audible, sound.Start + match.Index))
                    return need with { SceneId = scene, Key = key };
            }
            return null;
        }

        internal bool Matches(string description, string text) =>
            objects.Any(e => e.Design.Description == description && e.Pattern.IsMatch(text));

        internal IEnumerable<PassageSound> ObjectSounds(string audible)
        {
            foreach (var (design, pattern) in objects)
                foreach (Match match in pattern.Matches(audible))
                    if (match.Length is > 0 and <= StorySound.MaximumSoundEvidenceLength &&
                        AudibleOccurrence(audible, match) && !match.ValueSpan.IsWhiteSpace())
                        yield return new(match.Index, match.Length, StorySound.Custom) { Design = design };
        }
    }
}
