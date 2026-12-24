using Numa.Core;

namespace Numa.Web.Services;

public sealed record SourceSegment(IReadOnlyList<PassageBlock> Blocks, int? AfterParagraph, IReadOnlyList<ChoiceCard> Choices)
{
    public IReadOnlyList<ChoiceCard> Viewpoints { get; init; } = [];
    public ChoiceCard? Reply { get; init; }
    public bool IncludesPlate { get; init; }
}
internal sealed record SourceInput(int Revision,int? Cut,int? End,IReadOnlyList<ChoiceCard>? Choices);

public static class SourceReading
{
    public static IReadOnlyList<SourceSegment> Segments(PublishedBook book, SavedRun reading, IReadOnlyList<PassageBlock> blocks)
    {
        var result = new List<SourceSegment>();
        var start = 0;
        foreach (var (cut,end,choices,viewpoints,reply) in Boundaries(book,reading))
        {
            result.Add(new(Slice(blocks,start,end),cut,choices)
                { Viewpoints = viewpoints, Reply = reply, IncludesPlate = ReviewedPlate(book,reading,end) });
            start = end;
        }
        if (result.Count > 0) result.Add(new(Slice(blocks,start,reading.Moments[^1].Text.Length),null,[]));
        return result;
    }

    public static int FinalPart(PublishedBook book,SavedRun reading) => Boundaries(book,reading).Count();

    // A locally resolved turn can replace the source text at the same scene.
    // In that case even a still eligible action has no visible paragraph marker.
    public static IReadOnlyDictionary<string,int> VisibleInterventions(PublishedBook book,SavedRun reading)
    {
        var cuts = new Dictionary<string,int>(StringComparer.Ordinal);
        foreach (var boundary in Boundaries(book,reading))
            foreach (var choice in boundary.Choices.Concat(boundary.Viewpoints))
                cuts.TryAdd(choice.Id,boundary.Cut);
        return cuts;
    }

    // A role tied to a paragraph remains tied to it even after that marker
    // drops out of the remaining text or becomes unavailable.
    public static IEnumerable<(StoryCharacter Person, StoryAction Action)> SectionViewpoints(BookEdition book,Scene scene) =>
        PovChoices.InSection(book,scene).Where(role => !ReadingControls.AtIntervention(scene,role.Action.Id));

    // The client identifies a segment. Resolve its offset and legal options
    // from the saved moment, including any earlier intervention and edited claims.
    public static SavedRun ForInput(PublishedBook book,SavedRun reading,int? part,int? intervention,
        string? actionId,bool custom,bool requiresEnd)
    {
        if (part<0) throw Unavailable();
        var scene=book.Scene(reading.State.SceneId);
        if (scene.Interventions.Count==0 || reading.Moments[^1].Detour!=null)
        {
            if (part>0 || intervention!=null) throw Unavailable();
            return reading;
        }
        var cuts=Boundaries(book,reading).ToArray();
        // Existing scripted menu selections represent the completed section.
        // An unpositioned typed request may use only the first visible segment.
        var index=part ?? (intervention!=null ? Array.FindIndex(cuts,c=>c.Cut==intervention) :
            custom ? 0 : cuts.Length);
        if (index<0 || index>cuts.Length) throw Unavailable();
        if (index==cuts.Length)
        {
            if (intervention!=null || actionId!=null && ReadingControls.AtIntervention(scene,actionId))
                throw Unavailable();
            return reading with { Input=new(reading.State.Revision,null,null,null) };
        }
        var active=cuts[index];
        if (requiresEnd || intervention!=null && (active.Cut!=intervention ||
                !active.Choices.Any(c=>c.Id==actionId) && !active.Viewpoints.Any(c=>c.Id==actionId)) ||
                actionId!=null && intervention==null)
            throw Unavailable();
        return reading with { Input=new(reading.State.Revision,active.Cut,active.End,active.Choices) };

        static InvalidOperationException Unavailable() =>
            new("This action is unavailable on the current passage. Read on or choose a displayed action.");
    }

