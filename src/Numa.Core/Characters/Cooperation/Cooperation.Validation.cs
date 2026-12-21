namespace Numa.Core;

public static partial class Cooperation
{
    internal static void Validate(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        static bool Text(string? value, int size) => !string.IsNullOrWhiteSpace(value) && value.Length <= size &&
            value == value.Trim() && !value.Any(char.IsControl);
        static bool TeamChoice(StoryAction action) => action.Team != null || action.TeamRequires != null;
        if (book.Rules.Any(r => TeamChoice(r.Action)))
            throw new BookValidationException("A role needs a local character scene.");
        if (book.FormatVersion<20 && (book.EventRules.Any(e=>e.RelationshipRequires?.Aspect=="resentment") ||
            scenes.Values.Any(s=>s.World?.Social?.Requirements.Any(g=>g.Requires.Aspect=="resentment")==true ||
                s.World?.Social?.Conversations.Any(c=>c.Requires?.Aspect=="resentment")==true)))
            throw new BookValidationException("Resentment gates need format 20.");
        var choices = scenes.Values.SelectMany(s => s.Actions.Where(TeamChoice).Select(a => (Scene:s, Action:a))).ToArray();
        if (choices.Length == 0) return;
        var roles = new Dictionary<(string Project,string Role),(string Worker,string Partner)>();
        foreach (var (scene,action) in choices)
        {
            if (book.FormatVersion < 18 || scene.Interventions.Count > 0 ||
                scene.Id == "choose-viewpoint" || scene.ViewpointId == "source-narrator")
                throw new BookValidationException("Shared undertakings need a format 18 character scene.");
            if (action.Team is not { } op) continue;
            bool offer = op.Kind == "offer";
            if (op.UsesFormat23 && (book.FormatVersion<23 ||
                op.AvailableAfterMinutes is int from && (!offer || from<1 ||
                    op.ValidForMinutes==null || from>=op.ValidForMinutes || op.FromAgreement) ||
                op.Priority!=null && (!offer || op.Priority is <1 or >10) ||
                op.Kind=="extend" && (op.Response is not ("accepted" or "declined") || op.ValidForMinutes==null)))
                throw new BookValidationException($"'{action.Id}' needs a dated format 23 appointment or an explicit response to an extension.");
            if (op.UsesFormat20 && (book.FormatVersion < 20 ||
                op.ValidForMinutes != null && (op.Kind is not ("offer" or "renew" or "extend") || op.ValidForMinutes is < 1 or > 525600) ||
                op.Kind=="renew" && op.ValidForMinutes == null ||
                (op.Kind=="delegate") != (op.DelegateId != null) ||
                op.DelegateId != null && !scene.People.Any(p=>p.Id==op.DelegateId && p.CanConverse) ||
                op.ResultFact != null && (!offer || !book.Facts.Any(f=>f.Id==op.ResultFact && f.Kind is "event" or "condition")) ||
                op.UntilFact != null && (!offer || !book.Facts.Any(f=>f.Id==op.UntilFact && f.ReaderVisible &&
                    f.KnownTo.Contains(scene.ViewpointId) && f.KnownTo.Contains(op.PartnerId!)))))
                throw new BookValidationException($"'{action.Id}' needs a dated role, shared purpose or available delegate in format 20.");
            if (!Text(op.Project,80) || !Text(op.Role,80) || !Text(op.Evidence,500) || op.Evidence.Length < 3 ||
                !scene.Passage.Contains(op.Evidence,StringComparison.Ordinal) &&
                !action.Passage.Contains(op.Evidence,StringComparison.Ordinal) ||
                !offer && op.Kind is not ("accept" or "decline" or "counter" or "contribute" or "withdraw" or
                    "claim" or "shirk" or "sabotage" or "inspect" or "clarify" or "prevented" or "forgot" or
                    "refuse" or "delegate" or "renew" or "extend") ||
                offer != (op.PartnerId != null) || offer != (op.Task != null) ||
                offer && (!Text(op.Task,200) || op.PartnerId == scene.ViewpointId ||
                    !scene.People.Any(p => p.CanConverse && p.Id == op.PartnerId)) ||
                (op.Kind == "counter" || op.Response == "countered") != (op.CounterTask != null) ||
                op.CounterTask != null && !Text(op.CounterTask,200) ||
                op.Response != null && op.Kind!="extend" && (!offer || op.Response is not ("accepted" or "declined" or "countered")) ||
                op.FromAgreement && (!offer || op.Response != null) ||
                op.MisunderstoodAs != null && (!offer || op.MisunderstoodAs == op.Task ||
                    op.Response is "declined" or "countered" || !Text(op.MisunderstoodAs,200)) ||
                op.Motive != null && (!offer || !Text(op.Motive,240)) ||
                offer && !roles.TryAdd((op.Project,op.Role),(scene.ViewpointId,op.PartnerId!)))
                throw new BookValidationException($"'{action.Id}' needs a unique cited role and valid negotiation.");
        }

        var delegates = choices.Select(c=>c.Action.Team).OfType<TeamOperation>()
            .Where(o=>o.DelegateId!=null).ToLookup(o=>(o.Project,o.Role),o=>o.DelegateId!);
        foreach (var (scene,action) in choices)
        {
            var actor = scene.ViewpointId;
            bool Known(string project,string role) => roles.TryGetValue((project,role),out var assignment) &&
                (actor == assignment.Worker || actor == assignment.Partner || delegates[(project,role)].Contains(actor));
            if (action.Team is { } op && (!Known(op.Project,op.Role) || op.DelegateId != null &&
                (roles[(op.Project,op.Role)].Worker != actor || roles[(op.Project,op.Role)].Partner == op.DelegateId)))
                throw new BookValidationException($"'{action.Id}' needs a contribution assigned to this participant.");
            if (action.TeamRequires is not { } gate) continue;
            if (!Known(gate.Project,gate.Role) || gate.Status is not ("offered" or "accepted" or "declined" or "withdrawn" or
                "countered" or "completed" or "shirked" or "sabotaged" or "claimed" or "disputed" or "misunderstood") &&
                (book.FormatVersion < 20 || gate.Status is not ("expired" or "prevented" or "forgotten" or "refused" or "delegated")) ||
                gate.AlsoCompleted is not { Count: <= 12 } || gate.AlsoCompleted.Any(r => r == gate.Role || !Known(gate.Project,r)) ||
                gate.AlsoCompleted.Distinct().Count() != gate.AlsoCompleted.Count ||
                gate.CreditId is { } claimant && roles[(gate.Project,gate.Role)] is var assignment &&
                    claimant != assignment.Worker && claimant != assignment.Partner &&
                    !delegates[(gate.Project,gate.Role)].Contains(claimant))
                throw new BookValidationException($"'{action.Id}' needs a known role, participants and observed status.");
        }
    }
}
