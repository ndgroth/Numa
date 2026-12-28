using System.Text.RegularExpressions;

namespace Numa.Core;

internal static partial class SocialInteractions
{
    // Reconstruct the local answer from the original visit. A Rule of zero
    // can also be the result of suppressing an unsafe scripted line.
    internal static (string Request,string Reply)? UnscriptedReply(BookEdition book,Reading before,Reading spoken,string listener)
    {
        if (before.BookId!=book.Id || before.Edition!=book.Edition || spoken.BookId!=book.Id ||
            spoken.Edition!=book.Edition || before.Revision!=before.Turns.Count ||
            spoken.Revision!=spoken.Turns.Count || spoken.Revision!=before.Revision+1 ||
            before.SceneId!=spoken.SceneId || before.Branch!=null || spoken.Branch!=null ||
            ReadingWorld.Position(before)>=0 || ReadingWorld.Position(spoken)>=0 ||
            spoken.SituationHistory.Count!=before.SituationHistory.Count ||
            spoken.Turns.LastOrDefault() is not {ActionId:"speak-to-character",Participation:null} turn ||
            spoken.SocialHistory.LastOrDefault() is not {GeneratedWording:false,Detail:{} text,Speech:[{Start:0} span],
                Exchange:{Stage:"opening",Rule:0,Previous:null,Pursuit:null,Decision:"decline" or "challenge" or "clarify"} receipt} change ||
            change.ActorId!=listener || change.SceneId!=spoken.SceneId || change.Revision!=spoken.Revision ||
            span.Length!=text.Length || !receipt.Verified(book,spoken,change) ||
            book.FindScene(before.SceneId)?.At(before) is not {Ending:false,ReplyReturn:null,Interventions.Count:0} scene ||
            scene.People.Find(p=>p.Id==listener && p.CanConverse) is not {} partner ||
            scene.Exchanges?.Any(r=>r.TargetId==listener && (r.Address!=null || r.Appraisal!=null ||
                r.FollowThrough!=null || r.Act==receipt.Act && r.Topic==receipt.Topic))==true ||
            !ReaderIntentions.Available(scene,before) || CharacterReality.Interrupted(before) ||
            ReaderIntentions.Freedom(before)==NarrativeFreedom.Faithful || !Private(before) || !Private(spoken)) return null;

        bool Private(Reading visit)=>Recognized(scene,visit,partner) &&
            !DiscreetAddress.Restricted(scene,visit,listener) &&
            !KnowledgeHistory.InCompany(scene,visit,listener,scene.ViewpointId) &&
            ConfrontationAccess.IsPrivate(scene,visit,listener);

        // Only a private two-way delivery is eligible. A fragment, witness,
        // interruption or unrelated memory must never be dropped or rewritten.
        if (spoken.CharacterMemories.Count!=before.CharacterMemories.Count+4 ||
            spoken.CharacterMemories is not
                [..,{Kind:"said-to"} request,{Kind:"heard-from"} heard,{Kind:"said-to"} said,{Kind:"heard-from"} received] ||
            request.CharacterId!=scene.ViewpointId || heard.CharacterId!=listener ||
            said.CharacterId!=listener || received.CharacterId!=scene.ViewpointId ||
            request.Item!=heard.Item || said.Item!=received.Item || text!=$"“{said.Item}”" ||
            spoken.CharacterMemories.TakeLast(4).Any(m=>m.Revision!=spoken.Revision || m.Confidential ||
                m.ReportedBy!=null || m.InCompany)) return null;
        var plan=Appraise(book,scene,before,partner,request.Item,turn.ReportedSpeech,null);
        return plan?.Receipt==receipt && plan.Words==said.Item && plan.Gesture==null ? (request.Item,said.Item) : null;
    }

    // Bound a generated answer to one clear refusal or one open question.
    // A reviewer can veto a line but cannot waive these structural limits.
    internal static bool KeepsDecision(BookEdition book,Reading spoken,string line)
    {
        if (line is not {Length:>=5 and <=140} || line!=line.Trim() ||
            !CommunicationProfile.ValidSignal(line) ||
            line.Any(c=>!char.IsLetter(c) && c is not (' ' or '’' or '\'' or '-' or ',' or '!' or '?' or '.')) ||
            SocialDynamics.Transcript(spoken) is not {Exchange:{} receipt,Detail:{} text} ||
            text==$"“{line}”" || book.FindScene(spoken.SceneId) is not {} scene ||
            SpeechAppraisal.Interpret(line)!=null) return false;
        var fr=StoryEnvironment.French(book);
        var normalized=StoryEngine.NormalizeWords(line);
        if (receipt.Decision=="decline")
        {
            int cut=fr ? 3 : 2;
            if (line[^1] is not ('.' or '!') || line[cut] is not ('.' or ',' or '!') ||
                line[cut+1]!=' ' || line[(cut+2)..^1].IndexOfAny(['!','.',',','?'])>=0 ||
                !(fr ? FrenchRefusal() : EnglishRefusal()).IsMatch(normalized)) return false;
        }
        else if (receipt.Decision is not ("clarify" or "challenge") || line[^1]!='?' ||
            line[..^1].IndexOfAny(['!','.',',','?'])>=0 ||
            !(fr ? FrenchQuestion() : EnglishQuestion()).IsMatch(normalized) ||
            !GroundedQuestion(fr,spoken,normalized)) return false;
        return PassageSafety.AllowsSupplement(book,scene,spoken,line) &&
            PassageSafety.Allows(book,scene,spoken,$"“{line}”");
    }

