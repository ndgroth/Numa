using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Foley;

// Only a positive match can place a take without another audition. Search
// synonyms alone do not make two performances equivalent.
public sealed partial class FoleyLibraryIndex
{
    private sealed record Take(SoundClip Clip, string Source, Evidence Sound);
    private static readonly Rules Installed = new(SoundData.Read<Definitions>("matching"));
    private readonly Rules rules;
    private readonly ILookup<(string Source, bool Loop), Take> library;

    public FoleyLibraryIndex(IReadOnlyList<SoundClip> clips) : this(clips, Installed) { }

    internal FoleyLibraryIndex(IReadOnlyList<SoundClip> clips, string extensionDirectory)
        : this(clips, new Rules(SoundData.Read<Definitions>("matching", extensionDirectory))) { }

    private FoleyLibraryIndex(IReadOnlyList<SoundClip> clips, Rules rules, bool audition = false)
    {
        this.rules = rules;
        library = clips.Where(c => (c.Approved || audition) && !c.CastSpecific && !SoundscapeTag.Tagged(c) && c.Loop.HasValue &&
                c.Seconds is >= 1 and <= StoryRecording.MaximumCatalogueSeconds && (c.Loop == true || c.Seconds <= 30) &&
                c.Keywords.Length <= 240 && c.Prompt.Length <= 1000)
            .Select(c => (Clip:c, Sound:new Evidence(rules, c.Prompt, c.Keywords)))
            .Select(item => new Take(item.Clip, item.Sound.Source(), item.Sound))
            .Where(t => t.Source.Length > 0)
            .ToLookup(t => (t.Source, t.Clip.Loop == true));
    }

    internal static bool Rotate(string source) => Installed.For(source).Rotation > 0;

    public static bool IsLabel(string? value) => value is { Length: >0 and <=64 } &&
        char.IsLetterOrDigit(value[0]) && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') &&
        value == value.ToLowerInvariant();

    public SoundClip? Choose(FoleyNeed need, int variation=0) => Choose(need, variation, null, out _);

    // Let the reader rank a bounded shortlist without bypassing editorial,
    // duration, performer or physical compatibility checks.
    public IReadOnlyList<SoundClip> CompatibleTakes(FoleyNeed need) =>
        ScoreTakes(need, out _).OrderByDescending(c => c.Score).ThenBy(c => c.Clip.Id, StringComparer.Ordinal)
            .Take(8).Select(c => c.Clip).ToArray();

    // Keep distinct acoustic requests apart in an audit without retaining
    // their descriptions. These are catalogue labels from the rule set.
    internal static string? ContextLabel(FoleyNeed need)
    {
        if (need.Description.Length>1250) return null;
        var terms=new Evidence(Installed,need.Description);
        var profile=Installed.For(need.Source);
        return terms.Setting ?? profile.ContextFeatures.FirstOrDefault(terms.Feature) ??
            profile.SameFeatures.FirstOrDefault(terms.Feature);
    }

    // Recheck a previously placed take against the evidence visible on this page.
    // This deliberately checks context only, not licensing or source eligibility.
    public static bool CompatibleContext(string cue, string evidence, string keywords, string prompt = "")
    {
        if (evidence.Length > 1250 || keywords.Length > 1250 || prompt.Length > 1250) return false;
        var source = cue switch { "heeltap" => "heels", "stepstop" => "footsteps", _ => cue };
        var profile = Installed.For(source);
        var request = new Evidence(Installed, evidence);
        var candidate = new Evidence(Installed, prompt, keywords);
        if (profile.Footwork && candidate.Feature("plural") != request.Feature("plural")) return false;
        return candidate.MatchesContext(request, source, profile, null);
    }

