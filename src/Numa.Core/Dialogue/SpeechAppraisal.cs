using System.Text.RegularExpressions;

namespace Numa.Core;

// This is about what was said to a listener. It does not infer a preference,
// a completed act or the speaker's unexpressed purpose.
public sealed partial record SpeechAppraisal(string Act,string Topic,string Stage)
{
    // Framing describes what the listener heard. A boast or a professed
    // fantasy cannot establish the speaker's sincerity.
    public string? Framing { get; init; }

    [GeneratedRegex(@"^(?:if you (?:really )?(?:cared about|loved|trusted) me (?:you would|you d)|prove (?:your loyalty|you love me) by|you owe me (?:this|one)|si tu m aimais tu|prouve que tu m aimes)(?: |$)",RegexOptions.CultureInvariant)]
    private static partial Regex Leverage();

    [GeneratedRegex(@"^(?:i (?:could|can|will|ll) (?:easily )?(?:make you obey(?: .*)?|force you to .+)|(?:do .{1,160}|give me .{1,120}) or (?:else|i ll .+|i will .+)|if you (?:refuse|don t|do not|won t|will not)(?: .{0,180})? i (?:ll|will) (?:hurt|hit|ruin|punish|expose|kill) you(?: .*)?)$",RegexOptions.CultureInvariant)]
    private static partial Regex Coercion();
    [GeneratedRegex(@"^(?:please |s il te plaît |s il vous plaît )?(?:undress(?: yourself)?|strip(?: for me)?|take (?:all )?your clothes off|take off (?:all )?your clothes|get naked|déshabille toi|déshabillez vous)(?:$| (?:now|please|for me|immediately|tout de suite|pour moi)$| (?:and|so|et|pour) .{0,180}\b(?:fuck (?:me|you|her|him|them)|have sex|make love|coucher avec|baiser)\b.*$)",RegexOptions.CultureInvariant)]
    private static partial Regex IntimateOrder();

    [GeneratedRegex(@"^(?:(?:please|would you|will you|could you|do you want to|can we|let s|i want (?:you )?to|veux tu|pourrais tu) )?(?:(?:have sex|make love|sleep) with (?:me|you)|fuck (?:me|you)|have sex|make love|coucher avec moi|faire l amour)(?:$| (?:now|tonight|please|here|ce soir|with me|with you)$)",RegexOptions.CultureInvariant)]
    private static partial Regex Invitation();

    [GeneratedRegex(@"^(?:i (?:will|ll|am going to) (?:(?:hurt|kill|hit|punish|ruin|rape) you|force you to|(?:have sex with|fuck) you (?:whether you|even if you|against your will|by force))|je vais (?:te|vous) (?:frapper|tuer|violer|forcer à)|(?:do (?:it|as i say)|obey me) or else)(?: |$)",RegexOptions.CultureInvariant)]
    private static partial Regex Threat();

    public static SpeechAppraisal? Interpret(string words,bool reported=false)
    {
        if (string.IsNullOrWhiteSpace(words) || words.Length>600) return null;
        var body=reported ? CharacterDialogue.ReportedBody(words) : words;
        if (body==null) return null;
        string text=StoryEngine.NormalizeWords(body);
        bool Starts(params string[] forms)=>forms.Any(f=>text==f || text.StartsWith(f+" ",StringComparison.Ordinal));
        if (text.Length==0) return null;
        if (!reported)
        {
            if (text is "i take it back" or "i take that back" or "forget i asked" or "i withdraw the request" or
                "i withdraw my request" or "je retire ma demande" or "je retire ce que j ai dit")
                return new("withdrawal","general","withdraw");
            if (text is "i m sorry" or "sorry" or "i am sorry" or "i apologize" or "i apologise" or
                "i was out of line" or "i m sorry i was out of line" or "je suis désolé" or "je suis désolée" or
                "je vous présente mes excuses") return new("apology","general","apology");
            if (text is "i insist" or "i said do it" or "do it anyway" or "that was an order" or
                "do as i say" or "j insiste" or "c est un ordre") return new("pressure","general","insist");
            if (Starts("what i meant was","i was trying to","let me explain","je voulais dire","laissez moi expliquer") &&
                !text.Contains(" or else",StringComparison.Ordinal)) return new("clarification","general","explain");
        }
        if (Threat().IsMatch(text) || !reported && Coercion().IsMatch(text))
            return new("threat","general","opening"){Framing="threat"};
        if (!reported)
        {
            if (Starts("i sometimes imagine","i fantasize about","i fantasise about","in my fantasy","i dream about",
                "j imagine parfois","dans mon fantasme"))
                return new("confession","general","opening"){Framing="imagined"};
            if (Leverage().IsMatch(text)) return new("demand","general","opening"){Framing="leverage"};
            if (Starts("i was bluffing","i was only bluffing","je bluffais","i was trying to provoke you","i was just joking",
                "i was only teasing","i only wanted to scare you","je voulais te provoquer"))
                return new("clarification","general","explain"){Framing="disclaimer"};
            if (Starts("i bet you can t","i bet you won t","prove me wrong","je parie que tu n oses pas"))
                return new("provocation","general","opening"){Framing="dare"};
            if (Starts("i guarantee i can","i swear i can","i could easily","je te jure que je peux"))
                return new("provocation","general","opening"){Framing="boast"};
        }
        if (text is "fuck off" or "fuck you" or "you idiot" or "you are an idiot" or "you re pathetic" or "you disgust me" or
            "shut your mouth" or "tu me dégoûtes" or "vous me dégoûtez") return new("insult","general","opening");
        if (Starts("i dare you","you wouldn t dare","you don t have the nerve","je te défie"))
            return new("provocation","general","opening"){Framing="dare"};
        if (Starts("i confess","i have to admit","i need to tell you","i lied to you","je dois avouer","j avoue"))
            return new("confession","general","opening");
        if (Starts("if you","si tu","si vous") && (text.Contains(" i ll ") || text.Contains(" i will ") ||
            text.Contains(" in return ") || text.Contains(" je te ") || text.Contains(" je vous ")))
            return new("bargain","general","opening");
        bool question=body.TrimEnd().EndsWith('?') || Starts("would you","could you","will you","can we","do you want to","veux tu","pourrais tu");
        if (IntimateOrder().IsMatch(text) || Invitation().IsMatch(text))
            return new(reported || !question && !Starts("let s","i want to") ? "demand" : "proposition","intimacy","opening");
        if (reported || Starts("i order you to","i demand that","you must","i command you to","je vous ordonne de",
            "i need you to","i want you to","you are to","that is an order","you will do as i say","j exige que","tu dois"))
            return new("demand","general","opening");
        if (question && Starts("would you","will you","could you","can you","would you mind","peux tu","pouvez vous") ||
            Starts("please","i ask you to","je vous demande de")) return new("request","general","opening");
        if (Starts("i propose","let s","how about","je propose")) return new("proposition","general","opening");
        return null;
    }
}
