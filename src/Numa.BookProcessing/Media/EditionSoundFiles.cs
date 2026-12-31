using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static class EditionSoundFiles
{
    internal static string[] Names(string? folder) => folder is null ? [] :
        Directory.GetFiles(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    public static async Task<string> AttachAsync(string source, string edition, string recordingDirectory, CancellationToken token = default)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var book = StoryPackage.Load(source).Book;
        if (!Version.TryParse(edition,out var version) || version.ToString() != edition || version <= Version.Parse(book.Edition))
            throw new InvalidDataException("Choose a numeric edition later than the source.");
        var parent = Path.GetDirectoryName(source) ?? throw new InvalidDataException("Choose an edition directory.");
        var destination = Path.Combine(parent,edition);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("That edition already exists. Choose a new edition.");
        var supplied = Directory.GetFiles(recordingDirectory);
        if (supplied.Length is 0 or > StoryRecording.MaximumFiles)
            throw new InvalidDataException("Supply a directory with up to 64 sound files.");
        var replacements = new Dictionary<StoryRecording,(string Name,string Path)>();
        foreach (var path in supplied)
        {
            var name = Path.GetFileName(path).ToLowerInvariant();
            if (StoryRecording.Parse(name) is not { } recording || !replacements.TryAdd(recording,(name,path)))
                throw new InvalidDataException("Name one recording for each cue or chapter cue, such as chapter-39-footsteps.mp3.");
        }
        var sourceAssets = StoryPackage.ContentDirectory(source,"assets");
        var files = (book.SoundFiles ?? []).Where(name => !replacements.ContainsKey(StoryRecording.Parse(name)!.Value))
            .Select(name => (Name:name, Path:Path.Combine(sourceAssets,name))).Concat(replacements.Values).ToArray();
        if (files.Length > StoryRecording.MaximumFiles || files.Sum(file => new FileInfo(file.Path).Length) > StoryRecording.MaximumTotalBytes)
            throw new InvalidDataException("Use up to 64 recordings and 64 MiB total per edition.");
        var revision = Guid.NewGuid();
        var stage = Path.Combine(parent,revision.ToString("N"));
        try
        {
            CopyPackage(source,stage,token);
            await WriteAsync(stage,files,token,edition);
            _ = new BookCatalog(stage).Edition(book.Id,edition);
            await EditionDirectory.CommitAsync(stage, destination, token);
            return destination;
        }
        finally { DeleteStagingDirectory(stage,parent,revision); }
    }

    internal static Task WriteAsync(string editionDirectory, string? incoming, CancellationToken token, string? edition = null) =>
        WriteAsync(editionDirectory,Names(incoming).Select(name => (name,Path.Combine(incoming!,name))).ToArray(),token,edition);

    private static async Task WriteAsync(string editionDirectory, IReadOnlyList<(string Name,string Path)> files,
        CancellationToken token, string? edition)
    {
        var bookPath = Path.Combine(editionDirectory,"book.json");
        var book = JsonNode.Parse(await File.ReadAllTextAsync(bookPath,token))!.AsObject();
        var assets = Directory.CreateDirectory(StoryPackage.ContentDirectory(editionDirectory,"assets")).FullName;
        if (book["soundFiles"] is JsonArray prior)
            foreach (var item in prior)
            {
                var name = item?.GetValue<string>();
                if (StoryRecording.Parse(name) is not null) File.Delete(Path.Combine(assets,name!));
            }
        if (files.Count == 0) book.Remove("soundFiles");
        else
        {
            book["formatVersion"] = Math.Max(book["formatVersion"]?.GetValue<int>() ?? 1,StoryRecording.FormatVersion);
            book["soundFiles"] = JsonSerializer.SerializeToNode(files.Select(file => file.Name).Order(StringComparer.Ordinal));
            foreach (var (name,path) in files)
            {
                token.ThrowIfCancellationRequested();
                File.Copy(path,Path.Combine(assets,name));
            }
        }
        if (edition is not null) book["edition"] = edition;
        await File.WriteAllTextAsync(bookPath,book.ToJsonString(StudioWorkspace.Json),token);
    }

    internal static void CopyPackage(string source, string destination, CancellationToken token)
    {
        foreach (var file in Directory.EnumerateFiles(source,"*",new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint
        }))
        {
            token.ThrowIfCancellationRequested();
            var target = Path.Combine(destination,Path.GetRelativePath(source,file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target);
        }
    }

    internal static void DeleteStagingDirectory(string path, string parent, Guid id)
    {
        var target = new DirectoryInfo(path);
        if (target.Exists && target.Parent?.FullName == Path.GetFullPath(parent) && target.Name == id.ToString("N") &&
            !target.Attributes.HasFlag(FileAttributes.ReparsePoint))
            target.Delete(recursive:true);
    }

}