    private List<(int Score, SoundClip Clip)> ScoreTakes(FoleyNeed need, out Profile profile)
    {
        profile = rules.For(need.Source);
        if (need.Seconds is < 1 or > StoryRecording.MaximumCatalogueSeconds ||
            !need.Loop && need.Seconds > 30 || need.Description.Length > 1250) return [];
        var source = rules.Redirects.FirstOrDefault(r => r.Sources.Contains(need.Source) &&
            (r.Styles == null || need.Style != null && r.Styles.Contains(need.Style)) &&
            (r.Materials == null || need.Material != null && r.Materials.Contains(need.Material)))?.Target ?? need.Source;
        profile = rules.For(source);
        var request = new Evidence(rules, need.Description);
        if (profile.RequireSetting && request.Setting == null) return [];
        var choices = new List<(int Score,SoundClip Clip)>();
        var candidates = library[(source,need.Loop)];
        foreach (var other in rules.Alternates)
            if (source == other.Source && request.Setting == other.Setting)
                candidates = candidates.Concat(library[(other.Candidate,need.Loop)].Where(t=>t.Sound.Has(other.Word)));
        foreach (var take in candidates)
        {
            var sound = take.Sound;
            var seconds = take.Clip.Seconds!.Value;
            if (!need.Loop && (seconds > need.Seconds * 2 + 1 || seconds * 3 < need.Seconds)) continue;
            // A counted performance repeats a single take. A pre-recorded
            // sequence would multiply the number of audible contacts.
            if (need.Seconds == 1 && (profile.SingleContact || need.Style == "knock") &&
                (seconds > 2 || !sound.Feature("single") || sound.Feature("counted") ||
                 sound.Feature("repeated") || sound.Feature("walking"))) continue;
            if (profile.SingleContact && profile.Footwork && need.Seconds > 1 &&
                (!sound.Feature("walking") || sound.Feature("counted") &&
                    !(request.Feature("plural") && sound.Feature("plural")))) continue;
            if ((profile.Footwork || source == "door") &&
                (request.Feature("gentle") && sound.Feature("forceful") ||
                 request.Feature("forceful") && sound.Feature("gentle"))) continue;
            if (!sound.Compatible(need,request,source,profile)) continue;
            var difference = need.Seconds - seconds;
            var score = sound.Overlap(request) * 2 - (need.Loop ? Math.Max(0, difference) : Math.Abs(difference));
            choices.Add((score,take.Clip));
        }
        return choices;
    }

    internal SoundClip? Choose(FoleyNeed need, int variation, IReadOnlyList<FoleyMatch>? semantic, out bool ranked)
    {
        ranked = false;
        var choices = ScoreTakes(need, out var profile);
        if (choices.Count == 0) return null;
        var bestScore = choices.Max(c => c.Score);
        // A close vector can settle a tie or overcome a single lexical token.
        // It cannot override the source, contact, setting, material, duration,
        // voice or approval checks above. Keep the ordinary fallback intact.
        if (semantic is { Count: > 0 })
        {
            var matches = choices.Where(c => c.Score >= bestScore - 2)
                .Join(semantic.Where(m => m.Similarity is >= .5 and <= 1.000001),
                    c => c.Clip.Id, m => m.RecordingId,
                    (c,m) => (c.Clip, Score:m.Similarity - (bestScore - c.Score) * .025))
                .OrderByDescending(c => c.Score).ThenBy(c => c.Clip.Id, StringComparer.Ordinal).Take(4).ToArray();
            if (matches.Length > 0)
            {
                ranked = true;
                var close = matches.TakeWhile(c => c.Score >= matches[0].Score - .035).Count();
                return matches[(int)((uint)variation % close)].Clip;
            }
        }
        var best = choices.Where(c=>c.Score >= bestScore - profile.Rotation).OrderByDescending(c=>c.Score)
            .ThenBy(c=>c.Clip.Id,StringComparer.Ordinal).Take(4).ToArray();
        return best[(int)((uint)variation % best.Length)].Clip;
    }

