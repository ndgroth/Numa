using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Numa.Core;

namespace Numa.Web.Services;

internal static class FoleyAudioCodec
{
    private const int MaximumSamples = 22_050 * 12;

    internal static async Task<float[]> DecodeAsync(byte[] audio, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var wave = audio.AsSpan().StartsWith("RIFF"u8);
        using var input = new MemoryStream(audio, writable: false);
        if (audio.Length > ContextSoundEffects.MaximumBytes || !StoryRecording.IsAudio(input, wave ? "clip.wav" : "clip.mp3"))
            throw new InvalidDataException("Expected MP3 or WAV audio up to 2 MiB.");

        // A non-seekable MP3 may decode with encoder delay and final frame
        // padding. Allow two extra frames on the pipe, never in the model.
        var limit = (MaximumSamples + (wave ? 0 : 2 * 1152)) * sizeof(float);
        var raw = await RunAsync(audio, limit,
            ["-f", wave ? "wav" : "mp3", "-i", "pipe:0", "-map", "0:a:0", "-ac", "1", "-ar", "22050", "-f", "f32le"], token);
        if (raw.Length % sizeof(float) != 0) throw new InvalidDataException("Incomplete decoded audio sample.");
        var samples = MemoryMarshal.Cast<byte, float>(raw.AsSpan(0, Math.Min(raw.Length, MaximumSamples * sizeof(float)))).ToArray();
        Validate(samples);
        return samples;
    }

    internal static async Task<byte[]> EncodeAsync(float[] samples, string treatment,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Validate(samples);
        var audio = await RunAsync(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), ContextSoundEffects.MaximumBytes,
            ["-f", "f32le", "-ac", "1", "-ar", "22050", "-i", "pipe:0", "-af",
             treatment+",alimiter=limit=0.82:level=false:latency=true", "-c:a", "libmp3lame", "-b:a", "128k", "-f", "mp3"], token);
        using var output = new MemoryStream(audio, writable: false);
        if (!StoryRecording.IsAudio(output, "clip.mp3")) throw new InvalidDataException("FFmpeg returned an invalid MP3.");
        return audio;
    }

    private static void Validate(float[] samples)
    {
        if (samples.Length is 0 or > MaximumSamples || Array.Exists(samples, sample => !float.IsFinite(sample)))
            throw new InvalidDataException("Expected up to 12 seconds of finite mono audio at 22,050 Hz.");
    }

    private static string Executable()
    {
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var folder = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(folder)) continue;
            var file = Path.Combine(folder, name);
            if (File.Exists(file)) return file;
        }
        throw new InvalidOperationException("FFmpeg is missing from the server PATH.");
    }

    private static async Task<byte[]> RunAsync(byte[] input, int limit, string[] arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo(Executable())
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-nostdin", "-hide_banner", "-loglevel", "error", "-protocol_whitelist", "pipe", "-threads", "1" }
        };
        start.Environment.Remove("FFREPORT");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add("pipe:1");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var process = Process.Start(start) ?? throw new IOException("Could not start FFmpeg.");
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        }
        using var interrupt = deadline.Token.Register(Stop);
        try
        {
            // Drain both output pipes while feeding stdin, including when a
            // decoder exits early. Never buffer or forward diagnostic text.
            var output = new byte[limit + 1];
            using var stdout = process.StandardOutput.BaseStream;
            using var stderr = process.StandardError.BaseStream;
            async Task<int> ReadAsync()
            {
                var received = await stdout.ReadAtLeastAsync(output, output.Length, false, deadline.Token);
                if (received > limit) Stop();
                return received;
            }
            var read = ReadAsync();
            var errors = stderr.CopyToAsync(Stream.Null, deadline.Token);
            var write = FeedAsync(process.StandardInput.BaseStream, input, deadline.Token);
            await Task.WhenAll(read, write, errors, process.WaitForExitAsync(deadline.Token)).WaitAsync(deadline.Token);
            var length = await read;
            if (length > limit) throw new InvalidDataException("Audio exceeded the conversion limit.");
            if (length == 0 || process.ExitCode != 0) throw new InvalidDataException("FFmpeg could not convert the audio.");
            return output[..length];
        }
        catch (Exception) when (deadline.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("FFmpeg timed out while converting audio.");
        }
        finally { Stop(); }
    }

    private static async Task FeedAsync(Stream input, byte[] bytes, CancellationToken token)
    {
        await using (input) await input.WriteAsync(bytes, token);
    }
}