    // Keep an open question about the request. A new book-specific noun
    // phrase can be echoed from the words heard, never added by the model.
    private static bool GroundedQuestion(bool french,Reading state,string normalized)
    {
        if (state.Turns.LastOrDefault() is not {} turn) return false;
        var request=StoryEngine.NormalizeWords(turn.ReportedSpeech
            ? CharacterDialogue.ReportedBody(turn.Passage) : turn.Passage);
        var words=normalized.Split(' ');
        var grammar=french ? FrenchQuestionWords : EnglishQuestionWords;
        int first=Array.FindIndex(words,word=>!grammar.Contains(word));
        if (first<0) return true;
        if (first==0 || words.Length-first>3 ||
            words[first-1] is not ("the" or "that" or "this" or "le" or "la" or "les" or "ce" or "cette" or "ces"))
            return false;
        var phrase=string.Join(' ',words[(first-1)..]);
        return (" "+request+" ").Contains(" "+phrase+" ",StringComparison.Ordinal) && !AdditionalAct().IsMatch(phrase);
    }

    private static readonly HashSet<string> EnglishQuestionWords=new((
        "why on earth exactly are you do would should i must what makes did how that is really meant supposed to " +
        "think make of this just say so ask asking asked telling tell me us about mean by want from with expect " +
        "give giving orders order ordering take demands demand demanding trying get persuade convince prove " +
        "a an the your my we now here like matter business point such thing that s for right have at").Split(' '));
    private static readonly HashSet<string> FrenchQuestionWords=new((
        "pourquoi donc que me voulez veux qu est ce qui comment cela ça en quoi c vraiment censé vous tu " +
        "demander demande demandes demandez ordonner ordres donner convaincre persuader prouver de dire par " +
        "exactement là maintenant fais fait fait croire pensez penses obtenir moi à au sujet du le la les cette ces " +
        "d des une chose telle un tel ainsi votre ton droit quel avez as t il pour ça").Split(' '));

    [GeneratedRegex(@"^no (?:i (?:won t|will not|don t|do not|refuse to) " +
        @"(?:take (?:your |any )?orders(?: from you)?|obey you|do (?:it|that|as you say|what you (?:say|ask|want))|" +
        @"be (?:ordered|pushed|bossed) around(?: by you)?)|" +
        @"(?:don t|do not|don t you|you don t get to|you can t) (?:ever )?(?:give me (?:any )?orders|" +
        @"order me (?:about|around)|tell me what to do|(?:speak|talk) to me (?:that way|like that)|threaten me)|" +
        @"(?:please )?leave me (?:well )?alone|that (?:is|s) (?:quite )?enough|i (?:won t|will not|refuse))$",RegexOptions.CultureInvariant)]
    private static partial Regex EnglishRefusal();
    [GeneratedRegex(@"^non (?:je (?:refuse|ne (?:le )?ferai pas(?: ça| cela)?|ne reçois (?:pas d|aucun) ordres?(?: de (?:vous|toi))?)|" +
        @"ne me (?:donnez? pas d ordres|menacez? pas|parlez? pas (?:comme ça|ainsi))|laissez? moi (?:donc )?tranquille|" +
        @"ça suffit(?: maintenant)?|c est (?:bien )?assez)$",RegexOptions.CultureInvariant)]
    private static partial Regex FrenchRefusal();
    [GeneratedRegex(@"^(?:why (?:on earth |exactly )?(?:are you|do you|would you|should i|must i|would i)|" +
        @"what (?:exactly )?(?:do you|are you|makes you|did you)|how (?:exactly )?(?:do you|would that|is that)|" +
        @"is that (?:really )?(?:meant|supposed) to) .+",RegexOptions.CultureInvariant)]
    private static partial Regex EnglishQuestion();
    [GeneratedRegex(@"^(?:pourquoi (?:donc )?|que (?:me |voulez |veux )|qu est ce qui |comment (?:cela |ça |veux |voulez )|en quoi |c est (?:vraiment )?censé ).+",RegexOptions.CultureInvariant)]
    private static partial Regex FrenchQuestion();
    [GeneratedRegex(@"\b(?:yes|sure|agreed|accept|agree|consent|promise|deal|allow|permission|okay|ok|already|will|ll|shall|let s|may|can|and|but|then|if|unless|oui|accord|accepte|promets|consens|permet|peux|et|mais|si|alors)\b",RegexOptions.CultureInvariant)]
    private static partial Regex AdditionalAct();

    internal static Reading RewordReply(BookEdition book,Reading before,Reading spoken,string listener,string line)
    {
        if (UnscriptedReply(book,before,spoken,listener)==null || !KeepsDecision(book,spoken,line)) return spoken;
        var change=spoken.SocialHistory[^1];
        var revised=change with {Detail=$"“{line}”",Speech=[change.Speech![0] with {Length=line.Length+2}],
            GeneratedWording=true};
        var memories=new List<CharacterMemory>(spoken.CharacterMemories);
        memories[^2]=memories[^2] with {Item=line};
        memories[^1]=memories[^1] with {Item=line};
        var result=spoken with {CharacterMemories=memories,SocialHistory=[..spoken.SocialHistory.SkipLast(1),revised]};
        return revised.Exchange!.Verified(book,result,revised) ? result : spoken;
    }
}
