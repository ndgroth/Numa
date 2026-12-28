using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed partial class StoryAction
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool ReportedSpeech { get; init; }
}

public static partial class CharacterDialogue
{
    // The comma or colon marks the start of the actual utterance. Everything
    // after it, including negations and conjunctions, belongs to the speaker.
    [GeneratedRegex(@"^(?:(?:i\s+)?(?:(?<ask>ask)|tell|say\s+to|reply\s+to|(?<soft>whisper)\s+to|(?<loud>shout)\s+to)|(?<fr>(?:je\s+)?(?:(?<ask>demande[r]?)|dis|dire|réponds|répondre|(?<soft>chuchote[r]?)|(?<loud>crie[r]?))\s+à))\s+(?<address>[^,:;?!]{1,190}?)\s*[:,]\s*(?<words>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DirectLine();

    [GeneratedRegex(@"^(?:i\s+)?(?<verb>ask|talk to|speak to)\s+(?:(?<address>[^,;:?!]{1,190}?)\s+)?(?<purpose>about|for|to)\s+(?<topic>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnglishInquiry();

    [GeneratedRegex(@"^(?:je\s+)?(?<verb>demande[r]?|parle[r]?)\s+(?:à\s+(?<address>[^,;:?!]{1,190}?)\s+)?(?:(?<help>de l['’]aide)|(?:des informations sur|à propos de|au sujet de|à propos du|au sujet du|à propos des|au sujet des)\s+(?<topic>.+))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FrenchInquiry();

    private static bool Quoted(string input) => input.IndexOfAny(['"','“','”','«','»'])>=0;

    public static bool IsDirectUtterance(string request) =>
        request.Length<=600 && !Quoted(request) && DirectLine().IsMatch(request.Trim());

    // In a reported command the infinitives describe what the listener is
    // being told to do. Neither one is an instruction to the story engine.
    // Keep the entire report, including perspective, pronouns and purpose.
    [GeneratedRegex(@"^(?:(?:please\s+)?(?:(?:i|i would like to|i want to|i['’]d like to)\s+)?(?:tell|instruct|order|command)\s+(?<address>[^,:;?!]{1,190}?)\s+(?:(?<negative>not|never)\s+)?to(?:\s+(?<body>.*))?|(?<fr>(?:(?:je\s+)?(?:dis|dire|ordonner)|j['’]ordonne)\s+à)\s+(?<address>[^,:;?!]{1,190}?)\s+(?:de\s+|d['’])(?<body>.*))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommandReport();

    // Explicit sequencing or a change back to the player is ambiguous.
    // A purpose clause such as "so I can ..." stays with the report.
    [GeneratedRegex(@"[;:]|[.!?]\s+\S|\b(?:then|afterwards|ensuite|puis)\b|(?:\b(?:and|but|or|while|whilst|et|mais|ou|pendant que|tandis que)\b|,|—)\s*(?:(?:also|now|next)\s+)*(?:i\b|we\b|je\b|nous\b|j['’])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SeparateCommand();

    public static bool IsCommandReport(string request) =>
        request.Length<=600 && !Quoted(request) && CommandReport().IsMatch(request.Trim());

    [GeneratedRegex(@"^(?:not|never|do not|don['’]?t|ne|n['’])\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NegativeInstruction();

    internal static string? ReportedBody(string request)
    {
        if (request.Length>600 || Quoted(request)) return null;
        var match=CommandReport().Match(request.Trim());
        var body=match.Groups["body"].Value.Trim();
        return match.Groups["negative"].Success || !body.Any(char.IsLetter) ||
            NegativeInstruction().IsMatch(body) || SeparateCommand().IsMatch(body) ? null : body;
    }

    internal static (string Target,string? Mode) ReportedRecipient(Scene scene,Reading state,string request)
    {
        var text=request.Trim();
        var match=CommandReport().Match(text);
        var body=match.Groups["body"].Value;
        if (!match.Success || text.Length>600 || Quoted(text) || text.Any(char.IsControl) ||
            !body.Any(char.IsLetter) || SeparateCommand().IsMatch(body))
            throw new InvalidOperationException("Give one instruction to the listener. Submit your own actions separately.");
        var address=match.Groups["address"];
        var (people,language)=Address(scene,address.Value.Trim(),strict:true);
        if (people.Length==0) throw MissingListener();
        if (people.Length==1) return (people[0].Id,Channel(scene,people[0],language));

        // Disambiguate only the address. Never turn reported wording into
        // an invented quotation or guess who a shared alias refers to.
        bool french=match.Groups["fr"].Success;
        var suffix=language==null ? "" : (french ? " en " : " in ")+language;
        var choices=new List<string>();
        foreach (var person in people)
        {
            try
            {
                var mode=ResolveMode(scene,person.Id,Channel(scene,person,language));
                CheckDelivery(scene,state,person.Id,text,mode);
                foreach (var label in person.Aliases.Prepend(person.Name))
                {
                    var name=label+suffix;
                    var suggested=text[..address.Index]+name+text[(address.Index+address.Length)..];
                    if (suggested.Length>600 || Quoted(suggested) ||
                        CommandReport().Match(suggested).Groups["address"].Value!=name ||
                        Address(scene,name,strict:true).People is not [var resolved] || resolved.Id!=person.Id) continue;
                    choices.Add(suggested);
                    break;
                }
            }
            catch (InvalidOperationException) { continue; }
            if (choices.Count==StoryEngine.MaximumSuggestions) break;
        }
        if (choices.Count==0) throw MissingListener();
        throw new ClarificationNeeded(choices,french ? "À qui voulez-vous parler ?" : "Who do you want to speak to?");
    }

    [GeneratedRegex(@"^(?:(?:i\s+)?(?:tell|answer|reply\s+to|say\s+to)|(?:je\s+)?(?:dis|dire|réponds|répondre)\s+à)\s+(?<rest>[^,;:]+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressedAnswer();

    // Drop an unambiguous address only within a pending question. The answer
    // itself must still match in full. No paraphrase is supplied on the player's behalf.
    internal static (string Target, string Words)? AnswerWords(Scene scene, string request)
    {
        var match = AddressedAnswer().Match(request);
        if (!match.Success) return null;
        var rest = match.Groups["rest"].Value;
        var (people, language) = Address(scene, rest, strict:false);
        if (people is not [var person] || language != null) return null;
        var name = person.Aliases.Append(person.Name)
            .Where(n => rest.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase)).MaxBy(n => n.Length);
        if (name == null) return null;
        var words = rest[name.Length..].TrimStart();
        if (words.StartsWith("that ",StringComparison.OrdinalIgnoreCase)) words = words[5..].TrimStart();
        if (words.StartsWith("que ",StringComparison.OrdinalIgnoreCase)) words = words[4..].TrimStart();
        return words.Length > 0 ? (person.Id, words) : null;
    }

    public static (string Target,string Words,string? Mode)? NaturalRequest(Scene scene,string request)
    {
        if (request.Length>600 || Quoted(request)) return null;
        var match=DirectLine().Match(request.Trim());
        if (!match.Success) return null;
        var words=match.Groups["words"].Value.Trim();
        if (words.Any(char.IsControl) || !words.Any(char.IsLetterOrDigit) ||
            match.Groups["ask"].Success && !words.EndsWith('?'))
            throw new InvalidOperationException("Give the exact words to say. End a question with a question mark.");
        var (listeners,language)=Address(scene,match.Groups["address"].Value.Trim(),strict:true);
        if (listeners.Length==0) throw MissingListener();
        if (listeners.Length>1) Confirm(scene,listeners,language,words,match.Groups["fr"].Success,Delivery(match,null));
        var target=listeners[0];
        var channel=Channel(scene,target,language);
        return (target.Id,words,Delivery(match,channel));
    }

    // Indirect requests express an intention, not a quotation. A suggested
    // line must pass the ordinary quoted dialogue path after the user picks it.
    public static void ClarifyIndirect(Scene scene,string request)
    {
        if (request.Length>600 || Quoted(request)) return;
        var text=request.Trim().TrimEnd('.','?','!').TrimEnd();
        var match=EnglishInquiry().Match(text);
        // A request to formulate a question has no named listener. Let the
        // ordinary scene reviewer check any proposed speech or reflection.
        if (match.Success && match.Groups["verb"].Value.Equals("ask",StringComparison.OrdinalIgnoreCase) &&
            StoryEngine.MatchText(match.Groups["address"].Value) is "a question" or "a few questions" or "questions")
            return;
        var french=!match.Success;
        if (french) match=FrenchInquiry().Match(text);
        if (!match.Success) return;
        var address=match.Groups["address"].Value.Trim();
        bool help=match.Groups["help"].Success;
        bool askingFor=match.Groups["purpose"].Value.Equals("for",StringComparison.OrdinalIgnoreCase);
        bool askingTo=match.Groups["purpose"].Value.Equals("to",StringComparison.OrdinalIgnoreCase);
        var verb=match.Groups["verb"].Value;
        if ((askingFor || askingTo) && !verb.Equals("ask",StringComparison.OrdinalIgnoreCase) ||
            askingTo && address.Length==0 ||
            help && !verb.StartsWith("demande",StringComparison.OrdinalIgnoreCase))
            throw MissingListener();
        var topic=match.Groups["topic"].Value.Trim();
        if (!help && (topic.Length is <1 or >140 || !topic.Any(char.IsLetterOrDigit) ||
            topic.Any(c=>!char.IsLetterOrDigit(c) && c is not (' ' or '-' or '\'' or '’')) ||
            StoryEngine.NormalizeWords(topic).Split(' ').Any(t=>t is "and" or "then" or "or" or "but" or
                "et" or "puis" or "ou" or "mais" or "ensuite" or "not" or "never" or "jamais" or "from" or "in" or "en")))
            throw new InvalidOperationException("Supply one short topic or give the exact words to say.");
        string words;
        if (french)
        {
            if (text.EndsWith(" du "+topic,StringComparison.OrdinalIgnoreCase)) topic="le "+topic;
            if (text.EndsWith(" des "+topic,StringComparison.OrdinalIgnoreCase)) topic="les "+topic;
            words=help ? "Pouvez-vous m’aider ?" : $"Que pouvez-vous me dire sur {topic} ?";
        }
        else if (askingTo)
        {
            // Confirm the speaker's words. Only the addressed character can
            // decide whether to comply, independently of this speech turn.
            if (!char.IsLetter(topic[0]) || StoryEngine.NormalizeWords(topic).Split(' ').Any(w =>
                w is "if" or "unless" or "otherwise" or "without" or "before" or "after" or "until" or "while" or "when"))
                throw new InvalidOperationException("Give one short request or supply the exact words to say.");
            words=$"Could you {topic}?";
        }
        else words=!askingFor ? $"What can you tell me about {topic}?" :
            topic.Equals("help",StringComparison.OrdinalIgnoreCase) ? "Could you help me?" : $"May I have {topic}?";
        if (address.Length==0)
        {
            var listeners=french ? Partners(scene).Take(2).ToArray() :
                Partners(scene).Where(p=>!p.Masked).Take(64).ToArray();
            if (french && listeners.Length!=1)
                throw new InvalidOperationException("Name one participant who can understand the question.");
            Confirm(scene,listeners,null,words,french);
        }
        var (people,language)=Address(scene,address,strict:true);
        if (askingTo) people=people.Where(p=>!p.Masked).ToArray();
        Confirm(scene,people,language,words,french);
    }

    private static InvalidOperationException MissingListener() =>
        new("Choose a participant who is present and understands this language.");

    private static void Confirm(Scene scene,ScenePerson[] people,string? language,string words,bool french,string? delivery=null)
    {
        var options=new List<string>();
        foreach (var person in people)
        {
            if (!CanConvey(scene,scene.ViewpointId,person.Id)) continue;
            var suffix=language==null ? "" : (french ? " en " : " in ")+language;
            var verb = delivery switch
            {
                "whisper|" => french ? "Chuchoter à" : "Whisper to",
                "shout|" => french ? "Crier à" : "Shout to",
                _ => french ? "Dire à" : "Tell"
            };
            var option=french ? $"{verb} {person.Name}{suffix} : «{words}»" : $"{verb} {person.Name}{suffix}, “{words}”";
            if (option.Length>600) continue;
            // A display name can itself be shared. An unaddressable option
            // should never be offered or silently assigned to another listener.
            try
            {
                if (QuotedRequest(scene,option) is { } parsed && parsed.Target==person.Id && parsed.Words==words)
                    options.Add(option);
            }
            catch (InvalidOperationException) { continue; }
            if (options.Count==StoryEngine.MaximumSuggestions) break;
        }
        if (options.Count==0) throw MissingListener();
        if (!french) throw new ClarificationNeeded(options, options.Count > 1
            ? "Who do you want to speak to?" : "Do you want to say this?");
        throw new ClarificationNeeded(options);
    }
}
