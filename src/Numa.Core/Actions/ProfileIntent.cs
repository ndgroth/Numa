using System.Text.RegularExpressions;

namespace Numa.Core;

// Recognise what the viewpoint is proposing, before the result is known.
// The same description can be used after an action was actually completed.
internal sealed partial record ProfileIntent
{
    internal enum Thought { None, Analyse, Weigh, Imagine, Plan, Improvise }
    internal enum Purpose { None, Advance, Deceive, Manipulate, Apologize, SeekSupport, Regroup, Mourn, Honour, Cheat }
    internal enum Exertion { None, Lift, Move, Sustain, Rest }

    internal Thought Reasoning { get; init; }
    internal Purpose Aim { get; init; }
    internal Exertion Effort { get; init; }
    internal string? Partner { get; init; }
    internal bool Investigate { get; init; }
    internal bool Verify { get; init; }
    internal bool Ask { get; init; }
    internal bool Help { get; init; }
    internal bool Confide { get; init; }
    internal bool Challenge { get; init; }
    internal bool Direct { get; init; }
    internal bool Conceal { get; init; }
    internal bool Persist { get; init; }
    internal bool Wait { get; init; }
    internal bool Danger { get; init; }
    internal bool Reckless { get; init; }
    internal bool Caution { get; init; }
    internal bool Gain { get; init; }
    internal bool Share { get; init; }
    internal bool Excess { get; init; }
    internal bool ShareProceeds { get; init; }

    private static readonly ProfileIntent Unknown = new();

    internal static ProfileIntent? Read(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (action.IsReaderControl || ReadingControls.Utility(action) || action.Participation != null ||
            action.ParticipationRequires != null || action.ExchangeRequires != null ||
            action.ReplyFollowUp != null || action.IsInterior) return null;
        var intent = ReadLabel(action.Label);
        bool inspect = action.Inspection != null || action.SourceUse?.Discovered == true ||
            action.Listening != null || action.Message?.Kind is "read" or "understand";
        bool ask = action.Interaction?.Words.EndsWith('?') == true || action.WorldAction is { Kind: "talk" } ||
            action.Account?.QuestionForm != null || action.Message?.Intent is "question" or "who" or "why" or "time" or "place";
        // A proposed gift is the same decision whether or not the other
        // person will accept. A loan return depends on known custody.
        var objectId = action.SocialResponse?.ItemId ?? action.Transfer?.ItemId;
        var held = objectId == null ? null : state.PersonalItems.Find(item =>
            item.Id == objectId && item.HolderId == scene.ViewpointId && !item.Consumed);
        bool offer = held != null || action.Handoff?.FromId == scene.ViewpointId;
        string? partner = action.ReplyRecipientId ?? action.SocialResponse?.Person.Id ?? action.Transfer?.RecipientId ??
            action.Exchange?.PersonId ?? action.Message?.RecipientId ?? action.Document?.RecipientId ??
            action.Team?.DelegateId ?? (action.Handoff is { } transfer
                ? transfer.FromId == scene.ViewpointId ? transfer.ToId : transfer.FromId : null) ??
            (action.Account is { QuestionForm: not null } inquiry ? inquiry.SpeakerId : null);
        if (partner == null && (intent.Help || intent.Share || intent.Ask || intent.Confide || intent.Challenge ||
            intent.Direct || intent.Aim is Purpose.Manipulate or Purpose.Deceive or Purpose.Apologize))
            partner = Addressee(scene, state, StoryEngine.MatchText(action.Label));
        if (partner != null && !scene.People.Any(p => p.Id == partner && SocialInteractions.Recognized(scene, state, p)))
            partner = null;

        // A goal method can supply a public hazard in a book's own terminology.
        // Its evidence must still be visible on this path.
        bool hazard = action.Method is { } method && !intent.Caution &&
            (action.Label == method.Evidence || SceneContinuity.Passage(scene, state).Contains(method.Evidence, StringComparison.Ordinal)) &&
            PassageSafety.Allows(book, scene, state, method.Risk) && Hazard().IsMatch(StoryEngine.MatchText(method.Risk));
        return intent with
        {
            Partner = partner,
            Aim = partner != null && held?.LentBy == partner ? Purpose.Honour : intent.Aim,
            Investigate = intent.Investigate || inspect,
            Verify = intent.Verify || action.Inspection != null,
            Ask = intent.Ask || ask,
            Share = intent.Share || offer,
            Persist = intent.Persist || action.FulfillsIntention != null,
            Danger = intent.Danger || hazard
        };
    }