    private static SourceInput? Input(SavedRun reading) =>
        reading.Input?.Revision==reading.State.Revision ? reading.Input : null;

    public static int? CurrentCut(SavedRun reading) => Input(reading)?.Cut;

    internal static int? VisibleThrough(PublishedBook book,SavedRun reading) =>
        Input(reading) is { } input ? input.End : Boundaries(book,reading).Select(cut => (int?)cut.End).FirstOrDefault();

    // Keep sound and art on the same side of each intervention as the text.
    internal static (int Start,int End,bool Complete)? Window(PublishedBook book,SavedRun reading,int part)
    {
        if (part < 0) return null;
        var start = 0;
        foreach (var cut in Boundaries(book,reading))
        {
            if (part-- == 0) return (start,cut.End,false);
            start = cut.End;
        }
        return part == 0 ? (start,reading.Moments[^1].Text.Length,true) : null;
    }

    internal static IReadOnlyList<StoryAction> VisibleChoices(PublishedBook book, SavedRun reading, IReadOnlyList<StoryAction> available)
    {
        var scene = book.Scene(reading.State.SceneId);
        if (scene.Interventions.Count == 0) return available;
        var choices = Input(reading) is { } input ? input.Choices : Boundaries(book,reading).FirstOrDefault().Choices;
        return choices==null ? ReadingControls.AfterInterventions(scene,available) :
            available.Where(a=>choices.Any(c=>c.Id==a.Id)).ToArray();
    }

    // ReadThrough is a position in the saved words. Intervention offsets refer
    // to the original chapter, before a prior outcome or changed claim.
    private readonly record struct SourcePosition(int Offset, ResolvedOpening Opening, int Shift)
    {
        internal int End(int cut) => Shift + Opening.Position(cut);
    }

    private static SourcePosition? Locate(Scene scene, Moment moment)
    {
        var offset = moment.SourceOffset ?? 0;
        if (moment.Detour != null || offset < 0 || offset >= scene.Passage.Length) return null;
        var opening = SceneContinuity.SavedOpening(scene, null, moment.ChangedClaims);
        var from = opening.Position(offset);
        if (from < 0 || from >= opening.Passage.Length) return null;
        var start = moment.Text.AsSpan().LastIndexOf(opening.Passage.AsSpan(from), StringComparison.Ordinal);
        return start < 0 ? null : new(offset, opening, start - from);
    }

    // The plate has its own editorial disclosure point. Resolve that position
    // in the saved words, including any prefix from the previous decision.
    internal static bool ReviewedPlate(PublishedBook edition, SavedRun reading, int through)
    {
        var scene = edition.Scene(reading.State.SceneId);
        if (scene.PlateEvidence is not { } span || reading.State.Branch != null ||
            reading.Moments[^1] is not { ArrivalIndex:null, ReadThrough:null, Narration:null } moment ||
            Locate(scene,moment) is not { } position || position.Opening.Passage != scene.Passage ||
            span.Start < position.Offset || position.End(span.End) > through) return false;
        return (scene.Image ?? scene.ReviewedOpeningPlate) is { } file &&
            PassageLayout.CurrentIllustration(edition,reading) == file;
    }

    internal static int? DepartureCut(Scene scene, Moment moment)
    {
        if (moment.ReadThrough is not int end || Locate(scene, moment) is not { } position) return null;
        foreach (var marker in scene.Interventions)
            if (marker.Offset >= position.Offset && position.End(marker.Offset) == end) return marker.Offset;
        return null;
    }

