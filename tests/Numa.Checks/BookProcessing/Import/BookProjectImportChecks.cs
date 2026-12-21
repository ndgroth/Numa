using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BookProjectImportChecks
{
    internal static async Task RunAsync(string? authoredProject = null, BookCatalog? published = null, string? editionPath = null)
    {
        var root = Directory.CreateTempSubdirectory("numa-project-import-");
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
            builder.Configuration["Numa:Studio:Path"] = Path.Combine(root.FullName, "studio");
            builder.Services.AddSingleton<StudioWorkspace>();
            using var host = builder.Build();
            var studio = host.Services.GetRequiredService<StudioWorkspace>();
            CheckMarkdownTable();
            await CheckWordAsync(studio);
            await CheckProjectAsync(studio, root.FullName, authoredProject, published, editionPath);
            await CheckRevisionAsync(studio, root.FullName);
            await CheckRelationshipsAsync(studio, root.FullName);
        }
        finally { root.Delete(recursive: true); }
    }

    private static void CheckMarkdownTable()
    {
        var source = ManuscriptImporter.ImportMarkdown("""
            # Station ledger
            ## Chapter 1: Arrival
            She checked the board.

            | Train | Platform | Time |
            | :--- | :---: | ---: |
            | **Express** | 4 | 12:30 |
            | Local | | 12:45 |

            | A | B |
            | perhaps | later |
            | C | D |
            """u8.ToArray(), "ledger.md", CancellationToken.None);
        Check.That(source.Chapters.Single().Paragraphs.Select(p => p.Text).SequenceEqual(
            ["She checked the board.", "Train · Platform · Time", "Express · 4 · 12:30", "Local ·  · 12:45",
             "| A | B | | perhaps | later | | C | D |"]), "Preserve table rows, empty cells and ordinary pipes.");
    }

    private static async Task CheckRelationshipsAsync(StudioWorkspace studio, string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "interaction")).FullName;
        void WriteFile(string file, string text) => File.WriteAllText(Path.Combine(folder, file), text);
        WriteFile("index.json", """
            {"schema":"numa.project-index","version":2,"title":"The letter",
             "source":{"path":"text.md"},"registers":{"cast":"cast.json"}}
            """);
        WriteFile("text.md", """
            # The letter

            ## Chapter 1: Arrival
            Ivo Dane arrived with a letter.

            ## Chapter 2: Return
            Mara Vale returned to the lock.
            """);
        WriteFile("cast.json", """
            {"schema":"numa.cast-index","version":2,"groups":[{"register":"people.json"}]}
            """);
        WriteFile("people.json", """
            {"schema":"numa.cast-group","version":2,"characters":[
              {"id":"keeper","name":"Mara Vale","profile":"mara.md","behaviourProfile":{
                "path":"mara.md#motivation-and-behaviour","chapters":[2],"towardIvo":[
                {"period":"Ch. 2-2","levels":{"trust":"Unknown","doubt":"None shown","envy":"Inapplicable"},
                 "motive":"PRIVATE motive.","response":"PRIVATE response."}]}},
              {"id":"visitor","name":"Ivo Dane","profile":"ivo.md"}]}
            """);
        WriteFile("ivo.md", "# Ivo Dane\n\n## Motivation\nTo post a letter.");
        var profile = "# Mara Vale\n\n" + new string('x', 5100) + "\n\n" + """
            ## Interaction with Ivo

            | Trait | Ch. 2-2 |
            | --- | --- |
            | Trust | Unknown |
            | Doubt | None shown |
            | Envy | Inapplicable |

            **Motive and limits**  PRIVATE motive.

            **Reader choices**  PRIVATE response.

            ## Motivation and behaviour
            [Chapter 2](text.md#return)
            """;
        WriteFile("mara.md", profile);
        var initial = await studio.ImportAsync(null, default, projectFolder: folder);
        var sourceHash = studio.Source(initial.Id).Sha256;
        var report = studio.Relationships(initial.Id);
        Check.That(report is { Version: 1, Records.Count: 1, Findings.Count: 0 },
            "a late relationship section must survive project import independently of the short profile");
        var record = report!.Records.Single();
        Check.That(record is { ActorId: "keeper", SubjectId: "visitor", FromChapter: 2, ToChapter: 2,
                SourcePath: "mara.md", Section: "interaction-with-ivo", EvidenceSection: "motivation-and-behaviour",
                RegisterPath: "people.json", RegisterSha256.Length: 64, Response: "PRIVATE response." } &&
            record.CitedChapters.SequenceEqual([2]) && record.Levels["trust"] == "Unknown" &&
            record.Levels["doubt"] == "None shown" && record.Levels["envy"] == "Inapplicable" &&
            record.SourceSha256 == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile))),
            "separate trait levels, stable IDs, period, citations and the exact profile digest survive");
        var replacement = profile.Replace("PRIVATE response.", "PRIVATE revised response.");
        WriteFile("mara.md", replacement);
        var second = await studio.ImportAsync(null, default, projectFolder: folder, revisionOf: (initial.Id, "source"));
        var updated = studio.Relationships(second.Id)!;
        var revised = updated.Records.Single();
        Check.That(studio.Source(second.Id).Sha256 == sourceHash && revised.SourceSha256 != record.SourceSha256 &&
            revised.RegisterSha256 == record.RegisterSha256 && revised.Response == "PRIVATE revised response." &&
            revised.ConflictingRegisterEntry?.Response == record.Response && updated.Findings.Count == 1 &&
            studio.Revision(second.Id) is { ChangedChapters.Count: 0, Profiles: ["Mara Vale"], ReviewChapters: [2] },
            "a late profile-only revision keeps the register alternative, flags the conflict and reviews only affected chapters");
        var review = new Numa.BookStudio.Pages.RelationshipsModel(studio);
        Check.That(review.OnGet(second.Id, q: "ivo") is Microsoft.AspNetCore.Mvc.RazorPages.PageResult &&
            review.RecordCount == 1 && review.Matches == 1 && review.FindingCount == 1,
            "the private Studio review is searchable before generating a draft");
        var cast = await CastPackage.LoadAsync(Path.Combine(studio.Folder(second.Id), PersonalUploadInput.CastPackage),
            second.CastDigest!, default);
        var edition = Directory.CreateDirectory(Path.Combine(root, "relationship-edition")).FullName;
        var source = studio.Source(second.Id);
        cast.WriteIdentities(studio.Folder(second.Id), source, default);
        var draft = cast.BindProfiles(FullBookCompiler.CreateDraft(source, new(second.Title, "Author", "", []),
            register: FullBookCompiler.ReadCastIdentities(studio.Folder(second.Id), source)));
        EditionCompiler.Write(edition, second.BookId, second.Edition, second.Title, "Author", draft, source,
            draft.Scenes.Select(s => s.Viewpoint).Distinct().ToArray());
        await cast.ApplyAsync(edition, default);
        var saved = JsonSerializer.Deserialize<CastRelationshipReport>(
            File.ReadAllBytes(Path.Combine(edition, "authoring", CastRelationshipReport.FileName)), StudioWorkspace.Json);
        Check.That(saved?.Records.Single().Response == revised.Response &&
            Directory.EnumerateFiles(edition, "*.json", SearchOption.AllDirectories)
                .Where(file => !Path.GetRelativePath(edition, file).StartsWith("authoring" + Path.DirectorySeparatorChar))
                .All(file => !File.ReadAllText(file).Contains("PRIVATE", StringComparison.Ordinal)),
            "compiled private evidence survives without leaking profile or register text into any playable file");

        WriteFile("people.json", File.ReadAllText(Path.Combine(folder, "people.json"))
            .Replace("PRIVATE response.", "PRIVATE revised response."));
        var aligned = await studio.ImportAsync(null, default, projectFolder: folder, revisionOf: (second.Id, "source"));
        Check.That(studio.Relationships(aligned.Id) is { Findings.Count: 0, Records: [{ ConflictingRegisterEntry: null }] } &&
            studio.Revision(aligned.Id) is { Profiles: ["Mara Vale"], ReviewChapters: [2] },
            "correcting the register clears the conflict without invalidating the other profile in the same file");

        using var patch = new MemoryStream();
        using (var zip = new ZipArchive(patch, ZipArchiveMode.Create, leaveOpen: true))
            Write(zip, "mara/profile.md", replacement);
        var third = await studio.ImportAsync(null, default, castPackage: Upload(patch, "update.zip"),
            revisionOf: (aligned.Id, "source"));
        Check.That(studio.Relationships(third.Id) is { Findings.Count: 0, Records: [{ ActorId: "keeper",
            SubjectId: "visitor", SourcePath: "mara/profile.md", RegisterPath: null, Response: "PRIVATE revised response." }] },
            "a standalone Markdown update binds to the other retained character and clears stale register evidence");
        using var text = new MemoryStream(File.ReadAllBytes(Path.Combine(folder, "text.md")));
        var plain = await studio.ImportAsync(Upload(text, "plain.md"), default);
        Check.That(studio.Relationships(plain.Id) is null, "a manuscript without profiles invents no private records");
        using var partial = new MemoryStream();
        using (var zip = new ZipArchive(partial, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "mara/profile.md", profile);
            Write(zip, "one/profile.md", "# Ivo Dane");
            Write(zip, "two/profile.md", "# Ivo Frost");
        }
        var uncertain = await studio.ImportAsync(null, default, castPackage: Upload(partial, "ambiguous.zip"),
            revisionOf: (plain.Id, "source"));
        Check.That(studio.Relationships(uncertain.Id) is { Findings.Count: 1, Records: [{ SubjectId: null, Subject: "Ivo" }] },
            "ambiguous names stay unresolved and visible for review");
        using var periods = new MemoryStream();
        using (var zip = new ZipArchive(periods, ZipArchiveMode.Create, leaveOpen: true))
            Write(zip, "mara/profile.md", """
                # Mara Vale

                ## Interaction with Ivo Frost

                | Trait | Ch. 1-1 | Ch. 2-2 |
                | --- | --- | --- |
                | Trust | Low | High |

                ### Ch. 2-2
                **Motive and limits**  She recognises his postmark.
                **Reader choices**  She gives him the letter.

                ### Ch. 1-1
                **Motive and limits**  She needs proof.
                **Reader choices**  She asks for a receipt.

                ## Motivation and behaviour
                [Chapter 2](text.md#return) [Chapter 1](text.md#arrival)
                """);
        var phased = await studio.ImportAsync(null, default, castPackage: Upload(periods, "phases.zip"),
            revisionOf: (uncertain.Id, "source"));
        Check.That(studio.Relationships(phased.Id) is { Findings.Count: 0, Records: [
                { SubjectId: "ivo-frost", CitedChapters: [1], Response: "She asks for a receipt." } early,
                { SubjectId: "ivo-frost", CitedChapters: [2], Response: "She gives him the letter." } late] } &&
            early.Levels["trust"] == "Low" && late.Levels["trust"] == "High",
            "period headings bind ratings and evidence even when the prose is written out of order");
        Console.WriteLine("Passed late relationship revisions, conflict review, privacy, partial ZIP and uncertain identities.");
    }

    private static async Task CheckRevisionAsync(StudioWorkspace studio, string root)
    {
        const string manuscript = """
            # A revision fixture

            ## Chapter 1: Arrival
            Mara Vale watched the lantern from the platform.

            ## Chapter 2: Crossing
            A boat was moored beside the bridge.

            ## Chapter 3: Home
            The kitchen door was open to the yard.
            """;
        using var original = new MemoryStream(Encoding.UTF8.GetBytes(manuscript));
        var first = await studio.ImportAsync(Upload(original, "revision.md"), default);
        var source = studio.Source(first.Id);
        var provider = new RevisionChoices();
        var writer = new SourceOpportunities(provider);
        var cache = Path.Combine(studio.Folder(first.Id), "section-cache");
        await writer.PrepareAsync(source, first.Title, "", cache, new Progress<StudioProgress>(), default);
        Check.That(provider.Chapters.Order().SequenceEqual([1, 2, 3]), "the original import prepares each chapter");

        using var manuscriptRevision = new MemoryStream(Encoding.UTF8.GetBytes(manuscript.Replace("A boat was moored beside the bridge.",
            "A boat was moored beside the bridge.\n\nThe wind pushed it against the bank.")));
        var revised = await studio.ImportAsync(Upload(manuscriptRevision, "revision.md"), default, revisionOf: (first.Id, "source"));
        var updated = studio.Source(revised.Id);
        Check.That(studio.Revision(revised.Id) is { } plan && plan.ChangedChapters.SequenceEqual([2]) &&
            plan.ReviewChapters.SequenceEqual([2]) && revised.Edition == "1.0.1" && !Directory.Exists(studio.Folder(first.Id)) &&
            updated.Chapters[2].Paragraphs.Single().Id == source.Chapters[2].Paragraphs.Single().Id,
            "a manuscript revision replaces the active workspace and retains stable citations outside the changed chapter");
        provider.Chapters.Clear();
        var shared = Path.Combine(root, "studio", "revision-analysis", first.Id.ToString("N"), "section-cache");
        await writer.PrepareAsync(updated, revised.Title, "", shared, new Progress<StudioProgress>(), default);
        Check.That(provider.Chapters.SequenceEqual([2]), "unchanged chapter choices are recovered after the previous project is removed");

        using var cast = new MemoryStream();
        using (var zip = new ZipArchive(cast, ZipArchiveMode.Create, leaveOpen: true))
            Write(zip, "mara/profile.md", "# Mara Vale\n\n## Motivation\nShe is waiting for a particular arrival.");
        var castRevision = await studio.ImportAsync(null, default, castPackage: Upload(cast, "cast.zip"), revisionOf: (revised.Id, "source"));
        Check.That(studio.Revision(castRevision.Id) is { } castPlan && castPlan.ChangedChapters.Count == 0 &&
            castPlan.ReviewChapters.SequenceEqual([1]) && castPlan.Profiles.SequenceEqual(["Mara Vale"]) &&
            castPlan.Portraits.Count == 0 && !Directory.Exists(studio.Folder(revised.Id)),
            "a cast-only revision targets chapters where the changed profile's character is present");
        provider.Chapters.Clear();
        await writer.PrepareAsync(studio.Source(castRevision.Id), castRevision.Title, "", shared, new Progress<StudioProgress>(), default);
        Check.That(provider.Chapters.SequenceEqual([1]), "review receipts from both previous imports survive source replacement");

        using var world = new MemoryStream();
        using (var zip = new ZipArchive(world, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "index.json", """
                {"schema":"numa.world-index","version":3,"records":"records.json",
                 "documents":[{"id":"place","path":"place.md"}],"chapters":[{"chapter":3,"documents":["place"]}]}
                """);
            Write(zip, "place.md", "# Places\nThe kitchen door opens onto the yard.");
            Write(zip, "records.json", """
                {"schema":"numa.world-register","version":2,"domains":[{"id":"place","tables":[{"kind":"place",
                 "records":[{"chapters":[3],"evidence":[{"chapter":3,"quote":"The kitchen door was open to the yard."}]}]}]}]}
                """);
        }
        var worldRevision = await studio.ImportAsync(null, default, worldZip: Upload(world, "world.zip"), revisionOf: (castRevision.Id, "source"));
        Check.That(studio.Revision(worldRevision.Id) is { } worldPlan && worldPlan.WorldChapters.SequenceEqual([3]) &&
            worldPlan.ReviewChapters.SequenceEqual([3]) && worldPlan.Profiles.Count == 0 && worldRevision.CastDigest == castRevision.CastDigest &&
            !Directory.Exists(studio.Folder(castRevision.Id)), "world-only revisions retain the current cast and target the cited chapter");
        using var patch = new MemoryStream();
        using (var zip = new ZipArchive(patch, ZipArchiveMode.Create, leaveOpen: true))
            Write(zip, "ivo/profile.md", "# Ivo Dane\n\n## Motivation\nHe is waiting for news.");
        var merged = await studio.ImportAsync(null, default, castPackage: Upload(patch, "patch.zip"), revisionOf: (worldRevision.Id, "source"));
        var profiles = await CastPackage.LoadAsync(Path.Combine(studio.Folder(merged.Id), PersonalUploadInput.CastPackage), merged.CastDigest!, default);
        Check.That(studio.Revision(merged.Id) is { } patchPlan && patchPlan.Profiles.SequenceEqual(["Ivo Dane"]) &&
            profiles.RevisionProfiles().Values.Select(profile => profile.Name).ToHashSet().SetEquals(["Ivo Dane", "Mara Vale"]),
            "a partial cast ZIP leaves profiles absent from the upload intact");
        Console.WriteLine("Passed source replacement and chapter cache reuse for manuscript, cast and world revisions.");
    }

    internal sealed class RevisionChoices : IStoryProvider
    {
        public bool Enabled => true;
        internal List<int> Chapters { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens, CancellationToken token = default)
        {
            var sections = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web).GetProperty("sections").EnumerateArray()
                .Select(section => new
                {
                    chapter = section.GetProperty("chapter").GetInt32(), anchor = section.GetProperty("samples")[0].GetProperty("id").GetString(),
                    label = "Notice what is here", outcome = "The scene settles into memory.", memory = "This place is familiar.",
                    recall = "The place comes back to mind.", ambience = "unspecified"
                }).ToArray();
            Chapters.AddRange(sections.Select(section => section.chapter));
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { sections }));
        }
    }

    private static async Task CheckWordAsync(StudioWorkspace studio)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "docProps/core.xml", """
                <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties"
                     xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:title>At the Gate</dc:title><dc:creator>V. Reader</dc:creator></cp:coreProperties>
                """);
            Write(zip, "word/document.xml", """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
                <w:p><w:pPr><w:pStyle w:val="TOC1"/></w:pPr><w:r><w:t>Chapter 1: Wrong</w:t></w:r></w:p>
                <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Arrival</w:t></w:r></w:p>
                <w:p><w:r><w:t xml:space="preserve">Mara stood </w:t></w:r><w:hyperlink><w:r><w:t>by the gate.</w:t></w:r></w:hyperlink></w:p>
                <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Return</w:t></w:r></w:p>
                <w:p><w:r><w:t>The rain drummed on the roof.</w:t></w:r></w:p>
                </w:body></w:document>
                """);
        }
        var project = await studio.ImportAsync(Upload(bytes, "crossing.docx"), default);
        var source = studio.Source(project.Id);
        Check.That(project.Title == "At the Gate" && project.Author == "V. Reader" && source.PageCount == 0 &&
            source.Chapters.Select(c => c.Title).SequenceEqual(["Arrival", "Return"]) &&
            source.Chapters[0].Paragraphs.Single().Text == "Mara stood by the gate.",
            "DOCX import preserves document metadata, heading order, inline text and paragraph citations");
    }

    private static async Task CheckProjectAsync(StudioWorkspace studio, string root, string? authoredProject, BookCatalog? published, string? editionPath)
    {
        const string article = """
            <article data-scene="mara-gate" class="role"><header><small>Chapter 2</small><h1>Mara Vale</h1></header>
            <button>Read aloud</button><p>The bridge was <em>open</em>.</p><img src="gate.png"><p>Rain &amp; wind.</p></article>
            """;
        var passage = IllustratedPassage.Read(article)["mara-gate"];
        Check.That(passage is { Chapter: 2, Name: "Mara Vale", Files: ["gate.png"] } &&
            passage.Digest == IllustratedPassage.Hash("The bridge was open.\n\nRain & wind."),
            "illustrated evidence preserves paragraph breaks and decoded prose without the interface text");
        Check.Throws<InvalidDataException>(() => IllustratedPassage.Read(article + article),
            "two illustrated passages cannot claim the same scene");

        const string manuscript = """
            # At the Gate

            ## Contents
            [Start](#start)

            ### Chapter 1: Arrival
            [Mara](../cast/mara/profile.md "Mara Vale") heard *rain drumming on the roof*.

            XXX — This private note reveals the ending.

            ### Chapter 2: Return
            The bridge was open.
            """;
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manuscript)));
        var tree = new Dictionary<string, string>
        {
            ["index.json"] = $$$"""
                {"schema":"numa.project-index","version":2,"title":"At the Gate","bookId":"at-the-gate",
                 "source":{"path":"text/master.md","sha256":"{{{sha}}}"},
                 "areas":[{"id":"exports-and-audits","links":[{"path":"output/history/old.md"},{"path":"output/history/review.md"}]}],
                 "registers":{"world":"world/index.json","artwork":"art/index.json"}}
                """,
            ["output/history/review.md"] = "# Review",
            ["text/master.md"] = manuscript,
            ["world/index.json"] = """
                {"schema":"numa.world-index","version":3,"records":"world/records.json","mapAtlas":"world/map.json",
                 "documents":[{"id":"weather","path":"world/weather.md"}],
                 "chapters":[{"chapter":1,"documents":["weather"]}]}
                """,
            ["world/records.json"] = """
                {"schema":"numa.world-register","version":2,"domains":[{"id":"weather","tables":[{"kind":"weather",
                 "records":[{"evidence":[{"chapter":1,"quote":"rain drumming on the roof"},
                 {"chapter":2,"quote":"rain drumming on the roof"}],"conditions":"Private material."}]}]}]}
                """,
            ["world/map.json"] = """
                {"schema":"numa.location-atlas","version":1,"places":[{"name":"the bridge","chapters":[2]}]}
                """,
            ["world/weather.md"] = "# Weather\nPrivate world-building.",
            ["art/index.json"] = """
                {"schema":"numa.artwork-index","version":2,"chapterPlates":[{"chapter":1,"image":"art/arrival.png"}],
                 "insetPlacements":"art/insets.json"}
                """,
            ["art/insets.json"] = $$"""
                {"version":2,"sha256":"{{sha}}","insets":[{"chapter":1,"image":"inset.png","sourceLine":8,
                 "afterText":"rain drumming on the roof","alt":"Rain over the gate","side":"right",
                 "alsoShow":[{"sceneId":"watch","afterText":"A drop fell."}]},
                 {"chapter":1,"image":"inset.png","sceneIds":["other"],"afterText":"rain drumming on the roof","alt":"Rain over the gate"}]}
                """
        };
        var folder = Directory.CreateDirectory(Path.Combine(root, "reference")).FullName;
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, value) in tree)
            {
                var location = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(location)!);
                File.WriteAllText(location, value);
                Write(zip, "reference/" + name, value);
            }
            using var png = new MemoryStream();
            new StbImageWriteSharp.ImageWriter().WritePng(new byte[3], 1, 1, StbImageWriteSharp.ColorComponents.RedGreenBlue, png);
            foreach (var name in new[] { "arrival.png", "inset.png" })
            {
                File.WriteAllBytes(Path.Combine(folder, "art", name), png.ToArray());
                using var entry = zip.CreateEntry("reference/art/" + name).Open();
                entry.Write(png.ToArray());
            }
        }
        var local = await studio.ImportAsync(null, default, projectFolder: folder);
        var zipped = await studio.ImportAsync(null, default, projectZip: Upload(bytes, "book.zip"));
        var source = studio.Source(local.Id);
        Check.That(source.Sha256 == studio.Source(zipped.Id).Sha256 && local.BookId == "at-the-gate" &&
            zipped.HasApprovedArtwork && studio.ProjectImport(local.Id) is { WorldRecords: 1, WorldEvidence: 2, ArtworkPlacements: 4 } &&
            source.Chapters[0].Paragraphs.Single().Text == "Mara heard rain drumming on the roof.",
            "ZIP and directory imports resolve the same source, references, Markdown prose and approved artwork");

        foreach (var project in new[] { local, zipped })
        {
            var receipt = studio.ProjectImport(project.Id)!;
            Check.That(receipt.ArtworkPlacements == 4 && receipt.MissingArchiveReports.SequenceEqual(["output/history/old.md"]) &&
                receipt.References.Any(r => r.Path == "output/history/review.md"),
                "ZIP and directory imports flag missing historical reports and preserve available ones");
        }
        var indexPath = Path.Combine(folder, "index.json");
        File.WriteAllText(indexPath, tree["index.json"].Replace("exports-and-audits", "setting"));
        await Check.ThrowsAsync<InvalidDataException>(() => studio.ImportAsync(null, default, projectFolder: folder),
            "a required reference cannot be skipped because of its directory");
        File.WriteAllText(indexPath, tree["index.json"].Replace("history/old.md", "history/../old.md"));
        await Check.ThrowsAsync<InvalidDataException>(() => studio.ImportAsync(null, default, projectFolder: folder),
            "archive references still require safe relative paths");
        File.WriteAllText(indexPath, tree["index.json"]);

        var earlier = new StudioCitations([new("earlier", "Mara approached.")]);
        var current = new StudioCitations([new("current", source.Chapters[0].Paragraphs.Single().Text)]);
        Check.That(WorldPreparation.ProjectEvidence(source, 1, earlier).Length == 0 &&
            WorldPreparation.ProjectEvidence(source, 2, current).Length == 0 &&
            WorldPreparation.ProjectEvidence(source, 1, current).Single() == new WorldPreparation.ProjectReviewFocus("weather and surroundings", "q1"),
            "world analysis receives a review focus only where the current passage exposes the registered evidence");
        var edition = Directory.CreateDirectory(Path.Combine(root, "placement")).FullName;
        Directory.CreateDirectory(Path.Combine(edition, "assets"));
        File.WriteAllText(Path.Combine(edition, "book.json"), """
            {"formatVersion":19,"characters":[],"scenes":[
               {"id":"arrive","chapter":1,"viewpointId":"source-narrator","passage":"Mara heard rain drumming on the roof."},
               {"id":"watch","chapter":1,"viewpointId":"watcher","passage":"A drop fell."},
               {"id":"other","chapter":1,"viewpointId":"other","passage":"Mara heard rain drumming on the roof. A drop fell."}]}
            """);
        var placements = await ApprovedArtwork.ApplyAsync(Path.Combine(studio.Folder(local.Id), ApprovedArtwork.InputName), edition, default);
        Check.That(placements.Select(item => item.Scene).SequenceEqual(["arrive", "arrive", "watch", "other"]) &&
            placements[1].File == placements[2].File &&
            Directory.EnumerateFiles(Path.Combine(edition, "assets")).Count() == 3,
            "an extra placement uses the same file and only its specified scene even when two passages share the cue");

        File.WriteAllText(Path.Combine(edition, "book.json"), """
            {"formatVersion":19,"characters":[],"scenes":[
               {"id":"arrive","chapter":1,"viewpointId":"source-narrator","passage":"Mara heard rain drumming on the roof. A drop fell."}]}
            """);
        var partial = await ApprovedArtwork.ApplyAsync(Path.Combine(studio.Folder(zipped.Id), ApprovedArtwork.InputName), edition, default);
        var missing = JsonSerializer.Deserialize<ArtworkPlacement[]>(
            JsonSerializer.SerializeToUtf8Bytes(partial.Where(p => p.Reason != null), JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        Check.That(missing is [{ Scene: null, IntendedSceneIds: ["watch"], TargetLabel: "Scene watch" },
                               { Scene: null, IntendedSceneIds: ["other"], TargetLabel: "Scene other" }] &&
            missing[0].File == partial[1].File && partial[1].Scene == "arrive" &&
            placements.All(row => row.IntendedSceneIds == null),
            "a missing shared use and a missing alternate keep their own targets even when both cues appear in the complete book");
        var legacy = JsonSerializer.Deserialize<ArtworkPlacement>(
            """{"file":"old.png","chapter":1,"viewpoint":"Mara","scene":null,"reason":"No match."}""", JsonSerializerOptions.Web)!;
        Check.That(legacy is { IntendedSceneIds: null, TargetLabel: "Mara" } &&
            (legacy with { Viewpoint = null }).TargetLabel == "Complete book" &&
            (legacy with { IntendedSceneIds = ["west", "east"] }).TargetLabel == "Mara · Scenes west, east" &&
            !JsonSerializer.Serialize(legacy, JsonSerializerOptions.Web).Contains("intendedSceneIds"),
            "older placement reports retain their viewpoint labels and serialization shape");

        File.AppendAllText(Path.Combine(folder, "text", "master.md"), "\nA stale index.");
        await Check.ThrowsAsync<InvalidDataException>(() => studio.ImportAsync(null, default, projectFolder: folder),
            "a stale project checksum cannot stage a manuscript");
        using var unsafeBytes = new MemoryStream();
        using (var zip = new ZipArchive(unsafeBytes, ZipArchiveMode.Create, leaveOpen: true))
            Write(zip, "../index.json", tree["index.json"]);
        await Check.ThrowsAsync<InvalidDataException>(() => studio.ImportAsync(null, default, projectZip: Upload(unsafeBytes, "book.zip")),
            "an archive path cannot escape the project folder");
        Check.That(studio.Projects().Count() == 3, "failed imports leave no open projects");
        if (authoredProject is null) return;

        var authored = await studio.ImportAsync(null, default, projectFolder: authoredProject);
        var authoredSource = studio.Source(authored.Id);
        var report = studio.ProjectImport(authored.Id)!;
        Check.That(authoredSource.Chapters.Count > 10 && authored.HasApprovedArtwork && authored.CastDigest is not null &&
            report.WorldRecords > 0 && report.WorldEvidence > 0 && report.ArtworkPlacements > authoredSource.Chapters.Count,
            "the configured authored project imports its complete manuscript, cast, world evidence and story artwork");
        var cast = await CastPackage.LoadAsync(Path.Combine(studio.Folder(authored.Id), PersonalUploadInput.CastPackage),
            authored.CastDigest!, default);
        if (published != null) CastIdentityChecks.CheckEdition(cast, published.Current("gold-rush"));
        if (editionPath != null && File.Exists(Path.Combine(editionPath, "authoring", "adaptation.json")))
            await ResponseApprovalChecks.CheckAdaptationAsync(cast, authoredSource, editionPath);
        cast.WriteIdentities(studio.Folder(authored.Id), authoredSource, default);
        var identities = FullBookCompiler.ReadCastIdentities(studio.Folder(authored.Id), authoredSource);
        var draft = ParticipantAnalysis.Enrich(cast.BindProfiles(FullBookCompiler.CreateDraft(authoredSource,
            new(authored.Title, "Author not listed", "", []), register: identities)), authoredSource);
        var compiled = Path.Combine(root, "authored-edition");
        var playable = draft.Scenes.Select(scene => scene.Viewpoint).Distinct(StringComparer.Ordinal).ToArray();
        EditionCompiler.Write(compiled, authored.BookId, "1.0.0", authored.Title, "Author not listed", draft, authoredSource, playable);
        var compiledBook = Path.Combine(compiled, "book.json");
        var before = SHA256.HashData(await File.ReadAllBytesAsync(compiledBook));
        await studio.RestoreArtworkRoutesAsync(authored, authoredSource with { Sha256 = new string('0', 64) }, compiled, default);
        var after = SHA256.HashData(await File.ReadAllBytesAsync(compiledBook));
        Check.That(before.SequenceEqual(after),
            "a different manuscript cannot inherit the prior illustrated routes");
        await studio.RestoreArtworkRoutesAsync(authored, authoredSource, compiled, default);
        await cast.ApplyAsync(compiled, default);
        var artwork = await ApprovedArtwork.ApplyAsync(Path.Combine(studio.Folder(authored.Id), ApprovedArtwork.InputName), compiled, default);
        var (editionBook, package) = BookCatalog.LoadEditionFolder(compiled);
        var book = package.Book;
        var pictures = ProjectPictures(authoredProject);
        Check.That(report.ArtworkPlacements == pictures.Count, "the project receipt accounts for every registered placement");
        VerifyPictures(pictures, compiled, editionBook, artwork);
        CompleteEditionCoverage.Verify(compiled, package, authoredSource, draft, illustrated: false);
        var playtest = await EditionPlaytest.RunAsync(package, draft, default, authoredSource, identities);
        var openings = PovChoices.ForOpening(book, editionBook.Scene(book.StartScene)).Count();
        Check.That(playtest.RoutesCompleted == openings,
            "the Studio playtest can finish every generated and restored opening");
        Console.WriteLine($"Studio finished all {openings} routes in the newly compiled edition.");
        if (studio.Relationships(authored.Id) is { } relationships)
        {
            var records = relationships.Records;
            var review = new ResponseReview(relationships);
            var sites = records.SelectMany(record => review.Sites(draft, record))
                .Where(site => site.InPeriod).ToList();
            var scenes = draft.Scenes.ToDictionary(s => (s.Viewpoint, s.Order));
            int witnessed = sites.Count(s => scenes[(s.SubjectRole, s.Order)].Participants
                .Any(p => p.PersonId == s.ActorRole && p.ObservesActions));
            Console.WriteLine($"Response review: {sites.Count} choices within scope, {witnessed} with direct observation.");
            var path = Path.Combine(compiled, "authoring", CastRelationshipReport.FileName);
            Check.That(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(Path.Combine(studio.Folder(authored.Id),
                CastRelationshipReport.FileName))), "compiled evidence is identical to the private import review");
            Console.WriteLine($"Relationships: {records.Count} periods, {records.Select(r => r.ActorId).Distinct().Count()} actors, " +
                $"{records.Sum(r => r.Levels.Count)} ratings, {records.Count(r => r.SubjectId == null)} unresolved subjects, " +
                $"{relationships.Findings.Count} findings.");
            foreach (var group in records.Where(r => r.FromChapter != null).GroupBy(r => r.Actor).Take(10))
                Console.WriteLine($"{group.Key}: {string.Join(", ", group.Select(r => r.Period))}");
            foreach (var message in relationships.Findings.Take(4)) Console.WriteLine(message);
        }
        var baseline = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending).OrderBy(s => s.Chapter).ToArray();
        Check.That(baseline.Length == authoredSource.Chapters.Count && baseline[0].Insets is { Count: > 0 } &&
            baseline[^1].Insets is { Count: > 0 } && book.Characters.Count > 2 && artwork.All(item => item.Scene != null),
            "the imported manuscript compiles with multiple viewpoints and artwork attached to opening and later passages");
        Console.WriteLine($"{authored.Title}: {authoredSource.Chapters.Count} chapters, {report.CastProfiles} profiles, " +
            $"{report.WorldRecords} world records, {report.WorldEvidence} passage matches, " +
            $"{artwork.Count(item => item.Scene != null)}/{report.ArtworkPlacements} artwork placements matched.");
    }

    // Read the authored register independently. Comparing two copies of the
    // staged ZIP would miss an import that dropped every alternate viewpoint.
    internal static IReadOnlyList<ApprovedArtwork.Picture> ProjectPictures(string folder)
    {
        using var files = BookProjectFiles.FromDirectory(Path.GetFullPath(folder));
        JsonElement Read(string path)
        {
            using var stream = files.Get(path, 4 * 1024 * 1024).Open();
            return JsonSerializer.Deserialize<JsonElement>(stream);
        }
        var index = Read(Read("index.json").GetProperty("registers").GetProperty("artwork").GetString()!);
        var pictures = new List<ApprovedArtwork.Picture>();
        string Digest(string path)
        {
            using var stream = files.Get(path, ApprovedArtwork.MaximumImageBytes).Open();
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        if (index.TryGetProperty("cover", out var cover) && cover.GetString() is { } path)
            pictures.Add(new(Path.GetFileName(path), Digest(path)));
        foreach (var plate in index.GetProperty("chapterPlates").EnumerateArray())
        {
            var image = plate.GetProperty("image").GetString()!;
            pictures.Add(new(Path.GetFileName(image), Digest(image), plate.GetProperty("chapter").GetInt32(),
                plate.TryGetProperty("viewpoint", out var pov) ? pov.GetString() : null));
        }
        var register = index.GetProperty("insetPlacements").GetString()!;
        foreach (var inset in Read(register).GetProperty("insets").EnumerateArray())
        {
            var image = BookProjectFiles.RelativeTo(register, inset.GetProperty("image").GetString()!);
            var manuscript = inset.TryGetProperty("sourceLine", out var line) && line.ValueKind == JsonValueKind.Number;
            var primary = new ApprovedArtwork.Picture(Path.GetFileName(image), Digest(image), inset.GetProperty("chapter").GetInt32(),
                inset.TryGetProperty("viewpoint", out var pov) ? pov.GetString() : null,
                inset.GetProperty("afterText").GetString(), inset.GetProperty("alt").GetString(),
                inset.TryGetProperty("side", out var side) ? side.GetString() : null,
                manuscript ? null : inset.GetProperty("sceneIds").EnumerateArray().Select(id => id.GetString()!).ToArray());
            pictures.Add(primary);
            if (inset.TryGetProperty("alsoShow", out var additional))
                foreach (var use in additional.EnumerateArray())
                    pictures.Add(primary with { SceneIds = [use.GetProperty("sceneId").GetString()!],
                        AfterText = use.GetProperty("afterText").GetString(), Viewpoint = null });
        }
        return pictures;
    }

    internal static string VerifyPictures(IReadOnlyList<ApprovedArtwork.Picture> pictures, string edition,
        PublishedBook published, IReadOnlyList<ArtworkPlacement> results)
    {
        var book = published.Book;
        var failed = results.Where(p => p.Scene == null || p.Reason != null).ToArray();
        Check.That(failed.Length == 0, $"{failed.Length}/{pictures.Count} placements failed. " +
            string.Join(", ", failed.Take(3).Select(p => $"{p.File} ({p.Reason})")));
        var expected = pictures.Select(p => "approved-" + p.File).ToHashSet(StringComparer.Ordinal);
        var references = book.Scenes.SelectMany(s => (s.Insets ?? []).Select(i => i.File).Append(s.Image))
            .Append(book.Cover).OfType<string>().Where(f => f.StartsWith("approved-", StringComparison.Ordinal)).ToArray();
        Check.That(references.Length == pictures.Count && expected.SetEquals(references) &&
            expected.IsSubsetOf(book.PublicImages()) && results.Count == pictures.Count &&
            results.DistinctBy(r => (r.File, r.Scene)).Count() == results.Count,
            "each registered use has its own public placement and matching receipt");
        var targets = new HashSet<string>(StringComparer.Ordinal);
        var names = book.Characters.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
        var verified = new List<object>(pictures.Count);
        foreach (var (picture, recorded) in pictures.Zip(results))
        {
            var name = "approved-" + picture.File;
            Check.That(recorded.File == picture.File, $"the placement receipt matches {name}");
            using var asset = File.OpenRead(Path.Combine(edition, "assets", name));
            var digest = Convert.ToHexString(SHA256.HashData(asset));
            Check.That(digest == picture.Sha256 && recorded.Chapter == picture.Chapter,
                $"image bytes and chapter match the project for {picture.File}");
            var scene = recorded.Scene == "cover" ? null : book.FindScene(recorded.Scene!);
            if (picture.Chapter == null)
                Check.That(recorded.Scene == "cover" && book.Cover == name, $"cover {name} has the correct placement");
            else
            {
                var target = scene ?? throw new InvalidDataException($"Missing scene for {name}.");
                var validRole = picture.Viewpoint is { } role
                    ? role.Equals(target.ViewpointId, StringComparison.OrdinalIgnoreCase) ||
                        role.Equals(names.GetValueOrDefault(target.ViewpointId), StringComparison.OrdinalIgnoreCase)
                    : picture.SceneIds is null ? target.ViewpointId == FullBookCompiler.BaselineId :
                        target.ViewpointId != FullBookCompiler.BaselineId;
                Check.That(target.Chapter == picture.Chapter && validRole &&
                    (picture.SceneIds == null || picture.SceneIds.Contains(target.Id, StringComparer.Ordinal)),
                    $"chapter and viewpoint match the authored register for {name} at {target.Id}");
                if (picture.AfterText == null)
                    Check.That(target.Image == name, $"chapter plate {name} is attached to {target.Id}");
                else
                {
                    targets.Add(target.Id);
                    var inset = target.Insets?.SingleOrDefault(i => i.File == name);
                    Check.That(inset != null && inset.AfterText == picture.AfterText && inset.Sha256 == digest &&
                        inset.Alt == picture.Alt && inset.Side == (picture.Side ?? "right"),
                        $"exact citation, description, side and reviewed bytes match {name} at {target.Id}");
                }
            }
            verified.Add(new { recorded, Role = scene?.ViewpointId, picture.AfterText, picture.Alt, picture.Side, digest });
        }
        var opened = CheckIllustratedRoutes(published, targets);
        Console.WriteLine($"Verified {expected.Count} files across {pictures.Count} placements. " +
            $"{pictures.Count(p => p.Chapter != null && p.AfterText == null)} plates, " +
            $"{pictures.Count(p => p.AfterText != null && p.SceneIds == null)} manuscript insets and " +
            $"{pictures.Count(p => p.SceneIds != null)} alternate insets. {opened} opening choices after route restoration.");
        return ManuscriptCast.Hash(verified);
    }

    private static int CheckIllustratedRoutes(PublishedBook edition, IReadOnlySet<string> targets)
    {
        var book = edition.Book;
        var start = edition.StartReading(null);
        var openings = PovChoices.ForOpening(book, edition.Scene(start.SceneId)).ToDictionary(x => x.Person.Id, x => x.Action);
        foreach (var route in targets.GroupBy(id => edition.Scene(id).ViewpointId))
        {
            Check.That(openings.ContainsKey(route.Key), $"an opening choice reaches the illustrated route for {route.Key}");
            var pending = route.ToHashSet(StringComparer.Ordinal);
            var queue = new Queue<Reading>();
            queue.Enqueue(StoryEngine.Apply(book, start, openings[route.Key].Id));
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (pending.Count > 0 && queue.TryDequeue(out var state))
            {
                var scene = edition.Scene(state.SceneId);
                Check.That(scene.ViewpointId == route.Key, $"remain on the illustrated route for {route.Key}");
                if (!visited.Add(scene.Id)) continue;
                if (pending.Remove(scene.Id))
                {
                    var preview = PreviewNavigation.Open(edition, state);
                    var visible = Enumerable.Range(0, SourceReading.FinalPart(edition, preview) + 1)
                        .SelectMany(part => PassageLayout.InsetsForPart(edition, preview, part))
                        .ToDictionary(i => i.File, StringComparer.Ordinal);
                    var text = preview.Moments[^1].Text;
                    Check.That(scene.Insets!.All(i => visible.TryGetValue(i.File, out var shown) &&
                        text.AsSpan(0, shown.End).EndsWith(i.AfterText, StringComparison.Ordinal)),
                        $"the reader shows every inset once at its cue at {scene.Id}");
                }
                if (pending.Count == 0 || scene.Ending) continue;
                foreach (var action in StoryEngine.Available(book, state).Where(a => a.To != null && !visited.Contains(a.To) &&
                    edition.Scene(a.To).ViewpointId == route.Key).DistinctBy(a => a.To))
                    queue.Enqueue(StoryEngine.Apply(book, state, action.Id));
            }
            Check.That(pending.Count == 0, $"unreachable illustrations for {route.Key} at {string.Join(", ", pending.Take(3))}");
        }
        return openings.Count;
    }

    private static FormFile Upload(MemoryStream stream, string name)
    {
        stream.Position = 0;
        return new(stream, 0, stream.Length, "file", name);
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var output = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        output.Write(text);
    }
}
