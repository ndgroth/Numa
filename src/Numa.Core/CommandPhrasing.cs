namespace Numa.Core;

// Paraphrase the operation while keeping the direction, quantity, possessor,
// specific noun, any secondary target and the order of the arguments.
internal static class CommandPhrasing
{
    internal sealed record Phrase(string Verb,string Object,bool Cautious)
    {
        internal bool Item => Object.Contains("@item",StringComparison.Ordinal);
        internal bool Person => Object.Contains("@person",StringComparison.Ordinal);
        internal bool Speech => Verb is "ask" or "tell" or "speak to" or "reply to" or
            "demander à" or "parler à" or "répondre à" or "dire à";
    }

    private static readonly Dictionary<string,string> Heads = BuildHeads();
    internal static bool IsVerb(string word) => Heads.ContainsKey(word) || word is "go" or "move" or "turn"
        or "pick" or "get" or "call" or "watch" or "walk" or "run" or "talk" or "speak" or "fly"
        or "va" or "vais" or "aller" or "vole" or "voler" or "marcher" or "marche" or "parler" or "entrer" or
        "sortir" or "retourner" or "regarde" or "dis" or "parle" or "dire";
    private static Dictionary<string,string> BuildHeads()
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        void Group(string canonical,params string[] variants)
        {
            result.Add(canonical,canonical);
            foreach (var form in variants) result.Add(form,canonical);
        }
        Group("inspect","examine","look at","take a look at","take a closer look at","take a good look at","study","look closely at","investigate");
        Group("observe","watch");
        Group("look");
        Group("search for","look for","seek");
        Group("look inside","look in","inspect inside","peer into");
        Group("look under","look beneath","look underneath");
        Group("look behind","peer behind");
        Group("turn on","switch on");
        Group("turn off","switch off");
        Group("put away");
        Group("give back");
        Group("look around","survey the surroundings","look about","survey my surroundings","inspect around me","look around me","scan the surroundings");
        Group("listen for","listen out for");
        Group("listen to");
        Group("listen");
        Group("photograph","take a picture of","take a photo of","take a photograph of");
        Group("read","read what is written on","read what s written on","read what is on","read what s on");
        Group("check");
        Group("compare");
        Group("write");
        Group("jot");
        Group("write down","jot down");
        Group("reread","re read");
        Group("recheck","re check");
        Group("reinspect","re inspect","look again at","take another look at");
        Group("indicate");
        Group("point out","point to","point at");
        Group("board");
        Group("get on");
        Group("read on","keep reading","continue reading");
        Group("remember","recall","think back to");
        Group("think about","reflect on");
        Group("speak to","talk to","talk with","speak with");
        Group("reply to","respond to");
        Group("ask");
        Group("tell");
        Group("give","hand","hand over");
        Group("show");
        Group("return to","go back to","head back to");
        Group("approach","move closer to","draw closer to","go closer to","get closer to","move nearer to","draw near to");
        Group("go upstairs","head upstairs");
        Group("go downstairs","head downstairs");
        Group("go to","head to","make my way to","proceed to");
        Group("move toward","move towards","head toward","head towards");
        Group("walk toward","walk towards","head on foot toward","head on foot towards");
        Group("fly toward","fly towards","take flight toward","take flight towards");
        Group("enter","go into","step into");
        Group("exit");
        Group("leave");
        Group("follow");
        Group("take","pick up");
        Group("place","put");
        Group("set");
        Group("put down","set down");
        Group("close","shut");
        Group("open","lift the lid of","raise the lid of","lift the lid on","open up");
        Group("walk into","walk in to","walk through into");
        Group("walk to","walk out to","walk over to","go on foot to","head on foot to");
        Group("lock");
        Group("unlock");
        Group("hold");
        Group("grip");
        Group("wait");
        Group("eat");
        Group("drink");
        Group("use");

