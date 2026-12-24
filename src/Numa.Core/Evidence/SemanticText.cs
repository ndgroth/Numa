using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Numa.Core;

// Published locators contain no character names, private topics or source words.
public sealed record SemanticLocator(string Relation,int Start,int Length,int? ChoiceIndex=null);

public static partial class SemanticWorld
{
    private sealed record Link(string Left,string Verb,string Right,int Start,int Length);
    private sealed record Extraction(IReadOnlyList<Link> Links);
    private static readonly ConditionalWeakTable<Scene,Extraction> StaticText=new();
    private static readonly ConditionalWeakTable<StoryAction,Extraction> Outcomes=new();

    // Only the source grammar is fixed. All nouns, signs, local terms, destinations,
    // units and dependencies are taken from the edition.
    private const RegexOptions Options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking;
    [GeneratedRegex(@"^(?:the |an? |les? |la |l[’']|une? |des |du |de la |de l[’'])",Options)]
    private static partial Regex Article();
    [GeneratedRegex(@"^[\p{L}\d][\p{L}\p{M}\d'’\-]*(?: [\p{L}\d][\p{L}\p{M}\d'’\-]*){0,6}$",Options)]
    private static partial Regex Name();
    [GeneratedRegex(@"\b(?:not|no|never|nothing|something|anyone|somebody|somewhere|nobody|cannot|someone|whether|before|until|without|where|whatever|whoever|why|because|everyone|might|maybe|supposedly|apparently|if|unless|perhaps|could|seems?|thinks?|claims?|said|says|pretends?|imagine|formerly|allegedly|sans|pas|sauf|plus|jamais|pourrait|si|peut-être|croit|pense|semble|autrefois|disait|dit|voudrait|nulle?|aucune?)\b",Options)]
    private static partial Regex Uncertain();
    [GeneratedRegex(@"^(?<a>[^,]+?)\s+(?<verb>means?|signals?|stands for|is the word for|is short for|signifie|désigne|veut dire|is also known as|is known as|is called|is named|is nicknamed|s[’']appelle|est appelé[e]?|est surnommé[e]?|requires the use of|requires|needs|nécessite|depends on|dépend de|opens|unlocks|controls|ouvre|déverrouille|commande|belongs to|appartient à|leads to|goes to|mène au|mène à|conduit à|conduit au)\s+(?<b>[^,]+)$",Options)]
    private static partial Regex Statement();
    [GeneratedRegex(@"^(?<a>[^,]+?)\s+(?:no longer means|ne signifie plus)\s+(?<b>[^,]+)$",Options)]
    private static partial Regex Withdrawn();
    [GeneratedRegex(@"^(?<a>[^,]+?),\s+(?:also known as|known as|also called|called|nicknamed|aussi appelé[e]?|appelé[e]?|alias|surnommé[e]?) (?<b>[^,]+?),\s+.+$",Options)]
    private static partial Regex AlsoKnown();
    [GeneratedRegex(@"^(?<a>[\p{Lu}][\p{L}\p{M}'’\-]*(?: [\p{Lu}][\p{L}\p{M}'’\-]*){0,3}),\s+(?:the |le |la |l[’'])(?<b>[^,]+),\s+.+$",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex NamedRole();
    [GeneratedRegex(@"^(?:in |en )(?<language>[^,]+),\s*(?<body>.+)$",Options)]
    private static partial Regex Dialect();
    [GeneratedRegex(@"^(?<a>.+?)\s+(?:sends?|routes?|takes?|carries|directs?)\s+(?<payload>.+?)\s+(?:(?<direction>(?:up|down)[\p{L}]+)\s+to\s+(?<destination>.+)|(?:to |by |via |through |along )(?<via>[^,]+?)(?:,?\s+to\s+(?<destination>.+))?)$",Options)]
    private static partial Regex Routing();
    [GeneratedRegex(@"^(?<a>.+?)\s+(?:(?:[lL][’'])(?:envoie|dirige|conduit|transporte)|(?:envoie|dirige|conduit|transporte)\s+(?<payload>.+?))\s+(?:au |aux |à |vers )(?<destination>.+?)(?:\s+(?:par |via |en )(?<via>.+))?$",Options)]
    private static partial Regex RoutingFrench();
    [GeneratedRegex(@"^(?<a>.+?)\s+(?:is used for|is needed for|sert à|servent à|est utilisé[e]? pour|is required for)\s+(?<c>.+)$",Options)]
    private static partial Regex Use();
    [GeneratedRegex(@"^(?:the |la |le |l[’'])?(?<a>.+?)\s+(?:is |est )(?<position>inside|on|under|in|dans|sur|sous)\s+(?<b>.+)$",Options)]
    private static partial Regex Placement();

    internal static string Clean(string value)=>Article().Replace(value.Trim().Trim('“','”','«','»','"').Trim(),"").Trim();
    private static bool Valid(string term)=>term.Length is >=1 and <=90 && Name().IsMatch(term) &&
        !StoryEngine.NormalizeWords(term).Split(' ').Any(w=>w is "which" or "but" or "who" or "that" or "where" or "how" or
            "until" or "each" or "and" or "or" or "yet" or "sans" or "que" or "qui" or "dont" or "mais" or "ou" or "et") &&
        StoryEngine.NormalizeWords(term) is not ("" or "they" or "it" or "he" or "she" or "i" or "there" or "this" or
            "that" or "you" or "we" or "je" or "nous" or "il" or "elle" or "ils" or "elles" or "ce" or "cela");

    // Stable syntax can be shared. Actor access, conditions and active claims
    // are always evaluated again when building a particular reading's graph.
    private static IReadOnlyList<Link> Parse(Scene scene,string text)=>
        text==scene.Passage ? StaticText.GetValue(scene.Canonical,s=>new(Extract(s.Passage))).Links : Extract(text);

    private static IReadOnlyList<Link> Outcome(StoryAction action)=>
        Outcomes.GetValue(action,a=>new(Extract(a.Passage))).Links;

    public static IEnumerable<SemanticLocator> Locators(Scene scene)
    {
        if(scene.Id=="choose-viewpoint" || scene.ViewpointId=="source-narrator" || scene.Interventions.Count>0)yield break;
        foreach(var edge in Parse(scene,scene.Passage))
            if(!scene.Speech.Any(s=>s.Start<edge.Start+edge.Length && s.Start+s.Length>edge.Start))
                yield return new(edge.Verb,edge.Start,edge.Length);
        foreach(var (index,choice) in scene.Actions.Index())
            if(choice.Speech.Count==0 && choice.Account==null)
                foreach(var edge in Outcome(choice))
                    yield return new(edge.Verb,edge.Start,edge.Length,index);
        // Cast locators record the visible name only. An authoring report is
        // never a shortcut around runtime recognition and encounter checks.
        foreach(var person in scene.People.Take(24))
        {
            if(person.Name.Length<2)continue;
            int at=scene.Passage.IndexOf(person.Name,StringComparison.Ordinal);
            if(at>=0 && (at==0 || !char.IsLetterOrDigit(scene.Passage[at-1])) &&
                (at+person.Name.Length==scene.Passage.Length || !char.IsLetterOrDigit(scene.Passage[at+person.Name.Length])))
                yield return new("participant",at,person.Name.Length);
        }
    }

    private static List<Link> Extract(string text)
    {
        List<Link> links=[];
        string? precedingSign=null;
        string? precedingItem=null;
        var cap=Math.Min(text.Length,12000);
        var quotes=SpeechAttribution.QuotationRanges(text[..cap]).ToArray();
        int at=0;
        while(at<cap && links.Count<=28)
        {
            int stop=text.IndexOfAny(['.','!','?','\n',';','。','！','？'],at,cap-at);
            if(stop<0 && cap<text.Length)break;
            int end=stop<0?cap:stop;
            int start=at;
            at=end+1;
            var clause=text[start..end].Trim();
            var sign=precedingSign;
            var item=precedingItem;
            precedingSign=precedingItem=null;
            if(clause.Length is <6 or >360 || clause.Any(char.IsControl) ||
                end<cap && text[end] is '?' or '？')continue;
            start=text.IndexOf(clause,start,StringComparison.Ordinal);
            int length=clause.Length;
            bool Add(string subject,string relation,string value)
            {
                if(!Valid(subject) || !Valid(value) || StoryEngine.MatchText(subject)==StoryEngine.MatchText(value))return false;
                links.Add(new(subject,relation,value,start,length));
                return true;
            }
            // An utterance can be heard without being understood. Only lexical
            // quotes flanking an explicit definition may be source evidence.
            if(quotes.Any(r=>r.Start.Value<end && r.End.Value>start &&
                (r.Start.Value<start || r.End.Value>end || r.Start.Value==start && r.End.Value==end ||
                    !Valid(text[(r.Start.Value+1)..(r.End.Value-1)].Trim())))) continue;
            var withdrawn=Withdrawn().Match(clause);
            if(withdrawn.Success)
            {
                Add(Clean(withdrawn.Groups["a"].Value),"no longer means",Clean(withdrawn.Groups["b"].Value));
                continue;
            }
            if(Uncertain().IsMatch(clause))continue;
            var dialect=Dialect().Match(clause);
            var statement=dialect.Success ? dialect.Groups["body"].Value : clause;
            var match=Statement().Match(statement);
            if(match.Success)
            {
                string relation=match.Groups["verb"].Value.ToLowerInvariant() switch
                {
                    "means" or "mean" or "signals" or "signal" or "stands for" or "is the word for" or "is short for" or "signifie" or "désigne" or "veut dire"=>"means",
                    "requires" or "needs" or "nécessite" or "requires the use of" or "depends on" or "dépend de"=>"requires",
                    "opens" or "ouvre"=>"opens",
                    "unlocks" or "déverrouille"=>"unlocks",
                    "controls" or "commande"=>"operates",
                    "belongs to" or "appartient à"=>"belongs to",
                    "leads to" or "goes to" or "mène au" or "mène à" or "conduit à" or "conduit au"=>"leads to",
                    _=>"also called"
                };
                var subject=Clean(match.Groups["a"].Value);
                var value=Clean(match.Groups["b"].Value);
                if(value.StartsWith("to ",StringComparison.OrdinalIgnoreCase) || value.StartsWith("that ",StringComparison.OrdinalIgnoreCase) ||
                    relation is "operates" or "opens" or "unlocks" && value.Contains(" for ",StringComparison.OrdinalIgnoreCase))continue;
                if(Add(subject,relation,value) && dialect.Success)
                    Add(subject,"term in",Clean(dialect.Groups["language"].Value));
                continue;
            }
            if(clause.IndexOfAny(['“','”','«','»','"'])>=0)continue;
            match=AlsoKnown().Match(clause);
            if(match.Success)
            {
                Add(Clean(match.Groups["a"].Value),"also called",Clean(match.Groups["b"].Value));
                continue;
            }
            match=NamedRole().Match(clause);
            if(match.Success)
            {
                Add(match.Groups["a"].Value,"role",Clean(match.Groups["b"].Value));
                continue;
            }
            match=Routing().Match(clause);
            bool french=!match.Success;
            if(french)match=RoutingFrench().Match(clause);
            if(match.Success)
            {
                var subject=Clean(match.Groups["a"].Value);
                var payload=Clean(match.Groups["payload"].Value);
                if(payload.Length==0 || payload.Equals("it",StringComparison.OrdinalIgnoreCase))payload=item ?? "";
                // A coordinated second sentence can omit a repeated head noun.
                if(french && sign!=null && !subject.Contains(' ') && sign.Contains(' ') &&
                    match.Groups["payload"].Length==0)subject=sign.Split(' ')[0]+" "+subject;
                var via=Clean(match.Groups["via"].Value);
                var destination=Clean(match.Groups["destination"].Value);
                if(match.Groups["direction"].Success)
                {
                    var direction=match.Groups["direction"].Value;
                    via=direction[(direction.StartsWith("up",StringComparison.OrdinalIgnoreCase)?2:4)..];
                }
                if(!Valid(subject) || !Valid(payload) || !Valid(via) || !Valid(destination))continue;
                precedingSign=subject;
                precedingItem=payload;
                Add(subject,"routes",payload);
                Add(subject,"destination",destination);
                Add(subject,"via",via);
                continue;
            }
            match=Use().Match(clause);
            if(match.Success)
            {
                Add(Clean(match.Groups["a"].Value),"used for",Clean(match.Groups["c"].Value));
                continue;
            }
            match=Placement().Match(clause);
            if(match.Success)
                Add(Clean(match.Groups["a"].Value),match.Groups["position"].Value.ToLowerInvariant(),Clean(match.Groups["b"].Value));
        }
        return links;
    }
}
