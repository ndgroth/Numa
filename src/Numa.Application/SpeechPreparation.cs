using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Core;

namespace Numa.Web.Services;

// Offline production uses only a validated edition and the local voice engine.
// A browser never submits a job, a directory, a cache key or an audio file.
public static class SpeechPreparation
{
    private const string Usage = """
        --prepare-speech <edition-folder> [--chapter N] [--scene ID | --samples [--role ID] [--sample-text TEXT] | --names]
            [--limit N] [--list | --audit | --listen-back [--retry N] | --refresh KEY | --replace KEY FILE.wav]
        """;

    public static async Task<int> RunAsync(string root, string voices, string[] args, CancellationToken token)
    {
        try
        {
            if (args is ["--help"]) { Console.WriteLine(Usage); return 0; }
            var options = Options.Parse(args);
            var folder = Path.GetFullPath(args[0], root);
            var package = StoryPackage.Load(folder);
            return await PrepareAsync(root, voices, package, options, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Console.Error.WriteLine("Stopped. Run the same command to continue from completed takes.");
            return 130;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or
            UnauthorizedAccessException or BookValidationException or System.ComponentModel.Win32Exception or JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private sealed record Options(int? Chapter, string? Scene, bool Samples, bool Names, string? Role, string? SampleText,
        int Limit, bool List, bool Audit, bool Listen, int Attempts, string? Key, string? Replace)
    {
        internal static Options Parse(string[] args)
        {
            if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Usage);
            int? chapter = null;
            int limit = int.MaxValue, attempts = 0;
            string? scene = null, role = null, key = null, replace = null, text = null;
            bool list = false, samples = false, names = false, audit = false, listen = false;
            for (var i = 1; i < args.Length; i++)
            {
                string Value() => ++i < args.Length && !string.IsNullOrWhiteSpace(args[i]) &&
                    !args[i].StartsWith("--", StringComparison.Ordinal) ? args[i] : throw new ArgumentException(Usage);
                int Number() => int.TryParse(Value(), out var number) && number > 0 ? number : throw new ArgumentException(Usage);
                switch (args[i])
                {
                    case "--scene": scene = Value(); break;
                    case "--chapter": chapter = Number(); break;
                    case "--limit": limit = Number(); break;
                    case "--samples": samples = true; break;
                    case "--names": names = true; break;
                    case "--role": role = Value(); break;
                    case "--sample-text": text = Value(); break;
                    case "--list": list = true; break;
                    case "--audit": list = audit = true; break;
                    case "--listen-back": list = audit = listen = true; break;
                    case "--retry": attempts = Number(); break;
                    case "--refresh" when key is null: key = Value(); break;
                    case "--replace" when key is null: key = Value(); replace = Value(); break;
                    default: throw new ArgumentException(Usage);
                }
            }
            if (names && (samples || text != null || role != null || scene != null || audit || chapter != null) ||
                text?.Length > 120 || samples && (scene != null || audit) || !samples && (role != null || text != null) ||
                attempts > 3 || attempts > 0 && !listen ||
                key != null && (key.Length != 64 || !key.All(char.IsAsciiHexDigit) || list))
                throw new ArgumentException(Usage);
            return new(chapter, scene, samples || names, names, role, text,
                limit, list, audit, listen, attempts, key?.ToLowerInvariant(), replace);
        }
    }

    private static IEnumerable<(string Scene, int Chapter, int Block, PassageBlock Line)> Blocks(
        StoryPackage package, Options options)
    {
        var book = package.Book;
        if (options.Samples)
        {
            var cast = ReadingCast.For(book);
            if (options.Names)
            {
                // Use the same narrator for every name and glossary item so
                // adjacent readings can be compared without changing actors.
                var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var actor in book.Characters.Where(c => c.Id != "source-narrator").OrderBy(c => c.Name,StringComparer.Ordinal))
                {
                    var words = cast.ForText(actor.Name);
                    if (words != null) covered.UnionWith(words.Keys);
                    var name = actor.Name.TrimEnd('.');
                    yield return (actor.Id,1,1,new PassageBlock(name+".",0,actor.Name)
                        { Narrator=cast.Narrator, Pronunciation=words });
                }
                if (book.Pronunciations != null)
                    foreach (var word in book.Pronunciations.Keys.Where(covered.Add))
                        yield return ("term-"+word,1,1,new PassageBlock(word+".",0,word)
                            { Narrator=cast.Narrator, Pronunciation=cast.ForText(word) });
                yield break;
            }
            int chapter = options.Chapter ?? 1;
            var phrase = options.SampleText ?? "The room is quiet. Are we ready to begin?";
            var pronunciation = cast.ForText(phrase);
            if (options.Role is null or "source-narrator")
                yield return ("source-narrator", chapter, 1, new PassageBlock(phrase, 0)
                    { Narrator = cast.Narrator, Pronunciation = pronunciation });
            foreach (var actor in book.Characters.Where(c => c.Id != "source-narrator" &&
                         (options.Role == null || c.Id == options.Role)))
                yield return (actor.Id, chapter, 1, new PassageBlock(phrase, 0, actor.Name)
                {
                    Voice = cast.Dialogue(actor.Id, null, chapter), VoicedLength = phrase.Length, Pronunciation = pronunciation
                });
            yield break;
        }

        // Recreate the fixed text of each opening. Dynamic changes and page
        // fragments use live synthesis unless they match a prepared take exactly.
        var start = package.StartReading();
        foreach (var scene in book.Scenes)
        {
            if (options.Scene != null && scene.Id != options.Scene ||
                options.Chapter != null && scene.Chapter != options.Chapter) continue;
            var state = start with { SceneId = scene.Id };
            var moment = new Moment(scene.Title, scene.Id, scene.Location, scene.Chapter, state.Minute, state.Facts,
                scene.Passage, null, null, "edition", ViewpointId: scene.ViewpointId);
            var blocks = PassageLayout.Current(book, new SavedRun(state, "", [moment], []));
            for (int i = 0; i < blocks.Count; i++) yield return (scene.Id, scene.Chapter, i + 1, blocks[i]);
        }
    }

    private static async Task<int> PrepareAsync(string root, string voices, StoryPackage package, Options options, CancellationToken token)
    {
        var library = new PreparedSpeech(voices);
        var auditions = options.Samples ? new AuditionSheet(voices) : null;
        using var engine = new LocalReadingSpeech(voices, NullLogger<LocalReadingSpeech>.Instance);
        using var listening = options.Listen ? new SpeechListening(voices, engine, options.Attempts) : null;
        if (listening is { Available: false }) throw new IOException("Install the local recognizer with scripts/Install-SpeechRecognition.ps1.");
        if (listening != null)
            Console.WriteLine($"Checking available English recordings locally. Reusing completed transcripts. Maximum retakes per flagged clip {options.Attempts}.");
        var audit = options.Audit || !options.Samples && !options.List && options.Key == null &&
            options.Chapter == null && options.Scene == null && options.Limit == int.MaxValue
            ? new SpeechAudit(voices, package.Book, listening) : null;
        const long budget = 8L * 1024 * 1024 * 1024;
        var used = options.List || !Directory.Exists(library.DirectoryPath) ? 0 :
            new DirectoryInfo(library.DirectoryPath).EnumerateFiles("*.wav", new EnumerationOptions
                { RecurseSubdirectories = true, MaxRecursionDepth = 1, AttributesToSkip = FileAttributes.ReparsePoint })
                .Sum(file => file.Length);
        using var node = Process.Start(new ProcessStartInfo
        {
            FileName = "node", UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { Path.Combine(root, "scripts", "prepare-speech.mjs") },
            RedirectStandardInput = true, StandardInputEncoding = new UTF8Encoding(false),
            RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        }) ?? throw new IOException("Node.js is required to prepare speech.");
        int rendered = 0, reused = 0, missing = 0;
        try
        {
            foreach (var block in Blocks(package, options))
            {
                token.ThrowIfCancellationRequested();
                var input = JsonSerializer.Serialize(block.Line, JsonSerializerOptions.Web);
                await node.StandardInput.WriteLineAsync(input.AsMemory(), token);
                var output = await node.StandardOutput.ReadLineAsync(token) ??
                    throw new IOException("The browser speech planner did not return a result.");
                var requests = JsonSerializer.Deserialize<ReadingSpeechRequest[]>(output, JsonSerializerOptions.Web)
                    ?? throw new InvalidDataException("Invalid speech plan.");
                int index = 0;
                foreach (var request in requests)
                {
                    index++;
                    var path = library.PathFor(request);
                    var key = Path.GetFileNameWithoutExtension(path);
                    if (options.Key != null && options.Key != key) continue;
                    var speaker = request.IsNarrator && !options.Names ? "Narrator" : block.Line.Speaker ?? block.Scene;
                    var label = $"{block.Chapter}\t{block.Scene}\t{block.Block}.{index}\t{speaker}";
                    async Task<bool> InspectAsync() => await audit!.InspectAsync(path, request, block.Line.Pronunciation,
                        new(block.Chapter, block.Scene, block.Block, index, speaker), token);
                    if (options.Audit)
                    {
                        if (await InspectAsync()) reused++; else missing++;
                        if (reused + missing >= options.Limit) break;
                        continue;
                    }
                    var existing = await PreparedSpeech.ExistingLengthAsync(path, token);
                    if (options.List || options.Key is null && existing > 0)
                    {
                        if (existing > 0) reused++; else missing++;
                        if (audit != null) await InspectAsync();
                        if (auditions != null) await auditions.AddAsync(block.Scene, speaker, path, existing > 0, token);
                        if (options.List || options.Samples)
                            Console.WriteLine($"{(existing == 0 ? "missing" : "ready")}\t{label}\t{path}");
                        if (options.List && reused + missing >= options.Limit) break;
                        continue;
                    }

                    byte[] wave;
                    if (options.Replace != null)
                        wave = await PreparedSpeech.ReadWaveAsync(Path.GetFullPath(options.Replace, root), token);
                    else
                    {
                        var result = await engine.RenderAsync(request, token, offline:true);
                        if (result.Wave == null)
                        {
                            Console.Error.WriteLine($"Unable to render {label} ({result.Status}).");
                            if (audit != null) await InspectAsync();
                            if (auditions != null) await auditions.AddAsync(block.Scene, speaker, path, false, token);
                            if (result.Status is LocalSpeechStatus.Unavailable or LocalSpeechStatus.Busy) return 1;
                            missing++;
                            continue;
                        }
                        wave = result.Wave;
                    }
                    used += wave.Length - existing;
                    if (used > budget) throw new IOException("The local performance library has reached its 8 GiB limit.");
                    if (options.Replace != null) await SpeechListening.MarkImportAsync(voices, wave, token);
                    await library.SaveAsync(request, wave, token);
                    if (audit != null) await InspectAsync();
                    if (auditions != null) await auditions.AddAsync(block.Scene, speaker, path, true, token);
                    if (options.Names && auditions != null && options.Key == null && options.Limit == int.MaxValue && rendered % 10 == 0)
                        await auditions.WriteAsync(package.Book,1,null,false,null,token,names:true);
                    Console.WriteLine($"saved\t{label}\t{path}");
                    rendered++;
                    if (rendered >= options.Limit || options.Key != null) break;
                }
                if (rendered >= options.Limit || options.List && reused + missing >= options.Limit ||
                    options.Key != null && rendered + missing != 0) break;
            }
        }
        finally
        {
            node.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { await node.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                if (!node.HasExited) node.Kill();
                await node.WaitForExitAsync(CancellationToken.None);
            }
        }
        if (rendered + reused + missing == 0)
            throw new InvalidDataException("No matching spoken passage, actor or take was found.");
        if (auditions != null)
            await auditions.WriteAsync(package.Book, options.Chapter ?? 1, options.Role,
                options.Limit < int.MaxValue || options.Key != null, options.SampleText, token, options.Names);
        if (audit != null)
            await audit.WriteAsync(options.Chapter, options.Scene, options.Limit < int.MaxValue, token);
        if (listening != null)
        {
            Console.WriteLine($"Listening pass transcribed {listening.Recognized} new clips, reused {listening.Reused} transcripts and encountered {listening.Failed} recognition failures.");
            if (listening.Failed > 0) return 1;
        }
        Console.WriteLine($"Saved {rendered}, ready {reused}, missing {missing}.");
        return options.List || missing == 0 ? 0 : 1;
    }
}
