namespace Numa.Core;

public sealed record ReplyPolicy(string Outcome = "answered")
{
    public string? Form { get; init; }
    public string? After { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = [];

    internal bool IsValid() =>
        Outcome is "answered" or "partial" or "deferred" or "evaded" or "refused" &&
        Form is null or "who" or "when" or "where" or "why" or "how" or "what" or "whether" or "request" &&
        After is null or "pending" or "partial" or "deferred" or "evaded" &&
        Aliases is { Count: <= 8 } && Aliases.All(alias=>alias is { Length: > 0 and <= 100 } &&
            alias == alias.Trim() && !alias.Any(char.IsControl) && alias.Any(char.IsLetterOrDigit));
}

public static partial class SocialDynamics
{
    private static bool Open(SocialChange question) =>
        question.Response is "pending" or "partial" or "deferred" or "evaded";

    internal static Reading Ask(Reading state, Scene scene, string target, string topic, string form)
    {
        var question = new SocialChange(state.Revision,scene.Id,topic,scene.ViewpointId,target,"question")
            { Minute=state.Minute, Detail=form, Response="pending" };
        return state with { SocialHistory=[..state.SocialHistory,question] };
    }

    private static SocialChange? PreviousQuestion(Reading state, string viewer, string target, string topic,string? form) =>
        state.SocialHistory.FindLast(s=>s.Kind == "question" && s.ActorId == viewer && s.SubjectId == target &&
            s.Key == topic && s.Detail == form && s.Revision < state.Revision);

    // Replace only this turn's provisional receipt. A fork keeps the previous
    // question status and the original order of the dialogue.
    private static Reading Answered(Reading state, SocialChange question, string status)
    {
        var history = new List<SocialChange>(state.SocialHistory);
        var index = history.LastIndexOf(question);
        history[index] = question with { Response=status };
        return state with { SocialHistory=history };
    }

    private static string QuestionForm(string words) =>
        StoryEngine.NormalizeWords(words).Split(' ',2)[0] switch
        {
            "who" or "whose" or "qui" => "who",
            "when" or "quand" => "when",
            "where" or "où" => "where",
            "why" or "pourquoi" => "why",
            "how" or "comment" or "combien" => "how",
            "what" or "which" or "que" or "quoi" or "quel" or "quelle" or "quels" or "quelles" => "what",
            _ => words.EndsWith('?') ? "whether" : "request"
        };

    internal static int Mention(string words, string topic)
    {
        var name = StoryEngine.NormalizeWords(topic);
        var space = name.IndexOf(' ');
        if (space > 0 && name[..space] is "the" or "a" or "an" or "le" or "la" or "les" or "l" or "un" or "une")
            name = name[(space+1)..];
        return name.Length == 0 ? -1 : words.IndexOf(" " + name + " ", StringComparison.Ordinal);
    }

