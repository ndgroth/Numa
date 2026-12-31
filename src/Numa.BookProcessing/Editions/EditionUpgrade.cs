using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Upgrade the reader package, never the source manuscript or an editorial draft.
// Only named reader files cross the boundary. All other project files stay put.
public static class EditionUpgrade
{
    private const int TargetFormat = 12;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public sealed record Result(string Directory, int Scenes, int Cues, int Lines, int Themes, int Paths, int Commands);

    public static async Task<Result> CreateAsync(string directory, string outputRoot, string edition,
        CancellationToken token = default, bool reanalyse = false, bool soundOnly = false, string? proposalsFile = null,
        bool enrich = false)
    {
        if (enrich && soundOnly) throw new InvalidDataException("A sound review cannot change reasoning rules.");
        reanalyse |= enrich;
        token.ThrowIfCancellationRequested();
        var input = new DirectoryInfo(directory).FullName;
        var root = new DirectoryInfo(outputRoot).FullName;
        if (!Version.TryParse(edition,out var version) || version.ToString()!=edition)
            throw new InvalidDataException("Choose a new numeric edition such as 2.0.0.");
        CheckDirectory(input);
        CheckDirectory(root);

        var book = await ReadAsync(Path.Combine(input,"book.json"),token);
        var world = await ReadAsync(Path.Combine(input,"world.json"),token);
        var modules = new List<(string Name,byte[] Bytes)>();
        var moduleRoot = StoryPackage.ContentDirectory(input,"world");
        if (Directory.Exists(moduleRoot))
        {
            CheckDirectory(moduleRoot);
            foreach (var file in Directory.EnumerateFiles(moduleRoot,"*.json").Order(StringComparer.Ordinal))
            {
                if (modules.Count>=64 || new FileInfo(file).Length>4*1024*1024)
                    throw new InvalidDataException("World modules exceed the package limit.");
                modules.Add((Path.GetFileName(file),await ReadAsync(file,token)));
            }
        }
        var original = StoryPackage.Load(book,world,modules);
        var before = original.Book;
        var verifiedAudio = AudioEvidence.Verify(input,before);
        if (proposalsFile != null && !reanalyse)
            throw new InvalidDataException("A proposal file belongs to a reanalysis.");
        var proposals = proposalsFile == null ? null : await ReadAsync(proposalsFile, token);
        var format = Math.Max(enrich ? 23 : reanalyse ? 16 : soundOnly ? StorySound.DescribedFormat : TargetFormat,before.FormatVersion);
        if (!Version.TryParse(before.Edition,out var previous) || version<=previous)
            throw new InvalidDataException("An upgrade requires an edition later than the source.");
        if (before.Volumes != null)
            throw new InvalidDataException("Linked volumes require matching edition references in both packages.");
        var parent = Path.Combine(root,before.Id);
        CheckDirectory(parent);
        var relative = Path.GetRelativePath(input,parent);
        if (!Path.IsPathRooted(relative) && relative!=".." && !relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))
            throw new InvalidDataException("Put upgraded editions outside the source package.");
        var destination = Path.Combine(parent,edition);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("That candidate already exists. Choose a new edition.");
        var stage = Directory.CreateDirectory(Path.Combine(parent,$".stage-{Guid.NewGuid():N}"));
        try
        {
            var analysis = new UpgradeAnalysis(before);
            var rules = reanalyse ? new EditionReanalysis(before,original.Guide) : null;
            rules?.PrepareInteractions(token);
            if (proposals != null) rules!.LoadProposals(original, proposals);
            if (rules != null) format = Math.Max(format,rules.ProposedFormat);
            async Task WriteDocument(string name, byte[] bytes)
            {
                token.ThrowIfCancellationRequested();
                var path = Path.Combine(stage.FullName,name);
                var document = JsonNode.Parse(System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'))!.AsObject();
                var changes = analysis.Evidence.Count;
                var enriched = rules?.AddAliases(document) ?? false;
                if (name=="book.json")
                {
                    document["formatVersion"] = format;
                    document["edition"] = edition;
                    if (!soundOnly || before.FormatVersion<2) analysis.SetDefaults(document);
                    rules?.AddProposedEvents(document);
                }
                if (document["scenes"] is JsonArray scenes)
                    foreach (var scene in scenes)
                    {
                        token.ThrowIfCancellationRequested();
                        if (soundOnly) analysis.EnrichSound(name,scene!.AsObject(),describeUnmatched:true);
                        else analysis.Enrich(name,scene!.AsObject());
                        if (rules != null)
                        {
                            enriched |= rules.Enrich(name,scene.AsObject());
                            enriched |= rules.EnrichInteractions(name,scene.AsObject());
                            enriched |= rules.AddProposedChoices(name,scene.AsObject());
                        }
                    }
                if (enriched || changes!=analysis.Evidence.Count || name=="book.json") bytes = JsonSerializer.SerializeToUtf8Bytes(document,Json);
                await File.WriteAllBytesAsync(path,bytes,token);
            }
            await WriteDocument("book.json",book);
            await WriteDocument("world.json",world);
            if (modules.Count>0) stage.CreateSubdirectory("world");
            foreach (var (name,bytes) in modules) await WriteDocument("world/"+name,bytes);
            var metadata = Path.Combine(input,"catalog.json");
            var listing = new CatalogMetadata();
            if (File.Exists(metadata))
            {
                var bytes = await ReadAsync(metadata,token);
                listing = CatalogMetadata.Parse(bytes);
                await File.WriteAllBytesAsync(Path.Combine(stage.FullName,"catalog.json"),bytes,token);
            }
            var assets = await CopyAssetsAsync(input,stage,listing.AssetNames(before),token);
            await TeaserSequence.CopyAsync(input, stage.FullName, before.Id, token);

            var after = StoryPackage.Load(stage.FullName);
            var publication = new BookCatalog(stage.FullName).Edition(before.Id,edition);
            var trials = await VerifyAsync(original,after,format,token,rules);
            rules?.CompareInteractions(original, after, token);
            if (format>=22 && rules!=null) rules.CheckQuestions(after,token);
            if (format>=23 && rules!=null) await rules.CheckHistoriesAsync(publication,token);
            var passed = trials.Paths.Where(p=>p.Status=="passed").ToArray();
            var counts = analysis.Evidence.CountBy(e=>e.Kind).ToDictionary();
            var result = new Result(destination,before.Scenes.Count,counts.GetValueOrDefault("sound"),
                counts.GetValueOrDefault("speaker"),counts.GetValueOrDefault("theme"),passed.Length,passed.Sum(p=>p.Steps.Count));
            var audit = new
            {
                version = 1, method = soundOnly ? "offline sound review" : "offline", bookId = before.Id,
                source = new { before.Edition, before.FormatVersion, bookSha256 = Convert.ToHexString(original.BookDigest.Span),
                    worldDigest = Convert.ToHexString(original.WorldDigest.Span) },
                candidate = new { edition, formatVersion = format, publication.Digest, publication.Metadata.Sample },
                assets, analysis.Evidence, counts, result.Scenes, result.Paths, result.Commands,
                skipped = trials.Paths.Where(p=>p.Status=="skipped").Select(p=>new { p.Id,p.Note })
            };
            var editorial = stage.CreateSubdirectory("authoring");
            if (verifiedAudio || soundOnly)
            {
                await AudioEvidence.WriteAsync(stage.FullName, after.Book, token);
                AudioEvidence.Verify(stage.FullName, after.Book);
            }
            if (proposals != null)
                await File.WriteAllBytesAsync(Path.Combine(editorial.FullName,"interaction-proposals.json"),proposals,token);
            if (soundOnly)
            {
                var review = after.Book.Scenes.GroupBy(scene=>scene.Chapter).OrderBy(group=>group.Key)
                    .Select(group=>new { chapter=group.Key, scenes=group.Select(scene=>new
                    {
                        scene.Id, scene.Title, scene.Ambience, scene.Ending,
                        cues=(scene.PassageSounds ?? []).Select(c=>new { c.Cue, c.Start, c.Length,
                            evidence=scene.Passage.Substring(c.Start,c.Length),c.Design })
                    }) });
                await File.WriteAllBytesAsync(Path.Combine(editorial.FullName,"sound-review.json"),
                    JsonSerializer.SerializeToUtf8Bytes(new { edition, chapters=review },new JsonSerializerOptions(Json) { WriteIndented=true }),token);
            }
            if (rules!=null)
                await File.WriteAllBytesAsync(Path.Combine(editorial.FullName,"reanalysis.json"),
                    JsonSerializer.SerializeToUtf8Bytes(rules.Report(original,after,passed.Length),Json),token);
            await EditionRuleReview.WriteAsync(after,Path.Combine(editorial.FullName,"upgrade-rules.json"),token);
            await SemanticIndex.WriteAsync(after,Path.Combine(editorial.FullName,"semantics.json"),token);
            await File.WriteAllBytesAsync(Path.Combine(editorial.FullName,"upgrade.json"),JsonSerializer.SerializeToUtf8Bytes(audit,Json),token);
            await File.WriteAllBytesAsync(Path.Combine(editorial.FullName,"upgrade-playtest.json"),JsonSerializer.SerializeToUtf8Bytes(trials,Json),token);
            await EditionDirectory.CommitAsync(stage.FullName, destination, token);
            return result;
        }
        catch
        {
            stage.Refresh();
            if (stage.Exists && stage.Parent?.FullName==parent && stage.Name.StartsWith(".stage-",StringComparison.Ordinal) &&
                !stage.Attributes.HasFlag(FileAttributes.ReparsePoint)) stage.Delete(recursive:true);
            throw;
        }
    }

