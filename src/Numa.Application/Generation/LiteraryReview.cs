using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record PassageStyle(int TypicalSentence,int LongerSentence,int ClauseBreaksPerHundred,
    int SpeechPercent,int VocabularyPercent);
public sealed record LiteraryReport(bool Repeated,bool RegisterShift,int SharedPhrases,PassageStyle Candidate);

public static partial class LiteraryReview
{
    private static readonly ConditionalWeakTable<Scene,PassageStyle> Styles=new();
    private static readonly SemaphoreSlim Warming=new(2);
    private static readonly ConditionalWeakTable<Scene,object> Warmed=new();

    [GeneratedRegex(@"[\p{L}\p{N}\p{M}]+",RegexOptions.CultureInvariant)]
    private static partial Regex Words();
    [GeneratedRegex(@"[.!?。！？…\n]+",RegexOptions.CultureInvariant)]
    private static partial Regex Breaks();

    public static PassageStyle Measure(string value)
    {
        var text=value[..Math.Min(value.Length,8000)];
        var sentences=Breaks().Split(text).Select(s=>Words().Count(s)).Where(n=>n>0).Order().ToArray();
        var terms=Words().Matches(text).Select(m=>m.Value).Take(256).ToArray();
        var spoken=SpeechAttribution.QuotationRanges(text).Sum(span=>span.GetOffsetAndLength(text.Length).Length);
        return new(sentences.Length==0 ? 0 : sentences[sentences.Length/2],
            sentences.Length==0 ? 0 : sentences[(sentences.Length-1)*9/10],
            text.Count(c=>c is ',' or '—' or ';' or ':' or '，')*100/Math.Max(1,sentences.Sum()),
            spoken*100/Math.Max(1,text.Length),terms.Distinct(StringComparer.OrdinalIgnoreCase).Count()*100/Math.Max(1,terms.Length));
    }

    public static PassageStyle Profile(Scene scene,Reading state)
    {
        if (state.Branch!=null || ReadingWorld.Position(state)>=0 || scene.Interventions.Count!=0)
            return Measure("");
        if (state.Environment!=null || scene.Arrivals.Count!=0 || scene.LocationClaims.Count!=0 || scene.SituationClaims.Count!=0)
            return Measure(SceneContinuity.Passage(scene,state));
        return Styles.GetValue(scene,s=>Measure(s.Passage));
    }

    // Only reusable static preparation belongs here. No prompts, private saves,
    // future passages or unselected outcomes leave the process.
    public static void Prepare(PublishedBook book,Scene current,IReadOnlyList<ChoiceCard> menu)
    {
        if (current.Ending || current.Interventions.Count!=0 || Warmed.TryGetValue(current,out _) || !Warming.Wait(0)) return;
        var ids=menu.Take(2).Select(c=>c.Id).ToHashSet(StringComparer.Ordinal);
        var scenes=current.Actions.Where(a=>ids.Contains(a.Id) && a.To!=null)
            .Select(a=>book.Book.FindScene(a.To!)).OfType<Scene>().Prepend(current)
            .Where(s=>s.Interventions.Count==0).Take(3).ToArray();
        Warmed.GetValue(current,_=>new());
        _=Task.Run(()=>
        {
            try
            {
                book.Guide.Prepare(scenes.Select(s=>s.Id));
                foreach (var scene in scenes) Styles.GetValue(scene,s=>Measure(s.Passage));
                // Precompute only public shape data for the two likely choices.
                // This work cannot reserve credits, advance time or commit text.
                foreach(var action in current.Actions.Where(a=>ids.Contains(a.Id)).Take(2))
                    NarrationPatterns.Shape(action.Passage);
            }
            finally { Warming.Release(); }
        });
    }

    private static IEnumerable<string> Phrases(string text)
    {
        var words=Words().Matches(text.ToLowerInvariant()).Select(w=>w.Value).Take(400).ToArray();
        for (int i=0;i+6<=words.Length;i++) yield return string.Join(" ",words,i,6);
    }

    // Keep recurring names, precise terms and short necessary phrases. A change
    // in case, line breaks or punctuation alone is not new narration.
    internal static string? CopyReason(string text,string approved)
    {
        if (text == approved.Trim()) return "verbatim";
        var source = StoryEngine.MatchText(approved);
        return source.Length>0 && StoryEngine.MatchText(text)==source ? "cosmetic" : null;
    }

    // A turn rewrite may vary sentence structure but cannot become a
    // continuation. Keep this bound specific to action narration, separate
    // from the deliberately longer expansion and treatment modes.
    internal static int ActionWordLimit(string approved, NarrationPlan plan) =>
        Math.Max(16, Math.Max(2 * NarrationPatterns.Shape(approved).Words, plan.TargetWords + 4));

