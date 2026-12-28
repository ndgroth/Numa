using Numa.Core;

namespace Numa.BookStudio;

internal static class WearableReview
{
    internal static string Describe(Wearable article, IReadOnlyList<PhysicalDemand> demands,
        Func<string,string>? actionLabel = null)
    {
        var fields = new List<string> { article.Evidence };
        if (article.Pictured) fields.Add("Image only");
        if (article.Category!=null) fields.Add($"Class · {article.Category}");
        foreach (var cue in article.Sensations ?? [])
        {
            fields.Add($"{cue.Sense} · {cue.Text} · {cue.Evidence}");
            if (cue.BlockedBy.Count>0) fields.Add($"Obscured by {string.Join(", ",cue.BlockedBy)}");
            if (cue.When is {} trigger) fields.Add($"Requires {trigger.Key} = {trigger.State}");
        }
        if (article.Outfit != null) fields.Add(article.Outfit);
        if (article.Material != null) fields.Add(article.Material);
        if (article.HeelMm is { } heel) fields.Add($"Heel {heel} mm");
        if (article.PlatformMm is { } platform) fields.Add($"Platform {platform} mm");
        if (article.EffectiveRiseMm is { } rise) fields.Add($"Effective rise {rise} mm");
        if (article.Traits != null) fields.AddRange(article.Traits.Select(t => $"{t.Key} · {t.Value}"));
        if (article.Sound is { } sound) fields.Add($"Audible · {sound.Text}");
        if (article.Acoustics is {} acoustic)
        {
            fields.Add($"{acoustic.Signature} on {acoustic.Surface} · {acoustic.Effect}");
            if (acoustic.ThroughDoor) fields.Add("Audible through the door");
            if (acoustic.FamiliarAfter>0) fields.Add($"Recognised after {acoustic.FamiliarAfter} distinct encounters");
        }
        if (article.Association is { } association)
        {
            fields.Add($"Viewpoint association · {association.Text}");
            if (association.When is { } when) fields.Add($"Requires {when.Key} = {when.State}");
        }
        foreach (var reminder in article.Reminders ?? [])
        {
            fields.Add($"After {reminder.Encounter} · {reminder.Cue.Sense} · {reminder.Cue.Text}");
            if (reminder.Scope!=null) fields.Add($"Same {reminder.Scope}");
            if (reminder.Attention is {} focus) fields.Add($"Attention · {focus.Group} · {focus.Pull}");
            fields.Add($"Present cue · {reminder.Cue.Evidence}");
            if (reminder.Relationship is { } threshold)
                fields.Add($"{threshold.Aspect} toward {threshold.SubjectId} · {threshold.Minimum} to {threshold.Maximum}");
            foreach (var row in reminder.Associations ?? [])
            {
                fields.Add($"{row.Key} · {row.State} · {string.Join(", ",row.Feelings)} · {row.Cue.Text}");
                fields.Add($"Current cue · {row.Cue.Evidence}");
                if (row.Pull!=null) fields.Add($"Response now · {row.Pull}");
                if (row.Senses!=null) fields.Add($"Confirm with {string.Join(" + ",row.Senses)}");
                if (row.EarlierEncounter!=null) fields.Add($"Earlier experience · {row.EarlierEncounter}");
                if (row.Cue.When is {} signal) fields.Add($"Requires {signal.Key} = {signal.State}");
                if (row.WithinMinutes!=null) fields.Add($"For {row.WithinMinutes} min");
            }
        }
        foreach (var demand in demands.Where(d => d.Wear?.Accepts(article.Key) == true))
        {
            var rule = demand.Wear!;
            fields.Add($"Action · {actionLabel?.Invoke(demand.ActionId) ?? demand.ActionId}");
            if (rule.Unresolved) fields.Add("Only before the meaning changes");
            if (rule.Senses!=null) fields.Add($"Requires {string.Join(" + ",rule.Senses)}");
            if (rule.MinimumRiseMm is { } min) fields.Add($"Minimum rise {min} mm");
            if (rule.MaximumRiseMm is { } max) fields.Add($"Maximum rise {max} mm");
            if (rule.BlockedCondition != null) fields.Add($"Unavailable when {rule.BlockedCondition}");
            if (rule.NeedsAssociation) fields.Add("Requires personal association");
            if (rule.Encounter is { } contact)
            {
                fields.Add($"Records {contact.Key} by {contact.Sense} · {contact.Evidence}");
                if (contact.PartnerId != null) fields.Add($"Requires sight of {contact.PartnerId}");
            }
            if (rule.Recall != null) fields.Add($"When recalling {rule.Recall}");
            if (rule.AssociationKey!=null) fields.Add($"Active meaning · {rule.AssociationKey}");
            if (rule.Attention is {} decision)
            {
                fields.Add($"Attention decision · {decision.Kind} · {decision.Evidence}");
                if (decision.Minutes is {} minutes) fields.Add($"For {minutes} min");
            }
            if (rule.Movement is { } movement)
            {
                fields.Add($"Movement · {movement.Evidence}");
                if (movement.Environment != null) fields.Add($"In {movement.Environment}");
                if (movement.Skill != null)
                    fields.Add(movement.RequiresSkill ? $"Requires {movement.Skill}" : $"Until practised in {movement.Skill}");
                if (movement.ExtraEffort > 0) fields.Add($"Extra effort {movement.ExtraEffort}");
                if (movement.FreeGrips > 0) fields.Add($"Free grips {movement.FreeGrips}");
                if (movement.Footing is { } footing)
                {
                    fields.Add($"On {footing.Surface} · {footing.Gait}");
                    if (footing.RequiresGait != null) fields.Add($"Requires prior movement · {footing.RequiresGait}");
                    if (footing.MaximumFatigue != null) fields.Add($"Fatigue limit {footing.MaximumFatigue}");
                    if (footing.MaximumHeelMm != null) fields.Add($"Heel clearance {footing.MaximumHeelMm} mm");
                    if (footing.MaximumPlatformMm != null) fields.Add($"Platform clearance {footing.MaximumPlatformMm} mm");
                    if (footing.Practice is {} practice)
                        fields.Add($"After {practice.After} movements at most {practice.WithinMinutes} min apart · extra effort {practice.ExtraEffort} · {practice.Evidence}");
                }
            }
        }
        return string.Join(" · ",fields);
    }
}
