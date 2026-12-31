using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Intelligence;

internal sealed record QualitySample(int Revision,string Text,string Source,string? Speaker,bool Callback,bool HasConsequence);
internal sealed record LiteraryFinding(string Name,string Observation,string Guidance,int Occurrences);

// Advisory signals across delivered prose. Never echo examples, character
// identities or rejected text in a finding. No signal grants a new story fact.
internal static partial class LiteraryQuality
{
    private const int Window = 24, Characters = 2400, Words = 256;
    private sealed record Passage(string Text,string Original,string[] Tokens,string? Speaker,
        bool Callback,bool Consequence,int Drift);

    private static readonly string[][] Gestures =
    [
        ["nodded","nods","hocha la tête","hoche la tête","a hoché la tête"],
        ["shrugged","shrugs","haussa les épaules","hausse les épaules","a haussé les épaules"],
        ["sighed","sighs","soupira","soupire","poussa un soupir","pousse un soupir"],
        ["raised an eyebrow","raises an eyebrow","haussa un sourcil","hausse un sourcil"],
        ["took a deep breath","takes a deep breath","inspira profondément","inspire profondément"],
        ["clenched his fists","clenched her fists","clenched my fists","serra les poings","serre les poings"]
    ];

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    [GeneratedRegex(@"\b(?:little did (?:he|she|they|i|we) know|everything (?:was about to|would) change|nothing would ever be the same|the tension (?:was palpable|hung in the air)|the silence was deafening|sans (?:me|se|nous) douter (?:que|de ce qui)|tout allait changer|rien ne serait plus (?:jamais )?comme avant|la tension était palpable|le silence était assourdissant)\b", Options)]
    private static partial Regex Suspense();

    [GeneratedRegex(@"\b(?:(?:felt|feels|was|were|is|am) (?:so |very )?(?:angry|afraid|anxious|sad|nervous|guilty|ashamed|relieved|lonely) because|(?:this|that|it) (?:made|makes) (?:him|her|me|them) feel|(?:étais|était|est|suis|sentait|sentais|sens|sent) (?:très )?(?:triste|en colère|anxieu[xs]e?|nerveu[xs]e?|coupable|soulagée?|seule?) parce que|(?:avait|avais|a|ai) peur parce que)\b", Options)]
    private static partial Regex Explanation();

    private static string Clip(string text)
    {
        if (text.Length <= Characters) return text;
        return text[..(char.IsHighSurrogate(text[Characters-1]) ? Characters-1 : Characters)];
    }

