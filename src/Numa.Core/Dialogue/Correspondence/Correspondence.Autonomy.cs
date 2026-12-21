namespace Numa.Core;

public static partial class Correspondence
{
    // A reply uses the same prepared inbox actions as a reader playing the
    // recipient. Actions with extra consequences need a separate event.
    private static bool MailOnly(StoryAction action) =>
        action.Message != null && action.To == null && action.Add.Count + action.Remove.Count == 0 &&
        action.Timing == null && action.Account == null && action.Document == null &&
        action.Team == null && action.Carrier == null && action.Episode == null &&
        action.Handoff == null && action.Exchange == null && action.EmotionalEffect == null &&
        action.SituationChanges.Count + action.ArcChanges.Count == 0 && action.WitnessSummary == null &&
        action.Forecast == null && action.Motives == null && action.Minutes is >= 0 and <= 1440;

    private static IEnumerable<StoryAction> Inbox(Scene site, string messageId, string responseId,
        string? status = null)
    {
        var response = site.Actions.Find(a => a.Id == responseId);
        if (response is not { Message: { } answer }) yield break;
        // Validation budgets the full chain. At decision time the recipient
        // may already have opened or understood this very message.
        if (answer.Kind is "answer" or "forward" or "understand" &&
            status is not ("understood" or "answered" or "forwarded"))
        {
            if (status != "read")
                yield return site.Actions.Single(a => a.Message?.Id == messageId && a.Message.Kind == "read");
            if (answer.Kind != "understand")
                yield return site.Actions.Single(a => a.Message?.Id == messageId && a.Message.Kind == "understand");
        }
        yield return response;
    }

    internal static void ValidateResponse(Initiative initiative, StoryEventRule rule, Scene site,
        IReadOnlyDictionary<string, Scene> scenes)
    {
        var id = initiative.MessageId;
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(initiative.ResponseId) ||
            site.ViewpointId != rule.ActorId || rule.Trigger is not { } trigger ||
            rule.OnEntry.Count != 0 || rule.Exchange != null ||
            rule.Discoveries.Count != 0 || rule.Witnesses.Count != 0 ||
            rule.Add.Count + rule.Remove.Count + rule.SituationChanges.Count != 0 ||
            scenes[trigger.SceneId].Actions.Find(a => a.Id == trigger.ActionId)?.Message is not { } sent ||
            sent.Id != id || sent.Kind is not ("send" or "forward" or "answer") ||
            site.Actions.Find(a => a.Id == initiative.ResponseId) is not { Message: { } op } response ||
            (op.Kind switch
            {
                "answer" or "forward" => op.SourceId != id,
                "ignore" or "read" or "understand" => op.Id != id,
                "send" => response.MessageRequires is not { Status: "missed" } gate ||
                    gate.Id != id || op.RecipientId != scenes[trigger.SceneId].ViewpointId,
                _ => true
            }))
            throw new BookValidationException($"'{rule.Id}' needs a message from its trigger and a prepared recipient action.");

        bool Unique(string kind) => site.Actions.Count(a => a.Message?.Id == id && a.Message.Kind == kind) == 1;
        if (op.Kind is "answer" or "forward" or "understand" && !Unique("read") ||
            op.Kind is "answer" or "forward" && !Unique("understand"))
            throw new BookValidationException($"'{rule.Id}' needs one local action for each step before the response.");
        var actions = Inbox(site,id,initiative.ResponseId).ToArray();
        if (!actions.All(MailOnly) || sent.Delay + actions.Sum(action => action.Minutes) > rule.Delay)
            throw new BookValidationException($"'{rule.Id}' must allow time for delivery and each local message step.");
    }

    internal static Reading? Respond(BookEdition book, Scene site, Reading state, Initiative initiative)
    {
        var incoming = Latest(state, initiative.MessageId!);
        if (incoming == null || incoming.Recipient != site.ViewpointId ||
            incoming.RecipientStatus is not ("delivered" or "missed" or "read" or "understood" or "forwarded" or "answered") ||
            incoming.CarrierId is { } carrier && !Carriers.Accessible(book,site,state,carrier)) return null;

        var local = state with { SceneId = site.Id };
        foreach (var action in Inbox(site,incoming.Id,initiative.ResponseId!,incoming.RecipientStatus))
        {
            // The recipient decides whom to make a promise to and whom to
            // trust with the news. A refusal and a reader's own choice stay available.
            if (action.Message is { Confidence: { } policy } op &&
                (policy == "betray" || policy is "accept" or "anonymous" &&
                    !Negotiations.Willing(local, site.ViewpointId, op.RecipientId!))) return null;
            if (StoryEngine.Available(book,local).FirstOrDefault(a => a.Id == action.Id) is not { } allowed) return null;
            local = Record(book,site,local,allowed);
            local = Carriers.Record(book,site,local,allowed);
        }
        return local;
    }
}
