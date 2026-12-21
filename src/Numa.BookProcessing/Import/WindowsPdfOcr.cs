using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Numa.BookStudio;

internal static class WindowsPdfOcr
{
    internal sealed record OcrLine(string Text, double Left, double Top, double Right, double Bottom);
    internal sealed record OcrPage(int Page, string Language, int Width, int Height, OcrLine[] Lines);

    internal static async Task ReadAsync(string path, IReadOnlyList<int> pages, Action<OcrPage> accept, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new InvalidDataException("Local scan recognition needs Windows OCR. Import a searchable PDF or turn off scan recognition.");
        var executable = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var helper = Path.Combine(AppContext.BaseDirectory, "Tools", "Read-ScannedPages.ps1");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", helper }) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception ex) { throw new InvalidDataException("Windows PowerShell could not start local scan recognition.", ex); }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(Math.Clamp(pages.Count, 3, 240)));
            var ct = timeout.Token;
            using var cancel = ct.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } });
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { path = Path.GetFullPath(path), pages }).AsMemory(), ct).ConfigureAwait(false);
            process.StandardInput.Close();
            var index = 0;
            while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is string line)
            {
                var result = JsonSerializer.Deserialize<OcrPage>(line, JsonSerializerOptions.Web);
                if (result is null || index >= pages.Count || result.Page != pages[index++] || result.Lines is null ||
                    result.Width <= 0 || result.Height <= 0)
                    throw new InvalidDataException("Windows OCR returned an incomplete page.");
                accept(result);
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            var reason = (await error.ConfigureAwait(false)).Trim();
            if (process.ExitCode != 0 || index != pages.Count)
                throw new InvalidDataException($"Windows OCR could not finish. {reason[..Math.Min(reason.Length, 400)]}".TrimEnd());
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidDataException("Windows OCR timed out on this document. Try importing a shorter section or a searchable PDF.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}
