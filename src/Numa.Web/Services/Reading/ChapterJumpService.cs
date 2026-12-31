using Microsoft.AspNetCore.Components.Authorization;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record JumpChapter(int Number, IReadOnlyList<JumpViewpoint> Viewpoints);
internal sealed record JumpViewpoint(string Id, string Name);

internal sealed class ChapterJumpService(ReaderLibrary library, IReadingStore store, BookCatalog catalog,
    AuthenticationStateProvider identity, IProfileEditionSource? profiles = null)
{
    internal const string LocalDeveloper = ReaderLibrary.LocalDeveloperClaim;

    internal static bool Available(HttpContext context) => ReadingDiagnostics.IsLocal(context) &&
        context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Validate the current interactive connection for each operation.")]
    internal async Task<string> OwnerAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!(await identity.GetAuthenticationStateAsync()).User.HasClaim(LocalDeveloper, "true"))
            throw new InvalidOperationException("Playtest tools require a local development session.");
        return await library.OwnerAsync();
    }

    internal async Task<IReadOnlyList<JumpChapter>> OptionsAsync(Guid readingId, CancellationToken token)
    {
        var owner = await OwnerAsync(token);
        var book = catalog.For(await store.ReadEditionAsync(owner, readingId, token)).Book;
        var cast = book.Characters.ToDictionary(person => person.Id, person => person.Name);
        var chapters = new List<JumpChapter>();
        foreach (var group in ChapterReplay.Targets(book).GroupBy(scene => scene.Chapter).OrderBy(group => group.Key))
        {
            token.ThrowIfCancellationRequested();
            var roles = group.Select(scene => new JumpViewpoint(scene.ViewpointId,
                scene.ViewpointId == "source-narrator" ? "Original narration" :
                ReaderName.Display(scene.ViewpointName ?? cast.GetValueOrDefault(scene.ViewpointId) ?? "Main character"))).ToArray();
            var names = roles.ToLookup(role => role.Name, StringComparer.CurrentCultureIgnoreCase);
            chapters.Add(new(group.Key, roles.Select(role => names[role.Name].Count() == 1
                ? role : role with { Name = $"{role.Name} ({role.Id})" }).ToArray()));
        }
        return chapters;
    }

    internal async Task<Guid> StartAsync(Guid readingId, int chapter, string viewpointId, CancellationToken token)
    {
        var owner = await OwnerAsync(token);
        var source = await store.ReadWindowAsync(owner, readingId, null, 1, token).ConfigureAwait(false);
        var edition = catalog.For(source.Save);
        if (profiles != null) edition = await profiles.ForReadingAsync(edition, token);
        var replay = await ChapterReading.ReplayAsync(edition, chapter, viewpointId, token);
        var debug = replay with { DebugSourceId = source.Save.DebugSourceId ?? readingId };
        var saved = await store.WriteAsync(owner, edition, debug, null, token);
        return saved.Save.State.Id;
    }

    internal async Task<Guid?> DiscardAsync(Guid readingId, CancellationToken token)
    {
        var owner = await OwnerAsync(token);
        var row = await store.ReadWindowAsync(owner, readingId, null, 1, token);
        if (row.Save.DebugSourceId is not Guid original || original == readingId)
            throw new InvalidOperationException("Only a debug reading can be discarded here.");
        // The source may have been deleted separately on the bookshelf.
        Guid? destination = original;
        try { await store.ReadEditionAsync(owner, original, token); }
        catch (KeyNotFoundException) { destination = null; }
        await store.DeleteAsync(owner, readingId, token);
        return destination;
    }
}
