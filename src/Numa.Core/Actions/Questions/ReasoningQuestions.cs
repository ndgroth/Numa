using System.Text.RegularExpressions;

namespace Numa.Core;

// Reader questions are resolved from this viewpoint's evidence. They use the
// normal recall turn so replay needs neither a model nor a speculative turn.
public static partial class ReasoningQuestions
{
    private const string Unknown = "There isn’t enough evidence to settle that yet.";
    private sealed record Answer(string Text,string? Focus=null)
    {
        public int? Revision { get; init; }
    }

    public static (StoryAction Action,Reading State)? Ask(BookEdition book,Reading state,string request,
        IReadOnlyList<StoryAction>? available=null)
    {
        if (state.Edition!=book.Edition || state.BookId!=book.Id ||
            request.Length is < 3 or > 300 || request.Any(char.IsControl) ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene,state))
            return null;
        var text=StoryEngine.MatchText(request);
        var deadline = DeadlineQuestion.Parse(text, request);
        var exchange = ExchangeQuestion.Parse(text);
        if ((deadline == null && exchange == null && !Question().IsMatch(text)) || ReaderIntentions.IsControl(request)) return null;
        // A question directed back to a live witness belongs to the
        // conversation. After reviewing a finding, it refers to that result.
        if (state.Turns.LastOrDefault()?.ActionId!=CharacterRecall.ActionId &&
            EvidenceDialogue.Target(scene,state,request)!=null) return null;
        var view=new Review(book,scene,state,available ?? StoryEngine.Available(book,state));
        // A basic upload has the same passages and live actions as a richer
        // edition. Only answer its exact evidence prompts. Advanced questions
        // still require the appropriate edition format.
        var reply = book.FormatVersion < 22
            ? view.Prompts().FirstOrDefault(p => StoryEngine.MatchText(p.Question) == text) is { } prompt
                ? new Answer(prompt.Answer) : null
            : deadline is { } question ? view.DeadlineAnswer(question) :
            exchange is { } conversation ? view.SpokenAnswer(conversation) : view.Resolve(text);
        if (reply == null) return null;
        var action=new StoryAction
        {
            Id=CharacterRecall.ActionId,Label="Consider the evidence",IsReaderControl=true,
            ReviewKey=reply.Focus, ReviewFocus=reply.Revision,Passage=view.Safe(reply.Text) ? reply.Text : Unknown
        };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    [GeneratedRegex(@"^(?:what|when|where|why|which|who|how|could|can|would|will|do|does|did|is|are|might|any|suppose|remind|explain|show me|check whether|have|has .+ been reliable|was|were|am|and|so|compare ways)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Question();

    [GeneratedRegex(@"\b(?:wait|waited|waiting|delay|delayed|stay|stayed|hold off|put it off)(?: for)? (?:(?:until |till |to )?(?<day>tomorrow|the next day)|(?<amount>\d{1,4}|a|an|one|two|three|four|five|ten|fifteen|thirty) (?<unit>minute|hour|day|min)s?)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex WaitQuestion();

    private static HashSet<string> Terms(string words) =>
        CharacterRecall.SignificantWords(words).Select(word=>word switch
        {
            "paid" or "pay" or "paidday" or "wage" or "wages" or "salary" or "earn" or "earnings" or "income" => "pay",
            "weekly" or "week" => "week",
            "depart" or "departed" or "leave" or "left" or "departure" or "sailed" or "sailing" => "depart",
            "actually" or "actual" or "really" or "real" or "corrected" or "true" or "right" or "tell" or
            "evidence" or "can" or "could" or "would" or "please" or "these" or "those" or "both" or "explain" or
            "much" or "many" or "does" or "makes" or "make" or "sense" or "any" or "our" or "which" or "wait" or
            "after" or "again" or "help" or "understand" or "show" or "think" or "should" or "know" => "",
            _ => word
        }).Where(w=>w.Length>0).Take(32).ToHashSet(StringComparer.Ordinal);

    private sealed partial class Review(BookEdition book,Scene scene,Reading state,IReadOnlyList<StoryAction> available)
    {
        private string Actor => scene.ViewpointId;
        public bool Safe(string line) => line.Length is > 0 and <=2400 && PassageSafety.Allows(book,scene,state,line);
        private IEnumerable<StoryAction> Actions() => available.Where(a=>!a.IsIncidental && !a.IsReaderControl &&
            scene.Actions.Any(x=>x.Id==a.Id) && Safe(a.Label)).Take(32);

        public Answer? Resolve(string text)
        {
            if (text.StartsWith("what ",StringComparison.Ordinal) || text.StartsWith("suppose ",StringComparison.Ordinal) ||
                text.StartsWith("would ",StringComparison.Ordinal) || text.StartsWith("could ",StringComparison.Ordinal))
            {
                var match=WaitQuestion().Match(text);
                if (match.Success) return Forecast(match);
            }
            if (TimingAnswer(text) is { } timing) return timing;
            if (book.FormatVersion>=23 && (text.Contains("way") || text.Contains("alternative") ||
                text.Contains("options") || text.StartsWith("how can i ") || text.StartsWith("how else can i ")) &&
                GoalPlanning.CompareMethods(book,scene,state,text,available) is { Count:>0 } routes)
                return new(GoalPlanning.DescribeMethods(routes));
            if (text.Contains("another way") || text.Contains("other way") || text.Contains("alternative") ||
                text.StartsWith("what else can i do") || text.StartsWith("what else could i try"))
                return Alternatives(text);
            if (text is "what changed because of that" or "what did that change" or "what was the consequence" or
                "what did my last decision change" or "what are the consequences")
                return new(Join(DecisionAnalysis.ObservedCauses(book,state).Take(3),
                    "There is no observed consequence I can trace back to that decision yet."));
            if (text is "what is due next" or "what s due next" or "when is my next deadline" or
                "what is my next deadline" or "which commitment is due first")
                return new(Obligations().FirstOrDefault(d => d.Deadline >= state.Minute).Text ??
                    "I have no upcoming commitment with a known deadline.");
            if (CommitmentAnswer(text) is { } commitment) return commitment;
            if (MailAnswer(text) is { } mail) return mail;
            if (ConversationAnswer(text) is { } conversation) return conversation;
            if (AccountAnswer(text) is { } account) return account;
            if (text is "what did i overhear" or "what have i overheard" or "what did i only partly hear" or
                "what did i miss hearing" or "which words did i catch" or "who was speaking out of earshot")
            {
                var speech = SocialDynamics.Overheard(book,scene,state);
                var selected = text switch
                {
                    "what did i overhear" or "what have i overheard" => speech.Where(h => h.Kind == "overheard-speech"),
                    "who was speaking out of earshot" => speech.Where(h => h.Kind == "visible-exchange"),
                    "which words did i catch" => speech.Where(h => h.Kind == "speech-fragment"),
                    _ => speech.Where(h => h.Kind != "overheard-speech")
                };
                return new(Join(selected.Take(8).Reverse().Select(h => h.Note),"I don't recall hearing anything like that."));
            }
            if (text is "what promises are outstanding" or "what do i need to remember")
                return new(Join(ReadingReview.Commitments(book,scene,state).Select(c=>c.Text),
                    Prompt("commitment")?.Answer ?? "I have no outstanding commitment I can verify."));
            if (text is "what am i overlooking" or "what did i miss" or "am i missing anything" or
                "what am i missing" or "what should i check" or "is there anything i missed" or "what have i missed")
            {
                var due=Obligations().FirstOrDefault();
                if (due.Text!=null) return new(due.Text);
                if (CorrectionHistory.Visible(book,scene,state).FirstOrDefault() is { } outstanding)
                    return new(outstanding);
                var issues=Findings().FirstOrDefault(e=>e.SceneId==scene.Id && e.Kind=="claim" && e.State!="supported");
                if (issues!=null) return Explain(issues,true);
                return new(Prompts().FirstOrDefault()?.Answer ?? Alternatives("").Text);
            }
            if (text is "what opportunity do i have" or "what could i do about that" or
                "what could i miss here" or "what is still possible")
                return new(Prompt("opportunity")?.Answer ?? Alternatives("").Text);
            if (text is "what condition matters here" or "what follows from this" or "what does that imply here")
                return new(Prompt("deduction")?.Answer ?? Unknown);
            if (text is "what should i double check" or "what seems inconsistent here")
                return new(Prompt("contradiction")?.Answer ?? CompareAccounts() ?? Unknown);
            if (text is "what consequence is already visible") return new(Prompt("consequence")?.Answer ?? Unknown);
            if (text is "what would that cost in time" or "how much time do these choices take")
                return new(Prompts().FirstOrDefault(p=>p.OtherActionId!=null)?.Answer ?? Join(Actions()
                    .Where(a=>WorldRules.Duration(scene,a)>0).Take(4)
                    .Select(a=>$"{a.Label} · {WorldRules.Duration(scene,a)} min"),Unknown));
            if (text is "which commitment is mentioned here") return new(Prompt("commitment")?.Answer ?? Unknown);
            bool both=text.Contains("both") && (text.Contains("true") || text.Contains("right") ||
                text.Contains("correct") || text.Contains("agree") || text.Contains("fit")) ||
                text is "do those statements conflict" or "do the accounts agree" or "are they consistent";
            bool explain=text is "why" or "how do i know" or "how do you know" or "why is that" or "what makes you say that" or
                "how do i know that" or "how did you work that out" or "what is that based on" or "where did that come from" ||
                text.Contains("make sense") || text.Contains("add up") || text.Contains("support that");
            bool follow=both || explain || text is "is that true" or "does that follow" or "can i trust that" or "are you sure";
            var terms=Terms(text);
            if (follow) terms.ExceptWith(["statements","claims","comments","accounts","reports","they","those",
                "sides","consistent","did","agree","fit","conflict","add","actually","correct",
                "you","your","sure","trust","say","work","out","based","come","support","makes","two","are"]);
            if (!follow && (terms.Count==0 || text.StartsWith("how can i ") || text.StartsWith("can i finish ") ||
                text.StartsWith("how do i ") || text.StartsWith("what if ") || text.StartsWith("why can t "))) return null;
            var known=Findings().Where(e=>!both || e.Kind=="claim").ToArray();
            if (both && known.Length==0) return new(CompareAccounts(terms) ?? Unknown);
            if (follow && terms.Count==0)
            {
                var last=state.Turns.LastOrDefault();
                var focus=last is { ActionId:CharacterRecall.ActionId } && last.FromSceneId==scene.Id ? last : null;
                var selected=known.FirstOrDefault(e=>e.Revision==focus?.ReviewFocus && e.Key==focus?.ReviewKey ||
                    e.Detail==focus?.Passage) ?? (focus?.ReviewKey!=null && !both ? null : known.FirstOrDefault());
                if (selected!=null) return Explain(selected,explain || both);
                return new(CompareAccounts() ?? Prompt("contradiction")?.Answer ?? Unknown);
            }
            var matches=known.Select(e=>(Item:e,Score:Score(e,terms))).Where(m=>m.Score>0)
                .OrderByDescending(m=>m.Score).Take(2).ToArray();
            if (matches.Length==0) return follow ? new(CompareAccounts(terms) ?? Unknown) : null;
            if (matches.Length==2 && matches[0].Score==matches[1].Score)
                return new("More than one conclusion fits. Which subject do you mean?");
            return Explain(matches[0].Item,explain || text.StartsWith("why "));
        }

        private int Score(CharacterExperience entry,HashSet<string> terms)
        {
            var names=Terms(entry.Detail!);
            var rules=book.FindScene(entry.SceneId)?.World?.Reality;
            var aliases=rules?.Calculations?.FirstOrDefault(c=>c.ActorId==Actor && c.Key==entry.Key)?.Queries ??
                rules?.Claims?.FirstOrDefault(c=>c.ActorId==Actor && c.Key==entry.Key)?.Queries ?? [];
            foreach (var phrase in aliases) names.UnionWith(Terms(phrase));
            int score=terms.Count(names.Contains);
            return score>=2 || score==1 && terms.Count==1 && !terms.Contains("time") ? score : 0;
        }

        private IEnumerable<CharacterExperience> Findings() =>
            state.ExperienceHistory.AsEnumerable().Reverse().Take(512).Where(e=>e.ActorId==Actor &&
                e.Revision<=state.Revision && e.Minute<=state.Minute && e.Kind is "claim" or "calculation" or "deduction")
                .DistinctBy(e=>(e.SceneId,e.Key)).Where(e=>e.Detail!=null && e.State!="unknown" &&
                    !(e.Expires<=state.Minute) && Safe(e.Detail)).Take(24);

        private Answer Explain(CharacterExperience entry,bool reasons)
        {
            var site=book.FindScene(entry.SceneId);
            if (site==null || entry.Kind!="deduction" && !CharacterReality.Verifies(site,state,entry)) return new(Unknown);
            var lines=new List<string>();
            if (entry.Kind=="claim")
                lines.Add(entry.State switch
                {
                    "supported"=>"The evidence supports all parts.",
                    "contradicted"=>"The evidence contradicts each part.",
                    "mixed"=>"Only part of the account holds up.",
                    "selective"=>"The retelling leaves something out.",
                    "disputed"=>"The evidence conflicts.",
                    _=>"There is still an open question."
                });
            if (entry.State=="tentative") lines.Add("This is still a possibility.");
            lines.Add(entry.Detail!);
            if (reasons)
            {
                var evidence=CharacterReality.EvidenceKeys(site,state,Actor,entry.Key);
                foreach (var key in evidence)
                {
                    var item=state.ExperienceHistory.FindLast(e=>e.ActorId==Actor && e.Key==key &&
                        e.Revision<=state.Revision && e.Minute<=state.Minute && e.Kind is "impression" or "report");
                    if (item?.Detail is { } line && !(item.Expires<=state.Minute) && Safe(line) && lines.Count<8)
                        lines.Add(line);
                }
            }
            return new(Join(lines,Unknown),entry.Key) { Revision=entry.Revision };
        }

        private string? CompareAccounts(HashSet<string>? subject=null)
        {
            foreach (var group in AccountReview.Entries(book,scene,state).Where(e=>e.Supporting)
                .GroupBy(e=>e.Row.Topic))
            {
                if (subject?.Count>0 && !Terms(group.Key).Overlaps(subject)) continue;
                var first = group.FirstOrDefault(e=>e.Rival!=null) ?? group.First();
                var a = first.Memory;
                var b = first.Rival ?? group.Skip(1).FirstOrDefault()?.Memory;
                if (b == null) continue;
                string result=StatementMeaning.Compare(a.Item,b.Item,
                    StatementMeaning.SharedDays(a.PaidDaysPerWeek,b.PaidDaysPerWeek)) switch
                {
                    ClaimRelation.Equivalent=>"They make the same claim.",
                    ClaimRelation.Compatible=>"They could both be true.",
                    ClaimRelation.Contradictory when KnowledgeHistory.ObservedMinute(state,a)==KnowledgeHistory.ObservedMinute(state,b)
                        =>"They conflict at the same time.",
                    ClaimRelation.Contradictory=>"The accounts differ. Check when each observation was made.",
                    _=>Unknown
                };
                return Join([result,a.Item,b.Item],Unknown);
            }
            return null;
        }

        private string Join(IEnumerable<string> lines,string fallback)
        {
            var selected = new List<string>();
            int remaining = 2400;
            foreach (var line in lines.Where(Safe).Distinct().Take(8))
            {
                if (line.Length > remaining) break;
                selected.Add(line);
                remaining -= line.Length + 2;
            }
            return selected.Count == 0 ? fallback : string.Join("\n\n",selected);
        }
    }
}
