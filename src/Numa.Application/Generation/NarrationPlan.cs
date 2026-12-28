using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record VoiceSample(string Mode,int Samples,PassageStyle? Pattern,IReadOnlyList<string> Guidance)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,string>? Techniques { get; init; }
    // Surface features for the writer, never psychological facts or permissions.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Contrasts { get; init; }
}
public sealed record NarrationPlan(string Weight,int TargetWords,int MaxTokens,VoiceSample Voice)
{
    internal static NarrationPlan For(BookEdition book,Scene scene,Reading state,StoryAction action,string outcome,string baseline,
        NarrativeRhythm rhythm,bool learned)
    {
        var shape=NarrationPatterns.Shape(outcome);
        var weight=learned || action.To!=null && action.To!=scene.Id || shape.Sentences>=3 ? "consequential" :
            action.Quiet || shape.Words<=5 ? "brief" : "ordinary";
        int target=weight switch
        {
            "brief"=>Math.Clamp(shape.Words+2,4,16),
            "consequential"=>Math.Clamp(Math.Max(shape.Words,rhythm.TargetWords),15,120),
            _=>Math.Clamp(Math.Max(shape.Words,rhythm.TargetWords/2),8,55)
        };
        var sample=NarrationPatterns.Context(book,scene,state,baseline,outcome,rhythm.Pace);
        if (sample.Techniques is {} technique)
        {
            // A change of pace can change space for an event, never the event itself.
            target=technique.GetValueOrDefault("pace") switch
            {
                "compressed"=>Math.Max(8,target*2/3),
                "extended" when weight!="brief"=>Math.Min(150,target+Math.Clamp(target/3,8,30)),
                _=>target
            };
        }
        // Do not truncate a long, precise outcome or an attributed quotation.
        target=Math.Max(target,shape.Words);
        int limit=shape.Speech ? 1800 : Math.Clamp(256+Math.Max(outcome.Length,target*5),420,1800);
        return new(weight,target,limit,sample);
    }
}

// Measurements and the approved technique-only profile are the only material
// reused. No earlier text, other viewpoint or unplayed scene enters a prompt.
internal static partial class NarrationPatterns
{
    internal sealed record Structure(int Words,int Sentences,bool Speech);
    private static readonly ConditionalWeakTable<string,Structure> Shapes=new();
    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+",RegexOptions.CultureInvariant)]
    private static partial Regex Words();
    [GeneratedRegex(@"[.!?。！？]+(?:\s+|$)",RegexOptions.CultureInvariant)]
    private static partial Regex Stops();
    internal static Structure Shape(string text)=>Shapes.GetValue(text,t=>
        new(Words().Count(t),Math.Max(1,Stops().Count(t)),WritingContract.HasSpeech(t)));

