using System.Data.Common;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Numa.Core;

namespace Numa.Web.Services;

public sealed class ElevenLabsCasting : IDisposable
{
    private sealed record CastFile(int Version, string BookId, Assignment[] Assignments);
    private sealed record Assignment(string VoiceId, string[] CharacterIds);
    private readonly Dictionary<string, Dictionary<string, string?>> assignments = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<BookEdition, Dictionary<string, string?>> keys = new();
    private readonly HashSet<string> allowed = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim capacity = new(2);
    private readonly IHttpClientFactory clients;
    private readonly IConfiguration config;
    private readonly ISoundBudget budget;

    public ElevenLabsCasting(string directory, IHttpClientFactory clients, IConfiguration config, ISoundBudget budget)
    {
        this.clients = clients;
        this.config = config;
        this.budget = budget;
        if (!Directory.Exists(directory)) return;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            AllowDuplicateProperties = false, MaxDepth = 8, RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (var path in Directory.EnumerateFiles(directory, "*.json", options))
        {
            try
            {
                using var input = File.OpenRead(path);
                if (input.Length is < 2 or > 256 * 1024 ||
                    JsonSerializer.Deserialize<CastFile>(input, json) is not { Version: 1, Assignments.Length: > 0 } file ||
                    !Identifier(file.BookId) || file.Assignments.Any(a => a is null ||
                        a.VoiceId is not { Length: > 0 and <= 64 } ||
                        !a.VoiceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
                        a.CharacterIds is not { Length: > 0 } || a.CharacterIds.Any(id => !Identifier(id)))) continue;
                if (!assignments.TryGetValue(file.BookId, out var roles))
                    assignments.Add(file.BookId, roles = new(StringComparer.Ordinal));
                foreach (var assignment in file.Assignments)
                    foreach (var id in assignment.CharacterIds) Assign(roles, id, assignment.VoiceId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Optional casting must not prevent local narration or log a private file.
            }
        }
        foreach (var voice in assignments.Values.SelectMany(roles => roles.Values))
            if (voice is not null) allowed.Add(voice);
    }

    private static bool Identifier(string? id) => id is { Length: > 0 and <= 256 } && char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    // Conflicting assignments stay ambiguous regardless of file order.
    private static void Assign(Dictionary<string, string?> map, string key, string? voice) =>
        map[key] = map.TryGetValue(key, out var previous) && previous != voice ? null : voice;

    public IEnumerable<string> BookIds => assignments.Keys;
    public bool Enabled => allowed.Count > 0 && !string.IsNullOrWhiteSpace(ApiKey);
    private string? ApiKey => bool.TryParse(config["Numa:Ai:Tasks:SoundEffects:Enabled"], out var enabled) && enabled
        ? ContextSoundEffects.ApiKey(config) : null;

    public string? VoiceFor(PublishedBook book, string id)
    {
        return Resolve(book,ReadingCast.For(book.Book).KeyFor(id));
    }

    public string? Resolve(PublishedBook book, string key) =>
        keys.GetValue(book.Book, Index).GetValueOrDefault(key);

    private Dictionary<string, string?> Index(BookEdition book)
    {
        var index = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (!assignments.TryGetValue(book.Id, out var roles)) return index;
        var cast = ReadingCast.For(book);
        foreach (var id in book.Characters.Select(c=>c.Id).Concat(book.Scenes.SelectMany(s=>s.Speakers.Select(c=>c.Id))).Distinct())
            if (roles.TryGetValue(id, out var voice)) Assign(index, cast.KeyFor(id), voice);
        return index;
    }

    public async Task<byte[]?> SpeakAsync(ReadingSpeechRequest speech, string voiceId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!speech.IsValid || speech.IsNarrator) return null;
        const string model = "eleven_multilingual_v2";
        using var content = JsonContent.Create(new { text = speech.Text, model_id = model });
        try { return await SendAsync("text-to-speech", voiceId, model, content, speech.Text.Length, token); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or
            DbException or TimeoutException or FormatException) { return null; }
    }

    // The editorial caller selects a synthetic take from the server library.
    public async Task<byte[]> ChangeAsync(byte[] mp3, int seconds, string voiceId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var input = new MemoryStream(mp3, writable: false);
        if (seconds is < 1 or > 30 || mp3.Length > ContextSoundEffects.MaximumBytes || !StoryRecording.IsAudio(input, "take.mp3"))
            throw new InvalidDataException("Choose a generated MP3 of 1 to 30 seconds and up to 2 MiB.");
        // For ID3v2 the shared validator reads four bytes of the first frame after the tag.
        var start = mp3.AsSpan().StartsWith("ID3"u8) ? (int)input.Position - 4 : 0;
        var end = mp3.Length;
        if (end - start >= 128 && mp3.AsSpan(end - 128, 3).SequenceEqual("TAG"u8)) end -= 128;
        const string model = "eleven_multilingual_sts_v2";
        using var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent(mp3, start, end - start);
        audio.Headers.ContentType = new("audio/mpeg");
        form.Add(audio, "audio", "take.mp3");
        form.Add(new StringContent(model), "model_id");
        return await SendAsync("voice-changer", voiceId, model, form, SoundBudget.Estimate(seconds), token);
    }

    private async Task<byte[]> SendAsync(string operation, string voiceId, string model, HttpContent content,
        int credits, CancellationToken token)
    {
        var key = ApiKey;
        if (string.IsNullOrWhiteSpace(key) || !allowed.Contains(voiceId))
            throw new InvalidOperationException("Select a configured ElevenLabs voice and enable server sound effects.");
        if (!await capacity.WaitAsync(0, token)) throw new InvalidOperationException("The voice service is busy.");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            using var client = clients.CreateClient(nameof(ContextSoundEffects));
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://api.elevenlabs.io/v1/{operation}/{voiceId}?output_format=mp3_44100_128") { Content = content };
            request.Headers.Add("xi-api-key", key);
            if (!await budget.TrySpendAsync(credits, timeout.Token))
                throw new InvalidOperationException("The voice request would exceed Numa’s monthly ElevenLabs budget.");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"ElevenLabs declined the voice request (HTTP {(int)response.StatusCode}).");
            return (await ContextSoundEffects.ReadClipAsync(response.Content, model, timeout.Token))?.Audio
                ?? throw new InvalidOperationException("ElevenLabs returned unusable voice audio.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The ElevenLabs voice request timed out.");
        }
        finally { capacity.Release(); }
    }

    public void Dispose() => capacity.Dispose();
}
