using Numa.Core;

namespace Numa.BookStudio;

// Schedule is the literal time clause, never an inferred duration. A daily
// cadence uses the story calendar. Each change has the source quantity's unit.
public sealed record CitedRoutine(string Schedule, decimal Delta, string Sense,
    int? EveryMinutes = null, bool Daily = false, int? Occurrences = null,
    string? ToolId = null, string? ClosedBy = null, string? ReceiverId = null, string? ReceiverSense = null);

internal static partial class SituationPreparation
{
    internal const string RoutineInstructions = """

        For a character encounter, check for recurring public services or work by another local person.
        A numeric situation can include "counterpartyId":"the present operator id" and
        "routine":{"schedule":"literal interval clause","delta":-1,"everyMinutes":15,"sense":"sight"}.
        Only propose this on the first observation. Require ONE exact quote from the displayed focus
        that includes the starting measure, operator's work, amount per occurrence and interval.
        Include wording for the replaceable starting assertion. Use sight only for a publicly visible
        balance or stock, hearing only for its spoken announcement. Never assume a private account is public.
        Give either a printed minute interval or daily=true for an explicit once-per-day schedule.
        Use occurrences (2–16) for an explicit count, otherwise omit for an ongoing routine.
        A decrease needs a stated or inherent minimum, an increase needs a stated maximum.
        Omit speculative predictions or a route controlled by the reader. A closure may set closedBy
        to a weather kind explicitly preventing this service. Supply toolId only for an existing,
        identified operator’s tool. Supply receiverId and receiverSense (sight or hearing) only where
        the quote explicitly describes simultaneous updates to the viewpoint’s existing personal device.
        No other remote knowledge or transfer of physical inventory is implied.
        """;

    internal const string RoutineReview = """

        Check every routine independently. Check the operator's presence, public nature of each report,
        exact quantity per occurrence and sign, frequency and duration, the stated resource limit,
        any tools, closures, and who actually owns a receiver that carries those reports. Reject
        an inferred appointment, invented time scale or unwarranted access to a private account.
        """;

    private static string? RoutineProblem(AdaptedScene scene, CitedSituation entry, CitedRoutine routine)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId || entry.CounterpartyId == null ||
            entry.Value == null || entry.Wording == null || entry.Label.Length > 80 ||
            !scene.Passage.Contains(entry.Evidence.Quote,StringComparison.Ordinal) ||
            !StudioSource.Short(routine.Schedule,120) || !entry.Evidence.Quote.Contains(routine.Schedule,StringComparison.Ordinal) ||
            routine.Sense is not ("sight" or "hearing") ||
            routine.Delta == 0 || !ContainsAmount(entry.Evidence.Quote,Math.Abs(routine.Delta)) &&
                !ContainsAmount(entry.Evidence.Quote,routine.Delta) ||
            (routine.Delta < 0 ? entry.Minimum == null : entry.Maximum == null) ||
            !AllowedAmount(entry,routine.Delta) ||
            (routine.Daily ? routine.EveryMinutes != null :
                routine.EveryMinutes is not (>= 1 and <= 525600) || !ContainsAmount(routine.Schedule,routine.EveryMinutes.Value)) ||
            routine.Occurrences is { } n && (n is < 2 or > 16 || !ContainsAmount(entry.Evidence.Quote,n)) ||
            routine.ClosedBy != null && !EnvironmentCondition.KnownKind(routine.ClosedBy))
            return "A routine needs a present operator, replaceable public quantity, bounded change and exact interval.";
        bool Held(string id, string actor) => scene.Possessions.Any(item => item.Id == id && item.HolderId == actor &&
            entry.Evidence.Quote.Contains(item.Name,StringComparison.OrdinalIgnoreCase));
        if (routine.ToolId != null && !Held(routine.ToolId,entry.CounterpartyId) &&
            !scene.Details.Any(d => d.PlacedItemId == routine.ToolId && d.InitialSurface != null &&
                entry.Evidence.Quote.Contains(d.Name,StringComparison.OrdinalIgnoreCase)) ||
            (routine.ReceiverId == null ? routine.ReceiverSense != null :
                routine.ReceiverSense is not ("sight" or "hearing") || !Held(routine.ReceiverId,scene.Viewpoint)))
            return "Cite the operator's tool and any personal receiver in the same local passage.";
        return null;
    }

    internal static void BindRoutines(BookEdition book, AdaptedScene scene, string sceneId)
    {
        foreach (var measure in scene.SituationEvidence ?? [])
        {
            if (measure.Routine is not { } routine) continue;
            var id = Id(scene.Viewpoint,measure.Key);
            var keeper = measure.CounterpartyId!;
            var interval = routine.Daily ? book.Calendar?.MinutesPerDay ?? 1440 : routine.EveryMinutes!.Value;
            book.EventRules.Add(new($"service-{id}",null,keeper,sceneId,routine.Schedule)
            {
                OnEntry=[sceneId], Delay=interval, Evidence=measure.Evidence.Quote,
                Recurrence=new(measure.Label,interval,routine.Occurrences ?? 16),
                Routine=new(routine.Sense,routine.ToolId,routine.ClosedBy,routine.ReceiverId,routine.ReceiverSense),
                SituationChanges=[new(id){ Delta=routine.Delta, KnownTo=[keeper], Evidence=measure.Evidence.ParagraphId }]
            });
        }
    }
}
