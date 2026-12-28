using Numa.BookStudio;

namespace Numa.Web.Services;

internal sealed record DiscoveryPreview(string Digest, long Revision, string Actor, bool LocalAvailable,
    IReadOnlyList<ApprovedTrait> Approved, IReadOnlyDictionary<TraitOccurrence, (int Chapter, string Text)> Citations,
    DiscoveryScan? Scan, bool LocalUsed);

internal sealed partial class CharacterProfileService
{
    private async Task<ProfileEditions.Editor> DiscoveryEditorAsync(Guid id, int revision, string actor, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, id, last, token);
        if (row.Revision != revision) throw new InvalidOperationException("The reading changed. Reopen this profile.");
        var editor = await profiles.OpenAsync(catalog.For(row.Save), token);
        Cast.For(editor.Edition, row.Save).Validate(actor, null);
        return editor;
    }

    internal async Task<DiscoveryPreview> OpenDiscoveriesAsync(Guid id, int revision, string actor,
        bool scan, bool local, CancellationToken token)
    {
        var editor = await DiscoveryEditorAsync(id, revision, actor, token);
        var citations = editor.Discoveries.SelectMany(d => d.Occurrences).Distinct().ToDictionary(o => o, o =>
        {
            var scene = editor.Edition.Book.FindScene(o.SceneId)!;
            return (scene.Chapter, scene.Passage.Substring(o.Start, o.Length));
        });
        DiscoveryScan? result = null;
        bool used = false;
        if (scan) (result, used) = await profiles.DiscoverAsync(editor, actor, local, token);
        return new(editor.Edition.Digest, editor.AuthorRevision, actor, profiles.CanDiscoverLocally(editor),
            editor.Discoveries, citations, result, used);
    }

    internal async Task SaveDiscoveryAsync(Guid id, int revision, DiscoveryPreview preview, DiscoveryEdit edit,
        CancellationToken token)
    {
        var editor = await DiscoveryEditorAsync(id, revision, preview.Actor, token);
        if (editor.Edition.Digest != preview.Digest || edit.Operation == DiscoveryOperation.Approve &&
            (edit.Proposal == null || preview.Scan?.Proposals.Contains(edit.Proposal) != true ||
                edit.Proposal.Evidence.Any(e => e.ActorId != preview.Actor)))
            throw new InvalidOperationException("Choose evidence from the current publication.");
        await profiles.SaveDiscoveryAsync(editor, preview.Revision, edit, token);
    }
}