    private static string? Addressee(Scene scene, Reading state, string label)
    {
        // Do not turn a mention into the recipient. "Ask Ada about Rui" is
        // directed to Ada. A mask or an ambiguous short name leaves it open.
        var address = Address().Match(label);
        if (!address.Success) return null;
        string rest = label[address.Length..];
        string? target = null;
        foreach (var person in scene.People)
        {
            if (!SocialInteractions.Recognized(scene, state, person)) continue;
            foreach (var name in person.Aliases.Prepend(person.Name).Take(16))
            {
                var match = StoryEngine.NormalizeWords(name);
                if (match.Length == 0 || !rest.StartsWith(match, StringComparison.Ordinal) ||
                    rest.Length > match.Length && rest[match.Length] != ' ') continue;
                if (target != null && target != person.Id) return null;
                target = person.Id;
                break;
            }
        }
        return target;
    }

    // Older editions often supply just a visible choice label. Limit the
    // fallback to direct requests and explicit trade-offs in that label.
    internal static ProfileIntent ReadLabel(string label)
    {
        if (label.Length is < 2 or > 320) return Unknown;
        string words = StoryEngine.MatchText(label);
        if (words.Length == 0 || Negated().IsMatch(words)) return Unknown;
        var thought = ReasoningFor(words);
        // Thinking about an act is not performing it. In particular imagining
        // a dangerous shortcut cannot make the reader more reckless.
        if (thought is Thought.Weigh or Thought.Imagine) return new() { Reasoning = thought };
        bool verify = Verification().IsMatch(words);
        // A deadline ("before lunch") alone does not establish that the
        // check guards the next activity ("before sailing").
        var precaution = Precaution().Match(words);
        bool caution = precaution.Success && precaution.Groups["activity"].Value is not ("morning" or "evening" or "spring");
        bool reckless = !caution && Bypass().IsMatch(words);
        bool question = AskFor().IsMatch(words);
        bool gain = !RoutinePayment().IsMatch(words) && Acquisition().IsMatch(words);
        bool share = SharedProceeds().IsMatch(words);
        return new()
        {
            Reasoning = thought,
            Aim = PurposeFor(words),
            Effort = EffortFor(words),
            Investigate = verify || Inquiry().IsMatch(words),
            Verify = verify,
            Ask = question,
            Help = Assistance().IsMatch(words),
            Confide = Disclosure().IsMatch(words),
            Challenge = Opposition().IsMatch(words),
            Direct = Command().IsMatch(words),
            Conceal = Privacy().IsMatch(words),
            Persist = Persistence().IsMatch(words),
            Wait = Waiting().IsMatch(words),
            Danger = reckless || !caution && FaceDanger().IsMatch(words),
            Reckless = reckless,
            Caution = caution,
            Gain = gain,
            Share = share || Generosity().IsMatch(words),
            Excess = gain && ExcessiveShare().IsMatch(words),
            ShareProceeds = share
        };
    }

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static Thought ReasoningFor(string words)
    {
        var match = Reflection().Match(words);
        if (match.Groups["analyse"].Success) return Thought.Analyse;
        if (match.Groups["weigh"].Success) return Thought.Weigh;
        if (match.Groups["imagine"].Success) return Thought.Imagine;
        if (match.Groups["plan"].Success) return Thought.Plan;
        return match.Success ? Thought.Improvise : Thought.None;
    }

    private static Purpose PurposeFor(string words)
    {
        var obligation = Obligation().Match(words);
        if (obligation.Success) return obligation.Groups["keep"].Success ? Purpose.Honour : Purpose.Cheat;
        var match = Motivation().Match(words);
        if (match.Groups["advance"].Success) return Purpose.Advance;
        if (match.Groups["deceive"].Success) return Purpose.Deceive;
        if (match.Groups["manipulate"].Success) return Purpose.Manipulate;
        if (match.Groups["apologize"].Success) return Purpose.Apologize;
        if (match.Groups["support"].Success) return Purpose.SeekSupport;
        if (match.Groups["regroup"].Success) return Purpose.Regroup;
        return match.Success ? Purpose.Mourn : Purpose.None;
    }

    private static Exertion EffortFor(string words)
    {
        var match = PhysicalTask().Match(words);
        if (match.Groups["lift"].Success) return Exertion.Lift;
        if (match.Groups["move"].Success) return Exertion.Move;
        if (match.Groups["sustain"].Success) return Exertion.Sustain;
        return match.Success ? Exertion.Rest : Exertion.None;
    }

