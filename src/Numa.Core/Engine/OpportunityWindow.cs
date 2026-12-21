namespace Numa.Core;

// The clock belongs to this occurrence of the opportunity, not to the current
// screen. Re-entering the same scene cannot renew an expired offer.
public sealed record OpportunityWindow(string ActionId, string Label, string Evidence)
{
    public int? ExpiresAfter { get; init; }
    public int? DeterioratesAfter { get; init; }
    public bool UntilWait { get; init; }
    public string? ReserveAction { get; init; }
    public int? HoldMinutes { get; init; }
    public string? WithdrawAction { get; init; }
    public string? ReopenAction { get; init; }
    public int? ReopensAfter { get; init; }
    public IReadOnlyList<string> Alternatives { get; init; } = [];

    public IEnumerable<string> ControlledActions() =>
        new[] { ActionId, ReserveAction, WithdrawAction, ReopenAction }.OfType<string>();

    internal bool Controls(string id) =>
        ActionId == id || ReserveAction == id || WithdrawAction == id || ReopenAction == id;

    internal bool Valid()
    {
        static bool Duration(int? value) => value is null or >= 1 and <= 525600;
        return !string.IsNullOrWhiteSpace(Label) && Label.Length <= 120 && !Label.Any(char.IsControl) &&
            (ExpiresAfter != null || UntilWait || WithdrawAction != null) &&
            !((ExpiresAfter != null || DeterioratesAfter != null) && UntilWait) &&
            Duration(ExpiresAfter) && Duration(DeterioratesAfter) && Duration(HoldMinutes) && Duration(ReopensAfter) &&
            (DeterioratesAfter == null || DeterioratesAfter < ExpiresAfter) &&
            (HoldMinutes == null) == (ReserveAction == null);
    }
}

public enum OpportunityStatus { Available, Reserved, Deteriorating, Withdrawn, Expired, Reopened }

public sealed record OpportunityChange(OpportunityStatus Status, int Since)
{
    internal bool Open => Status is not (OpportunityStatus.Withdrawn or OpportunityStatus.Expired);
}

public static class OpportunityWindows
{
    private static OpportunityChange? Last(Scene scene, Reading state, OpportunityWindow rule) =>
        state.ClockHistory.FindLast(e => e.Opportunity != null && e.ActorId == scene.ViewpointId &&
            e.SceneId == scene.Id && e.Key == rule.ActionId)?.Opportunity;

    // Project from the last witnessed change. Closed and reserved windows
    // have separate clocks. A long jump can span many regular openings.
    private static OpportunityChange At(OpportunityWindow rule, OpportunityChange prior, int minute)
    {
        var current = prior;
        if (current.Status == OpportunityStatus.Reserved)
        {
            var end = (long)current.Since + rule.HoldMinutes!.Value;
            if (minute < end) return current;
            current = new(OpportunityStatus.Expired, (int)end);
        }
        if (!current.Open)
        {
            if (rule.ReopensAfter is not int delay || minute - current.Since < delay) return current;
            current = new(OpportunityStatus.Reopened, current.Since + delay);
        }
        if (rule.ExpiresAfter is not int lifetime) return current;
        var elapsed = minute - current.Since;
        if (rule.ReopensAfter is int gap && elapsed >= lifetime + gap)
        {
            elapsed %= lifetime + gap;
            current = new(OpportunityStatus.Reopened, minute - elapsed);
        }
        if (elapsed >= lifetime) return new(OpportunityStatus.Expired, current.Since + lifetime);
        return elapsed >= rule.DeterioratesAfter ? new(OpportunityStatus.Deteriorating, current.Since) : current;
    }

    private static int? Next(OpportunityWindow window, OpportunityChange current)
    {
        var duration = current.Status switch
        {
            OpportunityStatus.Reserved => window.HoldMinutes,
            OpportunityStatus.Expired or OpportunityStatus.Withdrawn => window.ReopensAfter,
            OpportunityStatus.Deteriorating => window.ExpiresAfter,
            _ => window.DeterioratesAfter ?? window.ExpiresAfter
        };
        return duration <= int.MaxValue - current.Since ? current.Since + duration : null;
    }

    internal static int? NextDecision(Scene scene, Reading state)
    {
        int? earliest = null;
        foreach (var (window, current) in Observed(scene, state))
        {
            var next = Next(window, current);
            if (next != null && (earliest == null || next < earliest)) earliest = next;
        }
        return earliest;
    }

    private static bool Known(Scene scene, Reading state, OpportunityWindow window)
    {
        var target = scene.Actions.First(a => a.Id == window.ActionId);
        return target.Requires.All(state.Facts.Contains) && !target.Forbids.Any(state.Facts.Contains) &&
            (target.Label.Contains(window.Evidence, StringComparison.Ordinal) ||
                SceneContinuity.Passage(scene, state).Contains(window.Evidence, StringComparison.Ordinal));
    }