    // Within a group, any exact token, normalised root or keyword label may
    // match. Every group on a rule must hold. Absent groups act as vetoes.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Group(string[]? Words=null,string[]? Roots=null,string[]? Labels=null,bool Absent=false);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Rule(string Name,Group[] All,string[]? Sources=null,bool RequireSetting=false,bool Reject=false);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Redirect(string[] Sources,string Target,string[]? Styles=null,string[]? Materials=null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Alternate(string Source,string Setting,string Candidate,string Word);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class Profile
    {
        public int Rotation { get; init; }
        public bool SingleContact { get; init; }
        public bool Footwork { get; init; }
        public bool Vocal { get; init; }
        public bool RequireSetting { get; init; }
        public bool MatchSetting { get; init; }
        public bool NamedMaterial { get; init; }
        public bool MatchTaggedStyle { get; init; }
        public string[] SpecificStyles { get; init; } = [];
        public string[] RequireMaterialLabels { get; init; } = [];
        public string[] AvoidUnspecifiedMaterials { get; init; } = [];
        public string[] ContextWords { get; init; } = [];
        public string[] ContextFeatures { get; init; } = [];
        public string[] SameFeatures { get; init; } = [];
        public Dictionary<string,string[]> BlockedStyleLabels { get; init; } = [];
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class Definitions
    {
        public int Version { get; init; }
        public Dictionary<string,Profile> Profiles { get; init; } = [];
        public Rule[] Sources { get; init; } = [];
        public Rule[] Settings { get; init; } = [];
        public Rule[] Materials { get; init; } = [];
        public Rule[] Styles { get; init; } = [];
        public Rule[] Features { get; init; } = [];
        public string[] BlockedLabels { get; init; } = [];
        public string[] PriorityLabels { get; init; } = [];
        public string[] ExplicitSettings { get; init; } = [];
        public string[] DistinctStyles { get; init; } = [];
        public Redirect[] Redirects { get; init; } = [];
        public Alternate[] Alternates { get; init; } = [];
    }

    private sealed class Rules
    {
        private static readonly Profile Standard = new();
        private readonly Dictionary<string,Profile> profiles = new(StringComparer.Ordinal);
        internal readonly List<Rule> Sources = [], Settings = [], Materials = [];
        internal readonly List<Redirect> Redirects = [];
        internal readonly List<Alternate> Alternates = [];
        internal readonly HashSet<string> BlockedLabels = [], ExplicitSettings = [], KnownSources = [];
        internal readonly List<string> PriorityLabels = [], DistinctStyles = [];
        internal readonly ILookup<string,Rule> Styles, Features;
        internal Profile For(string source) => profiles.GetValueOrDefault(source, Standard);

        internal Rules(IReadOnlyList<Definitions> definitions)
        {
            var styles = new List<Rule>();
            var features = new List<Rule>();
            foreach (var item in definitions)
            {
                if (item.Version != 1 || item.Profiles is null || item.Redirects is null || item.Alternates is null)
                    throw InvalidRule();
                foreach (var (name,profile) in item.Profiles)
                {
                    if (!IsLabel(name) || profile == null || profile.Rotation is < 0 or > 100 || !profiles.TryAdd(name,profile)
                        || profile.BlockedStyleLabels == null ||
                        profile.BlockedStyleLabels.Any(pair=>!IsLabel(pair.Key) || !Tokens(pair.Value, true)))
                        throw InvalidRule();
                    ValidateTokens(profile.SpecificStyles,profile.RequireMaterialLabels,profile.AvoidUnspecifiedMaterials,
                        profile.ContextWords,profile.ContextFeatures,profile.SameFeatures);
                }
                ValidateTokens(item.BlockedLabels,item.PriorityLabels,item.ExplicitSettings,item.DistinctStyles);
                BlockedLabels.UnionWith(item.BlockedLabels);
                PriorityLabels.AddRange(item.PriorityLabels);
                ExplicitSettings.UnionWith(item.ExplicitSettings);
                DistinctStyles.AddRange(item.DistinctStyles);
                AddRules(Sources,item.Sources,true);
                AddRules(Settings,item.Settings);
                AddRules(Materials,item.Materials);
                AddRules(styles,item.Styles);
                AddRules(features,item.Features);
                foreach (var redirect in item.Redirects)
                {
                    if (redirect == null || !Tokens(redirect.Sources,true) || !IsLabel(redirect.Target) ||
                        redirect.Styles == null && redirect.Materials == null ||
                        !Optional(redirect.Styles) || !Optional(redirect.Materials)) throw InvalidRule();
                    Redirects.Add(redirect);
                }
                foreach (var alternate in item.Alternates)
                {
                    if (alternate == null || !IsLabel(alternate.Source) || !IsLabel(alternate.Setting) ||
                        !IsLabel(alternate.Candidate) || !IsLabel(alternate.Word)) throw InvalidRule();
                    Alternates.Add(alternate);
                }
            }
            KnownSources.UnionWith(Sources.Select(r => r.Name));
            KnownSources.UnionWith(PriorityLabels);
            KnownSources.UnionWith(profiles.Keys);
            Styles = styles.ToLookup(r=>r.Name,StringComparer.Ordinal);
            Features = features.ToLookup(r=>r.Name,StringComparer.Ordinal);
            if (Sources.Count == 0 || profiles.Values.SelectMany(p => p.SameFeatures.Concat(p.ContextFeatures)).Any(f => !Features.Contains(f))
                || DistinctStyles.Any(s => !Styles.Contains(s))) throw InvalidRule();
        }

        private static bool Tokens(string[]? values,bool required=false) => values is { Length: <=256 } &&
            (!required || values.Length > 0) && values.All(IsLabel);
        private static bool Optional(string[]? values) => values == null || Tokens(values,true);
        private static void ValidateTokens(params string[][] groups)
        {
            if (groups.Any(g=>!Tokens(g))) throw InvalidRule();
        }

        private static void AddRules(List<Rule> target, Rule[] records, bool source=false)
        {
            if (records == null || target.Count + records.Length > 4096) throw InvalidRule();
            foreach (var rule in records)
            {
                if (rule == null || !IsLabel(rule.Name) || rule.All is not { Length: <=16 } ||
                    !Optional(rule.Sources) || source && rule.Sources != null ||
                    !source && (rule.Reject || rule.RequireSetting) ||
                    rule.Sources == null && !rule.All.Any(g=>g is { Absent:false })) throw InvalidRule();
                foreach (var g in rule.All)
                    if (g == null || g.Words == null && g.Roots == null && g.Labels == null ||
                        !Optional(g.Words) || !Optional(g.Roots) || !Optional(g.Labels)) throw InvalidRule();
                target.Add(rule);
            }
        }

        private static InvalidDataException InvalidRule() => new("Invalid or conflicting Foley matching definition.");
    }

    [GeneratedRegex(@"(?:^|[\s,;])source[:=]([^\s,;.]*)(?=$|[\s,;.])", RegexOptions.CultureInvariant)]
    private static partial Regex SourceLabel();

    private sealed class Evidence
    {
        private readonly Rules rules;
        private readonly HashSet<string> words = [], roots = [], labels = [], excluded = [];
        private readonly string? declared;
        internal string? Setting { get; }

        internal Evidence(Rules rules,string description,string keywords="")
        {
            this.rules = rules;
            if (keywords.Length > 0)
            {
                Add(keywords, true);
                var markers = SourceLabel().Matches(keywords.ToLowerInvariant());
                if (markers.Count > 0)
                {
                    var name = markers[0].Groups[1].Value;
                    declared = markers.Count == 1 && IsLabel(name) ? name : "";
                }
            }
            Add(description, false);
            Setting = rules.Settings.FirstOrDefault(r=>Matches(r))?.Name;
        }

        private void Add(string value,bool label)
        {
            var normalized = value.Replace("non-sexual", "nonsexual", StringComparison.OrdinalIgnoreCase)
                .Replace("non sexual", "nonsexual", StringComparison.OrdinalIgnoreCase);
            foreach (var term in SoundSearch.Terms(normalized))
            {
                if (term.Excluded)
                {
                    excluded.Add(term.Alternatives[0]);
                    continue;
                }
                if (label) labels.Add(term.Word);
                words.Add(term.Word);
                roots.Add(term.Alternatives[0]);
            }
        }

        private bool Matches(Rule rule,string? source=null)
        {
            if (rule.Sources != null && (source == null || !rule.Sources.Contains(source))) return false;
            if (rule.RequireSetting && Setting == null) return false;
            foreach (var group in rule.All)
            {
                var present = group.Words != null && words.Overlaps(group.Words) ||
                    group.Roots != null && roots.Overlaps(group.Roots) ||
                    group.Labels != null && labels.Overlaps(group.Labels);
                if (present == group.Absent) return false;
            }
            return true;
        }

        internal bool Has(string word) => words.Contains(word);
        internal bool Feature(string feature) => rules.Features[feature].Any(r=>Matches(r));
        internal int Overlap(Evidence request) => request.words.Count(words.Contains);

        internal string Source()
        {
            if (labels.Overlaps(rules.BlockedLabels)) return "";
            // A new source may opt in through an explicit catalogue label.
            // Do not infer sources from arbitrary keywords or vendor/model names.
            // Existing sources still need all the evidence required by their rules.
            if (declared != null && !rules.KnownSources.Contains(declared))
            {
                var terms = SoundSearch.Terms(declared);
                return terms.Count > 0 && terms.All(t=>labels.Contains(t.Word) && !excluded.Contains(t.Alternatives[0]))
                    ? declared : "";
            }
            var source = rules.PriorityLabels.FirstOrDefault(labels.Contains);
            if (source == null)
            {
                var match = rules.Sources.FirstOrDefault(r=>Matches(r));
                if (match == null || match.Reject) return "";
                source = match.Name;
            }
            if (declared != null && source != declared) return "";
            if (excluded.Count > 0 && SoundSearch.Terms(source).Any(t=>excluded.Contains(t.Alternatives[0]))) return "";
            return source;
        }

        internal bool Compatible(FoleyNeed need,Evidence request,string source,Profile profile)
        {
            if (!MatchesContext(request, source, profile, need.Material)) return false;
            if (!Performers(need.Voice,request,profile) || !Style(need.Style,source,profile)) return false;
            if (!profile.Footwork &&
                (need.Material is not (null or "neutral") || need.Material == null && profile.AvoidUnspecifiedMaterials.Length > 0))
            {
                var material = profile.NamedMaterial ? source : rules.Materials.FirstOrDefault(r=>Matches(r,source))?.Name;
                if (need.Material != null && material != need.Material ||
                    need.Material == null && material != null && profile.AvoidUnspecifiedMaterials.Contains(material)) return false;
            }
            foreach (var label in profile.RequireMaterialLabels)
                if (Has(label) && need.Material != label) return false;
            foreach (var feature in profile.SameFeatures)
                if (Feature(feature) != request.Feature(feature)) return false;
            return true;
        }

        internal bool MatchesContext(Evidence request, string source, Profile profile, string? material)
        {
            if (request.excluded.Overlaps(roots)) return false;
            if (profile.MatchSetting && request.Setting is { } setting && setting != Setting &&
                !(rules.ExplicitSettings.Contains(setting) && Has(setting))) return false;
            foreach (var word in profile.ContextWords)
                if (Has(word) && !request.Has(word)) return false;
            foreach (var feature in profile.ContextFeatures)
                if (Feature(feature) && !request.Feature(feature)) return false;
            if (source is "door" or "drawer" &&
                (request.Feature("opening") && Feature("closing") ||
                 request.Feature("closing") && (Feature("opening") || Feature("release")))) return false;
            if (profile.Footwork)
            {
                var surface = rules.Materials.FirstOrDefault(r => Matches(r,source))?.Name;
                var expected = material is null or "neutral" ?
                    rules.Materials.FirstOrDefault(r => request.Matches(r,source))?.Name : material;
                if (expected != null && surface != expected && (surface != null || material is not (null or "neutral"))) return false;
                if (surface != null && expected == null && profile.AvoidUnspecifiedMaterials.Contains(surface)) return false;
            }
            return true;
        }

        private bool Performers(string? voice,Evidence request,Profile profile)
        {
            if (!profile.Vocal && !profile.Footwork) return true;
            var group = !Feature("solo") && (Feature("plural") || profile.Vocal && Feature("pair"));
            if (group != (voice == "group" || voice == null && request.Feature("plural"))) return false;
            var female = Feature("female");
            var male = Feature("male");
            return voice switch
            {
                "female" => female && !male,
                "male" => male && !female,
                "group" or null => !request.Feature("female") && !request.Feature("male") ||
                    request.Feature("female") == female && request.Feature("male") == male,
                "neutral" => !female && !male,
                _ => false
            };
        }

        private bool Style(string? style,string source,Profile profile)
        {
            if (style != null && profile.BlockedStyleLabels.TryGetValue(style,out var blocked) && labels.Overlaps(blocked))
                return false;
            if (profile.MatchTaggedStyle && labels.Count > 0 || labels.Overlaps(profile.SpecificStyles))
                return style != null && labels.Contains(style);
            if (profile.SpecificStyles.Length > 0)
                return style != null && profile.SpecificStyles.Contains(style) && rules.Styles[style].Any(r=>Matches(r,source));
            var distinct = false;
            foreach (var tone in rules.DistinctStyles)
            {
                if (!rules.Styles[tone].Any(r=>Matches(r,source))) continue;
                if (style == tone) return true;
                distinct = true;
            }
            if (distinct) return false;
            if (style is null or "neutral") return true;
            var specific = false;
            foreach (var rule in rules.Styles[style])
            {
                if (rule.Sources != null && !rule.Sources.Contains(source))
                {
                    if (rule.All.Length == 0) specific = true;
                    continue;
                }
                specific = true;
                if (Matches(rule,source)) return true;
            }
            return !specific && words.Contains(style);
        }
    }
}