        Group("examiner","examinez","regarder","regarde","regardez","inspecter","inspecte","inspectez",
            "étudier","étudie","etudier","etudie","observer de près","regarde de près","regarder de près","regardez de près");
        Group("observer","observez");
        Group("chercher","cherche","rechercher","recherche");
        Group("écouter","écoute","écoutez","ecouter","ecoute","ecoutez");
        Group("lire","lis","lisez");
        Group("consulter","consulte","consultez");
        Group("sonner","sonne","sonnez");
        Group("marcher jusqu à","marche jusqu à","aller à pied à","vais à pied à");
        Group("désigner","désigne","désignez");
        Group("montrer","montre","montrez");
        Group("poursuivre la lecture","continuer la lecture","continuer de lire","continuer à lire","continue de lire",
            "continue à lire","continue la lecture","poursuis la lecture");
        Group("se souvenir de","me souviens de","me souvenir de","se rappeler","me rappelle");
        Group("penser à","pense à","réfléchir à","réfléchis à");
        Group("parler à","parle à","parler avec","parle avec");
        Group("dire à","dis à");
        Group("demander à","demande à");
        Group("répondre à","réponds à","repondre à","reponds à");
        Group("donner","donne","donnez");
        Group("remettre","remets","remettez");
        Group("rendre","rends","rendez");
        Group("prendre","prends","prenez","ramasser","ramasse","ramassez");
        Group("ranger","range","rangez");
        Group("glisser","glisse","glissez");
        Group("saisir","saisis","saisissez");
        Group("tenir","tiens","tenez");
        Group("poser","pose","posez","déposer","dépose","déposez","deposer","depose");
        Group("mettre","mets","mettez");
        Group("laisser","laisse","laissez");
        Group("ouvrir","ouvre","ouvrez","soulever le couvercle de","soulève le couvercle de","lever le couvercle de");
        Group("marcher vers","marche vers","marchez vers","aller à pied vers","vais à pied vers");
        Group("gagner","gagne","me rendre à pied à");
        Group("fermer","ferme","fermez");
        Group("manger","mange","mangez");
        Group("boire","bois","buvez");
        Group("utiliser","utilise","utilisez");
        Group("attendre","attends","attendez");
        Group("regarder autour de moi","regarde autour de moi","observer les environs","observe les environs","faire le tour du regard");
        Group("suivre","suivez");
        Group("s approcher de","m approche de","m approcher de","se rapprocher de","me rapproche de","me rapprocher de");
        Group("approcher","approche");
        Group("aller à","vais à","me rends à","se rendre à");
        Group("retourner à","retourne à","reviens à","revenir à");
        Group("aller vers","vais vers","se diriger vers","me dirige vers","me diriger vers");
        Group("voler vers","vole vers","volez vers","m envole vers","s envoler vers","m envoler vers","prendre mon envol vers");
        Group("se poser sur","me pose sur","me poser sur","atterrir sur","atterris sur");
        Group("entrer dans","entre dans","entrez dans","rentrer dans","rentre dans","rentrez dans","pénétrer dans","pénètre dans");
        Group("sortir de","sors de","sortez de");
        Group("quitter","quitte","quittez");
        Group("descendre","descends","descendez");
        Group("rejoindre","rejoins","rejoignez");
        Group("partir","pars","partez");
        Group("écrire","écris","écrivez");
        Group("se tourner vers","me tourne vers","me tourner vers");
        Group("se pencher sur","me penche sur","me pencher sur");
        Group("guetter","guette","guettez");
        return result;
    }

    private static readonly HashSet<string> English = new(StringComparer.Ordinal)
    {
        "inspect","observe","look","search for","look inside","look under","look around","listen for","listen to","listen",
        "check","compare","write","jot","write down","set","put down",
        "turn on","turn off","put away","give back","look behind",
        "photograph","read","reread","recheck","reinspect","read on","remember","think about","speak to","reply to","ask","tell","give","show",
        "return to","approach","go to","move toward","walk toward","fly toward","enter","exit","leave","follow",
        "take","place","close","open","lock","unlock","hold","grip","wait","eat","drink","use","walk into","walk to","indicate","point out","get on","board"
    };

    internal static string? Progressive(string word)
    {
        if (word.Length < 5 || !word.EndsWith("ing",StringComparison.Ordinal)) return null;
        var stem=word[..^3];
        foreach (var form in new[]{stem,stem+"e",stem[^1]==stem[^2] ? stem[..^1] : ""})
            if (form.Length>0 && (Heads.ContainsKey(form) || form is "go" or "move" or "pick" or "fly" or
                "head" or "walk" or "turn" or "keep" or "continue" or "talk" or "speak" or "reply" or "respond")) return form;
        return null;
    }

    private static bool Manner(string word) => word is "carefully" or "cautiously" or "quietly" or "slowly" or
        "quickly" or "gently" or "closely" or "softly" or "silently" or "discreetly" or "attentivement" or
        "doucement" or "lentement" or "rapidement" or "silencieusement" or "prudemment" or "discrètement";

    private static bool Strip(ref string text,params string[] prefixes)
    {
        foreach (var prefix in prefixes)
            if (text.StartsWith(prefix+" ",StringComparison.Ordinal))
            {
                text=text[(prefix.Length+1)..];
                return true;
            }
        return false;
    }

    internal static Phrase? Parse(string input,bool request)
    {
        if (input.Length is 0 or >600 || input.Any(c=>c is '"' or '“' or '”' or '«' or '»' or ';' or ':' or '/' or '+'))
            return null;
        var text=StoryEngine.NormalizeWords(input);
        if (text.Length==0) return null;
        bool cautious=request && input.TrimEnd().EndsWith('?');
        Strip(ref text,"please","s il vous plaît","s il te plaît","s il vous plait","s il te plait");
        foreach (var suffix in new[]{" please"," s il vous plaît"," s il te plaît"," s il vous plait"," s il te plait"})
            if (text.EndsWith(suffix,StringComparison.Ordinal)) text=text[..^suffix.Length];
        if (request && Strip(ref text,"can i","could i","may i","puis je","est ce que je peux","pourrais je")) cautious=true;
        Strip(ref text,"i would like to","i d like to","i want to","i choose to","i decide to","choose to","decide to",
            "i am going to","i m going to","i ll","i will","je voudrais","je souhaite","je veux","je choisis de",
            "j aimerais","je décide de","je décide d");
        if (request && Strip(ref text,"i try to","try to","attempt to","j essaie de","j essaie d")) cautious=true;
        bool progressive=Strip(ref text,"i am","i m","proceed with","begin","start","i begin","i start");
        bool french=Strip(ref text,"je","j");
        if (!french) Strip(ref text,"i");
        if(request && text is "initiate approach" or "initiate approach sequence" or "start approach sequence" or "begin approach sequence")
        {
            text="approach";
            progressive=false;
            cautious=true;
        }
        var words=text.Split(' ',StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count is 0 or > 40) return null;
        if (progressive)
        {
            if (Progressive(words[0]) is not { } verb) return null;
            words[0]=verb;
        }
        else if (request && words.Count>1 && Progressive(words[0]) is { } gerund)
            words[0]=gerund;
        if (french && words.Count>1 && words[0]=="vais" && words[1] is not ("à" or "au" or "aux" or "vers") &&
            words[1].EndsWith('r')) words.RemoveAt(0);
        bool item=false,person=false;
        if (french && words.Count>1 && words[0] is "le" or "la" or "l" or "les")
        {
            item=true;
            words.RemoveAt(0);
        }
        if (french && words.Count>1 && words[0]=="lui")
        {
            person=true;
            words.RemoveAt(0);
            if (words[0] is "parle" or "demande" or "réponds" or "dis") words.Insert(1,"à");
        }
        if (request && words.Count>1)
        {
            for (int i=words.Count-1;i>=0;i--)
            {
                if (!Manner(words[i]) || i>2 && i!=words.Count-1) continue;
                if (words[i]=="closely" && i==1 && words[0]=="look" && words.Count>2 && words[2]=="at") continue;
                cautious=true;
                words.RemoveAt(i);
                if (i>0 && words[i-1] is "very" or "très") words.RemoveAt(--i);
            }
            if (words.Count==0) return null;
        }
        // Move only a final particle. "Put the letter down the chute" has a
        // destination. It must not be reduced to putting the letter down.
        if (words.Count>2 && (words[0]=="pick" && words[^1]=="up" ||
            words[0] is "turn" or "switch" && words[^1] is "on" or "off" && words[1] is not ("on" or "off") ||
            words[0]=="put" && words[^1]=="away" && words[1]!="away" ||
            words[0] is "set" or "put" or "write" or "jot" && words[^1]=="down" && words[1]!="down"))
        {
            var particle=words[^1];
            words.RemoveAt(words.Count-1);
            words.Insert(1,particle);
        }
        if (words.Count>4 && words[0]=="give" && words[1]!="back" && words.IndexOf("to") is var recipient &&
            recipient>2 && recipient<words.Count-1 && words[recipient-1]=="back")
        {
            words.RemoveAt(recipient-1);
            words.Insert(1,"back");
        }
        // French contractions are expanded only in French verb phrases.
        if (french || !Heads.TryGetValue(words[0],out var first) || !English.Contains(first))
        {
            for (int i=1;i<words.Count;i++)
                if (words[i] is "au" or "aux") words[i]="à";
                else if (words[i] is "du" or "d" || words[i]=="des" && words[i-1] is
                    "approcher" or "approche" or "rapprocher" or "rapproche" or "souvenir" or "souviens" or "sortir" or "sors") words[i]="de";
        }
        string? head=null;
        int used=Math.Min(words.Count,5);
        for (;used>0;used--)
            if (Heads.TryGetValue(string.Join(' ',words.Take(used)),out head)) break;
        if (head == null)
        {
            used=1;
            head=words[0];
            // A regular French -er verb has a singular present in -e.
            if (french && head.Length>3 && head.EndsWith('e')) head+="r";
        }
        if (french && words[0]=="observe" && used==1) head="observer";
        if (french && words[0]=="examine") head="examiner";
        if (head is "examiner" or "observer" && words.Count>used+3 &&
            words[^3]=="de" && words[^2]=="plus" && words[^1]=="près")
        {
            words.RemoveRange(words.Count-3,3);
            head="examiner";
        }
        // A specified means is significant. Do not silently substitute a
        // different way to open something or to reach the same destination.
        if (request && head is "open" or "ouvrir" && used>1 && words.Any(s=>s is "lid" or "couvercle"))
            cautious=true;
        if (request && words.Count>4 && words[^2]=="on" && words[^1]=="foot" &&
            words[0] is "head" or "go" or "proceed" && words[1] is "to" or "out")
        {
            if (words[1]=="to" || words[2]=="to")
            {
                used=words[1]=="to" ? 2 : 3;
                head="walk to";
                words.RemoveRange(words.Count-2,2);
            }
        }
        // Keep walking explicit, whichever side of the destination carries
        // the qualifier. An added condition or second destination survives.
        if (words.Count>4 && words[0] is "vais" or "va" or "aller" or "allez" or "entre" or "entrer" or "entrez" &&
            words[1]=="à" && words[2]=="pied" && words[3]=="dans")
        {
            head="entrer dans";
            used=4;
            words.AddRange(["à","pied"]);
        }
        else if (words.Count>4 && words[0] is "vais" or "va" or "aller" or "allez" &&
            words[1]=="dans" && words[^2]=="à" && words[^1]=="pied")
        {
            head="entrer dans";
            used=2;
        }
        if (head is "inspect" or "examiner" && words.Count>used+2 &&
            words[^2] is "in" or "en" && words[^1] is "detail" or "détail")
            words.RemoveRange(words.Count-2,2);
        if (head=="montrer" && words.Count>used+2 && words[^2]=="de" && words[^1]=="doigt")
        {
            head="montrer du doigt";
            words.RemoveRange(words.Count-2,2);
        }
        if (head=="mettre" && words.Skip(used+1).Any(w=>w is "dans" or "sur")) head="poser";
        if (head=="put down" && words.Skip(used+1).Any(w=>w is "on" or "in" or "into" or "onto" or "inside"))
            head="place";
        // "Suis Alice" is an imperative. "Je suis Alice" can also assert identity.
        if (head=="suis") { head="suivre"; cautious |= french; }
        // Keep the destination intact while resolving an attached object
        // pronoun ("pose-le sur ...") through the same inventory as "je le pose".
        if (request && head is "poser" or "mettre" or "ranger" or "glisser" &&
            words.Count > used + 2 && words[used] is "le" or "la" && words[used + 1] is "sur" or "dans" &&
            input.Contains("-"+words[used]+" ",StringComparison.OrdinalIgnoreCase))
        {
            item=true;
            used++;
        }
        bool english=English.Contains(head);
        if (french && english) return null;
        var args=new List<string>();
        for (int i=used;i<words.Count;i++)
        {
            var word=words[i];
            bool opening=i==used || words[i-1] is "to" or "of" or "from" or "in" or "on" or "into" or "at" or
                "with" or "under" or "beside" or "à" or "de" or "sur" or "dans" or "avec" or "sous" or "par";
            if (opening && i+1<words.Count && (word is "a" or "an" or "the" ||
                !english && word is "le" or "la" or "l" or "les" or "un" or "une" or "des")) continue;
            if (request && (i==used && word is "it" or "this" or "that" &&
                (i==words.Count-1 || words[i+1] is "to" or "on" or "in" or "into" or "at" or "with") ||
                !english && i==used && i==words.Count-1 && word is "le" or "la" or "les")) word="@item";
            if (request && (word is "him" or "them" || word=="her" && i==words.Count-1)) word="@person";
            if(head=="place" && word=="into") word="in";
            args.Add(word);
        }
        if (item) args.Insert(0,"@item");
        if (person)
        {
            if (head is "parler à" or "demander à" or "répondre à" or "dire à") args.Insert(0,"@person");
            else if (head is "donner" or "rendre") args.AddRange(["à","@person"]);
            else return null;
        }
        // Only a named destination makes "remettre" a handoff. Keep the
        // complete item and recipient when reversing the English word order.
        if (head=="remettre" && args.LastIndexOf("à") is var to && to>0 && to<args.Count-1)
            head="donner";
        if ((head=="give" || head=="show" && words.Count>used+2 && words[used+1]=="the") &&
            !args.Contains("to") && args.IndexOf("the") is var article &&
            article>0 && article<args.Count-1)
            args=[.. args.Skip(article+1),"to",.. args.Take(article)];
        // Only the opening question marker is interchangeable. An "if" later
        // in a request can be a condition on speaking, not the question itself.
        if (head=="ask" && args is ["if", _, ..]) args[0]="whether";
        // A second boundary can belong to a name or destination, as in
        // "compare the letter to Ada with the reply". Leave that intact.
        if (head=="compare" && !args.Contains("with") && args.IndexOf("to") is var split &&
            split>0 && split<args.Count-1 && split==args.LastIndexOf("to"))
            args[split]="with";
        // Repeating a specific observation is distinct from doing it once.
        // Preserve the entire object and the repeat marker in both word orders.
        if (head is "read" or "check" or "inspect" or "look under")
        {
            var suffixLength = args switch
            {
                [_, .., "once", "more"] => 2,
                [_, .., "one", "more", "time"] => 3,
                _ => 0
            };
            if (suffixLength>0)
            {
                args.RemoveRange(args.Count-suffixLength,suffixLength);
                args.Add("again");
            }
        }
        if (args.Count>0 && head is "reread" or "recheck" or "reinspect")
        {
            head=head[2..];
            args.Add("again");
        }
        return new(head,string.Join(' ',args),cautious);
    }

    internal static bool IsEnglishPlace(string word) => PlaceInFrench(word) != null;

    // Restrict shortened labels to known place nouns. A matching person's
    // name, colour or direction in the location cannot qualify the object.
    internal static bool IsFrenchSetting(string descriptor, string[] location) => descriptor switch
    {
        "port" => location.Any(word => word is "port" or "capitainerie"),
        "aéroport" => location.Any(word => word is "aéroport" or "aérogare"),
        "atelier" or "bibliothèque" or "château" or "école" or "église" or "gare" or "hôpital" or
        "hôtel" or "mairie" or "marché" or "musée" or "parc" or "phare" or "théâtre" or "tour" or
        "village" => location.Contains(descriptor, StringComparer.Ordinal),
        _ => false
    };

    // A movement may translate an entire simple common noun, never a
    // partial name, colour, quantity, possessive, person or condition.
    private static string? PlaceInFrench(string noun)=>noun switch
    {
        "airport"=>"aéroport", "bakery"=>"boulangerie",
        "beach"=>"plage", "bridge"=>"pont", "castle"=>"château", "church"=>"église",
        "city"=>"ville", "cliff"=>"falaise", "coast"=>"côte", "courtyard"=>"cour",
        "dock"=>"quai", "farm"=>"ferme", "forest"=>"forêt", "garden"=>"jardin",
        "harbor" or "harbour"=>"port", "hill"=>"colline", "hospital"=>"hôpital",
        "hotel"=>"hôtel", "house"=>"maison", "island"=>"île", "kitchen"=>"cuisine",
        "lake"=>"lac", "library"=>"bibliothèque", "lighthouse"=>"phare", "market"=>"marché",
        "mill"=>"moulin", "mountain"=>"montagne", "museum"=>"musée", "park"=>"parc",
        "railway station" or "train station"=>"gare", "restaurant"=>"restaurant",
        "river"=>"rivière", "school"=>"école", "shop"=>"magasin", "tower"=>"tour",
        "tunnel"=>"tunnel", "valley"=>"vallée", "village"=>"village", "workshop"=>"atelier",
        _=>null
    };

    // Translate the operation while preserving the exact means, direction
    // and destination. A handoff needs both the item and recipient.
    internal static bool SameAction(Phrase first,Phrase second)
    {
        // An exact request to consult a document should use the authored
        // reading, including its evidence, before a generic visual inspection.
        if (first.Object == second.Object &&
            (first.Verb == "check" && second.Verb == "read" &&
                first.Object.Split(' ')[^1] is "chart" or "schedule" or "report" or "timetable" or "bulletin" ||
             first.Verb == "consulter" && second.Verb == "lire" &&
                first.Object.Split(' ')[0] is "table" or "tableau" or "horaires" or "bulletin" or "rapport"))
            return true;
        if (first.Verb == "read" && second.Verb == "read" &&
            first.Object.Split(' ') is [var form, "from", var sender] && form is "letter" or "message" or "note" &&
            second.Object == $"{sender} s {form}") return true;
        static string Operation(string verb) => verb switch
        {
            "examiner"=>"inspect", "observer"=>"observe", "regarder autour de moi"=>"look around",
            "ouvrir"=>"open","fermer"=>"close","prendre"=>"take","utiliser"=>"use","lire"=>"read",
            "suivre"=>"follow","voler vers"=>"fly toward","marcher vers"=>"walk toward",
            "manger"=>"eat","boire"=>"drink","donner"=>"give","rendre"=>"return",
            "s approcher de"=>"approach","attendre"=>"wait","aller à"=>"go to",
            "marcher jusqu à"=>"walk to","retourner à"=>"return to",
            _=>verb
        };
        static string Target(Phrase phrase)
        {
            if (phrase.Verb is not ("donner" or "rendre")) return phrase.Object;
            var split=phrase.Object.LastIndexOf(" à ",StringComparison.Ordinal);
            return split<=0 ? phrase.Object : phrase.Object[..split]+" to "+phrase.Object[(split+3)..];
        }
        var op=Operation(first.Verb);
        if(op!=Operation(second.Verb))return false;
        if(Target(first)==Target(second))return true;
        if(op is not ("fly toward" or "walk toward" or "walk to" or "go to" or "approach" or "return to") ||
            English.Contains(first.Verb)==English.Contains(second.Verb))return false;
        var (english,french)=English.Contains(first.Verb)?(first,second):(second,first);
        return PlaceInFrench(english.Object)==french.Object;
    }
}