    public static OpportunityStatus? Status(Scene scene, Reading state, string actionId)
    {
        if (scene.Id != state.SceneId || scene.World?.Opportunities?.FirstOrDefault(w => w.ActionId == actionId) is not { } rule ||
            Last(scene, state, rule) is not { } previous || !Known(scene, state, rule)) return null;
        return At(rule, previous, state.Minute).Status;
    }

    private static IEnumerable<(OpportunityWindow Rule, OpportunityChange State)> Observed(
        Scene scene, Reading state)
    {
        if (scene.Id != state.SceneId || !ReaderIntentions.Available(scene, state)) yield break;
        foreach (var rule in scene.World?.Opportunities ?? [])
            if (Last(scene, state, rule) is { } prior && Known(scene, state, rule))
                yield return (rule, At(rule, prior, state.Minute));
    }

    // Work exclusively from the menu pool. A visible clock is not evidence
    // that the actor can still take the action, hold it or renew it.
    internal static IEnumerable<StoryAction> Timely(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<StoryAction> choices)
    {
        if (scene.World?.Opportunities is not { Count: > 0 }) yield break;
        StoryAction? Choice(string? id) => id == null ? null : choices.FirstOrDefault(a =>
            a.Id == id && PassageSafety.Allows(book, scene, state, a.Label));
        static long Closes((OpportunityWindow Rule, OpportunityChange State) slot) =>
            slot.State.Status == OpportunityStatus.Reserved ? (long)slot.State.Since + slot.Rule.HoldMinutes!.Value :
            slot.Rule.UntilWait ? -1 : slot.Rule.ExpiresAfter is int lifetime ? (long)slot.State.Since + lifetime : long.MaxValue;

        var known = Observed(scene, state).Where(s => PassageSafety.Allows(book, scene, state, s.Rule.Label)).ToArray();
        var open = known.Where(s => s.State.Open && Closes(s) != long.MaxValue).OrderBy(Closes).ToArray();
        foreach (var (rule, _) in open)
            if (Choice(rule.ActionId) is { } act) yield return act;
        foreach (var (rule, _) in open)
            if (Choice(rule.ReserveAction) is { } reserve) yield return reserve;
        foreach (var (rule, _) in known.Where(s => !s.State.Open).OrderByDescending(s => s.State.Since))
            if ((Choice(rule.ReopenAction) ?? rule.Alternatives.Select(Choice).FirstOrDefault(a => a != null)) is { } recovery)
                yield return recovery;
    }

    private static bool NeedsCheck(OpportunityWindow rule, OpportunityChange current) =>
        rule.UntilWait && current.Open && current.Status != OpportunityStatus.Reserved;

    private static IEnumerable<(OpportunityWindow Rule, OpportunityChange State)> ByNextChange(Scene scene, Reading state) =>
        Observed(scene, state).OrderBy(s => NeedsCheck(s.Rule, s.State) ? 0 : Next(s.Rule, s.State) ?? int.MaxValue);

    internal static IEnumerable<string> Forecast(Scene scene,Reading state,int minute)
    {
        foreach (var (window, now) in ByNextChange(scene, state))
        {
            var later = At(window, now, minute);
            if (NeedsCheck(window, later))
                yield return window.Label+" would need checking again.";
            else if (later != now)
            {
                var end = now.Status == OpportunityStatus.Reserved ? window.HoldMinutes : window.ExpiresAfter;
                var missed = now.Open && later.Open && later.Since > now.Since && end is int duration
                    ? $"The current {(now.Status == OpportunityStatus.Reserved ? "hold" : "offer")} would expire in {(long)now.Since + duration - state.Minute} min. "
                    : "";
                yield return missed + Description(window,later,minute,false);
            }
            else if (now.Status == OpportunityStatus.Reserved && Next(window, now) is int expires)
                yield return $"{window.Label} would still be reserved for {expires - minute} min.";
        }
    }

    // Taking an offer, reserving it and spending time on something else
    // have different effects. Work from the current occurrence, even if a
    // later opening happens to be available at the projected finish.
    internal static IEnumerable<(string Note,string? Warning)> Consequences(BookEdition book, Scene scene,
        Reading state, ChoiceTiming timing)
    {
        if (scene.World?.Opportunities is not { Count:>0 }) yield break;
        string id = timing.Action.Id;
        foreach (var (window,now) in ByNextChange(scene,state).OrderByDescending(s => s.Rule.Controls(id)))
        {
            if (!now.Open || !PassageSafety.Allows(book,scene,state,window.Label)) continue;
            bool held = now.Status == OpportunityStatus.Reserved;
            var span = held ? window.HoldMinutes : window.ExpiresAfter;
            long? left = (long)now.Since + span - state.Minute;
            string kind = held ? "hold" : "offer";
            string? warning = null;
            string? detail = null;
            if (id == window.ReserveAction)
                detail = $"a successful reservation would hold it for {window.HoldMinutes} min after booking.";
            else if (id == window.WithdrawAction)
                detail = $"this releases the current {kind}.";
            else if (id == window.ActionId)
            {
                if (left != null) detail = $"the current {kind} expires in {left} min.";
                else if (NeedsCheck(window,now)) detail = "available now, check again after waiting.";
            }
            else if (NeedsCheck(window,now) && id is "wait-in-place" or "clock:decision")
            {
                detail = "check availability again after waiting.";
                warning = "Check after waiting";
            }
            else if (left <= timing.Minutes)
            {
                detail = $"the current {kind} expires in {left} min.";
                warning = held ? "Hold expires" : "Offer expires";
                if (At(window,now,timing.Finish).Open)
                    detail += " A later opening is scheduled by the estimated finish.";
            }
            else if (!held && now.Status != OpportunityStatus.Deteriorating && window.DeterioratesAfter is int delay &&
                (long)now.Since + delay <= timing.Finish)
            {
                detail = $"last call in {(long)now.Since + delay - state.Minute} min.";
                warning = "Last call";
            }
            else if (held && timing.Minutes > 0) detail = $"the hold would have {left - timing.Minutes} min left.";
            if (detail == null) continue;
            string line = $"{window.Label} · {detail}";
            if (PassageSafety.Allows(book,scene,state,line)) yield return (line,warning);
        }
    }

