namespace Numa.Core;

public sealed partial class SemanticGraph
{
    private static string Key(string value)=>StoryEngine.NormalizeWords(value);
    private static string[] Terms(string value)=>Key(value).Split(' ',StringSplitOptions.RemoveEmptyEntries);
    private static bool Names(string text,string name)=>name.Length!=0 && (" "+text+" ").Contains(" "+name+" ",StringComparison.Ordinal);

    // Keep an exact subject together with its connected evidence. A raw graph,
    // a private identifier or a future outcome must never become model context.
    public string[] Context(string request,int limit=6)
    {
        if(limit<=0 || Relations.Count==0)return [];
        var query=Key(request[..Math.Min(request.Length,600)]);
        var words=Terms(query).Where(w=>w.Length>=3 && w is not ("the" or "and" or "les" or "des" or "une" or "dans" or "with" or "pour"))
            .ToHashSet(StringComparer.Ordinal);
        int Score(SemanticRelation edge)
        {
            if(query.Length==0)return 1;
            var subject=Key(edge.Subject);
            var value=Key(edge.Object);
            if(Names(query,subject) || Names(query,value))return 3;
            return Terms(subject+" "+value).Any(words.Contains)?2:0;
        }
        var scores=Relations.Select(e=>(Edge:e,Rank:Score(e))).ToArray();
        var linked=scores.Where(x=>x.Rank>0 && x.Edge.Relation is "via" or "routes" or "destination" or
                "means" or "term in" or "also called" or "role" or "requires" or "operates" or "opens" or "unlocks")
            .Select(x=>x.Edge.Subject).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return scores.Where(x=>x.Rank>0 || linked.Contains(x.Edge.Subject)).OrderByDescending(x=>x.Rank)
            .ThenByDescending(x=>x.Edge.Revision).Take(Math.Min(limit,12))
            .Select(x=>$"{x.Edge.Subject} · {x.Edge.Relation} · {x.Edge.Object} ({x.Edge.Confidence.ToString().ToLowerInvariant()}, {x.Edge.Source})")
            .ToArray();
    }

    private static bool Explicit(string input)
    {
        if(input.Length is <2 or >600 || input.Any(char.IsControl) ||
            input.IndexOfAny(['"','“','”','«','»',';',':'])>=0 || ReaderIntentions.IsControl(input))return false;
        return !Terms(input).Any(w=>w is "not" or "never" or "no" or "except" or "without" or "before" or "after" or
            "then" or "instead" or "and" or "or" or "avoid" or "don" or "can" or "t" or "cannot" or
            "sans" or "pas" or "jamais" or "sauf" or "ne" or "n" or "puis" or "après" or "et" or "ou" or "mais");
    }

    // Only the object phrase is reworded, never the action or its polarity.
    // Two explicit definitions can form a chain. A previously unseen sense of
    // a word is an alternative, never a new permission.
    private IEnumerable<string> Paraphrases(string input)
    {
        var links=Relations.Where(e=>e.Relation is "means" or "also called" or "role" &&
            e.Confidence is KnowledgeConfidence.Inferred or KnowledgeConfidence.Established or KnowledgeConfidence.Observed)
            .Select(e=>(Subject:Key(e.Subject),Value:Key(e.Object))).ToArray();
        var seen=new HashSet<string>(StringComparer.Ordinal){input};
        var queue=new Queue<(string Text,int Depth)>();
        queue.Enqueue((input,0));
        while(queue.TryDequeue(out var current))
        {
            var padded=" "+current.Text+" ";
            foreach(var pair in links)
            foreach(var (from,to) in new[]{pair,(pair.Value,pair.Subject)})
            {
                if(from.Length<2 || to.Length<2)continue;
                int start=padded.IndexOf(" "+from+" ",StringComparison.Ordinal);
                if(start<=0)continue;
                var expanded=(padded[..(start+1)]+to+padded[(start+1+from.Length)..]).Trim();
                if(expanded.Length>600 || !seen.Add(expanded))continue;
                yield return expanded;
                if(seen.Count>=16)yield break;
                if(current.Depth==0)queue.Enqueue((expanded,1));
            }
        }
    }

    // A selector is a local sign, product, designation or instruction in the
    // manuscript. Its discriminating terms identify the corresponding route.
    // In particular a generic noun shared by every selector is insufficient.
    private sealed record Route(string Sign,string Cargo,string Way,string Destination);
    private Route? ReferencedRoute(string input)
    {
        var routes=Relations.Where(r=>r.Relation is "routes" or "destination" or "via")
            .GroupBy(e=>Key(e.Subject)).Where(g=>g.All(e=>e.Confidence==KnowledgeConfidence.Inferred))
            .Select(g=>
            {
                string Value(string relation)=>Key(g.FirstOrDefault(e=>e.Relation==relation)?.Object ?? "");
                return new Route(g.Key,Value("routes"),Value("via"),Value("destination"));
            }).Where(x=>x.Cargo.Length>0 && x.Way.Length>0 && x.Destination.Length>0).ToArray();
        if(routes.Length==0)return null;
        var unique=routes.SelectMany(r=>Terms(r.Sign).Distinct()).CountBy(x=>x).Where(g=>g.Value==1 && g.Key.Length>=3)
            .Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        var mentions=routes.Where(r=>Names(input,r.Sign) || Names(input,r.Destination) || Names(input,r.Way) ||
            routes.Length>1 && Terms(r.Sign).Any(t=>unique.Contains(t) && Names(input,t))).ToArray();
        if(mentions is not [var route] || !Names(input,route.Cargo))return null;
        return route;
    }

