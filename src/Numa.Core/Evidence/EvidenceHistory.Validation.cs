namespace Numa.Core;

public static partial class EvidenceHistory
{
    private static bool Short(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit && value.Trim() == value && !value.Any(char.IsControl);

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes)
    {
        static bool UsesEvidence(StoryAction action) => action.Document != null || action.DisclosureRequires != null ||
            action.Account is { Basis: "cover" } or { TruthFact: not null };
        if (book.Rules.Any(r => UsesEvidence(r.Action)))
            throw new BookValidationException("Documents and private disclosures require a local character scene.");

        var choices = scenes.Values.SelectMany(scene => scene.Actions.Where(UsesEvidence)
            .Select(action => (Scene: scene, Action: action))).ToArray();
        if (choices.Length == 0) return;
        if (book.FormatVersion < 16)
            throw new BookValidationException("Documents and private disclosures require format 16.");
        var actors = book.Characters.Select(c => c.Id).Concat(scenes.Values.Select(s => s.ViewpointId))
            .Concat(scenes.Values.SelectMany(s => s.People).Select(p => p.Id)).ToHashSet(StringComparer.Ordinal);
        actors.Remove("source-narrator");
        var documents = new Dictionary<string, (DocumentOperation Operation, string Creator)>(StringComparer.Ordinal);
        foreach (var (scene, action) in choices)
        {
            if (scene.ViewpointId == "source-narrator" || scene.Id == "choose-viewpoint" || scene.Interventions.Count != 0)
                throw new BookValidationException($"'{action.Id}' needs a character scene for evidence.");

            if (action.DisclosureRequires is { } requirement &&
                (!Short(requirement.Topic, 80) ||
                requirement.Status is not ("asserted" or "heard" or "disputed" or "verified" or "maintaining") ||
                requirement.SubjectId is { } subject && !actors.Contains(subject) ||
                requirement.Text != null && !Short(requirement.Text, 600) ||
                requirement.MinimumCost is < 0 or > 100 ||
                requirement.MinimumCost > 0 && requirement.Status is not ("asserted" or "maintaining")))
                throw new BookValidationException($"'{action.Id}' needs a disclosure known to the viewpoint.");

            if (action.Account is { } account)
            {
                if (account.Basis != "cover" && account.TruthFact != null ||
                    account.Basis == "cover" && (account.SpeakerId != scene.ViewpointId ||
                    account.HeardBy is not { Count: > 0 and <= 16 } || account.HeardBy.Contains(account.SpeakerId) ||
                    account.HeardBy.Distinct().Count() != account.HeardBy.Count || !Short(account.Text, 600) ||
                    !Short(account.Topic, 80) || !action.Passage.Contains(account.Text, StringComparison.Ordinal) ||
                    book.Facts.FirstOrDefault(f => f.Id == account.TruthFact) is not { } truth ||
                    !FactVisibility.ForViewpoint(truth, scene) ||
                    StatementMeaning.Equivalent(truth.Label, account.Text, scene.World?.Social?.PayPeriod?.PaidDaysPerWeek)))
                    throw new BookValidationException($"'{action.Id}' needs an addressed cover story and a distinct known fact.");
            }

            if (action.Document is not { } op) continue;
            BookValidator.Identifier(op.Id, "document.id");
            var creates = op.Kind is "original" or "copy" or "send";
            var needsSource = op.Kind is "copy" or "send";
            var recipient = op.Kind is "move" or "send";
            var surface = op.Kind == "hide" || op.Kind == "find" && op.CarrierId == null;
            if (op.Id.Length > 120 || !creates && !surface && op.Kind is not ("move" or "delete" or "verify" or "store" or "remove" or "find") ||
                op.CarrierId != null && op.Kind is not ("original" or "copy" or "store" or "remove" or "find") ||
                op.Kind is "store" or "remove" && op.CarrierId == null ||
                op.Evidence is not { Length: >= 3 and <= 600 } || string.IsNullOrWhiteSpace(op.Evidence) ||
                !scene.Passage.Contains(op.Evidence, StringComparison.Ordinal) &&
                !action.Passage.Contains(op.Evidence, StringComparison.Ordinal) ||
                creates != (op.Name != null) || creates && !Short(op.Name, 120) ||
                needsSource != (op.SourceId != null) || recipient != (op.RecipientId != null) ||
                recipient && (op.RecipientId == scene.ViewpointId || !actors.Contains(op.RecipientId!)) ||
                op.Kind == "move" && !scene.People.Any(p => p.Id == op.RecipientId) ||
                surface != (op.Surface != null) || surface && !scene.Surfaces.Contains(op.Surface!) ||
                (op.Kind == "find") != (op.Found != null) || op.Found != null && (!Short(op.Found, 360) || action.To != null) ||
                (op.Kind == "original") != (op.Topic != null) || op.Topic != null && !Short(op.Topic, 80) ||
                op.Language != null && (op.Kind != "original" || !Short(op.Language, 60)) ||
                op.Text != null && (!creates || !Short(op.Text, 600)))
                throw new BookValidationException($"'{action.Id}' needs a cited and complete document operation.");

            if (op.Kind == "original" && (op.Text == null ||
                !scene.Passage.Contains(op.Text, StringComparison.Ordinal) &&
                !action.Passage.Contains(op.Text, StringComparison.Ordinal) &&
                (action.To == null || scenes[action.To].ViewpointId != scene.ViewpointId ||
                 !scenes[action.To].Passage.Contains(op.Text, StringComparison.Ordinal))))
                throw new BookValidationException($"'{action.Id}' must cite the original wording available on that choice.");
            if (!creates) continue;
            if (!documents.TryAdd(op.Id, (op, scene.ViewpointId)))
            {
                var old = documents[op.Id];
                if (old.Creator != scene.ViewpointId || op with { Evidence = old.Operation.Evidence } != old.Operation)
                    throw new BookValidationException($"Conflicting origins for document '{op.Id}'.");
            }
        }

        // A transcript can preserve a quoted portion of its parent. It cannot
        // supply text the source never contained or gain it from a later copy.
        foreach (var scene in scenes.Values)
        foreach (var choice in scene.Actions)
        {
            if (choice.Message is not { AttachmentId: { } source } message) continue;
            var copy = new DocumentOperation("copy", Carriers.Attachment(message.Id), message.Evidence) { SourceId = source };
            if (!documents.TryAdd(copy.Id, (copy, scene.ViewpointId)))
                throw new BookValidationException($"'{message.Id}' needs a unique attachment identity.");
        }
        foreach (var (_, action) in choices)
        {
            if (action.Document is not { } operation) continue;
            var id = operation.Id;
            string? excerpt = null;
            int links = 0;
            while (true)
            {
                if (++links > 16 || !documents.TryGetValue(id, out var entry))
                    throw new BookValidationException($"Document '{operation.Id}' needs a known original within sixteen links.");
                var document = entry.Operation;
                if (document.Text != null)
                {
                    if (excerpt != null && !document.Text.Contains(excerpt, StringComparison.Ordinal))
                        throw new BookValidationException($"'{operation.Id}' changes its source wording.");
                    excerpt = document.Text;
                }
                if (document.SourceId == null) break;
                id = document.SourceId;
            }
        }
    }
}
