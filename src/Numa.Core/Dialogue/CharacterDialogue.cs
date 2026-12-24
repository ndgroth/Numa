using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class CharacterDialogue
{
    private static bool ContactCandidate(Scene scene, ScenePerson person) =>
        !scene.Ending && scene.ViewpointId != "source-narrator" && person.CanConverse && person.Id != scene.ViewpointId;

    public static IEnumerable<ScenePerson> Contacts(Scene scene) => scene.People.Where(p => ContactCandidate(scene,p) &&
        (SeesSignal(scene,scene.ViewpointId,p.Id) || Attention.OrdinarySoundChannel(scene,scene.ViewpointId,p.Id) ||
            Attention.SoundChannel(scene,scene.ViewpointId,p.Id) && CanConvey(scene,scene.ViewpointId,p.Id)));

    public static IEnumerable<ScenePerson> Partners(Scene scene) => Contacts(scene).Where(p =>
        Attention.SoundChannel(scene,scene.ViewpointId,p.Id) && CanConvey(scene,scene.ViewpointId,p.Id));

    private static ScenePerson Addressee(Scene scene, string target, string words, DialogueMode channel)
    {
        if (string.IsNullOrWhiteSpace(words) || words.Length > 600)
            throw new InvalidOperationException("Enter up to 600 characters of dialogue.");
        if (channel.Signal && !CommunicationProfile.ValidSignal(words.Trim()))
            throw new InvalidOperationException("Describe one observable signal without quoting speech.");
        return Contacts(scene).SingleOrDefault(p => p.Id == target)
            ?? throw new InvalidOperationException("That character is unavailable for conversation here.");
    }

    public static ScenePerson Addressee(Scene scene, string target, string words, string? mode = null) =>
        Addressee(scene,target,words,ResolveMode(scene,target,mode));

    public static (string Target, string Words, string? Mode)? QuotedRequest(Scene scene,string request)
    {
        var match=QuotedLine().Match(request.Trim());
        if (!match.Success) return null;
        var address = match.Groups["name"].Value.Trim();
        if (Recipient(scene,address,quoted:true) is not { } target) return null;
        return (target.Id,match.Groups["words"].Value.Trim(),Delivery(match,target.Mode));
    }

    private static string? Delivery(Match match, string? mode) =>
        match.Groups["soft"].Success ? "whisper|" + mode : match.Groups["loud"].Success ? "shout|" + mode : mode;

    // Keep an unavailable named contact out of action interpretation and free
    // prose as well. A longer name takes precedence over a shared first name.
    private static (string Id,string? Mode)? Recipient(Scene scene, string address, bool quoted=false)
    {
        var (people,language)=Address(scene,address,quoted);
        if (people.Length==0) return null;
        if (people.Length>1) throw new InvalidOperationException("Choose the intended participant from the conversation menu.");
        return (people[0].Id,Channel(scene,people[0],language));
    }

    private static (ScenePerson[] People,string? Language) Address(Scene scene,string address,bool strict)
    {
        var matches = scene.People.Where(p => ContactCandidate(scene,p))
            .SelectMany(p => p.Aliases.Append(p.Name).Select(name => (Person:p,name)))
            .Where(m => address.Equals(m.name,StringComparison.OrdinalIgnoreCase) ||
                address.StartsWith(m.name + " ",StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.name.Length).ToArray();
        if (matches.Length == 0) return ([],null);
        var name = matches[0].name;
        var people = matches.Where(m=>m.name.Length==name.Length).Select(m=>m.Person).DistinctBy(p=>p.Id).ToArray();
        var tail = address[name.Length..].Trim();
        if (!tail.StartsWith("in ",StringComparison.OrdinalIgnoreCase) && !tail.StartsWith("en ",StringComparison.OrdinalIgnoreCase))
        {
            if (strict && tail.Length != 0)
                throw new InvalidOperationException("Use one exact participant name and an available language.");
            return (people,null);
        }
        return (people,tail[3..].Trim());
    }

    private static string? Channel(Scene scene,ScenePerson person,string? requested)
    {
        var modes = Modes(scene,person.Id);
        if (!modes.Any(m => !m.Signal)) throw NoSpokenMode(modes);
        if (requested == null) return null;
        var channel = modes.FirstOrDefault(m => !m.Signal &&
            string.Equals(m.Language ?? scene.ManuscriptLanguage,requested,StringComparison.OrdinalIgnoreCase));
        if (channel is null) throw new InvalidOperationException("That language is unavailable for this conversation.");
        return channel.Id;
    }

    public static void CheckSpokenRequest(Scene scene, string request)
    {
        var match = Addressed().Match(request.Trim().TrimEnd('.', '!', '?'));
        if (match.Success) _ = Recipient(scene,match.Groups["address"].Value.Trim());
    }

    [GeneratedRegex(@"^(?:(?:i\s+)?(?:(?:speak|talk|say hello|whisper|speak directly)\s+to|ask|tell|address|reply to|respond to)|(?:je\s+)?(?:parle[r]?|demande[r]?|dis|dire|réponds|répondre)\s+à)\s+(?<address>[^,?!“”«»""]+)", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Addressed();

    [GeneratedRegex("""^(?:(?:(?:i\s+)?(?:tell|ask|say to|reply to|(?<soft>whisper) to|(?<loud>shout) to)|(?:je\s+)?(?:dis|dire|demande|demander|réponds|répondre|(?<soft>chuchote[r]?)|(?<loud>crie[r]?))\s+à)\s+(?<name>[^,:"“”«»]{1,190}?)\s*[:,]?\s*["“«](?<words>[^"“”«»]+)["”»]|(?:(?:i\s+)?(?:say|(?<soft>whisper)|(?<loud>shout))|(?:je\s+)?(?:dis|dire|(?<soft>chuchote[r]?)|(?<loud>crie[r]?)))\s+["“«](?<words>[^"“”«»]+)["”»]\s+(?:to|à)\s+(?<name>[^,:"“”«»]{1,190}?))[.!]?$""",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLine();

    public static (StoryAction Action, Reading State) Speak(BookEdition book, Reading state, string target,
        string words, string? reply, string? mode = null, bool signalReviewed = false)
    {
        var scene = book.Scenes.Single(s => s.Id == state.SceneId).At(state);
        var channel = ResolveMode(scene,target,mode);
        var person = Addressee(scene,target,words,channel);
        words = words.Trim();
        if (channel.Signal && !signalReviewed && !EstablishedSignal(scene,words))
            throw new InvalidOperationException("Try a movement or sound established for this character.");
        CheckDelivery(scene,state,target,words,channel);
        var exchange = !channel.Signal && Attention.SoundReaches(scene,state,target,scene.ViewpointId) &&
            CanConvey(scene,target,scene.ViewpointId);
        var passage = channel.Signal
            ? SignalText(DialogueCast.Viewpoint(book,scene)?.Name ?? person.SubjectName ?? "Someone",words)
            : $"“{words}”";
        List<SpokenSpan> speech = channel.Signal ? [] : [new(0,passage.Length,scene.ViewpointId) { Delivery = channel.Delivery }];
        var label = channel.Signal ? $"Signal to {person.Name}" : channel.Language is { } language
            ? $"Speak to {person.Name} in {language}" : $"Speak to {person.Name}";
        // A cited signal can answer a question. It cannot grant an agreement,
        // physical action or translation.
        var response = exchange ? null : VisibleResponse(scene,state,target,
            Profile(scene,target)?.Signal ?? (channel.Signal ? "returns a signal." : "responds without words."));
        if (response is not null) passage += "\n\n" + SignalText(person.Name,response);
        var action = new StoryAction { Id="speak-to-character", Label=label, Passage=passage, Speech=speech };
        var next = StoryEngine.ApplyResolved(book,state,action);
        next = Deliver(book,scene,state,next,action.Id,person,words,channel);
        if (exchange && book.FormatVersion >= BookEdition.SimulationFormat)
            next = SocialInteractions.DecideSpeech(book,scene,state,next,person,words) ?? next;
        if (response != null && SocialDynamics.Transcript(next) is { } exchangeResult &&
            exchangeResult.ActorId == person.Id)
        {
            // The authored answer replaces the generic acknowledgment, including in replay.
            var spokenText = passage[..passage.IndexOf("\n\n",StringComparison.Ordinal)];
            action = new StoryAction { Id=action.Id,Label=label,Passage=spokenText,Speech=speech };
            next.Turns[^1] = next.Turns[^1] with { Passage=spokenText };
        }
        else if (response != null)
            Remember(scene,person,next.Revision,next.CharacterMemories,response,null,signal:true,answer:true,next);
        var spoken = (action,next);
        return reply is null || !exchange || SocialDynamics.Transcript(next)!=null ? spoken : WithReply(book,spoken,target,reply);
    }

    internal static Reading Deliver(BookEdition book, Scene scene, Reading before, Reading next, string actionId,
        ScenePerson person, string words, DialogueMode channel)
    {
        var memories = new List<CharacterMemory>(next.CharacterMemories);
        Remember(scene,person,next.Revision,memories,words,channel.Language,channel.Signal,answer:false,before,channel.Delivery);
        next = next with { CharacterMemories=memories };
        if (!channel.Signal) next = Negotiations.Hear(book,scene,next,scene.ViewpointId,person.Id,words);
        next = SocialDynamics.Advance(book,scene,next,actionId,
            channel.Signal ? null : person.Id, words, channel.Signal ? person.Id : null);
        return ReaderIntentions.AfterSpeech(book,scene,before,next);
    }

    internal static string SignalText(string name, string gesture) =>
        $"{name} {gesture}" + (char.IsPunctuation(gesture[^1]) ? "" : ".");

    internal static void Remember(Scene scene, ScenePerson partner, int revision, List<CharacterMemory> memories,
        string expression, string? language, bool signal, bool answer,Reading? state=null, string? delivery=null)
    {
        var speaker = answer ? partner.Id : scene.ViewpointId;
        var listener = answer ? scene.ViewpointId : partner.Id;
        var senderKind = signal ? "sent-signal" : "said-to";
        memories.Add(new(speaker,listener,senderKind,expression,scene.Id,revision,answer ? partner.SubjectName : partner.Name)
            { Language = language });
        void Receive(string id, string? name, bool witness)
        {
            if (signal && (state == null ? !SeesSignal(scene,speaker,id) : !SignalReaches(scene,state,speaker,id,expression))) return;
            if (state!=null) name=CharacterReality.Identity(state,id,speaker)?.Detail ?? name;
            if (witness && !signal && state != null &&
                !Attention.Full(scene,state,speaker,id,language,expression,delivery,name,revision,memories)) return;
            var kind = signal ? "observed-signal" : !Understands(scene,id,language) ? "unfamiliar-speech" :
                witness ? "overheard-speech" : "heard-from";
            // Unrecognized words, including their language, are never copied to
            // the listener. Learning a language later cannot translate this memory.
            memories.Add(kind == "unfamiliar-speech"
                ? new(id,speaker,kind,"",scene.Id,revision,name)
                : new(id,speaker,kind,expression,scene.Id,revision,name) { Language = language });
        }
        Receive(listener,answer ? partner.Name : partner.SubjectName,false);
        foreach (var witness in scene.People.Where(p => p.Id != speaker && p.Id != listener &&
            (signal && IsAudibleSignal(expression) ? WorldRules.Listens(scene,p) :
             signal ? Attention.Sees(scene,speaker,p.Id) : Attention.ObservesSpeech(scene,speaker,p))))
            Receive(witness.Id,answer ? partner.Name : witness.SubjectName,true);
    }

    // Composition can supply the other half of a resolved exchange. It cannot run the turn again.
    public static (StoryAction Action, Reading State) WithReply(BookEdition book,
        (StoryAction Action, Reading State) spoken, string target, string reply)
    {
        var (action,state) = spoken;
        var scene = book.Scenes.Single(s => s.Id == state.SceneId).At(state);
        var partner = Addressee(scene,target,reply);
        if (action.HasGeneratedReply || action.Id != "speak-to-character" || SocialInteractions.Resolved(state,target) ||
            state.Turns.LastOrDefault() is not { ActionId: "speak-to-character" } turn ||
            turn.Passage != action.Passage || turn.Revision != state.Revision ||
            !CanReply(scene,state,target,out var language))
            throw new InvalidOperationException("This turn has no outstanding reply from that character.");
        var passage = $"{action.Passage}\n\n“{reply}”";
        var speech = new List<SpokenSpan>(action.Speech) { new(action.Passage.Length+2,reply.Length+2,target) };
        var answered = new StoryAction { Id=action.Id, Label=action.Label, Passage=passage, Speech=speech, HasGeneratedReply=true };
        var turns = new List<Turn>(state.Turns);
        turns[^1] = turn with { Passage=passage, Speech=speech };
        var memories = new List<CharacterMemory>(state.CharacterMemories);
        Remember(scene,partner,state.Revision,memories,reply,language,signal:false,answer:true,state);
        if(Negotiations.ReviewReply(book,scene,state,target,reply)!=null)
            state=Negotiations.Hear(book,scene,state,target,scene.ViewpointId,reply);
        return (answered,state with { Turns=turns, CharacterMemories=memories });
    }
}
