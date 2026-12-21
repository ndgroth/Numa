namespace Numa.Foley;

public sealed record GeneratedSound(string Model, byte[] Audio);

public interface IGeneratedSoundCache
{
    Task<byte[]?> ResolveSoundAsync(byte[] context, string prompt, Func<string,CancellationToken,Task<GeneratedSound?>>? create,
        CancellationToken token, SoundFormat? format = null);
    Task<byte[]?> SoundAsync(byte[] hash, CancellationToken token);
}
