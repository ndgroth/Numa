using System.Text.RegularExpressions;

namespace Numa.Core;

// This layer can ask questions only. It never grants access or resolves an
// action. A selected label goes through the normal parser on the next request.
public static partial class ReaderIntentions
{
    [GeneratedRegex(@"^(?:je |j |nous |mon |ma |mes |la |le |les |puis je |comment |est ce |aller |ouvrir |lire |prendre |faire |entrer |rendre |envoyer |donner |utiliser |voir |examiner |chercher |plutôt |finalement |qu |que )|\b(?:dans|sur|avec|vers|pour|une|les|des|du|au|aux|par|depuis|jusqu|cette|celui|celle)\b",RegexOptions.CultureInvariant)]
    private static partial Regex FrenchInput();

    [GeneratedRegex(@"(?:^(?:actually|on second thought|i mean|no i meant|instead|finalement|en fait|je voulais dire|non plutôt|plutôt)\b|(?:,|—|;)\s*(?:no[ ,]+(?:i meant |instead )?|actually[ ,]+|i mean[ ,]+|non[ ,]+(?:plutôt )?|plutôt |finalement[ ,]+))[\s,]*(?<new>.+)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex ChangeOfMind();

    [GeneratedRegex(@"^(?:ask (?<name>.+?) (?:my last question|the same question|again)|repeat my (?:last )?question to (?<name>.+)|(?<fr>reposer (?:la même|ma dernière) question à |je repose (?:la même|ma dernière) question à )(?<name>.+?))[.!?]?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex RepeatTo();

    public static bool InFrench(string input)=>FrenchInput().IsMatch(StoryEngine.NormalizeWords(input));

    private static bool SafeLabel(IReadOnlyList<StoryAction> allowed,StoryAction a)=>
        a.Label.Length is >0 and <=600 && !a.Label.Any(char.IsControl) &&
        StoryEngine.MatchAction(allowed,a.Label)==a.Id;

    public static void CheckReferences(Scene scene,Reading state,IReadOnlyList<StoryAction> allowed,string input,
        IReadOnlyList<string>? displayed=null)
    {
        if(!Available(scene,state) || IsControl(input) || CharacterDialogue.IsDirectUtterance(input) ||
            input.IndexOfAny(['"','“','”','«','»'])>=0) return;
        var fr=InFrench(input);
        var text=StoryEngine.NormalizeWords(input);
        if (text.EndsWith(" one please", StringComparison.Ordinal)) text = text[..^7];
        if (EnglishAlternatives(text, allowed, state, scene) is { } question) throw question;
        if (MenuReference.Parse(input) is { } reference)
        {
            if (SocialDynamics.AnswerTarget(scene,state,input) != null) return;
            ConfirmMenuReference(reference, allowed, displayed);
        }
        if(RepeatTo().Match(input) is { Success:true } retry)
        {
            var name=StoryEngine.NormalizeWords(retry.Groups["name"].Value);
            var people=CharacterDialogue.Contacts(scene).Where(p=>!CharacterReality.Masked(scene,state,p.Id) &&
                StoryEngine.NormalizeWords(p.Name)==name &&
                CharacterDialogue.CanConvey(scene,scene.ViewpointId,p.Id)).Take(2).ToArray();
            if(people is [var person])
            {
                var old=state.CharacterMemories.FindLast(m=>m.CharacterId==scene.ViewpointId &&
                    m.SubjectId==person.Id && m.Kind=="said-to" && m.Item.TrimEnd().EndsWith('?') &&
                    ReadingConcepts.Remembered(state,m));
                if(old is {ReportedSpeech:false} && old.Item.IndexOfAny(['“','”','«','»','"'])<0)
                {
                    var mode=old.Language==null?"":(fr?" en ":" in ")+old.Language;
                    var line=fr?$"Dire à {person.Name}{mode} : «{old.Item}»":$"Tell {person.Name}{mode}, “{old.Item}”";
                    if(line.Length<=600 && CharacterDialogue.QuotedRequest(scene,line) is { } speech &&
                        speech.Target==person.Id && speech.Words==old.Item)
                        throw new ClarificationNeeded([line],fr?"Reposer cette question ?":"Ask this question again?");
                }
            }
            throw new InvalidOperationException(fr?"Aucune question à reprendre avec cette personne ici.":
                "There is no question you can repeat to that listener here.");
        }
        if(text is "forget my last order" or "cancel my last plan" or "annuler mon dernier ordre" or "annuler mon dernier projet")
        {
            var last=Pending(scene,state).MaxBy(d=>d.Revision);
            if(last==null)throw new InvalidOperationException(fr?"Aucune consigne en attente.":"There is no pending instruction.");
            throw new ClarificationNeeded(["cancel intention "+last.Revision],
                (fr?"Annuler cette consigne ? ":"Withdraw this instruction? ")+last.Text);
        }
        var correction=ChangeOfMind().Match(input);
        if (correction.Success && SocialDynamics.AnswerTarget(scene,state,input) != null) return;
        if(correction.Success)
        {
            input=correction.Groups["new"].Value.Trim();
            text=StoryEngine.MatchText(input);
            if(text.Length==0 || IsControl(input) || input.Contains(';'))
                throw new InvalidOperationException("Give the revised action on its own.");
            ValidateUtterance(input);
            if(StoryEngine.MatchAction(allowed,input) is { } id && allowed.First(a=>a.Id==id) is { } exact && SafeLabel(allowed,exact))
                throw new ClarificationNeeded([exact.Label],fr?"Choisir cette action à la place ?":"Choose this action instead?");
        }
        var lastTurn=state.Turns.LastOrDefault();
        if(text is "the other one" or "the other" or "l autre" or "l autre option")
        {
            if(lastTurn!=null && lastTurn.FromSceneId==scene.Id && lastTurn.SceneId==scene.Id &&
                lastTurn.Offered is { } offered && offered.Contains(lastTurn.ActionId))
            {
                var others=allowed.Where(a=>a.Id!=lastTurn.ActionId && offered.Contains(a.Id) && SafeLabel(allowed,a))
                    .Select(a=>a.Label).Take(4).ToArray();
                if(others.Length!=0) throw new ClarificationNeeded(others,fr?"Laquelle préférez-vous ?":"Which other action do you mean?");
            }
            throw new InvalidOperationException(fr?"Précisez le choix actuel.":"Name the current choice you mean.");
        }
        var fragment=text.StartsWith("the ") && text.EndsWith(" one") && text.Length>8 ? text[4..^4] :
            text.StartsWith("celui ") || text.StartsWith("celle ") ? text[6..] :
            correction.Success ? text : null;
        if(fragment is {Length:>0})
        {
            var terms=Terms(fragment);
            var candidates=allowed.Where(a=>terms.Count>0 && terms.IsSubsetOf(Terms(a.Label)) && SafeLabel(allowed,a))
                .Select(a=>a.Label).Distinct().Take(4).ToArray();
            if(candidates.Length>0)throw new ClarificationNeeded(candidates,fr?"Est-ce votre choix ?":"Is this the choice you mean?");
            if(correction.Success)throw new InvalidOperationException(fr?"Précisez la nouvelle action.":"Name the revised action and target.");
        }
    }

    // A question can name two objects, or just a class of objects. Match
    // public labels on this page and ask. Never commit either alternative.
    [GeneratedRegex(@"^(?:(?:i )?(?<verb>read|inspect|examine|open|close|follow) one of (?:the (?<noun>\p{L}+)s|(?<them>them))|(?:which (?<noun>\p{L}+) )?should i (?<verb>read|inspect|examine|open|close|follow) (?:the )?(?<first>\p{L}+(?: s)?) or (?:the )?(?<second>\p{L}+(?: s)?)|(?:i )?(?<verb>read|inspect|examine) (?<it>it))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex EnglishAlternativePattern();

    [GeneratedRegex(@"^(?:i )?(?:give|hand) (?:(?:her|him|them) the (?<item>.+)|the (?<item>.+) to (?:her|him|them))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex EnglishRecipientPattern();

    private static ClarificationNeeded? EnglishAlternatives(string text, IReadOnlyList<StoryAction> allowed,
        Reading state, Scene scene)
    {
        // A pronoun alone cannot select a recipient. Match the entire item
        // name so unrelated possessions or an added condition cannot slip in.
        if (EnglishRecipientPattern().Match(text) is { Success: true } handoff)
        {
            var held = state.PersonalItems.Where(item => item.HolderId == scene.ViewpointId && !item.Consumed &&
                StoryEngine.NormalizeWords(item.Name) == handoff.Groups["item"].Value).Take(2).ToArray();
            if (held is not [var item]) return null;
            var recipients = allowed.Take(64).Where(a => a.Transfer is { } transfer && transfer.ItemId == item.Id &&
                    !CharacterReality.Masked(scene, state, transfer.RecipientId) && SafeLabel(allowed, a))
                .DistinctBy(a => a.Transfer!.RecipientId).Take(StoryEngine.MaximumSuggestions).Select(a => a.Label).ToArray();
            return recipients.Length >= 2 ? new(recipients, "Who should receive it?") : null;
        }
        var match = EnglishAlternativePattern().Match(text);
        if (!match.Success || StoryEngine.MatchAction(allowed, text) != null) return null;
        if (match.Groups["it"].Success && state.PersonalItems.Any(i => i.HolderId == scene.ViewpointId && !i.Consumed))
            return null;
        var verb = match.Groups["verb"].Value;
        if (match.Groups["them"].Success && verb != "follow") return null;
        var noun = match.Groups["noun"].Value;
        var first = match.Groups["first"].Value;
        var second = match.Groups["second"].Value;
        if (first.Length > 0 && first == second) return null;
        var options = new List<string>();
        foreach (var action in allowed.Take(64))
        {
            if (ReadingControls.Utility(action) || CommandPhrasing.Parse(action.Label, false) is not { } target ||
                target.Verb != (verb == "examine" ? "inspect" : verb) || !SafeLabel(allowed, action)) continue;
            if (first.Length > 0)
            {
                var suffix = noun.Length == 0 ? "" : " " + noun;
                if (target.Object != first + suffix && target.Object != second + suffix) continue;
            }
            else if (noun.Length != 0 && target.Object != noun && !target.Object.EndsWith(" " + noun, StringComparison.Ordinal))
                continue;
            options.Add(action.Label);
            if (options.Count == StoryEngine.MaximumSuggestions) break;
        }
        return options.Count >= 2 ? new(options, "Which one do you mean?") : null;
    }

    private static HashSet<string> Terms(string text)=>StoryEngine.MatchText(text).Split(' ',StringSplitOptions.RemoveEmptyEntries)
        .Where(w=>w is not ("the" or "a" or "an" or "to" or "on" or "by" or "at" or "of" or "in" or "with" or
            "la" or "le" or "les" or "l" or "un" or "une" or "de" or "à" or "au" or "du" or "dans" or "par" or "sur" or "avec"))
        .ToHashSet(StringComparer.Ordinal);

    // Semantic neighbours are candidates for clarification only. An unknown
    // means, omitted object or change of direction must never silently vanish.
    private static string Family(string verb)=>verb switch
    {
        "inspect" or "observe" or "read" or "examiner" or "observer" or "lire" or "check" or "consult" or
            "consulter" or "consulte" or "scrutinize" or "étudier" or "scruter" or "scrute"=>"study",
        "go to" or "walk to" or "walk toward" or "move toward" or "aller à" or "aller vers" or "marcher vers" or
            "marcher jusqu à" or "gagner" or "rejoindre" or "reach" or "travel" or "proceed" or "head" or
            "carry" or "emprunte" or "emprunter"=>"approach",
        "send" or "deliver" or "give" or "ship" or "mail" or "envoyer" or "envoie" or "donner" or "livrer" or "poster"=>"deliver",
        "enter" or "walk into" or "entrer dans" or "get on" or "board" or "monter dans"=>"enter",
        "open" or "ouvrir" or "unlock" or "déverrouiller" or "déverrouille" or "unlatch"=>"open",
        "shut" or "close" or "fermer" or "lock" or "verrouiller"=>"close",
        "attach" or "affix" or "stick" or "coller" or "colle" or "fixer" or "fixe"=>"attach",
        "accept" or "accepter" or "accepte" or "receive" or "recevoir"=>"accept",
        "take" or "prendre" or "obtain" or "collect" or "retrieve" or "récupérer" or "get"=>"obtain",
        _=>verb
    };

    public static bool CompatibleActionGoal(string request,string choice)
    {
        var proposed = CommandPhrasing.Parse(request,true);
        var offered = CommandPhrasing.Parse(choice,false);
        return offered?.Speech != true && (proposed is null ||
            !proposed.Speech && offered is not null && Family(proposed.Verb)==Family(offered.Verb));
    }

    private sealed record RequestSubject(string Verb, string Item, string? Person = null);

    // A generated transfer quotes the inventory label, not a line of speech.
    // Only unwrap those names for matching. The reader still sees the exact
    // executable label and quoted user input keeps its usual dialogue rules.
    private static CommandPhrasing.Phrase? GuidancePhrase(StoryAction action)
    {
        var label = action.Label;
        if (action.Transfer != null || action.SocialResponse?.Kind == "declined-offer")
            label = label.Replace("« ", "", StringComparison.Ordinal).Replace(" »", "", StringComparison.Ordinal);
        return CommandPhrasing.Parse(label, false);
    }

    // Keep the addressee separate from the topic. "Ask Lou about the letter"
    // and "Give the letter to Lou" share both nouns but change custody differently.
    private static RequestSubject? SubjectOf(CommandPhrasing.Phrase phrase)
    {
        var target = phrase.Object;
        if (phrase.Verb is "give" or "donner" or "remettre" or "remets" or "offer" or "offrir")
        {
            var to = phrase.Verb is "give" or "offer" ? " to " : " à ";
            int cut = target.LastIndexOf(to,StringComparison.Ordinal);
            if (cut >= 0) return new("give",target[..cut],target[(cut + to.Length)..]);
            // "Hand Lou the letter" names the recipient before the object.
            int article = target.IndexOf(" the ",StringComparison.Ordinal);
            return article > 0 ? new("give",target[(article + 5)..],target[..article]) : new("give",target);
        }
        if (phrase.Verb is "ask" or "speak to" or "demander à" or "parler à" or "interroge" or "interroger" or
            "demander" or "demande" or "parler" or "parle")
        {
            var words = " " + target;
            foreach (var boundary in new[] { " about ", " à propos de ", " à sujet de ", " des informations sur ", " sur ", " de " })
            {
                var cut = words.IndexOf(boundary,StringComparison.Ordinal);
                if (cut < 0) continue;
                var person = words[..cut].Trim();
                var item = words[(cut + boundary.Length)..];
                var space = item.IndexOf(' ');
                if (space > 0 && item[..space] is "the" or "a" or "an" or "la" or "le" or "les" or "un" or "une" or "l")
                    item = item[(space + 1)..];
                return new("ask",item,person.Length == 0 ? null : person);
            }
            return null;
        }
        return phrase.Verb is "read" or "lire" or "inspect" or "examiner" or "open" or "ouvrir" or
            "take" or "prendre" or "close" or "fermer" ? new(phrase.Verb,target) : null;
    }

    // Guidance never resolves an action. Only a public label that round-trips
    // through this exact eligible pool can be offered for a fresh submission.
    public static ClarificationNeeded? RequestGuidance(IReadOnlyList<StoryAction> allowed, string input)
    {
        if (allowed.Count == 0 || input.Length is 0 or > 600 || IsControl(input) ||
            CharacterDialogue.IsDirectUtterance(input) ||
            CommandPhrasing.Parse(input,true) is not { Item:false, Person:false } request) return null;
        var text = StoryEngine.NormalizeWords(input);
        bool question = input.TrimEnd().EndsWith('?') || text.StartsWith("can i ",StringComparison.Ordinal) ||
            text.StartsWith("could i ",StringComparison.Ordinal) || text.StartsWith("may i ",StringComparison.Ordinal) ||
            text.StartsWith("puis je ",StringComparison.Ordinal) || text.StartsWith("pourrais je ",StringComparison.Ordinal) ||
            text.StartsWith("est ce que je peux ",StringComparison.Ordinal);
        var source = SubjectOf(request);
        if (!question && source is null) return null;
        var french = InFrench(input) || request.Verb is "lire" or "examiner" or "ouvrir" or "prendre" or "fermer" or
            "donner" or "demander à" or "parler à" or "interroge" or "interroger" or "remettre" or "remets";
        string Confirm() => french ? "Cette action est possible. Voulez-vous la faire ?" :
            "That action is available. Do you want to take it?";
        var exact = StoryEngine.MatchAction(allowed,input);
        if (exact != null)
        {
            var pick = allowed.First(a => a.Id == exact);
            if (source?.Verb == "ask" && GuidancePhrase(pick) is { } mapped &&
                SubjectOf(mapped)?.Verb == "give" && SafeLabel(allowed,pick))
                return new([pick.Label],TransferWarning(french));
            if (!question || pick.Aliases.Append(pick.Label).Any(s => s.TrimEnd().EndsWith('?') &&
                StoryEngine.MatchText(s) == StoryEngine.MatchText(input))) return null;
            return SafeLabel(allowed,pick) ? new([pick.Label],Confirm()) : null;
        }
        if (RequiresSpecificMeans(request) && !IsGoalQuestion(input))
        {
            var subject = WithoutMethod(request.Object);
            var unsupported = false;
            foreach (var action in allowed)
            foreach (var wording in action.Aliases.Prepend(action.Label))
            {
                if (CommandPhrasing.Parse(wording,false) is not { } target ||
                    target.Verb != request.Verb || WithoutMethod(target.Object) != subject) continue;
                if (target.Object == request.Object) return null;
                unsupported = true;
            }
            // "With" can name a companion as well as a tool. Neither may
            // disappear when asking a provider for a possible interpretation.
            if (unsupported) throw new InvalidOperationException(french
                ? "Je ne peux pas effectuer cette action comme vous le demandez. Rien n’a changé."
                : "I can’t carry out that action as specified. Nothing has changed.");
        }
        if (NegativeStart().IsMatch(text) || HasMethod(request.Object) ||
            text.Split(' ').Any(t => t is "without" or "sans" or "except" or "sauf" or "not" or "ne" or "pas" or
                "never" or "jamais" or "unless" or "then" or "ensuite")) return null;
        var matches = new List<string>();
        var transfers = new List<string>();
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in allowed.Take(64))
        {
            if (GuidancePhrase(action) is not { } target) continue;
            if (CommandPhrasing.SameAction(request,target))
                return question && SafeLabel(allowed,action) ? new([action.Label],Confirm()) : null;
            if (source is not { Item.Length: > 0 } || SubjectOf(target) is not { } candidate ||
                source.Person != null && candidate.Person != source.Person ||
                !(" " + candidate.Item + " ").Contains(" " + source.Item + " ",StringComparison.Ordinal) ||
                !SafeLabel(allowed,action)) continue;
            if (source.Verb == candidate.Verb)
            {
                matches.Add(action.Label);
                items.Add(candidate.Item);
            }
            else if (source.Verb == "ask" && candidate.Verb == "give") transfers.Add(action.Label);
        }
        if (matches.Count == 0 && transfers.Count > 0)
            return new(transfers.Take(StoryEngine.MaximumSuggestions).ToArray(),TransferWarning(french));
        if (matches.Count == 0) return null;
        var prompt = matches.Count == 1
            ? (french ? "Voulez-vous faire ceci ?" : "Is this the action you mean?")
            : items.Count > 1 && source?.Item is "letter" or "lettre"
                ? (french ? "De quelle lettre s’agit-il ?" : "Which letter do you mean?")
                : (french ? "Laquelle de ces actions voulez-vous faire ?" : "Which one do you mean?");
        return new(matches.Take(StoryEngine.MaximumSuggestions).ToArray(),prompt);
    }

    private static string TransferWarning(bool french) => french
        ? "Vous souhaitez poser une question. Ce choix propose de remettre l’objet. Rien n’a changé de mains."
        : "You asked about the item. This choice offers to hand it over. Nothing has changed hands.";

    public static bool IsGoalQuestion(string input)
    {
        var text=StoryEngine.NormalizeWords(input);
        return text.StartsWith("how can i ",StringComparison.Ordinal) ||
            text.StartsWith("comment puis je ",StringComparison.Ordinal) || text.StartsWith("find a way to ",StringComparison.Ordinal);
    }

    public static ClarificationNeeded? Alternative(IReadOnlyList<StoryAction> choices,string input,string? obstacle=null)
    {
        if(choices.Count==0 || IsControl(input) || input.Length>600 || input.IndexOfAny(['"','“','«',';',':'])>=0) return null;
        var text=StoryEngine.MatchText(input);
        if(NegativeStart().IsMatch(text) || text.Split(' ').Any(t=>t is "not" or "no" or "without" or "avoid" or "never" or
            "except" or "instead" or "don" or "jamais" or "pas" or "sans" or "sauf" or "ne" or "ni"))return null;
        foreach(var prefix in new[]{"i need to ","my goal is to ","how can i ","find a way to ","je dois ","mon but est de ","comment puis je "})
            if(text.StartsWith(prefix,StringComparison.Ordinal)){text=text[prefix.Length..];break;}
        if(CommandPhrasing.Parse(text,true) is not {Item:false,Person:false} source)return null;
        if (RequiresSpecificMeans(source) && !IsGoalQuestion(input)) return null;
        if(source.Speech)return PreparatoryChoice(choices,source,text,InFrench(input));
        var goal=Family(source.Verb);
        // A stated purpose is never proof of its result. Offer only an
        // entire, independently supported first action for confirmation.
        if(goal=="study" || IsMovement(source,goal))
        {
            foreach(var divider in new[]{" pour "," afin de "," afin d "," in order to "," so i can "," to find "," to see ",
                " to inspect "," to examine "," to ask "," to check "," to collect "," to retrieve "," to get "})
            {
                var cut=text.IndexOf(divider,StringComparison.Ordinal);
                if(cut<=0 || cut+divider.Length>=text.Length)continue;
                var first=text[..cut];
                var optionsForPurpose=choices.Where(c=>SafeLabel(choices,c) && EquivalentCommands(first,c.Label))
                    .Select(c=>c.Label).Distinct().Take(4).ToArray();
                if(optionsForPurpose.Length!=0)return new(optionsForPurpose,InFrench(input)?
                    "Seule cette première étape est vérifiée. Le résultat souhaité reste incertain.":
                    "Only this first step is verified. It may not achieve the rest of your goal.");
            }
        }
        if(source.Verb is "take" or "prendre" &&
            new[]{" to "," vers "," jusqu à "}.Any(p=>source.Object.Contains(p,StringComparison.Ordinal))) goal="approach";
        var nouns=Terms(source.Object);
        if(nouns.Count==0)return null;
        var fr=InFrench(input);
        if(nouns.Overlaps(["what","whether","if","qui","que","si"]))return PreparatoryChoice(choices,source,text,fr);
        var supplied=Terms(WithoutMethod(source.Object));
        var sourceMethod=HasMethod(source.Object);
        var candidates=new List<(string Label,int Score)>();
        foreach(var a in choices.Take(64))
        {
            if(CommandPhrasing.Parse(a.Label,false) is not {Speech:false} target)continue;
            var kind=Family(target.Verb);
            var terms=Terms(target.Object);
            if(terms.Count==0)continue;
            if(kind!=goal)continue;
            if(IsMovement(source,goal) && Destination(source)!=Destination(target))continue;
            // An alternative route must name the same destination. A transfer
            // candidate must preserve its recipient and object.
            bool method=sourceMethod || HasMethod(target.Object);
            var argument=Terms(WithoutMethod(target.Object));
            if(argument.Count==0 || !(terms.IsSubsetOf(nouns) ||
                method && argument.SetEquals(supplied)))continue;
            if(goal=="deliver" && !argument.SetEquals(supplied)) continue;
            if(!terms.Where(t=>t.Any(char.IsDigit)).ToHashSet().SetEquals(nouns.Where(t=>t.Any(char.IsDigit))))continue;
            if(!SafeLabel(choices,a))continue;
            candidates.Add((a.Label,terms.Count*2+(source.Verb==target.Verb?1:0)));
        }
        if(candidates.Count==0)return PreparatoryChoice(choices,source,text,fr);
        var options=candidates.OrderByDescending(c=>c.Score).Select(c=>c.Label).Distinct().Take(4).ToArray();
        return new(options,obstacle ?? (fr?"Je ne peux pas confirmer tous les détails. Voici les options possibles. Rien n’a changé.":
            "I can’t verify every detail. These are available ways to proceed. Nothing has changed."));
    }

    public static string ExplainMiss(Scene scene,string input,bool live)
    {
        bool fr=InFrench(input);
        if(scene.Interventions.Count>0)return fr?"Cette action ne correspond pas au passage affiché. Choisissez une option visible.":
            "That action does not match this part of the passage. Choose one of the visible options.";
        if(CommandPhrasing.Parse(input,true) is { } p)
        {
            if(p.Person || p.Item || p.Object.Length==0)return fr?"Précisez la personne ou la chose concernée.":
                "Name the person or object you mean. I can’t identify the target here.";
            if(p.Speech)return fr?"Nommez une personne présente et donnez les mots à prononcer.":
                "Name a listener here and give the exact words to say.";
            if(HasMethod(p.Object))return fr?"Je ne peux pas établir que ce moyen est disponible. Essayez de préciser votre but.":
                "I can’t verify that method here. Try describing the result you want.";
            if(Family(p.Verb)=="study")
                return fr?"Je ne peux pas établir ce détail à partir du passage visible. Essayez « Regarder autour de moi ».":
                    "I can’t establish that detail from the visible passage. Try “What do I notice?”";
            if(Family(p.Verb) is "open" or "close")
                return fr?"Aucune manipulation vérifiée de cet objet n’est disponible. Essayez de l’examiner.":
                    "I can’t verify a way to operate that object here. Try examining it first.";
            if(Family(p.Verb)=="deliver")
                return fr?"Précisez l’objet, son destinataire et le moyen de transfert disponible.":
                    "I can’t verify that transfer. Name the item, its recipient and an available way to deliver it.";
            if(Family(p.Verb) is "approach" or "enter")
                return fr?"Je ne trouve pas de trajet vérifié vers ce lieu depuis ici. Choisissez une destination accessible.":
                    "I can’t verify a route there from here. Choose a reachable destination.";
        }
        return fr ? (live ? "Impossible de vérifier cette action ici." : "Aucune action hors ligne ne correspond à cette demande.")+
            " Essayez « Que puis-je faire ici ? »." :
            (live ? "I couldn’t verify this action here." : "I couldn’t match this request offline.")+
            " Try “What can I do here?” or name one action and its target.";
    }

    private static readonly string[] Methods=[" with "," using "," by "," via "," avec "," à l aide de "," en utilisant "," par "];
    private static bool RequiresSpecificMeans(CommandPhrasing.Phrase phrase) =>
        phrase.Verb is "open" or "ouvrir" or "close" or "fermer" && HasMethod(phrase.Object);
    private static bool IsMovement(CommandPhrasing.Phrase phrase,string purpose)=>purpose is "approach" or "enter" ||
        phrase.Verb is "fly toward" or "voler vers" or "return to" or "retourner à" or "leave" or "quitter" or "sortir de";
    private static string Destination(CommandPhrasing.Phrase phrase)
    {
        var target=phrase.Object;
        // A carried item or the name of the road can precede the actual
        // destination. Preserve its full ordered name, including numbers,
        // qualifiers and identifiers such as "North" or "Two".
        if(phrase.Verb is "carry" or "take" or "prendre" or "emprunte" or "emprunter")
        {
            foreach(var divider in new[]{" jusqu à "," vers "," to "})
            {
                var cut=target.LastIndexOf(divider,StringComparison.Ordinal);
                if(cut<0)continue;
                target=target[(cut+divider.Length)..];
                if(divider==" vers " && target.IndexOf(' ') is >0 and var end &&
                    target[..end] is "le" or "la" or "les" or "l")
                    target=target[(end+1)..];
                break;
            }
        }
        return WithoutMethod(target);
    }
    private static bool HasMethod(string text)=>Methods.Any(m=>text.Contains(m,StringComparison.Ordinal));
    private static string WithoutMethod(string text)
    {
        int cut=Methods.Select(m=>text.IndexOf(m,StringComparison.Ordinal)).Where(i=>i>0).DefaultIfEmpty(text.Length).Min();
        return text[..cut];
    }
}
