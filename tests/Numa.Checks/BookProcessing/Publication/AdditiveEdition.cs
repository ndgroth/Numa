using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

// A reviewed complete-book route can survive a paragraph-only expansion. Reject
// replacements and deletions instead of guessing where a decision has moved.
internal static class AdditiveEdition
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject Read(string path) => JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
    private static string Text(this JsonNode item, string key) => item[key]!.GetValue<string>();
    private static int Number(this JsonNode item, string key) => item[key]!.GetValue<int>();
    private static IEnumerable<JsonObject> Rows(this JsonObject item, string key) =>
        item[key]?.AsArray().Select(n => n!.AsObject()) ?? [];

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static void Save(string file, object content)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(content, Json) + "\n");
        File.Move(temp, file, true);
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidDataException(why);
    }

    private static Dictionary<int,JsonObject> Baselines(JsonObject book) => book.Rows("scenes")
        .Where(s => s["viewpointId"]?.ToString() == FullBookCompiler.BaselineId && s["ending"]?.GetValue<bool>() != true)
        .ToDictionary(s => s.Number("chapter"));

    private sealed class Revision
    {
        private readonly int[] oldStarts, newStarts, linked;
        private readonly ImportedChapter chapter;
        internal string Before { get; }
        internal string After { get; }
        internal int Added => newStarts.Length - oldStarts.Length;

        internal Revision(string before, ImportedChapter source)
        {
            chapter = source;
            Before = before;
            var old = before.Split("\n\n");
            var next = chapter.Paragraphs.Select(p => p.Text).ToArray();
            After = string.Join("\n\n", next);
            oldStarts = Starts(old);
            newStarts = Starts(next);
            linked = new int[old.Length];
            int pos = 0;
            for (int i = 0; i < old.Length; i++)
            {
                while (pos < next.Length && next[pos] != old[i]) pos++;
                Require(pos < next.Length, $"Chapter {source.Number}, paragraph {i+1} is not an additive change.");
                linked[i] = pos++;
            }
            // Repeated text beside a new duplicate gives two valid alignments.
            // Neither is a reliable evidence anchor.
            pos = next.Length - 1;
            for (int i = old.Length-1; i >= 0; i--)
            {
                while (pos >= 0 && next[pos] != old[i]) pos--;
                Require(pos-- == linked[i], $"Ambiguous insertion in chapter {source.Number}.");
            }
        }

        private static int[] Starts(string[] paragraphs)
        {
            int pos = 0;
            return paragraphs.Select(p => { var start = pos; pos += p.Length + 2; return start; }).ToArray();
        }

        private static int Paragraph(int[] starts, int offset)
        {
            var i = Array.BinarySearch(starts, offset);
            return i < 0 ? ~i - 1 : i;
        }

        internal int Move(int at)
        {
            Require(at >= 0 && at <= Before.Length, "Offset outside the old passage.");
            var i = Paragraph(oldStarts, at);
            return newStarts[linked[i]] + at - oldStarts[i];
        }

        internal void Rebase(JsonObject scene, JsonObject catalogue)
        {
            var id = scene.Text("id");
            foreach (var key in new[] {"passageSounds","speech"})
            foreach (var item in scene.Rows(key))
            {
                var old = item.Number("start");
                var length = item.Number("length");
                var moved = Move(old);
                Require(After.AsSpan(moved,length).SequenceEqual(Before.AsSpan(old,length)), $"Overlap in {key}, {id}.");
                item["start"] = moved;
            }
            foreach (var (field, coord, label) in new[] {
                ("sourceHandoffs", "endOffset", "quote"), ("sourceSituations", "endOffset", "quote"),
                ("interventions", "offset", "afterQuote"), ("locationClaims", "start", "quote"),
                ("situationClaims", "start", "quote") })
            foreach (var item in scene.Rows(field))
            {
                if (item[coord] is null) continue;
                var old = item.Number(coord);
                var moved = coord == "start" || old == 0 ? Move(old) : Move(old-1) + 1;
                if (item[label]?.GetValue<string>() is { Length: >0 } evidence)
                    Require(coord == "start" ? After.AsSpan(moved).StartsWith(evidence, StringComparison.Ordinal)
                        : After.AsSpan(0,moved).EndsWith(evidence,StringComparison.Ordinal), $"Evidence in {id}/{field} moved.");
                item[coord] = moved;
                if (item["paragraphId"]?.ToString().StartsWith("text-",StringComparison.Ordinal) == true)
                    item["paragraphId"] = chapter.Paragraphs[Paragraph(newStarts,moved)].Id;
            }
            scene["passage"] = After;
            if (catalogue["weatherSoundBreaks"]?[id] is JsonArray breaks)
                for (int i = 0; i < breaks.Count; i++) breaks[i] = Move(breaks[i]!.GetValue<int>());
            if (catalogue["choiceWindows"]?[id] is not JsonObject windows) return;
            var oldWords = Regex.Matches(Before, @"\S+");
            var positions = Regex.Matches(After, @"\S+").Select((m,i) => (m.Index,i)).ToDictionary(x => x.Index,x => x.i);
            foreach (var window in windows.Select(w => w.Value!.AsObject()))
            foreach (var key in new[] {"firstWord","lastWord"})
                if (window[key] != null)
                {
                    var position = window.Number(key);
                    window[key] = position == oldWords.Count ? positions.Count : positions[Move(oldWords[position].Index)];
                }
        }
    }

    private static (int[] Chapters, int Added) Update(JsonObject book, JsonObject catalogue, ImportedBook source)
    {
        var narrators = Baselines(book);
        Require(narrators.Count == source.Chapters.Count, "Chapter count changed.");
        List<int> changed = [];
        int added = 0;
        var scenes = book.Rows("scenes").ToLookup(s => s.Number("chapter"));
        foreach (var chapter in source.Chapters)
        {
            var narrator = narrators[chapter.Number];
            Require(narrator.Text("title") == chapter.Title, $"Heading changed in chapter {chapter.Number}.");
            var revision = new Revision(narrator.Text("passage"),chapter);
            if (revision.Added > 0) changed.Add(chapter.Number);
            added += revision.Added;
            foreach (var scene in scenes[chapter.Number])
            {
                if (ReferenceEquals(scene,narrator) || scene["sourceEntryOffset"] == null) continue;
                var start = scene.Number("sourceEntryOffset");
                var passage = scene.Text("passage");
                if (passage == revision.Before)
                {
                    Require(start == 0, "Invalid full-passage opening.");
                    revision.Rebase(scene,catalogue);
                }
                else
                {
                    var moved = revision.Move(start);
                    scene["sourceEntryOffset"] = moved;
                    if (revision.Before.AsSpan(start).StartsWith(passage,StringComparison.Ordinal))
                        Require(revision.After.AsSpan(moved).StartsWith(passage,StringComparison.Ordinal),
                            $"An insertion overlaps an opening in chapter {chapter.Number}.");
                }
            }
            revision.Rebase(narrator,catalogue);
        }
        return (changed.ToArray(),added);
    }

    private static void CopyEdition(string from, string to, string version)
    {
        Require(!Directory.Exists(to) && !Path.GetRelativePath(from,to).Equals(".",StringComparison.Ordinal)
            && !to.StartsWith(from + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),
            "Use a fresh destination outside the prior package.");
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false };
        foreach (var file in Directory.EnumerateFiles(from,"*",options))
        {
            var relative = Path.GetRelativePath(from,file);
            var basename = Path.GetFileName(file);
            if (Path.GetDirectoryName(relative) == "authoring" && basename is "release-verification.json" or
                "publication-refresh.json" or "playtest.json" or "virtual-readers.json" or "semantics.json")
                relative = Path.Combine("authoring","history",version,basename);
            var target = Path.Combine(to, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target);
        }
    }

    private static async Task RefreshWorldAsync(string root, string authoring, ImportedBook source)
    {
        var index = Path.Combine(root,"index.json");
        if (!File.Exists(index)) return;
        var project = Read(index);
        var receiptFile = Path.Combine(authoring,"project-import.json");
        if (!File.Exists(receiptFile)) return;
        var receipt = Read(receiptFile);
        var registers = project["registers"];
        using var files = BookProjectFiles.FromDirectory(root);
        if (registers?["world"]?.GetValue<string>() is { } world)
        {
            var temp = Directory.CreateTempSubdirectory("numa-additive-");
            try
            {
                var importer = new BookProjectImporter(files,temp.FullName);
                var revised = await importer.ImportWorldAsync(source,default,world);
                var worldReceipt = Read(Path.Combine(temp.FullName,BookProjectImporter.ReceiptName));
                receipt["worldEvidence"] = worldReceipt.Number("worldEvidence");
                receipt["worldRecords"] = worldReceipt.Number("worldRecords");
                var worldIndex = Read(Path.Combine(temp.FullName,"project-input",world));
                foreach (var (file,name) in new[] { (world,"index"), (worldIndex["mapAtlas"]?.ToString(),"atlas"),
                    (worldIndex["records"]?.ToString(),"records") })
                    if (file != null)
                        File.Copy(Path.Combine(temp.FullName,"project-input",file),Path.Combine(authoring,$"project-world-{name}.json"),true);
                Save(Path.Combine(authoring,"project-world-evidence.json"),new { version = 1, sourceSha256 = revised.Sha256,
                    chapters = revised.WorldHints, fingerprints = revised.WorldFingerprints });
            }
            finally { temp.Delete(true); }
        }
        if (registers?["chapterCrosswalk"]?.GetValue<string>() is { } crosswalk)
        {
            using var input = files.Get(crosswalk, 4*1024*1024).Open();
            await using var target = File.Create(Path.Combine(authoring,"chapter-crosswalk.json"));
            await input.CopyToAsync(target);
        }
        foreach (var entry in receipt.Rows("references"))
        {
            var file = entry.Text("path");
            if (file.StartsWith("cast/",StringComparison.Ordinal)) continue;
            using var input = files.Get(file,4*1024*1024).Open();
            entry["sha256"] = Convert.ToHexString(SHA256.HashData(input));
        }
        Save(receiptFile,receipt);
    }

    private static void ValidateArt(string root, JsonObject book, string fingerprint)
    {
        var path = Path.Combine(root,"artwork","inset-placements.json");
        if (!File.Exists(path)) return;
        var art = Read(path);
        Require(art.Text("sha256").Equals(fingerprint,StringComparison.OrdinalIgnoreCase), "Artwork register has a different source.");
        RefreshInsets(book, art);
    }

    internal static void RefreshInsets(JsonObject book, JsonObject art)
    {
        var byFile = art.Rows("insets").ToDictionary(i => "approved-" + i.Text("image"));
        var nested = byFile.Values.Where(i => i.Text("image").Contains('/')).ToLookup(i => i.Number("chapter"));
        foreach (var scene in book.Rows("scenes"))
        foreach (var inset in scene.Rows("insets"))
        {
            var file = inset.Text("file");
            if (!byFile.TryGetValue(file, out var link))
            {
                // Repeated ChapterNNN/Insets/Inset01.jpg names become numbered
                // ZIP entries. A sequence number can change when plates are added.
                if (nested.Count == 0 || !file.StartsWith("approved-", StringComparison.Ordinal)) continue;
                var candidates = nested[scene.Number("chapter")];
                if (!candidates.Any()) continue;
                bool SameName(JsonObject row) => file == "approved-" + Path.GetFileName(row.Text("image"));
                bool numbered = file.StartsWith("approved-project-image-", StringComparison.Ordinal);
                if (!numbered && !candidates.Any(SameName)) continue;
                var matches = candidates.Where(row => row.Text("sha256").Equals(inset.Text("sha256"),
                    StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                Require(matches.Length == 1 && (numbered || SameName(matches[0])),
                    $"Changed or ambiguous artwork for {file} in {scene.Text("id")}. Explicit review is required.");
                link = matches[0];
            }
            Require(link.Text("sha256").Equals(inset.Text("sha256"),StringComparison.OrdinalIgnoreCase),
                "A chapter illustration has changed. Explicit review is required.");
            var text = scene.Text("passage");
            // A photograph reused in an alternate viewpoint has its own citation.
            var uses = link.Rows("alsoShow").Where(use => use.Text("sceneId") == scene.Text("id")).Take(2).ToArray();
            Require(uses.Length <= 1, $"Duplicate placement of {inset.Text("file")} in {scene.Text("id")}.");
            var phrase = (uses.FirstOrDefault() ?? link).Text("afterText");
            var pos = text.IndexOf(phrase,StringComparison.Ordinal);
            Require(pos >= 0 && pos == text.LastIndexOf(phrase,StringComparison.Ordinal),
                $"Ambiguous artwork anchor in {scene.Text("id")}.");
            inset["afterText"] = phrase;
            inset["side"] = (uses.FirstOrDefault()?["side"] ?? link["side"])?.DeepClone() ?? "right";
            inset["alt"] = link["alt"]!.DeepClone();
        }
    }

    // Independent fixture. One Unicode code point in the insertion occupies two
    // UTF-16 positions in the reader, and two repeated old paragraphs must not be
    // silently redirected to a newly inserted duplicate.
    private static void CheckOffsets()
    {
        static ImportedChapter Part(params string[] paragraphs) =>
            new(1, "The harbor", paragraphs.Select((text,i) => new SourceParagraph($"text-{i + 1:D6}",0,0,text)).ToArray());
        var move = new Revision("Waves.\n\nBell.", Part("Waves.", "A sail \U0001F6A2.", "Bell."));
        var scene = JsonNode.Parse("""
            {"id":"pier","passageSounds":[{"start":8,"length":4}],
             "interventions":[{"paragraphId":"text-000002","offset":13,"afterQuote":"Bell."}]}
            """)!.AsObject();
        var meta = JsonNode.Parse("""
            {"weatherSoundBreaks":{"pier":[8]},"choiceWindows":{"pier":{"turn":{"firstWord":1}}}}
            """)!.AsObject();
        move.Rebase(scene,meta);
        var at = move.After.IndexOf("Bell.",StringComparison.Ordinal);
        Require(scene["passageSounds"]![0]!.Number("start") == at &&
            scene["interventions"]![0]!.Number("offset") == at+5 &&
            scene["interventions"]![0]!.Text("paragraphId") == "text-000003" &&
            meta["weatherSoundBreaks"]!["pier"]![0]!.GetValue<int>() == at &&
            meta["choiceWindows"]!["pier"]!["turn"]!.Number("firstWord") == 4, "Additive revision offset check.");
        Check.Throws<InvalidDataException>(() => new Revision("Bell.", Part("Bell.", "Bell.")), "Reject ambiguous inserts");
        Check.Throws<InvalidDataException>(() => new Revision("Bell.", Part("Gone.")), "Reject overwritten passages");
    }

    internal static async Task RunAsync(string previous, string manuscript, string destination, bool verify,
        string? performanceSheet = null, string? reviewFile = null)
    {
        CheckOffsets();
        previous = Path.TrimEndingDirectorySeparator(Path.GetFullPath(previous));
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        manuscript = Path.GetFullPath(manuscript);
        var root = Path.GetDirectoryName(manuscript)!;
        if (!File.Exists(Path.Combine(root,"index.json")) && Directory.GetParent(root) is { } parent &&
            File.Exists(Path.Combine(parent.FullName,"index.json"))) root = parent.FullName;
        var source = ManuscriptImporter.ImportMarkdown(await File.ReadAllBytesAsync(manuscript),Path.GetFileName(manuscript),default);
        var version = Path.GetFileName(destination);
        var before = BookCatalog.LoadEditionFolder(previous).Edition;
        Require(Version.TryParse(version, out var next) && next > Version.Parse(before.Book.Edition),
            "Use a newer numeric edition for the target folder.");
        var priorFile = Path.Combine(previous,"book.json");
        var prior = Read(priorFile);
        var priorHash = Hash(priorFile);
        var previousReference = Read(Path.Combine(previous,"references.json"))["manuscript"]!;
        var bookPath = Path.Combine(destination,"book.json");
        var cataloguePath = Path.Combine(destination,"catalog.json");
        var referencesPath = Path.Combine(destination,"references.json");
        var authoring = Path.Combine(destination,"authoring");
        var record = Path.Combine(authoring,"publication-refresh.json");
        if (!verify)
        {
            var baseline = Read(priorFile);
            var catalogue = Read(Path.Combine(previous,"catalog.json"));
            baseline["edition"] = version;
            var (changed, added) = Update(baseline, catalogue, source);
            ValidateArt(root, baseline, source.Sha256);
            CopyEdition(previous,destination,before.Book.Edition);
            Directory.CreateDirectory(authoring);
            Save(bookPath,baseline);
            Save(cataloguePath,catalogue);
            Save(referencesPath,new { bookId = before.Book.Id, edition = version,
                manuscript = new { path = new Uri(manuscript).AbsoluteUri, sha256 = source.Sha256.ToLowerInvariant() } });
            await RefreshWorldAsync(root,authoring,source);
            Save(record,new { version = 1, edition = version, baseEdition = before.Book.Edition, baseDigest = before.Digest,
                baseBookSha256 = priorHash, baseManuscriptSha256 = previousReference.Text("sha256"),
                manuscriptSha256 = source.Sha256.ToLowerInvariant(), chapters = source.Chapters.Count,
                paragraphs = source.Chapters.Sum(c => c.Paragraphs.Count), sourceUpdate = new { chapters = changed, addedParagraphs = added } });
            await File.WriteAllTextAsync(Path.Combine(destination,"AUTHORING.md"),
                $"# {before.Book.Title} {version}\n\nBook Studio read all {source.Chapters.Count} chapters from the Markdown source in references.json. " +
                $"This revision adds {added} paragraphs across {changed.Length} chapters. Existing choices and alternate viewpoints continue from {before.Book.Edition}. " +
                "Sound and dialogue annotations are editorial interpretations. Earlier reports retain their original fingerprints in the authoring history.\n");
        }
        var update = Read(record);
        var book = Read(bookPath);
        var references = Read(referencesPath);
        var current = BookCatalog.LoadEditionFolder(destination).Edition;
        Require(current.Book.Id == before.Book.Id && current.Book.Edition == version && update.Text("baseDigest") == before.Digest &&
            update.Text("baseBookSha256") == priorHash && references["manuscript"]!.Text("sha256") == source.Sha256.ToLowerInvariant() &&
            Hash(manuscript) == source.Sha256.ToLowerInvariant() && Hash(priorFile) == priorHash, "Source or edition changed.");
        var narrators = Baselines(book);
        Require(narrators.Count == source.Chapters.Count, "Wrong number of complete chapters.");
        foreach (var ch in source.Chapters)
            Require(narrators[ch.Number].Text("title") == ch.Title &&
                narrators[ch.Number].Text("passage") == string.Join("\n\n",ch.Paragraphs.Select(p => p.Text)),
                $"Source changed in chapter {ch.Number}.");
        var scenes = book.Rows("scenes").ToDictionary(s => s.Text("id"));
        foreach (var s in prior.Rows("scenes"))
            Require(JsonNode.DeepEquals(s["actions"],scenes[s.Text("id")]["actions"]), $"Choice change in {s.Text("id")}.");
        update["bookSha256"] = Hash(bookPath);
        update["readingDigest"] = current.Digest;
        update["sourceScenes"] = scenes.Count;
        update["actions"] = scenes.Values.Sum(s => s.Rows("actions").Count());
        if (File.Exists(Path.Combine(authoring,"project-import.json")))
        {
            var receipt = Read(Path.Combine(authoring,"project-import.json"));
            foreach (var key in new[] {"castProfiles","worldRecords","worldEvidence","artworkPlacements"})
                update[key] = receipt[key]?.DeepClone();
        }
        Save(record,update);
        var report = new { bookId = current.Book.Id, edition = version, readingDigest = current.Digest,
            sourceSha256 = source.Sha256.ToLowerInvariant(), bookSha256 = Hash(bookPath), chapters = source.Chapters.Count,
            scenes = current.Book.Scenes.Count, assets = current.Assets.Count, structureVerified = true };
        Save(Path.Combine(authoring,"package-verification.json"),report);
        if (verify && performanceSheet != null && reviewFile != null)
        {
            var sheet = await SoundPerformanceSheet.ReadAsync(performanceSheet,default);
            sheet.Validate(before);
            var carry = SoundCarryover.Match(before.Book, current.Book, sheet.Events);
            Require(carry.Unresolved.Length == 0 && carry.Matched.Length == sheet.Events.Length,
                $"{carry.Unresolved.Length} sound placements need review.");
            Console.WriteLine($"Carried forward {carry.Matched.Length} sound placements.");
            Save(reviewFile, new { version = 1, folder = destination, projectRoot = Directory.GetParent(
                Path.GetDirectoryName(manuscript)!)!.FullName, master = manuscript, masterSha256 = Hash(manuscript),
                baseEdition = before.Book.Edition, baseDigest = before.Digest, fingerprint = current.PublicationFingerprint() });
        }
        Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