    private static async Task<VirtualReaderReport> VerifyAsync(StoryPackage original,StoryPackage upgraded,int format,
        CancellationToken token, EditionReanalysis? analysis)
    {
        var before = original.Book;
        var after = upgraded.Book;
        if (before.Id!=after.Id || before.Edition==after.Edition || after.FormatVersion!=format ||
            before.Scenes.Count!=after.Scenes.Count || !before.PublicImages().SequenceEqual(after.PublicImages()) ||
            !(before.SoundFiles ?? []).SequenceEqual(after.SoundFiles ?? []))
            throw new InvalidDataException("The upgrade changed the package identity, scene count or assets.");
        foreach (var scene in before.Scenes)
        {
            var current = after.FindScene(scene.Id);
            if (current==null || current.Passage!=scene.Passage || current.ViewpointId!=scene.ViewpointId ||
                !current.LiteraryCues.SequenceEqual(scene.LiteraryCues) ||
                !current.LiteraryLinks.SequenceEqual(scene.LiteraryLinks) ||
                !current.Perspectives.SequenceEqual(scene.Perspectives) ||
                (analysis == null && scene.Actions.Count != current.Actions.Count) ||
                current.Actions.Count < scene.Actions.Count ||
                scene.Actions.Zip(current.Actions).Any(pair =>
                    pair.First.PerspectiveRequires != pair.Second.PerspectiveRequires ||
                    (pair.First.Id,pair.First.To,pair.First.Passage) != (pair.Second.Id,pair.Second.To,pair.Second.Passage) &&
                    analysis?.PreservedByInspection(scene.Id,pair.First,pair.Second,after) != true))
                throw new InvalidDataException($"The upgrade changed an authored route in {scene.Id}.");
        }
        var baseline = await VirtualReaders.RunAsync(original,token);
        var candidate = await VirtualReaders.RunAsync(upgraded,token);
        if (baseline.Pairs.Concat(candidate.Pairs).Any(p=>p.Failure!=null) ||
            baseline.Paths.Concat(candidate.Paths).Any(p=>p.Failure!=null))
            throw new InvalidDataException("A reading failed during the upgrade. " +
                baseline.Paths.Concat(candidate.Paths).FirstOrDefault(p => p.Failure != null)?.Failure);
        if(analysis != null)
        {
            // New local world data can change which starting scenario the
            // automatic planner chooses. Re-run every original input from its
            // original start, then independently verify the new receipts.
            var inputs=baseline with
            {
                Edition=candidate.Edition,Digest=candidate.Digest,
                // New optional choices can change the number of unchosen
                // alternatives. Compare these separately from route identity.
                Paths=baseline.Paths.Select(p=>p with { Evaluation=null, Alternatives=null,
                    Steps=p.Steps.Select(step=>step with {Receipt=null}).ToArray() }).ToArray()
            };
            foreach(var report in new[]{inputs,candidate})
            foreach(var path in report.Paths.Where(p=>p.Status=="passed"))
            {
                var replay=await VirtualReaders.ReplayAsync(upgraded,report,path.Id,token);
                if (ReferenceEquals(report, inputs))
                    analysis.CompareAlternatives(baseline.Paths.Single(p => p.Id == path.Id),replay);
                if(replay.Failure!=null || replay.Steps.Count!=path.Steps.Count ||
                    replay.Steps.Zip(path.Steps).Any(pair=>pair.First.SceneId!=pair.Second.SceneId))
                    throw new InvalidDataException($"Reanalysis changed a playable route ({path.Id}, " +
                        $"{replay.Steps.Count}/{path.Steps.Count}, {replay.Steps.LastOrDefault()?.SceneId}, " +
                        $"{replay.Failure?.Code} {replay.Failure?.Message}).");
            }
        }
        else
        {
            // Nested checkpoint arrays must compare by value.
            if (candidate.Paths.Count!=baseline.Paths.Count ||
                !JsonSerializer.SerializeToUtf8Bytes(candidate.Pairs,Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(baseline.Pairs,Json)))
                throw new InvalidDataException("A paired reading changed during the upgrade.");
            foreach (var prior in baseline.Paths)
            {
                var current=candidate.Paths.SingleOrDefault(p=>p.Id==prior.Id);
                if (current==null || prior.Scenario!=current.Scenario || prior.StartScene!=current.StartScene ||
                    prior.Status!=current.Status || !prior.Steps.SequenceEqual(current.Steps))
                    throw new InvalidDataException($"A reading failed or changed during upgrade ({prior.Id}).");
            }
        }
        return candidate;
    }