    private static IEnumerable<(int Cut, int End, List<ChoiceCard> Choices, List<ChoiceCard> Viewpoints, ChoiceCard? Reply)>
        Boundaries(PublishedBook book, SavedRun reading)
    {
        var scene=book.Scene(reading.State.SceneId);
        var moment=reading.Moments[^1];
        if (scene.Interventions.Count==0 || Locate(scene,moment) is not { } position) yield break;
        // A viewpoint entry is legal only at its own marker. Keep it out of
        // both the four story suggestions and the free-text matching pool.
        var roles=PovChoices.InSection(book.Book,scene.At(reading.State))
            .Where(role=>role.Person.Id!=scene.ViewpointId).DistinctBy(role=>role.Action.Id)
            .ToDictionary(role=>role.Action.Id,role=>role.Person,StringComparer.Ordinal);
        var available=StoryEngine.Available(book.Book,reading.State)
            .Where(a=>!ReadingControls.Utility(a) || roles.ContainsKey(a.Id)).ToDictionary(a=>a.Id,StringComparer.Ordinal);
        foreach (var group in scene.Interventions.Where(i=>i.Offset>=position.Offset && available.ContainsKey(i.ActionId))
            .GroupBy(i=>i.Offset).OrderBy(g=>g.Key))
        {
            var end=position.End(group.Key);
            var choices=group.Where(i=>!roles.ContainsKey(i.ActionId)).Select(i=>available[i.ActionId])
                .DistinctBy(a=>a.Label).Take(StoryEngine.MaximumSuggestions)
                .Select(a=>new ChoiceCard(a.Id,a.Label)).ToList();
            var viewpoints = new List<ChoiceCard>();
            ChoiceCard? reply = null;
            foreach (var marker in group.Where(i => roles.ContainsKey(i.ActionId)).DistinctBy(i => roles[i.ActionId].Id)
                .OrderByDescending(i => book.ViewpointScore(roles[i.ActionId].Id)))
            {
                var action = available[marker.ActionId];
                if (action.To is { } to && book.Book.FindScene(to)?.ReplyReturn != null)
                {
                    reply = new(action.Id, action.Label);
                    viewpoints.Add(reply);
                }
                else viewpoints.Add(new(action.Id, roles[action.Id].Name));
            }
            yield return (group.Key,end,choices,viewpoints,reply);
        }
    }

    internal static List<PassageBlock> Slice(IReadOnlyList<PassageBlock> blocks,int start,int end)
    {
        var result=new List<PassageBlock>();
        foreach (var b in blocks)
        {
            var from=Math.Max(start-b.TextStart,0);
            var to=Math.Min(end-b.TextStart,b.Text.Length);
            if (from>=to) continue;
            if(from==0 && to==b.Text.Length) {result.Add(b);continue;}
            while (from < to && char.IsWhiteSpace(b.Text[from])) from++;
            if (from >= to) continue;
            var visible=b.Text[from..to].TrimEnd();
            var skipped=b.Text[..from].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Length;
            var voiced = Math.Clamp(b.VoicedLength-from,0,visible.Length);
            result.Add(b with
            {
                Text=visible, WordStart=b.WordStart+skipped, TextStart=b.TextStart+from,
                VoicedLength=voiced, Speaker=voiced == 0 ? null : b.Speaker, Portrait=voiced == 0 ? null : b.Portrait,
                Voice=voiced == 0 ? b.Narrator : b.Voice,
                Pronunciation=ReadingCast.ForText(visible,b.Pronunciation)
            });
        }
        return result;
    }

    public static void CheckAction(Scene scene, Moment moment, int offset, string? actionId)
    {
        if (Locate(scene,moment) is not { } position || offset<position.Offset ||
            !scene.Interventions.Any(i=>i.Offset==offset && i.ActionId==actionId))
            throw new InvalidOperationException("That choice is unavailable at this passage.");
    }

    public static List<Moment> Append(SavedRun save,Moment next,Scene origin,int? intervention)
    {
        var history=new List<Moment>(save.Moments);
        var previous=history[^1];
        if (intervention is int cut)
        {
            var position=Locate(origin,previous) ??
                throw new InvalidOperationException("The selected passage can no longer be located.");
            history[^1]=previous with {ReadThrough=position.End(cut)};
        }
        history.Add(next);
        return history;
    }

    public static string ResumeAfter(string outcome,Scene scene,int offset,IReadOnlyList<int>? changed = null)
    {
        var opening=SceneContinuity.SavedOpening(scene,null,changed);
        var remainder=opening.Passage[opening.Position(offset)..];
        return remainder.StartsWith("\n\n",StringComparison.Ordinal) ? outcome+remainder : outcome+"\n\n"+remainder;
    }
}