    // Only the reader's own words, previously introduced subjects and public
    // wording of authored topics can open a question. No private answer enters
    // the eligible pool or determines the order of the suggested questions.
    private static Reading HearQuestions(BookEdition book, Scene scene, Reading state, string target, string words,
        IReadOnlyList<ConversationRule> rules)
    {
        var authored = rules.Where(rule=>rule.WhenAddressed && rule.WhenNegotiating == null && rule.ActorId == target)
            .SelectMany(rule=>(rule.Reply?.Aliases ?? []).Prepend(rule.Topic)
                .Select(alias=>(Topic:rule.Topic,Alias:alias))).ToArray();
        var familiar = CharacterAccounts.Recent(book,state,scene.ViewpointId)
            .Select(m=>(Topic:m.Topic!,Alias:m.Topic!)).ToArray();
        // A returning reader can ask about a subject printed here without
        // knowing that a conversation took place. Never use who received it,
        // the private wording, or even whether it ran to choose the topics.
        if (book.FormatVersion >= BookEdition.SocietyFormat && book.RelayTopics.Contains(scene.Id))
        {
            var passage = SceneContinuity.Passage(scene,state);
            familiar = [..familiar,..book.RelayTopics[scene.Id]
                .Where(t => WorldStudy.FindPhrase(passage,t,StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(t => (t,t))];
        }
        var prior = RecentSubject(scene,state,target);
        string? last = prior?.Key;
        // An internal motive label is never a suitable public resumption
        // unless the author explicitly made it an addressable subject.
        if (prior?.Inquiry != null && !authored.Any(a=>a.Topic == last)) last = null;
        var asked = new HashSet<(string Topic,string Form)>();
        foreach (string part in Clauses(words))
        {
            var normalized = " " + StoryEngine.NormalizeWords(part) + " ";
            var form = QuestionForm(part);
            var matches = authored.Concat(form == "request" ? [] : familiar)
                .Select(a=>(a.Topic, Index:Mention(normalized,a.Alias), Length:a.Alias.Length))
                .Where(item=>item.Index >= 0).OrderBy(item=>item.Index).ThenByDescending(item=>item.Length)
                .DistinctBy(item=>item.Index).Select(item=>item.Topic).Distinct().Take(4).ToList();
            if (matches.Count == 0 && form != "request" && RefersBack(part))
            {
                if (last != null) matches.Add(last);
                else if (prior?.Inquiry != null && part.Length <= 80) matches.Add(part.TrimEnd('?'));
            }
            foreach (var topic in matches)
            {
                if (asked.Count == 4) return state;
                if (asked.Add((topic,form)) && PassageSafety.Allows(book,scene,state,topic))
                    state = Ask(state,scene,target,topic,form);
            }
            last = matches.Count == 1 ? matches[0] : null;
        }
        return state;
    }

    // Keep distinct question forms separate. A later answer about when an
    // event happened must not close a question about who was there.
    private static IEnumerable<SocialChange> Asked(Reading state, string viewer, string? partner = null) =>
        state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Kind == "question" && s.ActorId == viewer &&
            s.Revision <= state.Revision && s.Minute <= state.Minute && (partner == null || s.SubjectId == partner))
            .DistinctBy(s => (s.SubjectId, s.Key, s.Detail));

    internal static IEnumerable<StoryAction> Questions(BookEdition book, Scene scene, Reading state, ScenePerson partner,
        string? language, IReadOnlyList<CharacterMemory> familiar)
    {
        var viewer = scene.ViewpointId;
        var french = StoryEnvironment.French(book);
        var prior = Asked(state,viewer,partner.Id).Take(32).ToArray();
        if (ReaderIntentions.Available(scene,state) && ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful)
            foreach (var pending in prior.Where(Open).Take(4))
                if (Question(pending.Key,pending.Revision,pending.Detail ?? "what",true,
                    prior.Count(p=>p.Key == pending.Key && Open(p))>1) is { } follow)
                    yield return follow;
        foreach (var memory in familiar)
        {
            if (prior.Any(previous => previous.Key == memory.Topic &&
                (Open(previous) || previous.Revision >= memory.Revision &&
                 !(previous.Minute < memory.ValidUntil && memory.ValidUntil <= state.Minute))))
                continue;
            // A standalone observation justifies asking a potential witness
            // when the edition puts them within sight or earshot.
            if (memory.Kind == "event-observation" && !partner.ObservesActions && !partner.HearsSpeech) continue;
            if (Question(memory.Topic!,memory.Revision,"what",false) is { } option) yield return option;
        }

        StoryAction? Question(string topic,int revision,string form,bool resume,bool distinguish=false)
        {
            var label = french ? $"Interroger {partner.Name} sur {topic}" : $"Ask {partner.Name} about {topic}";
            var words = french ? $"Que pouvez-vous me dire sur {topic} ?" : $"What can you tell me about {topic}?";
            if (resume)
            {
                label = french ? $"Revenir sur {topic} avec {partner.Name}" : $"Ask {partner.Name} again about {topic}";
                words = french ? $"Pouvons-nous revenir sur {topic} ?" : $"Can we come back to {topic}?";
                if (distinguish)
                {
                    var query = french ? form switch { "when"=>"quand", "where"=>"où", "who"=>"qui",
                        "what"=>"quoi","why"=>"pourquoi","how"=>"comment",_=>"préciser" } : form;
                    label += " · " + query;
                    words = french ? $"Et pour {topic}, {query} ?" : $"And about {topic}, {query}?";
                }
            }
            if (!PassageSafety.Allows(book,scene,state,label) || !PassageSafety.Allows(book,scene,state,words) ||
                StoryEngine.NamesPreparedAction(book,state,label)) return null;
            var line = $"“{words}”";
            var verb = distinguish ? "resume-"+form : resume ? "resume" : "ask";
            return new StoryAction
            {
                Id=$"report-{partner.Id}-{verb}-{revision}-{topic}", Label=label, CharacterReaction=true,
                Aliases=french && !resume ? [$"Ask {partner.Name} about {topic}"] : [],
                FollowUp=resume ? FollowUpKind.Dialogue : null, Passage=line, Speech=[new(0,line.Length,viewer)],
                Account=new(viewer,topic,words,"question") { QuestionForm=form, Language=language, HeardBy=[partner.Id] }
            };
        }
    }

    private static Reading ReplyToQuestion(BookEdition book, Scene scene, Reading state, SocialChange question,
        IReadOnlyList<ConversationRule> rules)
    {
        var viewer = scene.ViewpointId;
        var partner = scene.People.Find(p=>p.Id == question.SubjectId);
        if (partner == null || CharacterReality.Masked(scene,state,partner.Id) ||
            !Attention.SoundReaches(scene,state,partner.Id,viewer) ||
            !CharacterDialogue.TryLanguage(scene,partner.Id,viewer,out var language)) return state;
        // A guarded or exhausted authored answer always takes precedence over
        // an automatic report. Its private prerequisites stay private.
        bool guarded = rules.Any(r=>r.WhenAddressed && r.ActorId == partner.Id && r.Topic == question.Key);
        if (!guarded && book.FormatVersion >= BookEdition.SimulationFormat &&
            state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == state.Revision)
                .FirstOrDefault(m => m.CharacterId == partner.Id && m.SubjectId == viewer && m.Kind == "heard-from") is { } heard &&
            SocialInteractions.Deliberate(book,scene,state,partner,heard.Item,question.Key) is { } response)
            return Answered(response,question,Transcript(response)?.Response is "refused" or "silent" ? "refused" : "deferred");
        var source = guarded ? null : KnowledgeHistory.Preferred(state, partner.Id, question.Key);
        if (source != null && !CharacterAccounts.Reportable(book,state,source)) source = null;
        if (!guarded && book.FormatVersion >= 16)
            source = EvidenceHistory.Answer(state, partner.Id, viewer, question.Key, source);
        var exchange = new SocialChange(state.Revision,scene.Id,question.Key,partner.Id,viewer,"exchange")
            { Minute=state.Minute, Response="report" };
        if (source != null && KnowledgeHistory.Current(state,source) && source.ReportedBy != viewer &&
            (book.FormatVersion < BookEdition.SocietyFormat || SocialRelay.CanForward(source,viewer)) &&
            CharacterAccounts.Report(book,source) is { } words &&
            CommunicationProfile.ValidSignal(words) && PassageSafety.Allows(book,scene,state,words))
        {
            var line = $"“{words}”";
            var memories = new List<CharacterMemory>(state.CharacterMemories);
            CharacterDialogue.Remember(scene,partner,state.Revision,memories,words,language,false,true,state);
            var account = new CharacterAccount(partner.Id,question.Key,source.Item,"reported")
            {
                Language=language, Origin=source,
                HeardBy=[viewer,..scene.People.Where(p=>p.Id != partner.Id && p.Id != viewer &&
                    WorldRules.Listens(scene,p)).Select(p=>p.Id)]
            };
            state = CharacterAccounts.Record(state with { CharacterMemories=memories },scene,account,
                book.FormatVersion >= BookEdition.SocietyFormat ? book.FormatVersion : 0);
            if (book.FormatVersion >= 16)
            {
                var delivered = new List<SocialChange>();
                var previous = state.SocialHistory.FindLast(s => s.ActorId == partner.Id && s.SubjectId == viewer &&
                    s.Key == question.Key && s.Kind == "asserted")?.Claim;
                foreach (var recipient in account.HeardBy.Where(id => state.CharacterMemories.Exists(m =>
                    m.CharacterId == id && m.Revision == state.Revision && m.ReportedBy == partner.Id &&
                    m.Topic == question.Key && m.Item == source.Item)))
                    EvidenceHistory.RecordClaim(scene, state, delivered, partner.Id, recipient, question.Key,
                        source.Item, recipient != viewer, cover: previous?.Cover == true, truthFact: previous?.TruthFact);
                state = state with { SocialHistory = [..state.SocialHistory, ..delivered] };
            }
            state = Answered(state,question,"answered");
            exchange = exchange with { Detail=line, Speech=[new(0,line.Length,partner.Id)] };
        }
        else
        {
            var silence = StoryEnvironment.French(book) ? $"{partner.Name} ne répond pas." :
                StoryEnvironment.Past(book,scene) ? $"{partner.Name} gave no answer." : $"{partner.Name} gives no answer.";
            exchange = exchange with { Detail=silence };
        }
        return state with { SocialHistory=[..state.SocialHistory,exchange] };
    }
}
