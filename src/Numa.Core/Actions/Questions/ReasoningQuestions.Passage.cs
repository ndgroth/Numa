using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed partial class Scene
{
    internal IReadOnlyList<PassageLead> Leads { get; set; } = [];
}

internal sealed record PassageLead(int Start,string Words,string? Category,HashSet<string> Terms);
public sealed record ReadingPrompt(string Kind,string Question,int Offset,string Excerpt,string Answer,
    string? ActionId=null,string? OtherActionId=null);

public static partial class ReasoningQuestions
{
    // Review an exact passage once, including chapters with no authored world.
    // These are prompts to examine an implication, never new facts or promises.
    [GeneratedRegex(@"(?<commitment>\b(?:promised (?:to|the [a-z]+ (?:i|he|she|they|that)|[a-z]+ (?:a|that|to|he|she|they|i))|undertook to|agreed to|owed|committed to|obliged to|due by|was to be paid|reservation|appointment)\b)|(?<contrast>\b(?:two versions|contradicted|inconsistent with|discrepancy|wrong (?:amount|time|name|date|number)|did not (?:match|agree|add up)|didn.t match|was supposed to (?:get|receive|have)|had not said|corrected (?:bill|statement|time|entry|figure))\b)|(?<condition>\b(?:unless|only if|only when|provided that|required|necessary|because|as long as|would have to|which meant|could(?: not|n.t) .{2,32} (?:until|without)|meant that|before .{2,32} could)\b)|(?<effect>\b(?:charged|deducted|meant losing|as a result|in return|therefore|otherwise|consequently|left him with|left her with|would cost|paid for)\b)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex ReadingSignal();

    private static IEnumerable<(int Start, string Words)> Sentences(string passage)
    {
        var quotes=SpeechAttribution.QuotationRanges(passage).Select(r=>r.GetOffsetAndLength(passage.Length)).ToArray();
        int q=0,start=0;
        while (start<passage.Length)
        {
            int end=passage.IndexOfAny(['.','!','?','\n'],start);
            if (end<0) break;
            int first=start;
            start=end+1;
            if (passage[end]!='.' || end-first is < 15 or > 239) continue;
            while (first<end && char.IsWhiteSpace(passage[first])) first++;
            while (q<quotes.Length && quotes[q].Offset+quotes[q].Length<=first) q++;
            if (first>=end || !char.IsUpper(passage[first]) || q<quotes.Length && quotes[q].Offset<=end ||
                first>=4 && passage.AsSpan(0,first).TrimEnd().EndsWith("Dr.")) continue;
            var line=passage[first..start];
            if (line.Any(char.IsControl) || line.IndexOfAny(['"','“','”','«','»','{','}'])>=0 ||
                line.EndsWith(" Dr.",StringComparison.Ordinal) || line.EndsWith(" Mr.",StringComparison.Ordinal) ||
                line.EndsWith(" Mrs.",StringComparison.Ordinal) ||
                end+1<passage.Length && char.IsDigit(passage[end+1])) continue;
            yield return (first, line);
        }
    }

    internal static void Index(Scene scene)
    {
        // SourceEntryOffset locates the encounter in a different passage.
        // A character's own evidence and its citations are local to this scene.
        if (scene.Ending || scene.Interventions.Count!=0 || scene.ViewpointId=="source-narrator" ||
            scene.ReplyReturn != null || scene.Id=="choose-viewpoint") return;
        var lines=new List<PassageLead>();
        var perKind=new Dictionary<string,int>();
        foreach (var (first,line) in Sentences(scene.Passage))
        {
            var signal=ReadingSignal().Match(line);
            string? category=signal.Groups["commitment"].Success ? "commitment" :
                signal.Groups["contrast"].Success ? "contradiction" :
                signal.Groups["condition"].Success ? "deduction" : signal.Success ? "consequence" : null;
            var count=perKind.GetValueOrDefault(category ?? "");
            if (count>=(category==null ? 40 : 6)) continue;
            var terms=Terms(line);
            terms.RemoveWhere(w=>w.Length<4 || w is "there" or "then" or "into" or "them" or "down" or "back" or
                "took" or "went" or "came" or "were" or "next" or "other" or "made" or "before" or "only" or "through" or
                "first" or "last" or "time" or "side" or "after" or "over" or "than" or "under" or "left" or "about" or
                "while" or "same" or "think" or "right" or "still" or "well" or "take" or "read" or "give" or
                "look" or "keep" or "stay" or "come" or "turn" or "make");
            if (terms.Count==0) continue;
            lines.Add(new(first,line,category,terms));
            perKind[category ?? ""]=count+1;
        }
        scene.Leads=lines;
    }

    public static IReadOnlyList<ReadingPrompt> Suggestions(BookEdition book,Reading state)
    {
        if (book.Id!=state.BookId || book.Edition!=state.Edition ||
            book.FindScene(state.SceneId)?.At(state) is not { } site || !ReaderIntentions.Available(site,state))
            return [];
        return new Review(book,site,state,StoryEngine.Available(book,state)).Prompts().ToArray();
    }

    private sealed partial class Review
    {
        private ReadingPrompt? Prompt(string category) => Prompts().FirstOrDefault(p=>p.Kind==category);

        public IEnumerable<ReadingPrompt> Prompts()
        {
            if (scene.Canonical.Leads.Count==0) yield break;
            var passage=SceneContinuity.Passage(scene,state);
            // A compiled use is a real action while this particular item is
            // accessible. A navigation label is never evidence of a decision.
            var uses = available.Where(a => a.ItemUpdate?.SourceId is { } source &&
                scene.ItemUses?.Any(u => u.ItemId == source && u.Label == a.Label) == true && Safe(a.Label));
            var choices=Actions().Where(a => !ReadingControls.Utility(a)).Concat(uses).DistinctBy(a => a.Id)
                .Select(a=>(Action:a,Words:Terms(a.Label),Minutes:WorldRules.Duration(scene,a))).ToArray();
            if (choices.Length==0) yield break;
            // A changed arrival may quote an earlier claim or embed it inside
            // a denial. Only retain sentences still stated in the visible text.
            var leads = scene.Canonical.Leads;
            if (passage != scene.Canonical.Passage)
            {
                var visible = leads.Select(l => l.Words).ToHashSet(StringComparer.Ordinal);
                visible.IntersectWith(Sentences(passage).Select(s => s.Words));
                leads = leads.Where(l => visible.Contains(l.Words)).ToArray();
            }
            var links=leads
                .SelectMany(l=>choices.Select(c=>(Line:l,c.Action,c.Minutes,Score:c.Words.Count(l.Terms.Contains))))
                .OrderByDescending(l=>l.Score).ThenBy(l=>l.Line.Start).ToArray();
            var shown=new HashSet<string>();
            // Use a real prerequisite the observer has already acquired.
            if (choices.Any(c=>c.Action.Requires.Count>0))
            {
                var facts=FactVisibility.ForPrompt(book,scene,state).Where(f=>Safe(f.Label)).ToDictionary(f=>f.Id);
                foreach (var link in links.Where(l=>l.Score>0 && l.Action.Requires.Count>0))
                {
                    var fact=link.Action.Requires.Select(k=>facts.GetValueOrDefault(k)).FirstOrDefault(f=>f!=null);
                    if (fact==null || !Safe(link.Line.Words)) continue;
                    string answer=$"{link.Line.Words}\n\nYou can act on this now. {fact.Label}\n{link.Action.Label}";
                    if (!Safe(answer)) continue;
                    shown.Add("deduction");
                    yield return new("deduction","What condition matters here?",link.Line.Start,link.Line.Words,
                        answer,link.Action.Id);
                    break;
                }
            }
            foreach (var item in links)
            {
                var (line,choice,minutes,score)=item;
                string? kind=line.Category;
                if (score>0 && minutes>0 && !shown.Contains("consequence") &&
                    choices.Any(c=>c.Minutes>0 && c.Minutes<minutes))
                {
                    var quicker=choices.Where(c=>c.Minutes>0 && c.Minutes<minutes).MinBy(c=>c.Minutes);
                    string comparison=$"{line.Words}\n\n“{choice.Label}” advances the clock by {minutes} min. "+
                        $"“{quicker.Action.Label}” saves {minutes-quicker.Minutes} min by comparison.";
                    if (Safe(comparison))
                    {
                        shown.Add("consequence");
                        yield return new("consequence","What would that cost in time?",line.Start,line.Words,
                            comparison,choice.Id,quicker.Action.Id);
                    }
                }
                if (kind==null && score>0) kind="opportunity";
                if (kind==null || shown.Contains(kind) || !Safe(line.Words)) continue;
                string? related=score>0 ? choice.Id : null;
                var (question,advice)=kind switch
                {
                    "opportunity"=>("What opportunity do I have?","You can follow up on this now."),
                    "deduction"=>("What condition matters here?","Check what the next step depends on."),
                    "commitment"=>("Which commitment is mentioned here?","Check the terms before counting on this arrangement."),
                    "contradiction"=>("What should I double check?","This detail is worth comparing with the earlier account."),
                    _=>("What consequence is already visible?","Consider the consequence already described.")
                };
                if (related!=null) advice+="\n"+choice.Label;
                var response=line.Words+"\n\n"+advice;
                if (!Safe(response)) continue;
                shown.Add(kind);
                yield return new(kind,question,line.Start,line.Words,response,related);
            }
        }
    }
}
