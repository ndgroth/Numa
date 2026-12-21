using Numa.Core;

namespace Numa.BookStudio;

public sealed record EditionMoment(string Viewpoint, int Order);
public sealed record VariationState(string Key, string Description, string AtFirst, string AtReturn,
    PreparedTurn? Change = null, PossessionGuard? Held = null, PreparedTurn? Followup = null)
{
    public string? WitnessSummary { get; init; }
    public string? FollowupState { get; init; }
}
public sealed record WorldVariation(string Id, string Subject, EditionMoment First, EditionMoment Return,
    StudioEvidence FirstEvidence, StudioEvidence ReturnEvidence, string ReplaceFirst, string ReplaceReturn, List<VariationState> States)
{
    public StudioEvidence? Intervention { get; init; }
}

internal static class EditionContinuity
{
    internal static void Bind(BookEdition book, StudioDraft draft)
    {
        if (draft.WorldVariations.Count==0) return;
        var playable=book.Scenes.ToDictionary(s=>s.Id);
        var moments=draft.Scenes.GroupBy(s=>s.Viewpoint).SelectMany(route=>route.OrderBy(s=>s.Order)
            .Select((s,i)=>(Key:new EditionMoment(s.Viewpoint,s.Order), Scene:playable.GetValueOrDefault($"role.{s.Viewpoint}.{i+1}"))))
            .ToDictionary(x=>x.Key,x=>x.Scene);
        foreach (var plan in draft.WorldVariations)
        {
            if (moments.GetValueOrDefault(plan.First) is not {} first || moments.GetValueOrDefault(plan.Return) is not {} later) continue;
            var group="fixture."+plan.Id;
            foreach (var variant in plan.States)
            {
                var key=group+"."+variant.Key;
                var guard=new List<string>();
                if (variant.Change is {} change)
                {
                    if (!first.Fixtures.Contains(group)) first.Fixtures.Add(group);
                    if (!later.Fixtures.Contains(group)) later.Fixtures.Add(group);
                    // The reviewed observations can describe a single state very
                    // differently in the two encounters. Bind both by the same ID.
                    var assertions = new[] { variant.AtFirst, variant.AtReturn }
                        .Where(s => s.Any(char.IsLetterOrDigit)).Distinct(StringComparer.Ordinal).ToArray();
                    book.Facts.Add(new() { Id=key, Kind="condition", Label=variant.Description, Fixture=group, Assertions=assertions });
                    first.Actions.Add(new(){Id=key+".set",Label=change.Label,Aliases=change.Aliases,Passage=change.Passage,
                        WitnessSummary=variant.WitnessSummary,Add=[key],Forbids=[key]});
                    guard.Add(key);
                }
                if (!string.IsNullOrWhiteSpace(variant.AtFirst))
                    first.Arrivals.Add(Arrival(first,plan.ReplaceFirst,variant.AtFirst,guard,variant.Held));
                later.Arrivals.Add(Arrival(later,plan.ReplaceReturn,variant.AtReturn,guard,variant.Held));
                if (variant.Followup is not {} response) continue;
                var seen=key+".followed";
                book.Facts.Add(new(){Id=seen,Kind="event",Label=response.Label,KnownTo=[later.ViewpointId]});
                var additions=new List<string>{seen};
                if(variant.FollowupState is {} target) additions.Add(group+"."+target);
                later.Actions.Add(new(){Id=key+".respond",Label=response.Label,Aliases=response.Aliases,Passage=response.Passage,
                    Requires=guard,Held=variant.Held,Forbids=[seen],Add=additions});
            }
        }
    }

    private static SceneArrival Arrival(Scene scene,string replace,string prose,List<string> requires,PossessionGuard? held)
    {
        if (replace.Length==0)
            return new(){Passage=scene.Passage+"\n\n"+prose,Speech=[..scene.Speech],Requires=requires,Held=held};
        int at=scene.Passage.IndexOf(replace,StringComparison.Ordinal);
        if (at<0) throw new InvalidDataException($"The passage in {scene.Id} changed. Review the conditional opening.");
        var spans=scene.Speech.Where(s=>s.Start+s.Length<=at || s.Start>=at+replace.Length)
            .Select(s=>s.Start<at?s:s with { Start=s.Start+prose.Length-replace.Length }).ToList();
        return new(){Passage=scene.Passage[..at]+prose+scene.Passage[(at+replace.Length)..],Speech=spans,Requires=requires,Held=held};
    }
}