    [GeneratedRegex(@"^(?:(?<analyse>calculate|compute|add up|analyse|analyze|deduce|solve|reconstruct|reason through|" +
        @"work out (?:how much|how many|how long|what|when|who)|count (?:how|back)|compare .+ (?:against|with)|calculer|déduire|résoudre)|" +
        @"(?<weigh>weigh (?:the |my )?(?:costs?|risks?|consequences|options)|consider (?:what|whether|the risks?|the consequences)|decide whether)|" +
        @"(?<imagine>imagine|visuali[sz]e|picture (?:how|what|a|the)|wonder (?:how|what|whether)|imaginer)|" +
        @"(?<plan>plan (?:a|the|how)|draw up a plan|map out|work out how to|planifier)|" +
        @"improvise|repurpose|devise a workaround|(?:use|try) .+ as (?:a|an|the)|improviser)\b", Options)]
    private static partial Regex Reflection();

    [GeneratedRegex(@"^(?:(?<advance>apply for (?:a |the )?(?:promotion|post|position|scholarship)|seek (?:a )?promotion|" +
        @"run for office|compete for|try to win|stand for election)|" +
        @"(?<deceive>lie to|deceive|mislead|tell .+ a lie|forge (?:a|the)|mentir à|tromper)|" +
        @"(?<manipulate>manipulate|blackmail|trick .+ into|pressure .+ into|play on .+ fears?|manipuler)|" +
        @"(?<apologize>apologi[sz]e|make amends|ask for forgiveness|say sorry|demander pardon)|" +
        @"(?<support>ask .+ for (?:help|support|reassurance)|seek (?:comfort|reassurance))|" +
        @"(?<regroup>calm (?:down|myself|yourself)|collect (?:myself|yourself)|steady (?:my|your|his|her|their) (?:voice|breathing|nerves)|" +
        @"take a deep breath|pause before (?:replying|answering|speaking))|mourn|grieve|visit .+ grave|pay my respects)\b", Options)]
    private static partial Regex Motivation();

    [GeneratedRegex(@"^(?:(?<keep>(?:keep|fulfil|fulfill|honour|honor) (?:my|your|his|her|their|the) (?:promise|pledge|oath)|" +
        @"keep (?:my|your|his|her|their) word|return (?:the |a )?borrowed|tenir (?:ma|sa) parole)|" +
        @"break (?:my|your|his|her|their|the) (?:promise|pledge|oath|word)|renege on|cheat (?:at|in)|tricher au)\b", Options)]
    private static partial Regex Obligation();

    [GeneratedRegex(@"^(?:(?<lift>hoist|heave|haul|(?:lift|carry|push|pull) (?:a |the )?(?:heavy|loaded|full|massive|bulky)|soulever .+ lourd)|" +
        @"(?<move>climb (?:a |the )?(?:stairs|ladder|steps|hill|wall)|(?:walk|run|crawl|hurry|limp) (?:across|along|down|up|towards?|through|to)|" +
        @"(?:go|walk|run) (?:upstairs|downstairs)|monter les escaliers)|" +
        @"(?<sustain>keep (?:running|walking|climbing|rowing|swimming)|(?:run|walk|row|swim|hike) for (?:hours|miles|an hour|another hour))|" +
        @"rest (?:here|for|until)|rest$|take a (?:rest|break|breather)|catch (?:my|your|his|her|their) breath|se reposer)\b", Options)]
    private static partial Regex PhysicalTask();