    internal static bool Eligible(Scene scene, Reading state, string id)
    {
        if (scene.World?.Opportunities?.FirstOrDefault(w => w.Controls(id)) is not { } window) return true;
        if (Last(scene, state, window) is not { } previous || !Known(scene, state, window)) return false;
        var current = At(window, previous, state.Minute);
        if (id == window.ReopenAction) return !current.Open;
        if (!current.Open) return false;
        if (id != window.ReserveAction) return true;
        if (current.Status == OpportunityStatus.Reserved) return false;
        // A reservation must be complete before the existing offer lapses.
        var reserve = scene.Actions.First(a => a.Id == id);
        return window.ExpiresAfter is not int expires ||
            (long)state.Minute + WorldRules.Duration(scene, reserve) < (long)current.Since + expires;
    }

    private static string Description(OpportunityWindow window, OpportunityChange current, int minute, bool french)
    {
        var phrase = current.Status switch
        {
            OpportunityStatus.Reserved => french ? "réservé" : "reserved",
            OpportunityStatus.Deteriorating => french ? "dernière chance" : "closing soon",
            OpportunityStatus.Withdrawn when window.UntilWait => french ? "disponibilité à confirmer" : "availability needs checking",
            OpportunityStatus.Withdrawn => french ? "offre retirée" : "withdrawn",
            OpportunityStatus.Expired => french ? "offre expirée" : "expired",
            OpportunityStatus.Reopened => french ? "de nouveau disponible" : "available again",
            _ when window.UntilWait => french ? "disponible avant une attente" : "available now, check again after waiting",
            _ => french ? "disponible" : "available"
        };
        var detail = $"{window.Label} · {phrase}";
        if (Next(window, current) is not int next) return detail;
        var change = !current.Open ? french ? "réouverture" : "reopens" :
            current.Status is OpportunityStatus.Available or OpportunityStatus.Reopened && window.DeterioratesAfter != null
                ? french ? "dernier appel" : "last call"
                : french ? "expiration" : "expires";
        return $"{detail} · {change} {(french ? "dans" : "in")} {next - minute} min";
    }

    internal static IEnumerable<string> Visible(BookEdition book, Scene scene, Reading state)
    {
        foreach (var (window, current) in ByNextChange(scene, state))
        {
            var text = Description(window, current, state.Minute, StoryEnvironment.French(book));
            if (PassageSafety.Allows(book, scene, state, text)) yield return text;
        }
    }

    internal static Reading Advance(BookEdition book, Scene scene, Reading before, Reading after, StoryAction? action)
    {
        if (scene.World?.Opportunities is not { } windows || !ReaderIntentions.Available(scene, after)) return after;
        var changes = new List<ClockEntry>();
        foreach (var window in windows)
        {
            if (!Known(scene, after, window)) continue;
            var previous = Last(scene, before, window);
            var current = previous == null ? new OpportunityChange(OpportunityStatus.Available, after.Minute)
                : At(window, previous, after.Minute);
            if (before.SceneId == after.SceneId && action != null)
            {
                if (action.Id == window.ReserveAction) current = new(OpportunityStatus.Reserved, after.Minute);
                else if (action.Id == window.ReopenAction) current = new(OpportunityStatus.Reopened, after.Minute);
                else if (action.Id == window.WithdrawAction || NeedsCheck(window, current) &&
                    action.Id is "wait-in-place" or "clock:decision")
                    current = new(OpportunityStatus.Withdrawn, after.Minute);
            }
            if (current == previous) continue;
            var text = Description(window, current, after.Minute, StoryEnvironment.French(book));
            if (!PassageSafety.Allows(book, scene, after, text)) continue;
            changes.Add(new(after.Revision, scene.ViewpointId, scene.Id, window.ActionId, after.Minute, 1, text,
                previous != null) { Opportunity = current });
        }
        return changes.Count == 0 ? after : after with { ClockHistory = [..after.ClockHistory, ..changes] };
    }
}
