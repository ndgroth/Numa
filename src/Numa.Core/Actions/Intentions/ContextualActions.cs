using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReaderIntentions
{
    [GeneratedRegex("""^(?:(?:(?:i\s+)?(?:reply|answer|say|respond|ask(?: him| her| them)?)|(?:je\s+)?(?:lui\s+)?(?:dis|demande|réponds|répondre))\s*[:,]?\s*["“«](?<words>[^"“”«»]+)["”»]|(?<again>ask again|repeat my question|je répète ma question|répéter ma question))[.!]?$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FollowUpPattern();

    [GeneratedRegex(@"^(?<order>if|when)\s+(?<condition>.+?)\s+then\s+(?<action>.+)$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConditionalOrder();

    [GeneratedRegex(@"^(?:i\s+)?(?:(?:carry\s+out|perform|do|make|take)\s+(?:a\s+|an\s+)?(?:quick\s+|brief\s+)?inventory(?:\s+of\s+my\s+(?:items|possessions|belongings|things|gear))?|(?:review|check|inspect)\s+(?:what\s+i(?:'m|\s+am)\s+carrying|my\s+possessions))(?<tail>[.!]?|\s*[,;]?\s+(?:then|before)\s+.+)$",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex InventoryRequest();

    [GeneratedRegex(@"^(?:je\s+)?(?:(?:fais|faire|dresse|dresser)\s+l['’]inventaire(?:\s+de\s+mes\s+(?:affaires|objets))?|(?:consulte|consulter|vérifie|vérifier)\s+mon\s+inventaire)(?<tail>[.!]?|\s*[,;]?\s+(?:puis|ensuite|avant)\s+.+)$",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex FrenchInventoryRequest();

    public static string Normalize(string input)
    {
        if (!input.Any(c=>c is '"' or '“' or '”' or '«' or '»'))
        {
            foreach (var prefix in new[]{"I'd like to ","I’d like to ","I would like to ","I want to ","Please ","Je voudrais ","J’aimerais ","J'aimerais "})
                if (input.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && input.Length>prefix.Length)
                {
                    input=input[prefix.Length..].TrimStart();
                    break;
                }
            // "Carry out an inventory" is an enquiry. It cannot select a
            // pending instruction by its number or inspect another owner.
            if(InventoryRequest().Match(input) is { Success:true } inventory)
                return "Check my inventory"+inventory.Groups["tail"].Value;
            if(FrenchInventoryRequest().Match(input) is { Success:true } frenchInventory)
                return "Vérifier mon inventaire"+frenchInventory.Groups["tail"].Value;
        }
        if (input.StartsWith("always ",StringComparison.OrdinalIgnoreCase)) return "always: "+input[7..];
        var conditional = ConditionalOrder().Match(input);
        return conditional.Success && !input.Any(c => c is '"' or '“' or '”')
            ? $"when: {conditional.Groups["condition"].Value} then {conditional.Groups["action"].Value}" : input;
    }

    private static CharacterMemory? Conversation(Scene scene, Reading state) =>
        state.CharacterMemories.FindLast(m => m.SceneId == scene.Id && m.CharacterId == scene.ViewpointId &&
            ReadingConcepts.Remembered(state,m) && m.Kind is "said-to" or "heard-from");

    public static (string Target,string Words,string? Mode)? FollowUp(Scene scene, Reading state, string input)
    {
        var match = FollowUpPattern().Match(input);
        if (!match.Success) return null;
        var latest = Conversation(scene,state);
        if (latest != null && !CurrentEncounter(state,scene,latest.Revision))
            throw new InvalidOperationException("Name a current participant to start a new conversation.");
        var previous = match.Groups["again"].Success ? state.CharacterMemories.FindLast(m =>
            m.SceneId == scene.Id && m.Kind == "said-to" && m.CharacterId == scene.ViewpointId &&
            m.SubjectId == latest?.SubjectId && ReadingConcepts.Remembered(state,m)) : null;
        if (previous?.ReportedSpeech==true)
            throw new InvalidOperationException("The last instruction was reported indirectly. Give it again or supply the exact words to say.");
        var words = previous?.Item ?? match.Groups["words"].Value;
        var contacts = CharacterDialogue.Contacts(scene).ToList();
        if (words.Length == 0 || contacts.Count == 0)
            throw new InvalidOperationException("There is no conversation to continue here.");
        var target = contacts.Find(p => p.Id == latest?.SubjectId);
        if (target == null && latest == null)
        {
            var options=contacts.Where(p => CharacterDialogue.CanConvey(scene,scene.ViewpointId,p.Id))
                .Select(p => $"Tell {p.Name} “{words}”").Where(text=>text.Length<=600).Take(4).ToList();
            if (options.Count != 0) throw new ClarificationNeeded(options);
        }
        if (target == null || !CharacterDialogue.CanConvey(scene,scene.ViewpointId,target.Id))
            throw new InvalidOperationException("This speaker and listener cannot continue that conversation.");
        var language = previous?.Language ?? latest?.Language;
        return (target.Id,words,language == null ? null : "speech:"+language);
    }

    [GeneratedRegex(@"^(?:(?:please|i|je|j|we|let me|i would like to|i d like to|i want to|i decide to|i am|i m|i will|i ll|je voudrais|j aimerais|je veux|je vais|je préfère|s il vous plaît) )*(?:no|not|never|don t|dont|do not|can t|cannot|won t|will not|wouldn t|would not|refuse to|avoid|ne|n|pas|jamais|sans)(?: |$)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NegativeStart();

    [GeneratedRegex(@"\b(?:and|but|or|et|ou|mais|puis|then|ensuite|before|after|avant de|après avoir)\s+(?:(?:i|je|j|also|then|ensuite|puis|please|me|m|do|ne|n)\s+)*(?<verb>[\p{L}]+)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FurtherClause();

    public static void ValidateUtterance(string input)
    {
        if (IsControl(input)) return;
        // A speaker can say “do not go”. Only the actor's command is subject
        // to the polarity and sequencing check. The dialogue parser owns words.
        int quote=input.IndexOfAny(['"','“','«']);
        var lead=quote<0 ? input : input[..quote];
        var text=StoryEngine.NormalizeWords(lead);
        if (NegativeStart().IsMatch(text) || FurtherClause().Matches(text).Any(m =>
            CommandPhrasing.IsVerb(m.Groups["verb"].Value) && !Simultaneous(text,m)))
            throw new InvalidOperationException("Give one affirmative action, or separate steps with “then”.");
    }

    // Holding still while listening is one possible observation. Preserve
    // both parts for review without selecting either as a standalone action.
    private static bool Simultaneous(string text,Match clause)
    {
        if (!clause.Value.StartsWith("and ",StringComparison.Ordinal) &&
            !clause.Value.StartsWith("et ",StringComparison.Ordinal)) return false;
        var first=text.Split(' ').FirstOrDefault(t => t is not ("i" or "je" or "j" or "please"));
        return first is "wait" or "pause" or "stay" or "stand" or "remain" or "stop" or
            "attendre" or "attends" or "rester" or "reste" &&
            clause.Groups["verb"].Value is "listen" or "watch" or "look" or "observe" or
                "écouter" or "écoute" or "regarder" or "regarde" or "observer";
    }

    internal static bool CurrentEncounter(Reading state,Scene scene,int revision) =>
        state.Turns.TakeLast(16).All(t => t.Revision<=revision || t.SceneId==scene.Id && t.FromSceneId==scene.Id) &&
        state.Revision-revision<=16;

    private static IReadOnlyList<CommandPhrasing.Phrase> References(Scene scene,Reading state,CommandPhrasing.Phrase phrase)
    {
        if (!phrase.Item && !phrase.Person) return [phrase];
        var names=new List<string> { "" };
        var contacts=new List<string> { "" };
        bool uncertain=phrase.Cautious;
        if (phrase.Item)
        {
            var focus=state.Directives.FindLast(d => d.Kind=="focus" && d.ActorId==scene.ViewpointId);
            var held=state.PersonalItems.Where(i=>!i.Consumed && i.HolderId==scene.ViewpointId &&
                (i.Container==null || scene.Capabilities?.CanUseStorage!=false)).Take(40).ToArray();
            if (focus?.ItemId != null && CurrentEncounter(state,scene,focus.Revision))
            {
                if (held.Count(i=>i.Name==focus.Text)>1) uncertain=true;
                held=held.Where(i=>i.Id==focus.ItemId).ToArray();
            }
            else if (held.Length!=1) uncertain=true;
            names=held.Select(i=>StoryEngine.NormalizeWords(i.Name)).Where(s=>s.Length>0).Distinct().ToList();
        }
        if (phrase.Person)
        {
            var memory=Conversation(scene,state);
            var people=scene.People.Where(p=>p.Id!=scene.ViewpointId).Take(32).ToArray();
            if (memory != null && CurrentEncounter(state,scene,memory.Revision))
                people=people.Where(p=>p.Id==memory.SubjectId).ToArray();
            else uncertain=true;
            if (phrase.Speech) people=people.Where(p=>p.CanConverse &&
                CharacterDialogue.CanConvey(scene,scene.ViewpointId,p.Id)).ToArray();
            contacts=people.Select(p=>StoryEngine.NormalizeWords(p.Name)).Where(s=>s.Length>0).Distinct().ToList();
        }
        if (names.Count==0 || contacts.Count==0)
            throw new InvalidOperationException("Name an object or participant available to this character.");
        if (names.Count*contacts.Count>64)
            throw new InvalidOperationException("Name the intended object and participant.");
        return (from item in names from person in contacts select phrase with
        {
            Object=phrase.Object.Replace("@item",item,StringComparison.Ordinal).Replace("@person",person,StringComparison.Ordinal),
            Cautious=uncertain
        }).ToArray();
    }

    private enum Fit { None, Partial, Complete }

    public static bool EquivalentCommands(string first,string second)
    {
        if (StoryEngine.MatchText(first)==StoryEngine.MatchText(second)) return true;
        var a=CommandPhrasing.Parse(first,true);
        var b=CommandPhrasing.Parse(second,false);
        return a!=null && b!=null && CommandPhrasing.SameAction(a,b);
    }

    private static Fit Compare(StoryAction action,IReadOnlyList<CommandPhrasing.Phrase> requests)
    {
        var result=Fit.None;
        foreach (var text in action.Aliases.Prepend(action.Label))
        {
            if (CommandPhrasing.Parse(text,false) is not { } target) continue;
            foreach (var request in requests)
            {
                if (request.Object.Length==0 && target.Verb.StartsWith(request.Verb+" ",StringComparison.Ordinal))
                    result=Fit.Partial;
                if (request.Object.Length>0 && request.Object==target.Object &&
                    (request.Verb is "walk to" or "enter" && target.Verb=="walk into" ||
                     request.Verb=="get on" && target.Verb=="board" ||
                     request.Verb=="point out" && target.Verb=="indicate" ||
                     request.Verb=="montrer du doigt" && target.Verb=="désigner" ||
                     request.Verb=="examiner" && target.Verb=="observer" ||
                     request.Verb=="inspect" && target.Verb=="observe" ||
                     request.Verb=="gagner" && target.Verb=="entrer dans" && request.Object.EndsWith(" à pied",StringComparison.Ordinal)))
                    result=Fit.Partial;
                if (CommandPhrasing.SameAction(request,target))
                {
                    if (!request.Cautious) return Fit.Complete;
                    result=Fit.Partial;
                    continue;
                }
                if (request.Verb!=target.Verb) continue;
                // Omitted qualifiers may narrow the question. Additional words
                // in the request are never silently dropped to fit a choice.
                if (target.Object.Length==0) continue;
                if (request.Object is "" or "the" or "a" or "an" or "le" or "la" or "les" ||
                    target.Object.StartsWith(request.Object+" ",StringComparison.Ordinal) ||
                    target.Object.EndsWith(" "+request.Object,StringComparison.Ordinal)) result=Fit.Partial;
            }
        }
        return result;
    }

    // A definite short name can omit the current place, but never a colour,
    // owner or direction merely because only one action is unlocked.
    private static bool ImpliedBySetting(Scene scene, Reading state, string input, CommandPhrasing.Phrase request,
        StoryAction action, IEnumerable<StoryAction> alternatives)
    {
        if (request.Cautious || request.Item || request.Person || request.Speech || input.Contains('?') ||
            request.Object.Length==0 || CommandPhrasing.Parse(action.Label,false) is not { } target) return false;
        var frenchEntry = request.Verb=="entrer dans" && target.Verb=="entrer dans" &&
            target.Object==request.Object+" à pied";
        if (frenchEntry && (scene.Interventions.Count!=0 ||
            StoryEngine.MatchText(input).Contains(" dans un ",StringComparison.Ordinal) ||
            StoryEngine.MatchText(input).Contains(" dans une ",StringComparison.Ordinal))) return false;
        if ((frenchEntry || request.Verb=="enter" && target.Verb=="walk into" && target.Object==request.Object) &&
            action.To!=null && action.To!=scene.Id)
        {
            // An unqualified entry can use the only ordinary walking route.
            // A second way in, even one currently locked, needs a choice.
            return !alternatives.Any(other => other.Id!=action.Id && (other.To==action.To ||
                other.Aliases.Prepend(other.Label).Any(label =>
                    CommandPhrasing.Parse(label,false) is { } route &&
                    (route.Verb is "enter" or "walk into" or "entrer dans" ||
                        route.Object.StartsWith("into ",StringComparison.Ordinal) || route.Object.StartsWith("dans ",StringComparison.Ordinal)) &&
                    (" "+route.Object+" ").Contains(" "+request.Object+" ",StringComparison.Ordinal))));
        }
        if (scene.Interventions.Count!=0 || request.Verb!=target.Verb || action.To!=null ||
            request.Object.Any(c=>!char.IsLetter(c))) return false;
        var noun = request.Object;
        var location = StoryEngine.NormalizeWords(scene.Location).Split(' ');
        var parts = target.Object.Split(' ');
        var french = parts is [var item,"de",var place] && item==noun &&
            CommandPhrasing.IsFrenchSetting(place,location);
        if (!french && !(parts is [var descriptor,var name] && name==noun &&
            CommandPhrasing.IsEnglishPlace(descriptor) && location.Contains(descriptor,StringComparer.Ordinal))) return false;
        bool Definite(string word) => french ? word is "la" or "le" or "l" or "les" : word=="the";
        var command=StoryEngine.MatchText(input).Split(' ');
        var subject=Array.IndexOf(command,noun);
        if (subject<=0 || !Definite(command[subject-1])) return false;
        var words=StoryEngine.NormalizeWords(SceneContinuity.Passage(scene,state)).Split(' ');
        var index=Array.IndexOf(words,noun);
        return index>0 && Definite(words[index-1]) && Array.LastIndexOf(words,noun)==index &&
            !alternatives.Any(other=>other.Id!=action.Id && other.Aliases.Prepend(other.Label).Any(label=>
                CommandPhrasing.Parse(label,false) is { } alternative && alternative.Verb==request.Verb &&
                alternative.Object.Split(' ').Contains(noun,StringComparer.Ordinal)));
    }

    public static string Complete(Scene scene, Reading state, IReadOnlyList<StoryAction> choices, string input,
        BookEdition? book=null)
    {
        if (IsControl(input) || choices.Count==0 || input.Any(c=>c is '"' or '“' or '”' or '«' or '»')) return input;
        if (StoryEngine.MatchAction(choices,input)!=null) return input;
        var text=StoryEngine.MatchText(input);
        if (ChoiceQuestion().Match(text) is { Success:true } query)
            OfferChoices(choices,query);
        if (RepeatsAction(text))
            return PreviousAction(scene,state,choices)?.Label ??
                throw new InvalidOperationException("That action cannot be repeated here.");
        if (book != null && state.PersonalItems.Count > 0 && Available(scene,state) && Freedom(state) != NarrativeFreedom.Faithful)
            IncidentalActions.ClarifyInventory(book, scene, state, choices, input);
        if (text.Length<2 || CommandPhrasing.Parse(input,true) is not { } request) return input;
        var variants=References(scene,state,request);
        var matches=choices.Select(a => (Action:a,Match:Compare(a,variants))).Where(pair=>pair.Match!=Fit.None).ToArray();
        var complete=matches.Where(pair=>pair.Match==Fit.Complete).Select(pair=>pair.Action).ToArray();

        // A locked synonym never becomes a path through an unrelated action.
        var available=choices.Select(a=>a.Id).ToHashSet(StringComparer.Ordinal);
        var declared=scene.Actions.Concat(book?.Rules.Where(r=>r.AppliesTo(scene)).Select(r=>r.Action) ?? []);
        if (declared.Any(a=>!available.Contains(a.Id) && Compare(a,variants)==Fit.Complete))
            throw new InvalidOperationException("That prepared action is unavailable in this situation.");
        if (complete.Length==0 && matches.Length==1 &&
            ImpliedBySetting(scene,state,input,request,matches[0].Action,choices.Concat(declared)))
            complete=[matches[0].Action];
        if (complete.Length==1 && StoryEngine.MatchAction(choices,complete[0].Label)==complete[0].Id)
        {
            CharacterDialogue.CheckSpokenRequest(scene,complete[0].Label);
            return complete[0].Label;
        }
        if (matches.Length>0)
        {
            var options=(complete.Length>0 ? complete : matches.Select(pair=>pair.Action))
                .Where(a=>StoryEngine.MatchAction(choices,a.Label)==a.Id)
                .Select(a=>a.Label).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
            if (options.Length==0) throw new InvalidOperationException("Choose the intended action on the menu.");
            // In first person, être and suivre have the same form. Never
            // turn an introduction into a movement without confirmation.
            if (request.Verb=="suivre" && text.StartsWith("je suis ",StringComparison.Ordinal))
                throw new ClarificationNeeded(options, "Voulez-vous suivre cette personne ?");
            throw new ClarificationNeeded(options);
        }
        if (book!=null && Available(scene,state) && Freedom(state)!=NarrativeFreedom.Faithful &&
            request.Verb is "take" or "prendre" or "retrieve" or "récupérer")
            IncidentalActions.ClarifyPickup(book,scene,state,input);
        if (request.Item && !request.Person && variants is [{ Cautious:false } expansion] &&
            request.Verb is "place" or "leave" or "mettre" or "poser" or "ranger" or "glisser" or "laisser" &&
            request.Object.StartsWith("@item ",StringComparison.Ordinal))
        {
            // Preserve the item's spelling and the requested destination.
            // Normalization used for comparison can remove apostrophes.
            var suffix=request.Object["@item".Length..];
            if (suffix.Split(' ',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is not
                ("on" or "in" or "into" or "onto" or "inside" or "sur" or "dans")) return input;
            var name=expansion.Object[..^suffix.Length];
            var actual=state.PersonalItems.Where(i=>i.HolderId==scene.ViewpointId && !i.Consumed &&
                StoryEngine.NormalizeWords(i.Name)==name).Take(2).ToArray();
            if (actual is [var item])
            {
                var match=PlaceReference().Match(input);
                if (match.Success) return (request.Verb=="leave" ? "put" : request.Verb)+" "+item.Name+" "+match.Groups["where"].Value;
            }
        }
        return input;
    }

    [GeneratedRegex(@"\s(?<where>(?:on|in|into|onto|inside|sur|dans)\s+.+)$",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PlaceReference();

    [GeneratedRegex(@"^(?:what (?:can|could|may) i (?:do|try)(?: (?:here|next|with (?:the |a |an )?(?<subject>.+)))?|(?:show|list)(?: me)? (?:my |the )?(?:options|choices)|(?<fr>(?:que puis je faire|qu est ce que je peux faire)(?: (?:ici|ensuite|avec (?:le |la |les |l )?(?<subject>.+)))?|quelles sont mes options))$",RegexOptions.CultureInvariant)]
    private static partial Regex ChoiceQuestion();

    public static string[] InPlace(IReadOnlyList<StoryAction> choices,string name)
    {
        var noun=Terms(name);
        return choices.Where(c=>noun.Count>0 && noun.IsSubsetOf(Terms(c.Label)) && SafeLabel(choices,c) &&
            c.To==null && CommandPhrasing.Parse(c.Label,false) is { } p && Family(p.Verb) is "study" or "use" or "utiliser")
            .Select(c=>c.Label).Distinct().Take(StoryEngine.MaximumSuggestions).ToArray();
    }

    private static void OfferChoices(IReadOnlyList<StoryAction> choices,Match query)
    {
        var subject=query.Groups["subject"].Value;
        var french=query.Groups["fr"].Success;
        // Only the current action pool and labels are public. Never search
        // aliases, the next scene, pending facts or the action outcome.
        var options=choices.Where(a=>a.Label.Length<=600 && (subject.Length==0 ||
                (" "+StoryEngine.MatchText(a.Label)+" ").Contains(" "+subject+" ",StringComparison.Ordinal)))
            .Where(a=>StoryEngine.MatchAction(choices,a.Label)==a.Id)
            .Select(a=>a.Label).Distinct(StringComparer.OrdinalIgnoreCase).Take(StoryEngine.MaximumSuggestions).ToArray();
        if (options.Length==0) throw new InvalidOperationException(french
            ? "Aucune action disponible ne mentionne ce sujet." : "No available action names that subject.");
        throw new ClarificationNeeded(options,french ? "Choisissez une action ou précisez votre demande." :
            "Choose one available action or describe another.");
    }

    public static IReadOnlyList<string> Clarify(IReadOnlyList<StoryAction> choices,string request)
    {
        if (IsControl(request) || CommandPhrasing.Parse(request,true) is not { Item:false,Person:false } phrase ||
            NegativeStart().IsMatch(StoryEngine.MatchText(request))) return [];
        // A reader may supply a title or a possessor absent from a short
        // label. Show the exact label for confirmation, never assume identity.
        bool Qualified(StoryAction action)
        {
            if (phrase.Verb is not ("inspect" or "examiner" or "follow" or "suivre") ||
                CommandPhrasing.Parse(action.Label,false) is not { } target || target.Verb!=phrase.Verb) return false;
            if (phrase.Verb is "follow" or "suivre")
            {
                var first=phrase.Object.IndexOf(' ');
                return target.Object.Contains(' ') && first>0 &&
                    phrase.Object[(first+1)..]==target.Object && phrase.Object[..first] is
                        "mr" or "mrs" or "ms" or "dr" or "doctor" or "sir" or "lady" or "madame" or "monsieur" or
                        "professor" or "captain" or "capitaine" or "prince" or "princess" or "princesse";
            }
            var owned=OwnedInspection().Match(phrase.Object);
            if (!owned.Success) return false;
            var noun=owned.Groups["subject"].Value;
            return target.Object==noun || target.Object.StartsWith(noun+" on ",StringComparison.Ordinal);
        }
        return choices.Where(a=>(Compare(a,[phrase])==Fit.Partial || Qualified(a)) && StoryEngine.MatchAction(choices,a.Label)==a.Id)
            .Select(a=>a.Label).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
    }

    [GeneratedRegex(@"^(?:\p{L}+ ){1,2}s (?:\p{L}+ ){0,2}(?<subject>\p{L}{3,})$",RegexOptions.CultureInvariant)]
    private static partial Regex OwnedInspection();
}