    private static Passage Measure(QualitySample sample)
    {
        var text = Clip(sample.Text);
        var original = Clip(sample.Source);
        var words = StoryEngine.NormalizeWords(text).Split(' ',StringSplitOptions.RemoveEmptyEntries).Take(Words).ToArray();
        var source = StoryEngine.NormalizeWords(original);
        int drift = 0;
        // Compare like-sized, complete extracts. A single short reply or a
        // clipped chapter is weak evidence for any change of narrative voice.
        int sourceWords = source.Length == 0 ? 0 : 1 + source.Count(c => c == ' ');
        if (sample.Text.Length <= Characters && sample.Source.Length <= Characters &&
            words.Length is >= 18 and < Words && sourceWords is >= 18 and < Words &&
            Math.Max(words.Length,sourceWords) <= 2 * Math.Min(words.Length,sourceWords))
        {
            static int Sentences(string s) => Math.Max(1,s.Split(['.','!','?','…','\n'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Count(p => p.Any(char.IsLetter)));
            double written = (double)words.Length / Sentences(text);
            double authored = (double)sourceWords / Sentences(original);
            if (Math.Abs(written-authored) >= 8)
                drift = written > 2.2 * authored ? 1 : authored > 2.2 * written ? -1 : 0;
        }
        return new(" " + string.Join(' ',words) + " "," " + source + " ",words,
            string.IsNullOrWhiteSpace(sample.Speaker) ? null : sample.Speaker,sample.Callback,sample.HasConsequence,drift);
    }

    // Count at most one hit per passage. A refrain or gesture already in its
    // approved source should not instruct the writer to change that event.
    private static int Repeated(IEnumerable<string> keys) =>
        keys.GroupBy(k => k,StringComparer.Ordinal).Select(g => g.Count()).DefaultIfEmpty().Max();

    private static IEnumerable<string> Phrases(Passage p,int width,bool opening)
    {
        if (p.Tokens.Length < width || p.Text == p.Original) yield break;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i=0;i<=(opening ? 0 : p.Tokens.Length-width);i++)
        {
            var phrase = " " + string.Join(" ",p.Tokens,i,width) + " ";
            if (seen.Add(phrase) && !p.Original.Contains(phrase,StringComparison.Ordinal)) yield return phrase;
        }
    }

    internal static IReadOnlyList<LiteraryFinding> Evaluate(IReadOnlyList<QualitySample> samples,int dormantThreads)
    {
        var all = samples.TakeLast(Window).Where(s => s.Revision >= 0 && !string.IsNullOrWhiteSpace(s.Text))
            .DistinctBy(s => s.Revision).Select(Measure).Where(p => p.Tokens.Length > 0).ToArray();
        if (all.Length < 3) return [];
        var recent = all.TakeLast(12).ToArray();
        var prose = recent.Where(p => p.Speaker == null).ToArray();
        var spoken = all.Where(p => p.Speaker != null).ToArray();
        var results = new List<LiteraryFinding>();
        void Flag(int count,int threshold,string name,string observation,string guidance)
        {
            if (count >= threshold) results.Add(new(name,observation,guidance,count));
        }

        var gestures = Gestures.Max(group => prose.Count(p => group.Any(g => p.Text.Contains(" "+g+" ",StringComparison.Ordinal))
            && !group.Any(g => p.Original.Contains(" "+g+" ",StringComparison.Ordinal))));
        Flag(gestures,3,"Repeated gestures","Several passages add the same gesture.",
            "Leave out habitual gestures unless the approved outcome requires them.");
        Flag(prose.Count(p => Suspense().IsMatch(p.Text) && !Suspense().IsMatch(p.Original)),2,
            "Forced suspense","Several passages add a stock warning or a declaration of tension.",
            "Let the present detail carry tension. Avoid predicting what comes next.");
        Flag(prose.Count(p => Explanation().IsMatch(p.Text) && !Explanation().IsMatch(p.Original)),2,
            "Explained emotion","Several passages supply an explanation for a feeling.",
            "Keep explicit feelings and reasons only where the evidence supports them.");

        var drift = all.Where(p => p.Drift != 0).GroupBy(p => (p.Speaker,p.Drift))
            .Select(g => g.Count()).DefaultIfEmpty().Max();
        Flag(drift,3,"Voice drift","Sentence lengths repeatedly depart from the source in the same direction.",
            "Follow the approved prose’s sentence rhythm and clause lengths.");
        var shared = spoken.SelectMany(p => Phrases(p,4,true).Select(key => (key,p.Speaker)))
            .GroupBy(x => x.key).Select(g => g.GroupBy(x => x.Speaker).Where(s => s.Count() >= 2).ToArray())
            .Where(s => s.Length >= 2).Select(s => s.Sum(v => v.Count())).DefaultIfEmpty().Max();
        Flag(shared,4,"Similar voices","Different speakers repeatedly use the same added opening.",
            "Follow each speaker’s established diction. Preserve any fixed quotations exactly.");
        var dialogue = spoken.Where(p => p.Tokens.Length >= 5 && p.Text != p.Original)
            .GroupBy(p => (p.Speaker,p.Text)).Select(g => g.Count()).DefaultIfEmpty().Max();
        Flag(dialogue,3,"Repeated dialogue","A speaker repeats a whole added line.",
            "Avoid echoing earlier replies unless the approved words require it.");

        int openings = Repeated(prose.SelectMany(p => Phrases(p,4,true)));
        int phrases = Repeated(prose.SelectMany(p => Phrases(p,6,false)));
        Flag(openings,3,"Repeated openings","Several passages begin with the same added words.",
            "Vary the opening clause while keeping the same actor, event and viewpoint.");
        if (openings < 3 || phrases > openings)
            Flag(phrases,3,"Repeated phrasing","Several passages reuse a stretch of added prose.",
                "Vary the phrasing around required names, terms and quotations.");

        var tail = recent.TakeLast(8).ToArray();
        int callbacks = tail.Count(p => p.Callback);
        Flag(callbacks,Math.Max(4,(tail.Length+1)/2),"Frequent callbacks","Recent passages often refer back to earlier events.",
            "Stay with the current event unless a return to the past is essential.");
        if (tail.Length >= 6 && callbacks == 0)
            Flag(dormantThreads,2,"Dormant threads","Several open threads have been quiet through recent passages.",
                "Recall an unresolved detail only if it is already visible and relevant here.");
        var repeated = Repeated(tail.Where(p => !p.Consequence && !p.Callback && p.Speaker == null &&
                p.Tokens.Length is >= 2 and <= 24).Select(p => p.Original.Length > 2 ? p.Original : p.Text));
        Flag(repeated,3,"Repeated actions","A short action recurs without a recorded consequence.",
            "Keep recurring actions concise. Do not invent a consequence to distinguish them.");
        return results.ToArray();
    }
}
