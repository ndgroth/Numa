using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace Numa.Web.Services;

// Only the local authoring command writes these files. A matching performance
// can be used without the neural model installed and without an internet call.
public sealed class PreparedSpeech(string voices)
{
    internal string DirectoryPath { get; } = Path.Combine(voices, "performances");
    private const int MaximumBytes = 44 + 24_000 * 2 * 60;

    // Include the pinned renderer, pronunciation result, cast and actual blend.
    // The only data persisted are a digest and PCM audio. Path components never
    // come from the client, the book, a scene label or a supplied filename.
    public string PathFor(ReadingSpeechRequest request)
    {
        if (!request.IsValid) throw new ArgumentException("Invalid speech request.", nameof(request));
        var input = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Renderer = "kokoro-82m-q8-fbae9257-misaki-2.2.0-v1",
            Request = request, Voice = NeuralVoice.Select(request)
        });
        var hash = Convert.ToHexStringLower(SHA256.HashData(input));
        return Path.Combine(DirectoryPath, hash[..2], hash + ".wav");
    }

    public async Task<byte[]?> ReadAsync(ReadingSpeechRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = PathFor(request);
        if (!File.Exists(path)) return null;
        try { return await ReadWaveAsync(path, token); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Damage, a move or a permissions change must not interrupt reading.
            return null;
        }
    }

    // Resuming a long edition checks the format and length without decoding or
    // loading gigabytes of PCM for takes that have already been rendered.
    internal static async Task<int> ExistingLengthAsync(string path, CancellationToken token)
    {
        if (!File.Exists(path)) return 0;
        try
        {
            await using var file = Open(path);
            byte[] header = new byte[44];
            await file.ReadExactlyAsync(header, token);
            Validate(header, file.Length);
            return (int)file.Length;
        }
        catch (InvalidDataException) { return 0; }
        catch (EndOfStreamException) { return 0; }
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.Read | FileShare.Delete, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);

    internal static async Task<byte[]> ReadWaveAsync(string path, CancellationToken token)
    {
        await using var file = Open(path);
        if (file.Length is <= 44 or > MaximumBytes)
            throw new InvalidDataException("A take must contain at most 60 seconds of PCM audio.");
        var data = new byte[file.Length];
        await file.ReadExactlyAsync(data, token);
        Validate(data, data.Length);
        return data;
    }

    // One canonical RIFF header. This also keeps external metadata and any
    // extra payload in a replacement file out of the reader response.
    private static void Validate(ReadOnlySpan<byte> wave, long length)
    {
        if (length is <= 44 or > MaximumBytes || length % 2 != 0 ||
            !wave[..4].SequenceEqual("RIFF"u8) ||
            BinaryPrimitives.ReadInt32LittleEndian(wave[4..]) != length - 8 ||
            !wave[8..16].SequenceEqual("WAVEfmt "u8) ||
            BinaryPrimitives.ReadInt32LittleEndian(wave[16..]) != 16 ||
            BinaryPrimitives.ReadInt16LittleEndian(wave[20..]) != 1 ||
            BinaryPrimitives.ReadInt16LittleEndian(wave[22..]) != 1 ||
            BinaryPrimitives.ReadInt32LittleEndian(wave[24..]) != 24_000 ||
            BinaryPrimitives.ReadInt32LittleEndian(wave[28..]) != 48_000 ||
            BinaryPrimitives.ReadInt16LittleEndian(wave[32..]) != 2 ||
            BinaryPrimitives.ReadInt16LittleEndian(wave[34..]) != 16 ||
            !wave[36..40].SequenceEqual("data"u8) ||
            BinaryPrimitives.ReadInt32LittleEndian(wave[40..]) != length - 44)
            throw new InvalidDataException("Use mono PCM16 WAV at 24 kHz with a 44-byte header and no metadata.");
    }

    public Task SaveAsync(ReadingSpeechRequest request, byte[] wave, CancellationToken token) =>
        WriteWaveAsync(PathFor(request), wave, token, overwrite: true);

    internal static async Task WriteWaveAsync(string path, byte[] wave, CancellationToken token, bool overwrite)
    {
        token.ThrowIfCancellationRequested();
        Validate(wave, wave.Length);
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = Path.Combine(folder.FullName, Path.GetRandomFileName());
        try
        {
            await File.WriteAllBytesAsync(temporary, wave, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite);
        }
        finally { File.Delete(temporary); }
    }
}
