using System.Security.Cryptography;
using System.Text;

namespace Numa.Foley;

public sealed record SoundFormat(int Seconds, bool Loop)
{
    public const string Isolation = ". Isolated sound, no speech or music.";

    // A context identifies a performance in a reading. Only an approved take
    // may also be matched by its physical description and playback requirements.
    public byte[] MatchHash(string prompt)
    {
        var text = string.Join(' ', prompt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.EndsWith(Isolation, StringComparison.OrdinalIgnoreCase))
            text = text[..^Isolation.Length];
        var description = text.TrimEnd('.').TrimEnd().ToUpperInvariant();
        return SHA256.HashData(Encoding.UTF8.GetBytes($"numa.sound.match.v1\n{Seconds}\n{Loop}\n{description}"));
    }
}

public sealed record SoundClip(string Id, string Prompt, int? Seconds, bool? Loop, string Model, bool Approved, DateTime Created)
{
    public const string CastModel="numa-cast-";
    public bool CastSpecific => Model.StartsWith(CastModel,StringComparison.Ordinal);
    public string Keywords { get; init; } = "";
    public string Url => PlaybackUrl(Id);
    public static string PlaybackUrl(string id) => $"/sound-library/generated-{id}.mp3";
}

public interface ISoundCatalogueStore
{
    Task<IReadOnlyList<SoundClip>> ListClipsAsync(string search, bool approvedOnly, int offset, int take, CancellationToken token);
    Task<bool> SetKeywordsAsync(byte[] id, string keywords, CancellationToken token);
    Task<bool> ApproveClipAsync(byte[] id, CancellationToken token);
    Task<byte[]?> ApprovedAudioAsync(byte[] id, CancellationToken token);
}

public interface ISoundRenderer
{
    bool Configured { get; }
    Task<byte[]> PrepareAsync(string prompt, SoundFormat format, CancellationToken token, bool automatic=false);
}

public interface ITextRanker
{
    Task<IReadOnlyList<int>> RankAsync(string request, IReadOnlyList<string> candidates, int limit,
        CancellationToken cancellationToken = default);
}

public sealed partial class SoundCatalogue(ISoundRenderer effects, ISoundCatalogueStore store, ITextRanker? ranker = null)
{
    public bool Configured => effects.Configured;
    public bool SemanticAvailable => ranker is not null;

    public async Task<IReadOnlyList<SoundClip>> ListAsync(string? search, bool approvedOnly, int offset, int take,
        CancellationToken token, bool semantic = false)
    {
        search = search?.Trim() ?? "";
        if (search.Length > 100 || search.Contains('\0') || offset is < 0 or > 100_000 || take is < 1 or > 25)
            throw new InvalidOperationException("Use a shorter search or return to the first page.");
        // Rank the same single local embedding batch for every page, then slice.
        // No audio bytes or story context enter the search.
        const int window = 16;
        if (!semantic || ranker is null || offset >= window || search.Length == 0 || SoundSearch.IsRecordingId(search))
            return await store.ListClipsAsync(search, approvedOnly, offset, take, token);

        var matches = await store.ListClipsAsync(search, approvedOnly, 0, window, token);
        matches = await RankAsync(search,matches,token);
        var page = matches.Skip(offset).Take(take).ToList();
        if (matches.Count == window && page.Count < take)
            page.AddRange(await store.ListClipsAsync(search, approvedOnly, window, take - page.Count, token));
        return page;
    }

    private async Task<IReadOnlyList<SoundClip>> RankAsync(string search,IReadOnlyList<SoundClip> matches,CancellationToken token)
    {
        if (matches.Count<2 || ranker is null) return matches;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(3500));
        try
        {
            var descriptions = matches.Select(clip => $"{clip.Keywords} {clip.Prompt}".Trim()).ToArray();
            var order = await ranker.RankAsync(search,descriptions,matches.Count,timeout.Token);
            if (order.Count==matches.Count && order.Distinct().Count()==matches.Count &&
                order.All(index=>(uint)index<matches.Count))
                matches=order.Select(index=>matches[index]).ToArray();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException) { }
        token.ThrowIfCancellationRequested();
        return matches;
    }

    public async Task SetKeywordsAsync(string id, string? keywords, CancellationToken token)
    {
        var tags = string.Join(' ', (keywords ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (tags.Length > 240 || tags.Contains('\0'))
            throw new InvalidOperationException("Use up to 240 characters for sound keywords.");
        if (!await store.SetKeywordsAsync(RecordingId(id), tags, token))
            throw new InvalidOperationException("This recording is unavailable. Refresh the catalogue.");
    }

    public async Task<SoundClip> GenerateAsync(string prompt, int seconds, bool loop, CancellationToken token)
        => await GenerateAsync(prompt,seconds,loop,false,token);

    internal async Task<SoundClip> PrepareImportAsync(FoleyNeed need,CancellationToken token)
    {
        var prompt=need.Description.TrimEnd('.')+(need.Loop ? ". Continuous seamless natural loop." : ". Isolated natural Foley.")+
            " No speech, words or music.";
        var clip=await GenerateAsync(prompt,need.Seconds,need.Loop,true,token);
        if (clip.Approved) return clip;
        var labels=string.Join(", ",new[] { need.Source,need.Voice,need.Style,need.Material,
            need.Loop ? "loop" : null,"automatic" }.Where(s=>s!=null).Distinct());
        await SetKeywordsAsync(clip.Id,labels,token);
        await ApproveAsync(clip.Id,token);
        return clip with { Approved=true,Keywords=labels };
    }

    private async Task<SoundClip> GenerateAsync(string prompt, int seconds, bool loop,bool automatic, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 1000 || prompt.Contains('\0') || seconds is < 1 or > 30)
            throw new InvalidOperationException("Describe the sound in up to 1,000 characters and choose 1 to 30 seconds.");
        if (!Configured)
            throw new InvalidOperationException("Enable sound effects and configure the ElevenLabs key on the server.");
        var id = await effects.PrepareAsync(prompt.Trim(), new(seconds, loop), token,automatic);
        return (await ListAsync(Convert.ToHexStringLower(id), false, 0, 1, token)).SingleOrDefault()
            ?? throw new InvalidOperationException("The saved take is unavailable. Refresh the catalogue before trying again.");
    }

    public async Task ApproveAsync(string id, CancellationToken token)
    {
        if (!await store.ApproveClipAsync(RecordingId(id), token))
            throw new InvalidOperationException("This recording is unavailable. Refresh the catalogue.");
    }

    public async Task<byte[]> ApprovedAudioAsync(string id, CancellationToken token) =>
        await store.ApprovedAudioAsync(RecordingId(id), token)
        ?? throw new InvalidOperationException("Choose an approved recording with valid audio.");

    private static byte[] RecordingId(string id) => SoundSearch.IsRecordingId(id)
        ? Convert.FromHexString(id) : throw new InvalidOperationException("Select a recording from the catalogue.");
}