    internal static string? ActionDrift(string text, string approved, string visible, string previous, int limit)
    {
        if (NarrationPatterns.Shape(text).Words > limit) return "overlong";
        // A whole clause copied out of the setup can slip through a
        // paragraph-level repetition check when the rest is fresh. Exempt
        // any phrasing the author deliberately carried into this action.
        var source = Phrases(approved).ToHashSet(StringComparer.Ordinal);
        var background = Phrases(visible).ToHashSet(StringComparer.Ordinal);
        if (visible != previous) background.UnionWith(Phrases(previous));
        background.ExceptWith(source);
        if (background.Count > 0 && Phrases(text).Any(background.Contains)) return "repetition";
        if (source.Count > 0 && (" " + StoryEngine.NormalizeWords(text) + " ").Contains(
            " " + StoryEngine.NormalizeWords(approved) + " ", StringComparison.Ordinal)) return "verbatim";
        return null;
    }

    // A listener without shared evidence cannot claim a previous exchange.
    // An open question about the past makes no such assertion.
    [GeneratedRegex(@"^(?:you (?:ve |have )?(?:mentioned|said|told me) (?:it|that|this) (?:before|earlier|already)|you (?:ve |have )?already (?:told me|said|mentioned)|we (?:ve |have )?(?:already (?:discussed|talked about)|talked about (?:this|that) before)|vous m en avez déjà parlé|tu m en as déjà parlé)\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SharedClaim();

    [GeneratedRegex(@"\b(?:(?:the \p{L}+|that|as|what) we (?:discussed|agreed|planned|talked about)|our (?:earlier|last|previous) conversation|notre (?:dernière|précédente) conversation)\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AssumedConversation();

    internal static bool ClaimsPriorExchange(string line) =>
        line.Split(['.', '!', ';', '…'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(s =>
            {
                var words = StoryEngine.NormalizeWords(s);
                return AssumedConversation().IsMatch(words) || !s.EndsWith('?') && SharedClaim().IsMatch(words);
            });

    // Prose matching deliberately tolerates short phrases. In dialogue a
    // whole repeated line can be short enough to evade that check.
    internal static bool RepeatsReply(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<CharacterMemory> recent, string words, string line)
    {
        var answers = recent.Where(m => m.Kind == "heard-from").TakeLast(12).ToArray();
        if (answers.Length == 0) return false;
        var last = answers[^1];
        if (!StoryEnvironment.French(book) && last.SceneId == scene.Id &&
            StoryEngine.NormalizeWords(line) == StoryEngine.NormalizeWords(last.Item))
        {
            var prompt = StoryEngine.NormalizeWords(words);
            if (AsksForRepeat(prompt)) return false;
            var question = recent.LastOrDefault(m => m.Revision == last.Revision && m.Kind == "said-to");
            if (question != null && prompt != StoryEngine.NormalizeWords(question.Item) && Words().Count(line) >= 3)
                return true;
        }
        return Evaluate(Profile(scene,state),line,answers.Select(m => m.Item)).Repeated;
    }

    internal static bool RequestsRepetition(string words) => AsksForRepeat(StoryEngine.NormalizeWords(words));

    private static bool AsksForRepeat(string text)
    {
        foreach (var prefix in new[] { "could you ", "can you ", "would you ", "please " })
            if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text[prefix.Length..];
        if (text.EndsWith(" please", StringComparison.Ordinal)) text = text[..^7];
        return text is "again" or "repeat that" or "say that again" or "repeat yourself" or "repeat what you said";
    }

    // Avoid rejecting an intentional recurring line supplied by the edition.
    public static LiteraryReport Evaluate(PassageStyle profile,string candidate,IEnumerable<string> history,string approved="")
    {
        var previous=history.TakeLast(12).Select(s=>s[..Math.Min(s.Length,3000)]).ToArray();
        var phrases=Phrases(candidate).Except(Phrases(approved)).Distinct().ToHashSet();
        var hits=phrases.Count==0 ? 0 : previous.SelectMany(Phrases).Distinct().Count(phrases.Contains);
        var normalized=StoryEngine.MatchText(candidate);
        var repeated=normalized.Length>=24 && normalized!=StoryEngine.MatchText(approved) &&
            previous.Any(s=>StoryEngine.MatchText(s)==normalized) ||
            hits>=3 && hits*2>=phrases.Count ||
            // A recurring objective or proper name can appear in otherwise
            // different passages. Require substantial overlap with this draft.
            hits>0 && hits*3>=phrases.Count && previous.Count(s=>Phrases(s).Any(phrases.Contains))>=3;
        var style=Measure(candidate);
        var shifted=profile.TypicalSentence>=5 && normalized.Length>180 &&
            (style.TypicalSentence>Math.Max(35,profile.LongerSentence*3) || style.LongerSentence*4<profile.TypicalSentence);
        return new(repeated,shifted,hits,style);
    }

    internal static IEnumerable<string> History(BookEdition book,Scene scene,Reading state) =>
        state.Turns.TakeLast(12).Where(t=>book.FindScene(t.FromSceneId)?.ViewpointId==scene.ViewpointId &&
            t.ActionId!="reader:instruction").Select(t=>t.Passage);
}