    [GeneratedRegex(@"^(?:do not|don t|not|never|refuse to|avoid|decline to|pretend to|ne pas)\b", Options)]
    private static partial Regex Negated();
    [GeneratedRegex(@"^(?:ask|question|approach|tell|help|protect|comfort|warn|support|trust|challenge|confront|order|instruct|offer|give|confide in|share with|talk to|speak to|lie to|deceive|mislead|manipulate|blackmail|trick|pressure|play on|apologi[sz]e to|say sorry to|demander à|aider|protéger|interroger|prévenir|ordonner à|mentir à|tromper|manipuler)\s+", Options)]
    private static partial Regex Address();
    [GeneratedRegex(@"^(?:check|verify|compare|double check|cross check|test|confirm|vérifier|comparer|confirmer)\b", Options)]
    private static partial Regex Verification();
    [GeneratedRegex(@"^(?:investigate|inspect|examine|explore|study|search|read|listen|notice|observe|watch|find out|glance at|look (?:for|inside|under|behind|into|through|at|around|beneath)|ask (?:why|whether|how|what)|examiner|fouiller|explorer|lire|écouter|chercher|observer|regarder)\b", Options)]
    private static partial Regex Inquiry();
    [GeneratedRegex(@"^(?:ask|question|approach|talk to|speak to|demander|interroger|parler à)\b", Options)]
    private static partial Regex AskFor();
    [GeneratedRegex(@"^(?:help|protect|defend|comfort|support|rescue|warn|offer (?:help|assistance|a hand)|aider|protéger|défendre|secourir|prévenir)\b", Options)]
    private static partial Regex Assistance();
    [GeneratedRegex(@"^(?:confide in|trust|tell .+ (?:the truth|the secret|what happened)|speak honestly|se confier à|dire la vérité)\b", Options)]
    private static partial Regex Disclosure();
    [GeneratedRegex(@"^(?:confront|challenge|accuse|stand up to|object to|confronter|accuser|contester)\b", Options)]
    private static partial Regex Opposition();
    [GeneratedRegex(@"^(?:order|instruct|command|ordonner à)\b", Options)]
    private static partial Regex Command();
    [GeneratedRegex(@"^(?:conceal|hide|say nothing|keep quiet|keep .+ (?:secret|to myself)|rester silencieux|cacher|dissimuler)\b", Options)]
    private static partial Regex Privacy();
    [GeneratedRegex(@"^(?:try again|try once more|persist|keep trying|resume|finish|retry|réessayer|reprendre|persister)\b", Options)]
    private static partial Regex Persistence();
    [GeneratedRegex(@"^(?:wait|pause|give .+ time to|attendre|patienter)\b", Options)]
    private static partial Regex Waiting();
    [GeneratedRegex(@"^(?:take (?:the |a )?(?:safer|safest|safe) |wait (?:until|for) .+ (?:safe|clear)|turn back from|(?:check|verify) .+ before (?<activity>\p{L}+ing)\b|test .+ first|take precautions|mettre .+ à l abri)", Options)]
    private static partial Regex Precaution();
    [GeneratedRegex(@"^(?:ignore|disregard|bypass|skip) (?:the |a )?(?:warning|safety|safeguards?|precautions?)\b|^(?:rush|run|drive|jump|cross|enter|take|go|proceed|charge|climb|sail|advance|press on)\b.*\b(?:despite (?:the )?(?:warnings?|danger)|without (?:checking|a safety|a rope|protection)|recklessly)\b", Options)]
    private static partial Regex Bypass();
    [GeneratedRegex(@"^(?:(?:risk|risquer) |take (?:a|the) risk\b|(?:face|brave|affronter|braver|enter|climb|cross|advance|sail|run|charge|take|go|traverse|entrer|franchir|traverser) .*\b(?:danger|dangerous|unsafe|unstable|flames|storm|burning|flooded|collapsing|risky|under fire|dangereux|dangereuse)\b)", Options)]
    private static partial Regex FaceDanger();
    [GeneratedRegex(@"^(?:risk of |possible |may |could |you (?:may|might|could) )?(?:(?:serious|severe|physical|grave|deadly|cause|suffer|be|get) )*(?:injury|harm|danger|death|drowning|injured|falling|blessure|noyade)\b", Options)]
    private static partial Regex Hazard();
    [GeneratedRegex(@"\b(?:for (?:the )?(?:rent|bills|groceries|food|safekeeping)|to (?:pay|return|repay|the bank|cover)|wages|salary)\b", Options)]
    private static partial Regex RoutinePayment();
    [GeneratedRegex(@"^(?:(?:seize|take|claim|pocket|keep|steal|hoard|demand|grab|embezzle) (?:all |both |every |more |the |a |extra |another |remaining |entire |whole |last |larger |biggest )*(?:treasure|fortune|loot|riches|profits?|coins?|cash|money|gold(?: coins?| for (?:myself|yourself)|$)|jackpot|prize money|inheritance|windfall|bribe|reward)|(?:take|keep|demand) more than (?:my|your|a) (?:fair )?share|demand double (?:the )?(?:payment|price)|(?:empocher|prendre|garder) (?:tout |le |les |la )*(?:trésor|butin|fortune))\b", Options)]
    private static partial Regex Acquisition();
    [GeneratedRegex(@"^(?:hoard|embezzle|demand double|(?:keep|take|demand) more than|(?:pocket|keep|claim|grab|take) (?:the )?(?:extra|whole|entire|larger|biggest))\b", Options)]
    private static partial Regex ExcessiveShare();
    [GeneratedRegex(@"^(?:share (?:the |my )?(?:wealth|profit|loot|reward|money|coins)|partager le butin)\b", Options)]
    private static partial Regex SharedProceeds();
    [GeneratedRegex(@"^(?:give .+ (?:my share|my last|half of)|donate)\b", Options)]
    private static partial Regex Generosity();
}