    // A stated instrument can identify a local operation. Only exact nouns
    // and one declared target qualify. The engine's existing item requirements
    // continue to decide whether there is an available option at all.
    private (string Verb,string Noun)? InstrumentTarget(string input)
    {
        if(CommandPhrasing.Parse(input,true) is not {Verb:"use" or "utiliser",Item:false,Person:false} phrase)return null;
        var targets=Relations.Where(e=>e.Relation is "opens" or "unlocks" && e.Confidence==KnowledgeConfidence.Inferred &&
            Key(e.Subject)==phrase.Object).Select(e=>(e.Relation,Key(e.Object))).Distinct().Take(2).ToArray();
        return targets is [var target] ? target : null;
    }
    private static bool MatchesInstrument(string label,(string Verb,string Noun) item)=>
        CommandPhrasing.Parse(label,false) is { } target && target.Object==item.Noun &&
        (item.Verb=="opens" ? target.Verb is "open" or "ouvrir" : target.Verb is "unlock" or "déverrouiller");

    private static bool Sends(string text)=>Terms(text).FirstOrDefault(w=>w is not ("i" or "je" or "j" or "please"))
        is "hand" or "deliver" or "ship" or "give" or "send" or "dispatch" or "post" or "route" or "pass"
        or "déposer" or "dépose" or "envoyer" or "envoie" or "remettre" or "remets" or "donner" or "donne"
        or "livrer" or "livre" or "expédier" or "expédie";

    private static bool MatchesRoute(Route route,string label)
    {
        var command=Key(label);
        if(!Sends(command) || !Names(command,route.Cargo) ||
            !Names(command,route.Way) && !Names(command,route.Destination))return false;
        // A recipient, quantity, second operation or extra restriction on the
        // offered label must never be smuggled in via a route paraphrase.
        var supported=Terms(route.Cargo+" "+route.Way+" "+route.Destination).ToHashSet(StringComparer.Ordinal);
        return Terms(command).Skip(1).All(w=>supported.Contains(w) || w is "the" or "to" or "by" or "via" or "along" or
            "le" or "la" or "les" or "l" or "par" or "au" or "à" or "en" or "vers");
    }

    public ClarificationNeeded? Suggest(IReadOnlyList<StoryAction> allowed,string request)
    {
        if(Relations.Count==0 || allowed.Count==0 || !Explicit(request) || StoryEngine.MatchAction(allowed,request)!=null)return null;
        var input=Key(request);
        var variants=Paraphrases(input).ToArray();
        var route=Sends(input) ? ReferencedRoute(input) : null;
        if(route!=null && Terms(input).Where(t=>t.Any(char.IsDigit)).Except(Terms(route.Cargo)).Any())return null;
        var instrument=InstrumentTarget(input);
        if(route==null && variants.Length==0 && instrument==null)return null;
        var labels=allowed.Take(64).Where(a=>a.Label.Length<=600 && !a.Label.Any(char.IsControl) &&
                (route!=null && MatchesRoute(route,a.Label) || instrument!=null && MatchesInstrument(a.Label,instrument.Value) ||
                    variants.Any(t=>ReaderIntentions.EquivalentCommands(t,a.Label))) &&
                StoryEngine.MatchAction(allowed,a.Label)==a.Id)
            .Select(a=>a.Label).Distinct(StringComparer.OrdinalIgnoreCase).Take(StoryEngine.MaximumSuggestions).ToArray();
        if(labels.Length==0)return null;
        bool fr=ReaderIntentions.InFrench(request);
        var reason=route!=null ?
            (fr ? $"Le passage associe « {route.Sign} » à « {route.Way} » et à « {route.Destination} ». Est-ce votre choix ?" :
            $"The passage links “{route.Sign}” with “{route.Way}” and “{route.Destination}”. Is this the route you mean?") :
            instrument!=null ? (fr ? "Le passage relie cet outil à une action disponible. Confirmer ?" :
                "The passage connects that tool with this available action. Is this what you mean?") :
            (fr ? "Ce terme a un sens particulier dans ce récit. Confirmer l’action ?" :
            "This term has a local meaning in the story. Is this the action you mean?");
        return new(labels,reason);
    }
}
