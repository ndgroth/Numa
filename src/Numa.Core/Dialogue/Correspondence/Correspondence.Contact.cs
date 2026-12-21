namespace Numa.Core;

public static partial class Correspondence
{
    // An identified correspondent can be addressed at a distance. In-person
    // attendance and a prior successful connection are separate questions.
    internal static string? RemoteContact(Reading state, string actor, StoryAction action)
    {
        if (action.Message?.RecipientId is { } recipient) return recipient;
        if ((action.Message?.Id ?? action.MessageRequires?.Id) is not { } id ||
            Latest(state, id) is not { } message) return null;
        if (message.Sender == actor) return message.Recipient;
        return message.Recipient == actor && message.RecipientStatus != null ? message.Sender : null;
    }
}
