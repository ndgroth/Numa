namespace Numa.Core;

// An editor may identify a dependency that ordinary nouns cannot express.
// The link nominates a past receipt. It grants no action or change of fact.
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record PassageDependency(string Origin,string Action,string Destination,string Quote);

// Alternatives share a private group. Only the highest-priority eligible
// rule in that group can appear in the reader's closing pages.
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ClosingRule(string Group,int Priority,string Kind,string Text)
{
    public int Version { get; init; }=1;
    public string? CharacterId { get; init; }
    public string? Question { get; init; }
    public IReadOnlyList<string> Requires { get; init; }=[];
    public IReadOnlyList<string> Forbids { get; init; }=[];
    public IReadOnlyList<string> Decisions { get; init; }=[];
}

// Permissions apply to additional material in an individual reading.
// The edition's own actions, dialogue and endings remain playable.
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record AuthorPolicy
{
    public bool PreserveProse { get; init; }
    public bool AdditionalDialogue { get; init; } = true;
    public bool AutonomousBehaviour { get; init; } = true;
    public bool NewCharacters { get; init; } = true;
    public bool HistoricalChanges { get; init; } = true;
    public bool NewRelationships { get; init; } = true;
    public bool CentralDeaths { get; init; } = true;
    public bool AlternativeSequences { get; init; } = true;
    public bool AlternativeEndings { get; init; } = true;
    public bool Epilogue { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PassageDependency>? PassageDependencies { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ClosingRule>? ClosingRules { get; init; }
    public IReadOnlyDictionary<string,string> EpiloguePassages { get; init; } =
        new Dictionary<string,string>(StringComparer.Ordinal);
    public bool Reconvergence { get; init; } = true;
    public bool PersonalityChanges { get; init; } = true;
    public IReadOnlyList<string> ProtectedScenes { get; init; } = [];
    public IReadOnlyList<string> ProtectedFacts { get; init; } = [];
    public IReadOnlyList<string> ProtectedCharacters { get; init; } = [];
    // A purpose is a private equivalence supplied by the author. Keys are
    // exact, edition-wide unique published actions, never labels or prefixes.
    public IReadOnlyDictionary<string,string> RoutePurposes { get; init; } =
        new Dictionary<string,string>(StringComparer.Ordinal);
}

public static class AuthorialIntegrity
{
    public static void ValidateReferences(BookEdition book,AuthorPolicy policy) =>
        BookValidator.ValidateReferences(book,policy,
            book.Scenes.Select(s=>s.Id).ToHashSet(StringComparer.Ordinal),
            book.Facts.Select(f=>f.Id).ToHashSet(StringComparer.Ordinal));

    public static bool CharacterProtected(BookEdition book,string characterId) =>
        book.AuthorPolicy?.ProtectedCharacters.Contains(characterId,StringComparer.Ordinal) == true;

    public static bool Protected(BookEdition book,Scene scene) =>
        scene.Direction?.Techniques.GetValueOrDefault("detail")=="authored only" ||
        book.AuthorPolicy is { } policy && (policy.ProtectedScenes.Contains(scene.Id,StringComparer.Ordinal) ||
            scene.HistoryOrigin is { } source && policy.ProtectedScenes.Contains(source.Id,StringComparer.Ordinal) ||
            CharacterProtected(book,scene.ViewpointId));

    public static bool CanRewrite(BookEdition book,Scene scene)
    {
        if (Protected(book,scene)) return false;
        if (book.AuthorPolicy is not { } policy) return true;
        if (policy.PreserveProse || policy.ProtectedCharacters.Count>0 &&
            (scene.People.Any(p=>CharacterProtected(book,p.Id)) ||
             scene.Speech.Any(s=>CharacterProtected(book,s.CharacterId)))) return false;
        if (policy.ProtectedFacts.Count==0) return true;
        bool Locked(string id) => policy.ProtectedFacts.Contains(id,StringComparer.Ordinal);
        return !scene.Arrivals.Any(a=>a.Requires.Any(Locked)) &&
            !scene.Actions.Any(a=>a.Requires.Any(Locked) || a.Forbids.Any(Locked) ||
                a.Add.Any(Locked) || a.Remove.Any(Locked));
    }

    public static bool CanConverse(BookEdition book,Scene scene,string characterId) =>
        book.AuthorPolicy?.AdditionalDialogue != false && !Protected(book,scene) &&
        !CharacterProtected(book,characterId);

    public static bool CanInitiate(BookEdition book,Scene scene,string characterId) =>
        book.AuthorPolicy?.AutonomousBehaviour != false && CanConverse(book,scene,characterId);

    // An unstructured side story cannot prove that it preserves a designated
    // person, event or relationship. Only allow it with explicit latitude.
    public static bool CanInventSequence(BookEdition book,Scene scene) =>
        CanRewrite(book,scene) && book.AuthorPolicy is null or
        { AlternativeSequences:true, HistoricalChanges:true, CentralDeaths:true, NewCharacters:true,
          NewRelationships:true, PersonalityChanges:true, AdditionalDialogue:true, AutonomousBehaviour:true,
          ProtectedCharacters.Count:0, ProtectedFacts.Count:0 };

    internal static bool AllowsDetail(BookEdition book,Scene scene,WorldDetail detail)
    {
        if (book.AuthorPolicy is not { } policy) return true;
        if (detail.Route?.MapWalk != null) return true;
        if (Protected(book,scene) || detail.Route!=null && !policy.AlternativeSequences ||
            (detail.Kind=="person" || detail.Resident!=null) && !policy.NewCharacters) return false;
        return detail.Resident?.Exchange==null || policy.AdditionalDialogue && policy.NewRelationships;
    }

    internal static bool AllowsWorldAction(BookEdition book,Scene scene,Reading state,WorldAction change)
    {
        if (book.AuthorPolicy is not { } policy || change.Kind=="back") return true;
        if (change.Target<0 || change.Target>=state.Additions.Count ||
            !AllowsDetail(book,scene,state.Additions[change.Target].Detail)) return false;
        return change.Kind!="talk" || policy.AdditionalDialogue &&
            (change.Relationship==null || policy.NewRelationships);
    }
}

internal static partial class BookValidator
{
    private static void ValidatePolicy(BookEdition book,IReadOnlySet<string> scenes,IReadOnlySet<string> facts)
    {
        if (book.AuthorPolicy is not { } policy) return;
        if (book.FormatVersion < BookEdition.AuthorPolicyFormat)
            throw new BookValidationException("Author permissions require book format 60.");
        ValidateReferences(book,policy,scenes,facts);
    }

    internal static void ValidateReferences(BookEdition book,AuthorPolicy policy,IReadOnlySet<string> scenes,
        IReadOnlySet<string> facts)
    {
        void Check(IReadOnlyList<string>? ids,IReadOnlySet<string> allowed,string where)
        {
            if (ids==null || ids.Count>allowed.Count)
                throw new BookValidationException($"Invalid reference list for {where}.");
            References(ids.ToList(),allowed,where);
        }
        Check(policy.ProtectedScenes,scenes,"authorPolicy.protectedScenes");
        Check(policy.ProtectedFacts,facts,"authorPolicy.protectedFacts");
        var cast=book.Characters.Select(c=>c.Id).Concat(book.Scenes.Select(s=>s.ViewpointId))
            .Concat(book.Scenes.SelectMany(s=>s.People.Select(p=>p.Id))).ToHashSet(StringComparer.Ordinal);
        Check(policy.ProtectedCharacters,cast,"authorPolicy.protectedCharacters");
        if (policy.PassageDependencies is {} links)
        {
            if (links.Count>256 || links.Distinct().Count()!=links.Count)
                throw new BookValidationException("Supply at most 256 distinct passage dependencies.");
            var sites=book.Scenes.ToDictionary(s=>s.Id,StringComparer.Ordinal);
            foreach (var link in links)
            {
                if (link is not {Origin: {Length:>0}, Action:{Length:>0},Destination:{Length:>0},Quote:{Length:>=4 and <=360}} ||
                    link.Quote.Any(char.IsControl) || !sites.TryGetValue(link.Origin,out var from) ||
                    !sites.TryGetValue(link.Destination,out var to) || to.Chapter<from.Chapter ||
                    from.HistoryScope!=to.HistoryScope || from.ViewpointId!=to.ViewpointId ||
                    !from.Actions.Any(a=>a.Id==link.Action && !a.IsReaderControl && !ReadingControls.Utility(a)) ||
                    !to.Passage.Contains(link.Quote,StringComparison.Ordinal) ||
                    to.Passage.IndexOf(link.Quote,StringComparison.Ordinal)!=to.Passage.LastIndexOf(link.Quote,StringComparison.Ordinal))
                    throw new BookValidationException("A dependency needs an authored decision and a unique quotation in a later passage for the same viewpoint.");
            }
        }
        if (policy.ClosingRules is { } rules)
        {
            if (rules.Count>64) throw new BookValidationException("Supply at most 64 conditional closing passages.");
            var known=book.Facts.Where(f=>f.ReaderVisible).Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
            var actions=book.Scenes.SelectMany(s=>s.Actions).Concat(book.Rules.Select(r=>r.Action))
                .GroupBy(a=>a.Id,StringComparer.Ordinal).Where(g=>g.Count()==1 &&
                    !g.First().IsReaderControl && !ReadingControls.Utility(g.First()))
                .Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
            var precedence=new Dictionary<string,HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            static bool Line(string? value,int maximum)=>value is { Length:>0 } && value.Length<=maximum &&
                value.Trim()==value && !value.Any(char.IsControl) && value.Any(char.IsLetterOrDigit);
            foreach (var rule in rules)
            {
                if (rule==null || rule.Version!=1 || !Line(rule.Group,80) || rule.Priority is <0 or >999 ||
                    rule.Kind is not ("epilogue" or "message" or "letter" or "outcome" or "reply") ||
                    !Line(rule.Text,1600) || (rule.Kind=="reply" ? !Line(rule.Question,240) : rule.Question!=null) ||
                    (rule.Kind=="epilogue" ? rule.CharacterId!=null : rule.CharacterId==null || !cast.Contains(rule.CharacterId)))
                    throw new BookValidationException("Check the closing group, priority, character, kind, question and wording.");
                if (!precedence.TryGetValue(rule.Group,out var used)) precedence[rule.Group]=used=[];
                if (!used.Add(rule.Priority))
                    throw new BookValidationException("Give each closing alternative in a group a distinct priority.");
                Check(rule.Requires,known,"closing required facts");
                Check(rule.Forbids,known,"closing excluded facts");
                Check(rule.Decisions,actions,"closing confirmed decisions");
                if (rule.Requires.Count+rule.Forbids.Count+rule.Decisions.Count>32 ||
                    rule.Requires.Count+rule.Decisions.Count==0 || rule.Requires.Intersect(rule.Forbids).Any())
                    throw new BookValidationException("Use one to 32 consistent conditions, including a required fact or decision.");
            }
        }
        if (policy.EpiloguePassages is not {Count:<=128})
            throw new BookValidationException("Supply at most 128 epilogue passages.");
        foreach (var (id,text) in policy.EpiloguePassages)
            if (!book.Facts.Any(f=>f.Id==id && f.ReaderVisible) || text is not {Length:>0 and <=1200} ||
                text.Trim()!=text || text.Any(char.IsControl) || !text.Any(char.IsLetterOrDigit))
                throw new BookValidationException("An epilogue passage requires a visible fact and one paragraph.");
        if (policy.RoutePurposes==null) throw new BookValidationException("Supply an authorPolicy.routePurposes map.");
        if (policy.RoutePurposes.Count==0) return;
        var exits=book.Scenes.SelectMany(s=>s.Actions.Select(a=>(scene:s,action:a)))
            .Where(p=>policy.RoutePurposes.ContainsKey(p.action.Id)).ToLookup(p=>p.action.Id,StringComparer.Ordinal);
        foreach (var (id,purpose) in policy.RoutePurposes)
        {
            Identifier(id,"authorPolicy.routePurposes");
            if (exits[id].Take(2).ToArray() is not [var exit] || exit.action.To==null ||
                exit.action.To==exit.scene.Id || ReadingControls.Utility(exit.action) ||
                book.Rules.Any(r=>r.Action.Id==id))
                throw new BookValidationException("A route purpose needs one unambiguous published movement action.");
            if (purpose is not { Length:>0 and <=120 } || purpose!=purpose.Trim() ||
                purpose.Any(char.IsControl) || !purpose.Any(char.IsLetterOrDigit))
                throw new BookValidationException("A route purpose needs a short single-line description.");
        }
    }
}