    private static void CheckDirectory(string path)
    {
        for (var dir=new DirectoryInfo(path); dir!=null; dir=dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Use ordinary directories for the source and candidates.");
    }

    private static Task<byte[]> ReadAsync(string path,CancellationToken token)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Linked package files cannot be upgraded.");
        return File.ReadAllBytesAsync(path,token);
    }

    private static async Task<Dictionary<string,string>> CopyAssetsAsync(string input,DirectoryInfo stage,
        IEnumerable<string> files,CancellationToken token)
    {
        var folder = StoryPackage.ContentDirectory(input,"assets");
        CheckDirectory(folder);
        var output = stage.CreateSubdirectory("assets");
        var hashes = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (Path.GetFileName(file)!=file || Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp") &&
                StoryRecording.Parse(file) is null && !BookPresentation.IsSlideVideo(file) && file is not (BookPresentation.Movie or BookPresentation.Audio))
                throw new InvalidDataException("Invalid package asset name.");
            var path = Path.Combine(folder,file);
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Linked assets cannot be upgraded.");
            await using var source = File.OpenRead(path);
            await using var target = new FileStream(Path.Combine(output.FullName,file),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
            await source.CopyToAsync(target,token);
            source.Position = target.Position = 0;
            var hash = await SHA256.HashDataAsync(source,token);
            var copy = await SHA256.HashDataAsync(target,token);
            if (!hash.SequenceEqual(copy))
                throw new IOException($"Asset copy failed verification for {file}.");
            hashes.Add(file,Convert.ToHexString(hash));
        }
        return hashes;
    }
}
