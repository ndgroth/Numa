using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record VoiceSample(string Mode,int Samples,PassageStyle? Pattern,IReadOnlyList<string> Guidance);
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
        // Do not truncate a long, precise outcome or an attributed quotation.
        target=Math.Max(target,shape.Words);
        int limit=shape.Speech ? 1800 : Math.Clamp(256+Math.Max(outcome.Length,target*5),420,1800);
        return new(weight,target,limit,NarrationPatterns.Context(book,scene,state,baseline,outcome,rhythm.Pace));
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
        if(Comedy().IsMatch(text))return "humour";
        if(Closeness().IsMatch(text))return "intimacy";
        if(Tension().IsMatch(text))return "suspense";
        return WritingContract.HasSpeech(text)?"dialogue":"description";
    }

    internal static VoiceSample Context(BookEdition book,Scene scene,Reading state,string visible,string outcome,
        string pace,bool dialogue=false)
    {
        var mode=dialogue?"dialogue":pace=="urgent"?"suspense":Mode(outcome);
        if(mode=="description")mode=Mode(visible);
        var voice=book.NarrativeStyle?.Voice;
        var guidance=(voice?.Guidance ?? []).Where(g=>g.StartsWith(mode+" ",StringComparison.OrdinalIgnoreCase) ||
            g.StartsWith(mode+":",StringComparison.OrdinalIgnoreCase) || mode!="description" && Mode(g)==mode)
            .Take(2).ToArray();
        if(scene.Interventions.Count!=0 || state.Branch!=null || ReadingWorld.Position(state)>=0)
            return new(mode,0,null,guidance);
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
        return new(mode,passages.Count,passages.Count==0?null:LiteraryReview.Measure(string.Join("\n",passages)),guidance);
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
