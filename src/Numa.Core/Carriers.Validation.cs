namespace Numa.Core;

public static partial class Carriers
{
    internal static void Validate(BookEdition book, IReadOnlyDictionary<string,Scene> scenes)
    {
        if (book.PhysicalItems.Any(p => p.Capacity != null && (book.FormatVersion < 18 || p.Capacity is < 1 or > 1000)))
            throw new BookValidationException("A physical carrier needs capacity from 1 to 1,000 in format 18.");
        if (book.Rules.Any(r => r.Action.Carrier != null))
            throw new BookValidationException("Carrier interactions require a local choice.");
        var choices = scenes.Values.SelectMany(s => s.Actions.Where(a =>
            a.Carrier != null || a.Document?.CarrierId != null || a.Message is { CarrierId:not null } or { AttachmentId:not null })
            .Select(a => (Scene:s, Action:a))).ToArray();
        if (choices.Length == 0) return;
        var items = scenes.Values.SelectMany(s => s.InitialPlacements.Select(p => p.Id)
            .Concat(s.Possessions.Select(p => p.Id))).ToHashSet(StringComparer.Ordinal);
        var facts = book.Facts.Where(f => f.Kind == "item").Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var messages = scenes.Values.SelectMany(s => s.Actions).Select(a => a.Message).OfType<MessageOperation>().ToLookup(m => m.Id);
        var documents = scenes.Values.SelectMany(s => s.Actions).Select(a => a.Document)
            .OfType<DocumentOperation>().Where(d => d.Kind is "original" or "copy" or "send").Select(d => d.Id).ToHashSet();
        bool Carrier(string id) => !string.IsNullOrWhiteSpace(id) && items.Contains(id) != facts.Contains(id);
        foreach (var (scene, action) in choices)
        {
            if (book.FormatVersion < 18 || scene.ViewpointId == "source-narrator" || scene.Interventions.Count > 0 ||
                scene.Id == "choose-viewpoint" || action.Document?.CarrierId is { } holder && !Carrier(holder))
                throw new BookValidationException($"'{action.Id}' requires a named carrier and format 18 character scene.");
            if (action.Message is { } message)
            {
                var channel = message.Channel ?? messages[message.Id].FirstOrDefault(m => m.Kind == "draft")?.Channel;
                if (message.Kind is not ("answer" or "send" or "forward") ||
                    message.CarrierId is { } id && (!Carrier(id) || channel != "letter") ||
                    message.AttachmentId is { } file && (!documents.Contains(file) || channel == "phone" ||
                        action.Document != null))
                    throw new BookValidationException($"'{action.Id}' needs a physical letter or an accessible attachment.");
            }
            if (action.Carrier is not { } op) continue;
            if (op.Kind is not ("attach" or "detach" or "inspect") ||
                !Carrier(op.CarrierId) || (op.ItemId == null) == (op.MessageId == null) ||
                op.ItemId is { } item && (!items.Contains(item) || item == op.CarrierId) ||
                op.MessageId is { } key && (op.Kind == "attach" || !messages[key].Any(m => m.CarrierId == op.CarrierId)) ||
                action.Message != null || action.Document != null || action.Handoff != null || action.Exchange != null ||
                string.IsNullOrWhiteSpace(op.Evidence) || op.Evidence.Length is < 3 or > 600 ||
                !scene.Passage.Contains(op.Evidence, StringComparison.Ordinal) && !action.Passage.Contains(op.Evidence, StringComparison.Ordinal) ||
                (op.Kind == "inspect") != (op.Found != null) || op.Found != null && (action.To != null ||
                    string.IsNullOrWhiteSpace(op.Found) || op.Found.Length > 360 || op.Found.Any(char.IsControl)))
                throw new BookValidationException($"'{action.Id}' needs a cited carrier action and a unique target.");
        }
    }
}