    [GeneratedRegex(@"\b(laugh\w*|grin\w*|wit|jok\w*|ironi\w*|ridiculous|absurd\w*|rire|rit|riait|sourit|plaisant\w*|drôle|comique)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Comedy();
    [GeneratedRegex(@"\b(hush\w*|fear\w*|dread\w*|footsteps|sudden\w*|silence|silent\w*|tense|suspense|threat\w*|peur|soudain\w*|menace\w*|inquiet\w*)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Tension();
    [GeneratedRegex(@"\b(whisper\w*|tender\w*|embrac\w*|affection|intim\w*|caress\w*|fondly|tendre\w*|murmur\w*|chuchot\w*)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Closeness();

    private static string Mode(string text)
    {
        if(Tension().IsMatch(text))return "suspense";
        if(Closeness().IsMatch(text))return "intimacy";
        if(Comedy().IsMatch(text))return "humour";
        return WritingContract.HasSpeech(text)?"dialogue":"description";
    }

    internal static VoiceSample Context(BookEdition book,Scene scene,Reading state,string visible,string outcome,
        string pace,bool dialogue=false)
    {
        var tones=new List<string>(3);
        if (Tension().IsMatch(outcome) || Tension().IsMatch(visible)) tones.Add("suspense");
        if (Closeness().IsMatch(outcome) || Closeness().IsMatch(visible)) tones.Add("intimacy");
        if (Comedy().IsMatch(outcome) || Comedy().IsMatch(visible)) tones.Add("humour");
        var mode=dialogue?"dialogue":pace=="urgent" || tones is ["suspense",_,..] ? "suspense":Mode(outcome);
        if(mode=="description")mode=Mode(visible);
        var voice=book.NarrativeStyle?.Voice;
        IEnumerable<string> ForMode(string key) => (voice?.Guidance ?? []).Where(g=>
            g.StartsWith(key+" ",StringComparison.OrdinalIgnoreCase) ||
            g.StartsWith(key+":",StringComparison.OrdinalIgnoreCase) || key!="description" && Mode(g)==key);
        var guidance=tones.Count<2 ? ForMode(mode).Take(2).ToArray() :
            tones.Prepend(mode).Distinct().SelectMany(key=>ForMode(key).Take(1)).Distinct().Take(3).ToArray();
        var technique=scene.Direction is {} direction && state.SceneId==scene.Id && state.Branch==null &&
            scene.Interventions.Count==0 && ReadingWorld.Position(state)<0 &&
            visible.Contains(direction.Cue,StringComparison.Ordinal) &&
            SceneContinuity.Passage(scene,state).Contains(direction.Cue,StringComparison.Ordinal)
            ? direction.For(book,scene,state) : null;
        VoiceSample Sample(int count,PassageStyle? style) => new(mode,count,style,guidance)
            { Contrasts=tones.Count>1 ? tones : null, Techniques=technique };
        if(scene.Interventions.Count!=0 || state.Branch!=null || ReadingWorld.Position(state)>=0)
            return Sample(0,null);
        // Only prior, uncut authored outcomes for this actor. A player line,
        // detour, hidden report or generated paraphrase cannot train the profile.
        var passages=new List<string>();
        foreach(var turn in state.Turns.TakeLast(64).Reverse())
        {
            if(turn.Passage.Length is <24 or >2400 || book.FindScene(turn.FromSceneId) is not { Interventions.Count:0 } origin ||
                origin.ViewpointId!=scene.ViewpointId || !origin.Actions.Any(a=>a.Id==turn.ActionId && a.Passage==turn.Passage) ||
                passages.Contains(turn.Passage) || Mode(turn.Passage)!=mode)continue;
            passages.Add(turn.Passage);
            if(passages.Count==6)break;
        }
        if(visible.Length>=24 && Mode(visible)==mode && !passages.Contains(visible))passages.Insert(0,visible);
        return Sample(passages.Count,passages.Count==0?null:LiteraryReview.Measure(string.Join("\n",passages)));
    }
}

// A reviewer can reject a multi-sentence result because one number or
// explicit negative was lost. Keep the rest locally. Send only the index
// and category with the original evidence, then recheck the complete text.
internal sealed partial record SentenceRepair(int Index,int Start,int Length,string Reason,string Original)
{
    [GeneratedRegex(@"(?<=[.!?。！？])\s+(?=[\p{Lu}\p{Lo}\d])",RegexOptions.CultureInvariant)]
    private static partial Regex Boundary();
    [GeneratedRegex(@"\p{Nd}+(?:[.,:]\p{Nd}+)*",RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();
    [GeneratedRegex(@"\b(?:not|no|never|without|neither|cannot|pas|sans|jamais|aucune?|ni)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Negative();

    internal static bool QuantitiesMatch(string approved, string draft) =>
        Numbers().Matches(approved).Select(x => x.Value).SequenceEqual(Numbers().Matches(draft).Select(x => x.Value));

    // A compact statement of what remained can name both a form and
    // a material. Preserve that description while allowing a new verb,
    // article or position in the sentence. Do not copy a relative clause.
    [GeneratedRegex(@"\b(?:there (?:was|were|is|are)|il y (?:avait|a)) (?:a |an |the |un |une |des |le |la )?(?<detail>(?:[\p{L}-]+ ){1,3}?(?:of|de|du|des) [\p{L}-]+(?: [\p{L}-]+){0,2}?)(?:[.,!?;]|$| (?:where the|où la|où le|où les) (?<landmark>[\p{L}-]+)\b| (?:where|when|near|at|by|on|in|under|beside|où|sur|dans|sous|près)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ResultPhrase();

    internal sealed record FixedDescription(string Text, string? Landmark);
    internal static FixedDescription[] FixedDescriptions(string approved) =>
        ResultPhrase().Matches(approved).Select(m => new FixedDescription(m.Groups["detail"].Value,
            m.Groups["landmark"].Success ? m.Groups["landmark"].Value : null)).Distinct().Take(4).ToArray();

    internal static bool KeepsDescriptions(IReadOnlyList<FixedDescription> descriptions, string draft)
    {
        if (descriptions.Count == 0) return true;
        var sentences = Boundary().Split(draft).Select(s => " " + StoryEngine.NormalizeWords(s) + " ").ToArray();
        foreach (var detail in descriptions)
        {
            // Both "a row of tiles" and "tiles in a row" can preserve
            // the result. Unrelated fragments elsewhere cannot supply it.
            var groups = StoryEngine.NormalizeWords(detail.Text).Split([" of ", " de ", " du ", " des "], 2,
                StringSplitOptions.RemoveEmptyEntries);
            var reference = detail.Landmark == null ? null : " " + StoryEngine.NormalizeWords(detail.Landmark) + " ";
            if (!sentences.Any(s => (reference == null || s.Contains(reference, StringComparison.Ordinal)) &&
                groups.All(g => s.Contains(" " + g + " ", StringComparison.Ordinal)))) return false;
        }
        return true;
    }

    // A named instrument already present in the passage is easy for a
    // paraphrase to drop while preserving the apparent end result.
    // Constrain only short, explicit uses with corroborating visible text.
    [GeneratedRegex(@"\b(?:use|used|uses|using) (?:a|an|the|her|his|their|my|our) (?<tool>(?:[\p{L}-]+ ){0,2}?(?<noun>[\p{L}-]+)) to \p{L}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NamedInstrument();

    internal static bool PreservesMeans(string visible, string approved, string draft)
    {
        string? context = null, result = null;
        foreach (Match match in NamedInstrument().Matches(approved))
        {
            context ??= " " + StoryEngine.NormalizeWords(visible) + " ";
            if (!context.Contains(" " + StoryEngine.NormalizeWords(match.Groups["tool"].Value) + " ",
                StringComparison.Ordinal)) continue;
            result ??= " " + StoryEngine.NormalizeWords(draft) + " ";
            if (!result.Contains(" " + StoryEngine.NormalizeWords(match.Groups["noun"].Value) + " ",
                StringComparison.Ordinal)) return false;
        }
        return true;
    }

    internal static SentenceRepair? Locate(string approved,string draft)
    {
        if(WritingContract.HasSpeech(approved) || WritingContract.HasSpeech(draft))return null;
        var sentences=Boundary().Split(approved);
        var parts=Boundary().Split(draft);
        if(sentences.Length is <2 or >8 || sentences.Length!=parts.Length)return null;
        SentenceRepair? found=null;
        int offset=0;
        for(int i=0;i<parts.Length;i++)
        {
            var a=sentences[i];
            var b=parts[i];
            if(b.Length==0)return null;
            var start=draft.IndexOf(b,offset,StringComparison.Ordinal);
            if(start<0)return null;
            offset=start+b.Length;
            bool quantities=!QuantitiesMatch(a,b);
            if(!quantities && Negative().IsMatch(a)==Negative().IsMatch(b))continue;
            if(found!=null)return null;
            found=new(i,start,b.Length,quantities?"quantities":"explicit negative",draft);
        }
        return found;
    }
    internal string? Join(string replacement)=>Boundary().IsMatch(replacement) || WritingContract.HasSpeech(replacement)
        ? null : Original[..Start]+replacement+Original[(Start+Length)..];
}
