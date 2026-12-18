namespace Numa.BookStudio;

// Compare the source-linked route independently of import IDs, private profile text and media paths.
internal static class ConversionFingerprint
{
    internal static string For(StudioDraft draft) => ManuscriptCast.Hash(new
    {
        Setting = Citations(draft.Setting.Evidence),
        Cast = draft.Cast.OrderBy(person => person.Id, StringComparer.Ordinal).Select(person => new
        {
            person.Id, person.Name, Aliases = person.Aliases.Order(StringComparer.Ordinal),
            Evidence = Citations(person.Evidence)
        }),
        Scenes = draft.Scenes.OrderBy(scene => scene.Viewpoint, StringComparer.Ordinal).ThenBy(scene => scene.Order)
            .Select(scene => new
            {
                scene.Viewpoint, scene.Order, scene.Chapter, scene.Passage, scene.Location,
                Present = scene.Present.Order(StringComparer.Ordinal), Evidence = Citations(scene.Evidence),
                scene.InterventionAfter, scene.InterventionQuote, scene.Choices, scene.Details
            })
    });

    private static IEnumerable<StudioEvidence> Citations(IEnumerable<StudioEvidence> evidence) =>
        evidence.OrderBy(item => item.ParagraphId, StringComparer.Ordinal).ThenBy(item => item.Quote, StringComparer.Ordinal);
}
