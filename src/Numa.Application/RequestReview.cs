using Numa.Core;

namespace Numa.Web.Services;

public sealed record RequestFinding(string Operation,string Outcome,int Count,string FollowUp);

// Both the meter and the local report use this finite taxonomy. User text,
// model output, IDs and hidden rules are deliberately absent.
public sealed class RequestReview
{
    private readonly Dictionary<(string Operation,string Outcome),int> counts=[];
    public int Attempts { get; private set; }

    private static string Operation(string request)
    {
        if(request.Length is 0 or >600 || request.Any(char.IsControl))return "invalid-input";
        var text=StoryEngine.MatchText(request);
        if(ReaderIntentions.IsControl(request) || text.StartsWith("goal "))return "plans";
        if(CharacterDialogue.IsDirectUtterance(request))return "dialogue";
        if(request.Contains(';') || new[]{" while "," then "," puis "," en prenant "," without "," sans "}
            .Any(s=>text.Contains(s,StringComparison.Ordinal)))return "combined-intent";
        var head=text.Split(' ',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w=>w is not
            ("i" or "j" or "je" or "please" or "can" or "could" or "me" or "want" or "to" or "the"));
        return head switch
        {
            "inspect" or "watch" or "look" or "check" or "study" or "observe" or "investigate" or "read" or "examine" or
                "examiner" or "regarder" or "regarde" or "lire" or "lis" or "voir" or "écouter"=>"observation",
            "take" or "pick" or "put" or "give" or "carry" or "grab" or "place" or "hand" or "send" or
                "prendre" or "prends" or "donne" or "donner" or "rendre" or "remettre" or "déposer" or "poser"=>"custody",
            "walk" or "go" or "reach" or "fly" or "leave" or "approach" or "travel" or "follow" or
                "aller" or "marcher" or "plonger" or "voler" or "sortir" or "rejoindre" or "gagner"=>"movement",
            "call" or "ask" or "tell" or "reply" or "speak" or "say" or "signal" or "demande" or "parler" or "dire" or "répondre"=>"dialogue",
            "open" or "close" or "activate" or "turn" or "use" or "unlock" or "start" or "initiate" or
                "ouvre" or "ouvrir" or "fermer" or "utiliser" or "déverrouiller" or "track"=>"interaction",
            _=>"other"
        };
    }

    private static (string,string) Classify(string request,InvalidOperationException? error,bool marked)
    {
        var op=Operation(request);
        string outcome=error switch
        {
            null=>"resolved",
            ClarificationNeeded=>"confirmation",
            UnmatchedAction when marked=>"passage-boundary",
            UnmatchedAction {Reviewed:true}=>"unverified",
            UnmatchedAction when op=="other"=>"unknown-phrasing",
            UnmatchedAction=>"missing-match",
            _=>"blocked"
        };
        return (op,outcome);
    }

    internal static void Emit(string request,InvalidOperationException? error,bool marked)
    {
        var (op,result)=Classify(request,error,marked);
        StoryMetrics.InputDecisions.Add(1,new("operation",op),new("outcome",result));
    }

    public void Observe(string request,InvalidOperationException? error,bool marked=false)
    {
        var key=Classify(request,error,marked);
        Attempts++;
        counts[key]=counts.GetValueOrDefault(key)+1;
    }

    public RequestFinding[] Findings()=>counts.Where(p=>p.Key.Outcome!="resolved")
        .OrderByDescending(p=>p.Value).ThenBy(p=>p.Key.Operation,StringComparer.Ordinal).ThenBy(p=>p.Key.Outcome,StringComparer.Ordinal)
        .Select(p=>new RequestFinding(p.Key.Operation,p.Key.Outcome,p.Value,p.Key.Outcome switch
        {
            "confirmation"=>"Check whether targets or methods are genuinely ambiguous before adding a paraphrase.",
            "blocked"=>"Verify access and role restrictions. Keep justified refusals.",
            "passage-boundary"=>"Check marker timing against displayed text. Do not expose later choices.",
            "unverified"=>"Separate provider failure from lack of visible evidence.",
            "unknown-phrasing"=>"Collect a labelled example of this wording in the source language.",
            _=>p.Key.Operation switch
            {
                "observation"=>"Check visible descriptions, synonyms and available senses.",
                "movement"=>"Check known place names, route evidence and access conditions.",
                "dialogue"=>"Check addressee aliases, communication channels and language evidence.",
                "custody"=>"Check object aliases, placement, holder and transfer requirements.",
                "combined-intent"=>"Check whether the actions can safely share a turn or need an ordered plan.",
                _=>"Check whether the text establishes a world rule, an action or an exception."
            }
        })).ToArray();
}
