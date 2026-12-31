using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private IEnumerable<ReviewEntry> Situations()
    {
        foreach (var situation in book?.Situations ?? draft?.Situations ?? [])
            yield return new(situation.Label, $"Tracked situation{(situation.Kind is { } kind ? $" · {kind}" : "")}", situation.Id, situation.SubjectId)
            {
                Fields = [F("Counterparty", situation.CounterpartyId), F("Unit", situation.Unit), F("Initial value", Number(situation.InitialValue)),
                    F("Minimum", Number(situation.Minimum)), F("Maximum", Number(situation.Maximum)), F("Display number", Yes(situation.ShowValue)),
                    F("Who can know", Join(situation.KnownTo)), .. situation.Levels.Select(level => F($"From {level.From}", level.Label))],
                Evidence = Reference(situation.Evidence)
            };
        foreach (var scene in DraftScenes.OrderBy(s => s.Order))
        foreach (var observed in scene.SituationEvidence ?? [])
            yield return new(observed.Label, $"Source observation · {observed.Kind}", observed.Key, scene.Title)
            {
                Chapters = [scene.Chapter],
                Fields = [F("Subject", scene.Viewpoint), F("Counterparty", observed.CounterpartyId),
                    F("Observed value or stage", observed.Stage ?? Amount(observed.Value, observed.Unit)),
                    F("Wording if changed", observed.Wording?.Alternative),
                    .. (observed.Updates ?? []).Select(update => F(scene.Choices.ElementAtOrDefault(update.Choice)?.Label ?? $"Choice {update.Choice + 1}",
                        update.RequireCurrent ? "Requires the observed state" : update.Close ? "Closes the situation" : update.Stage ?? Amount(update.Delta, observed.Unit)))],
                Evidence = Cite([observed.Evidence])
            };
        if (book is null) yield break;
        var labels = book.Situations.ToDictionary(s => s.Id, s => s.Label, StringComparer.Ordinal);
        foreach (var scene in Scenes.OrderBy(s => s.Chapter))
        {
            foreach (var change in scene.SituationChanges)
                yield return ReviewChange(change, labels, "On scene entry", scene.Title, [scene.Chapter]);
            foreach (var source in scene.SourceSituations)
                yield return ReviewChange(source.Change, labels, "Source observation in play", scene.Title, [scene.Chapter], source.Quote);
            foreach (var action in scene.Actions)
            foreach (var entry in ActionSituations(action, labels, [scene.Chapter]))
                yield return entry;
        }
        foreach (var rule in book.Rules)
        foreach (var entry in ActionSituations(rule.Action, labels, SceneChapters(rule.Scenes)))
            yield return entry;
        foreach (var rule in book.EventRules)
        {
            var chapters = SceneChapters([rule.SiteSceneId]);
            foreach (var change in rule.SituationChanges)
                yield return ReviewChange(change, labels, "Event effect", rule.Id, chapters);
            foreach (var requirement in rule.SituationRequires)
                yield return ReviewRequirement(requirement, labels, "Event requirement", rule.Id, chapters);
        }
    }

    private IEnumerable<ReviewEntry> ActionSituations(StoryAction action, IReadOnlyDictionary<string, string> labels, IEnumerable<int> chapters) =>
        action.SituationChanges.Select(change => ReviewChange(change, labels, "Choice effect", action.Label, chapters))
            .Concat(action.SituationRequires.Select(requirement => ReviewRequirement(requirement, labels, "Choice requirement", action.Label, chapters)));

    private ReviewEntry ReviewChange(SituationChange change, IReadOnlyDictionary<string, string> labels, string kind, string context,
        IEnumerable<int> chapters, string? quote = null) =>
        new(labels.GetValueOrDefault(change.SituationId, change.SituationId), kind, change.SituationId, context)
        { Chapters = chapters, Fields = [F("Change", Change(change)), F("Source wording", quote)], Evidence = Reference(change.Evidence) };

    private static ReviewEntry ReviewRequirement(SituationRequirement requirement, IReadOnlyDictionary<string, string> labels, string kind,
        string context, IEnumerable<int> chapters) =>
        new(labels.GetValueOrDefault(requirement.SituationId, requirement.SituationId), kind, requirement.SituationId, context)
        { Chapters = chapters, Fields = [F("Active", Yes(requirement.Active)), F("At least", Number(requirement.AtLeast)), F("At most", Number(requirement.AtMost))] };

    private static string? Amount(decimal? value, string? unit) => value.HasValue ? $"{Number(value)} {unit}".TrimEnd() : null;

    private static string Change(SituationChange change) => Join(new[]
    {
        change.Initialize.HasValue ? $"Starts at {Number(change.Initialize)}" : null,
        change.Set.HasValue ? $"Sets {Number(change.Set)}" : null,
        change.Follows.HasValue ? $"After {Number(change.Follows)}" : null,
        change.Delta.HasValue ? $"Changes by {Number(change.Delta)}" : null,
        change.Observe ? "Observed" : null, change.Close ? "Closed" : null,
        change.KnownTo is { Count: > 0 } ? $"Known to {Join(change.KnownTo)}" : null
    }.OfType<string>());

    private IEnumerable<ReviewEntry> Environments()
    {
        if (draft?.Setting is { } setting)
            yield return new(setting.Place, "Setting analysis", Summary: setting.Period)
            {
                Edit = new("setting"), Fields = [F("Constraints", Join(setting.Constraints)), F("Excluded terms", Join(setting.ExcludedTerms))],
                Evidence = Cite(setting.Evidence)
            };
        if (book?.IncidentalPolicy is { } policy)
        {
            yield return new("Incidental object policy", "Playable edition")
            {
                Fields = [F("Common objects", Join(policy.CommonObjects)), F("Protected terms", Join(policy.ProtectedTerms))]
            };
            foreach (var env in policy.Environments)
                yield return new(env.Id, "Environment category", env.Id)
                { Fields = [F("Available objects", Join(env.Objects))] };
        }
        var castNames = (draft?.Cast ?? []).DistinctBy(c => c.Id).ToDictionary(c => c.Id,c => c.Name);
        foreach (var scene in DraftScenes.OrderBy(s => s.Order))
        {
            var details = scene.World?.ReviewDetails(scene, castNames).ToArray() ?? [];
            yield return new(scene.Location, "Adapted scene setting", scene.PlaceId, scene.Title)
            {
                Chapters = [scene.Chapter], Fields = [F("Viewpoint",castNames.GetValueOrDefault(scene.Viewpoint)),
                    F("Present",Join(scene.Present.Select(id=>castNames.GetValueOrDefault(id,id)))),
                    F("Can converse",Join(scene.Participants.Where(p=>p.CanConverse).Select(p=>castNames.GetValueOrDefault(p.PersonId,p.PersonId)))),
                    F("Can hear",Join(scene.Participants.Where(p=>p.HearsSpeech).Select(p=>castNames.GetValueOrDefault(p.PersonId,p.PersonId)))),
                    F("Carried by the viewpoint",Join(scene.Possessions.Where(p=>p.HolderId==scene.Viewpoint).Select(p=>p.Name))),
                    F("Local details",Join(scene.Details.Select(d=>d.Name))),
                    F("Current pressures",Join((scene.SituationEvidence??[]).Select(s=>s.Label))),
                    F("Authored opportunities",Join(scene.Choices.Select(c=>c.Label))),
                    F("Ambience", scene.Ambience), F("Surfaces", Join(scene.Surfaces)),
                    ..MediaFields(scene.Media),
                    F("Containers", Join(scene.Containers)), F("Storage limits", Limits(scene.StorageLimits)),
                    F("Abilities", Join(scene.Capabilities?.Profile.Abilities)), F("Limits", Join(scene.Capabilities?.Profile.Limits)),
                    ..details.Select(detail => F(detail.Label, detail.Description))],
                Evidence = Cite(scene.Evidence.Take(3),"Scene source")
                    .Concat(scene.Participants.SelectMany(p=>Cite(p.Evidence.Take(2),castNames.GetValueOrDefault(p.PersonId,p.PersonId))))
                    .Concat(scene.StorageEvidence.SelectMany(entry => Cite([entry.Evidence], entry.Name)))
                    .Concat(scene.Capabilities is { } capability ? Cite([capability.Evidence], capability.Basis) : [])
                    .Concat(details.SelectMany(detail => Cite([detail.Evidence], $"{detail.Label} · {detail.Basis}")))
            };
        }
        foreach (var scene in Scenes.OrderBy(s => s.Chapter))
            yield return new(scene.Location, "Playable scene setting", scene.PlaceId ?? scene.Id, scene.Title)
            {
                Chapters = [scene.Chapter], Fields = [F("Scene", scene.Id), F("Ambience", scene.Ambience),
                    ..MediaFields(scene.Media),
                    F("Environment categories", Join(scene.Environments)), F("Surfaces", Join(scene.Surfaces)),
                    F("Containers", Join(scene.Containers)), F("Storage limits", Limits(scene.StorageLimits)),
                    F("Fixtures", Join(scene.Fixtures)), F("Incidental objects", Join(scene.IncidentalItems)),
                    ..(scene.World?.Body?.Wardrobe ?? []).Select(w => F($"Wearable · {w.Name}",
                        WearableReview.Describe(w,scene.World!.Body!.Demands,
                            id => scene.Actions.First(a => a.Id == id).Label))),
                    F("Allow incidental objects", Yes(scene.AllowIncidentalItems))]
            };
    }

    private static string Limits(Dictionary<string, int> limits) => Join(limits.Select(pair => $"{pair.Key} ({pair.Value})"));

    private static IEnumerable<ReviewField> MediaFields(SceneMedia? media)
    {
        if (media == null) yield break;
        if (media.Music is { } music)
            yield return F("Instrumental music",$"{music.Theme} · {music.Mood} · tension {music.Tension:0.##}");
        static string Conditions(MediaCondition? when) => when == null ? "" : Join(
            when.Facts.Concat((when.Wearing ?? []).Select(key=>$"Wearing {key}")).Concat(when.Situations.Select(p=>$"{p.Key} = {p.Value}"))
                .Concat(when.Items.Select(p=>$"{p.Key} = {p.Value}"))
                .Concat((when.Vacated ?? []).Select(id=>$"Moved from its place · {id}"))
                .Append(when.Posture).Append(when.Feeling).Append(when.Environment).OfType<string>());
        static string Position(SoundPosition p) => $"{p.Metres} m, {p.Material}, pan {p.Pan}";
        foreach (var voice in media.Voices)
            yield return F("Speech delivery",Join(new[] {voice.CharacterId, voice.Delivery,
                voice.LineStart is int start ? $"At {start}" : "All lines",Conditions(voice.When)}.Where(s=>s.Length>0)));
        foreach (var sound in media.Sounds)
            yield return F("Sound position",Join(new[] {sound.Cue, $"At {sound.Start}",Position(sound.From),
                sound.To is { } to ? $"Moving to {Position(to)}" : "",Conditions(sound.When)}.Where(s=>s.Length>0)));
        foreach (var image in media.Images)
            yield return F(image.PortraitFor is null ? "Reviewed illustration" : "Reviewed portrait",
                Join(new[] {image.File,Join(image.Subjects),Conditions(image.When),
                    image.Arrival is int arrival ? $"Arrival {arrival}" : "", $"SHA-256 {image.Sha256}"}.Where(s=>s.Length>0)));
    }
}
