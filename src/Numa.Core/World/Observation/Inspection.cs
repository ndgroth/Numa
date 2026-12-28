using System.Text.Json.Serialization;

namespace Numa.Core;

// The condition is evaluated only after an eligible inspection is selected.
// Neither the menu nor route advice gets a different action when the fact changes.
public sealed partial record Inspection(string Fact, string Found, string Absent)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InspectionSearch? Search { get; init; }
    public string? ItemId { get; init; }
    public string? FoundTo { get; init; }
    public string Sense { get; init; } = "sight";
    public string? Topic { get; init; }

    internal static void Validate(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        if (book.Rules.Any(r => r.Action.Inspection != null))
            throw new BookValidationException("An inspection with a hidden outcome needs a local scene.");
        static bool Text(string? text,int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max &&
            text.Trim() == text && !text.Any(char.IsControl);
        var access=new HashSet<string>();
        foreach (var scene in scenes.Values)
        foreach (var action in scene.Actions)
        {
            if (action.Inspection is not { } check) continue;
            if (book.FormatVersion < 20 || scene.Interventions.Count > 0 ||
                scene.Id == "choose-viewpoint" || scene.ViewpointId == "source-narrator" ||
                !book.Facts.Any(f => f.Id == check.Fact) ||
                action.Requires.Contains(check.Fact) || action.Forbids.Contains(check.Fact) ||
                action.Add.Contains(check.Fact) || action.EffectiveRemovals.Contains(check.Fact) ||
                !Text(check.Found,800) || !Text(check.Absent,800) || check.Found == check.Absent ||
                check.Topic != null && !Text(check.Topic,80) ||
                check.Sense is not ("sight" or "hearing" or "touch" or "smell") ||
                check.ItemId != null && !scene.InitialPlacements.Any(p => p.Id == check.ItemId) &&
                    !scene.Possessions.Any(p => p.Id == check.ItemId) ||
                check.FoundTo != null && (!scenes.TryGetValue(check.FoundTo,out var destination) ||
                    destination.ViewpointId != scene.ViewpointId || destination.Interventions.Count != 0) ||
                action.To != null && action.To != scene.Id || action.Timing != null || action.Carrier != null ||
                action.Message != null || action.Document != null || action.Team != null || action.Account != null ||
                action.Handoff != null || action.Exchange != null || action.Speech.Count > 0)
                throw new BookValidationException($"'{action.Id}' needs a local format 20 inspection with distinct, unguarded results.");
            if (check.Search is not { } search) continue;
            bool Control(string? fact) => fact==null || fact!=check.Fact && book.Facts.Any(f=>f.Id==fact);
            if (book.FormatVersion<23 || !Text(check.Topic,80) || !Text(search.Incomplete,800) ||
                search.Incomplete==check.Found || search.Incomplete==check.Absent ||
                search.Minutes is <1 or >525600 || search.ValidForMinutes is <1 or >5256000 ||
                !Control(search.LightFact) || !Control(search.AccessFact) || !Control(search.DistractionFact) ||
                search.LightFact!=null && check.Sense!="sight" ||
                search.Ability!=null && !Text(search.Ability,180) ||
                search.AccessActions is not { Count:<=32 } || search.AccessActions.Any(id=>string.IsNullOrWhiteSpace(id)) ||
                search.AccessActions.Distinct().Count()!=search.AccessActions.Count)
                throw new BookValidationException($"'{action.Id}' needs a format 23 search with a topic, time, valid conditions and an inconclusive outcome.");
            access.UnionWith(search.AccessActions);
        }
        if (access.Count==0) return;
        var matches=scenes.Values.SelectMany(s=>s.Actions.Where(a=>access.Contains(a.Id)).Select(a=>(s,a.Id)))
            .ToLookup(x=>x.Id);
        foreach (var id in access)
        {
            if (matches[id].Take(2).ToArray() is not [var site])
                throw new BookValidationException($"A search access reference '{id}' needs a unique local action.");
            (site.s.SearchAccess ??= new(StringComparer.Ordinal)).Add(id);
        }
    }

    internal bool Accessible(BookEdition book,Scene scene,Reading state) =>
        Search!=null || WorldRules.CanSense(scene,scene.ViewpointId,Sense) &&
        (ItemId == null || Carriers.Accessible(book,scene,state,ItemId));

    internal (string Passage,string? To) Resolve(BookEdition book,Scene scene,Reading state,StoryAction action)
    {
        if (Search!=null && Limit(book,scene,state,action)!=null)
            return (action.Passage + "\n\n" + Search.Incomplete,action.To);
        bool found = state.Facts.Contains(Fact);
        return (action.Passage + "\n\n" + (found ? Found : Absent), found ? FoundTo ?? action.To : action.To);
    }

    internal Reading Record(BookEdition book,Scene scene,Reading before,Reading after,StoryAction action)
    {
        var limit=Search==null ? null : Limit(book,scene,before,action);
        bool found=limit==null && before.Facts.Contains(Fact);
        var item = limit!=null ? Search!.Incomplete : found ? Found : Absent;
        var memory = new CharacterMemory(scene.ViewpointId,scene.ViewpointId,
            Topic == null || limit!=null ? "observed-detail" : "account-observed",item,scene.Id,after.Revision)
        {
            Topic=Topic,ObservedAt=Search==null ? before.Minute : after.Minute, LocationBound=Search==null,
            ValidUntil=Search?.ValidForMinutes is int valid ? (int)Math.Min(int.MaxValue,(long)after.Minute+valid) : null,
            Search=Search==null ? null : new(limit!=null ? "incomplete" : found ? "found" : "absent",limit,Search.AccessActions),
            EvidenceSource="inspection/" + scene.Id + "/" + (ItemId ?? Fact)
        };
        return after with { CharacterMemories=[..after.CharacterMemories,memory] };
    }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Inspection? Inspection { get; init; }
    internal (string Passage,string? To,ResponseTrace? Response) Result(BookEdition book,Scene scene,Reading state)
    {
        var (passage, to) = Inspection?.Resolve(book,scene,state,this) ?? Discretion?.Resolve(scene,state,this) ?? (Passage,To);
        if (scene.Direction is {Return:{} change} direction && change.Applies(book,scene,state,direction.Cue,Id))
            passage+="\n\n"+change.Reflection;
        return book.ResponseIndex?.Resolve(book,scene,state,this,passage,to) ?? (passage,to,null);
    }
}
