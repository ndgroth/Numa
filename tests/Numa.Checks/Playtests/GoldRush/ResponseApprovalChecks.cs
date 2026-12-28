using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.Core;
using Numa.Web.Services;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class ResponseApprovalChecks
{
    private sealed class Offline : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task, string prompt, object input, int maxTokens,
            CancellationToken token = default) => throw new InvalidOperationException("The response review must run offline.");
    }

    private static async Task CheckStudioAsync(string root, string file, string digest, StudioDraft draft, ImportedBook source)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["Numa:Studio:Path"] = Path.Combine(root, "studio");
        builder.Services.AddSingleton<IStoryProvider>(new Offline());
        builder.Services.AddSingleton<StudioWorkspace>();
        using var host = builder.Build();
        var workspace = host.Services.GetRequiredService<StudioWorkspace>();
        var id = Guid.NewGuid();
        var folder = Directory.CreateDirectory(workspace.Folder(id)).FullName;
        var original = new StudioProject(id, "Dinner", "Author", "dinner", "1.0", "1920", "Leo", "party.md",
            2, 2, 2, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N")) { CastDigest = digest };
        var voice = new ManuscriptVoice { Language = "English", NarrativeStance = "Third person", Rhythm = "Short sentences",
            Diction = "Plain words", Dialogue = "Direct speech", Imagery = "Domestic objects" };
        void Write(string name, object value) => File.WriteAllBytes(Path.Combine(folder, name),
            JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
        Write("source.json", source);
        Write("project.json", original);
        Write(Path.GetFileName(workspace.DraftPath(original)), draft with { Voice = voice });
        File.Copy(file, Path.Combine(folder, PersonalUploadInput.CastPackage));
        await workspace.EditAsync(id, original.Draft!, current => current, default);
        var initial = workspace.Project(id);
        var page = new ResponseModel(workspace) { Cause = 0, Repair = 5, Opportunity = 3,
            Trait = "generosity", Passage = "Anne fetched his coat." };
        Check.That(page.OnGet(id, 0, 2) is Microsoft.AspNetCore.Mvc.RazorPages.PageResult &&
            page.CanSee && page.Effects.Count == 4 && page.Causes.Any(c => c.Value == "0"),
            "an older workspace recovers private evidence and exposes witnessed choices");
        var hash = ResponseReview.Hash(workspace.Relationships(id)!.Records.Single());
        var result = await page.OnPostAsync(id, 0, 2, initial.Draft!, hash, "approve", null, default);
        Check.That(result is RedirectToPageResult, "the Studio form can approve a response. " + page.Error);
        var built = workspace.Project(id);
        var response = workspace.Draft(built).ApprovedResponses.Single();
        Check.That(workspace.PlaytestReport(built)?.Responses is {Compiled:1,Trials:[{Status:"observed",Opportunity:true}]},
            "a real opening, observed reply, reload and follow-up underpin relationship coverage");
        Check.That(built.Build != null && built.Build != initial.Build &&
            StoryPackage.Load(workspace.BuildPath(built)).Book.Responses?.Single().Id == response.Id,
            "approval produced a verified unpublished build");
        var rejected = new ResponseModel(workspace) { Cause = 0, Opportunity = 4,
            Trait = "caution", Passage = "Anne waited at the door." };
        await rejected.OnPostAsync(id, 0, 2, built.Draft!, hash, "approve", null, default);
        Check.That(rejected.Error != null && workspace.Project(id).Build == built.Build && workspace.Project(id).Draft == built.Draft,
            "locking the only independent way forward leaves the previous build current");
        var withdraw = new ResponseModel(workspace);
        Check.That(await withdraw.OnPostAsync(id, 0, null, initial.Draft!, hash, "withdraw", response.Id, default)
            is ObjectResult { StatusCode: 409 }, "a stale tab cannot withdraw an approval");
        result = await new ResponseModel(workspace).OnPostAsync(id, 0, null, built.Draft!, hash, "withdraw", response.Id, default);
        var restored = workspace.Project(id);
        Check.That(result is RedirectToPageResult && restored.Build != built.Build && restored.Published == null &&
            StoryPackage.Load(workspace.BuildPath(restored)).Book.Responses == null,
            "withdrawal rebuilds without the response and leaves publication alone");
    }

    // Trial only. The proposed addition lives in the disposable test edition.
    internal static async Task CheckAdaptationAsync(CastPackage cast, ImportedBook source, string editionPath)
    {
        await using var stream = File.OpenRead(Path.Combine(editionPath, "authoring", "adaptation.json"));
        using var document = await JsonDocument.ParseAsync(stream);
        var archive = document.RootElement;
        // The old adaptation describes the original PDF. The publication
        // refresh records the Markdown source used by the current edition.
        using var refresh = JsonDocument.Parse(await File.ReadAllBytesAsync(
            Path.Combine(editionPath, "authoring", "publication-refresh.json")));
        Check.That(refresh.RootElement.GetProperty("manuscriptSha256").GetString() == source.Sha256,
            "the refreshed edition and current manuscript agree");
        var draft = cast.BindProfiles(archive.GetProperty("draft").Deserialize<StudioDraft>(StudioWorkspace.Json)!);
        var review = new ResponseReview(cast.Relationships);
        var karla = cast.RelationshipAt("karla-reich", "max-morrow", 83)!;
        var site = review.Sites(draft, karla).Single(s => s.Chapter == 83 && s.Choice == 2 && s.InPeriod);
        const string proposal = "“There,” Karla said to Nina. “He does know where to look.”";
        draft = review.Approve(draft, karla, site, site, null, null, "dismissiveness", proposal, null, true);
        review.Validate(draft);
        var trial = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(editionPath, "book.json")))!.AsObject();
        // A response needs at least 24. Newer world fragments can rely on later features.
        trial["formatVersion"] = Math.Max(24, trial["formatVersion"]!.GetValue<int>());
        trial["responses"] = JsonSerializer.SerializeToNode(ResponseReview.Compile(draft), JsonSerializerOptions.Web);
        var fragments = Directory.GetFiles(Path.Combine(editionPath, "world"), "*.json").Order()
            .Select(path => (Path.GetFileName(path), File.ReadAllBytes(path))).ToArray();
        var book = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(trial),
            await File.ReadAllBytesAsync(Path.Combine(editionPath, "world.json")), fragments);
        var action = book.Book.Responses!.Single();
        var state = book.StartReading("as-" + site.SubjectRole);
        for (var step = 0; state.SceneId != action.Cause.SceneId && step < 93; step++)
        {
            var next = StoryEngine.Available(book.Book, state).First(a => a.To != null && a.To != state.SceneId &&
                a.Id.StartsWith(state.SceneId + ".choice.", StringComparison.Ordinal));
            state = StoryEngine.Apply(book.Book, state, next.Id);
        }
        var observed = StoryEngine.Apply(book.Book, state, action.Cause.ActionId);
        var control = StoryEngine.Apply(book.Book, state, EditionCompiler.RouteChoiceId(state.SceneId, 1));
        Check.That(observed.Turns[^1].Passage.EndsWith(proposal, StringComparison.Ordinal) &&
            observed.Turns[^1].Speech?.Count(s => s.CharacterId == action.ActorId &&
                s.Start >= observed.Turns[^1].Passage.Length - proposal.Length) == 2 &&
            !control.Turns[^1].Passage.Contains(proposal) && observed.SceneId == control.SceneId,
            "only the glance at the plate receives the proposed response in the temporary edition");
        Console.WriteLine("Passed a private chapter 83 response trial with current profiles and the archived Nika adaptation.");
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("reviewed-response-");
        try
        {
            const string opening = "Anne watched Leo tap the glass. The guests kept talking.";
            const string next = "Anne watched Leo look towards the door.";
            var first = new StudioEvidence("first", opening);
            var later = new StudioEvidence("later", next);
            var source = new ImportedBook("party.md", "source", 2, [
                new(1, "The signal", [new("first", 1, 1, opening)]),
                new(2, "Another dinner", [new("later", 2, 2, next)])], []);
            SceneChoice Choice(string label, string result, bool local = false) => new(label, result, "", null, null, "", "") { Local = local };
            AdaptedScene Scene(int n, StudioEvidence evidence, List<SceneChoice> choices) =>
                new(n, n, "guest", "Dinner", "Parlour", evidence.Quote, ["host"], [], [evidence], [], choices)
                { Participants = [new("host", true, null, [evidence]) { HearsSpeech = true, CanConverse = true }] };
            var original = new StudioDraft(new("1920", "Parlour", ["The host sees the guests out."], [], [first]),
                [new("guest", "Leo", [], "A guest.", "", "", [first]), new("host", "Anne", [], "The host.", "", "", [first])],
                [Scene(1, first, [Choice("Tap the glass", "Leo tapped twice."), Choice("Leave the glass alone", "He let go.")]),
                Scene(2, later, [Choice("Look towards the door", "Leo looked up.", true),
                    Choice("Take the offered coat", "Leo took the coat."),
                    Choice("Stay for dinner", "He took his seat."),
                    Choice("Explain the signal", "Leo shook his head and pointed to the broken glass.", true)])]);
            const string generous = "Anne brought him his coat.";
            const string cautious = "Anne put her hand on the door but waited for a nod.";
            async Task<PublishedBook> Compile(string version, string level)
            {
                var folder = root.CreateSubdirectory(version).FullName;
                var file = Path.Combine(folder, "cast.zip");
                using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
                {
                    using (var person = new StreamWriter(zip.CreateEntry("leo/profile.md").Open())) person.WriteLine("# Leo");
                    using var host = new StreamWriter(zip.CreateEntry("anne/profile.md").Open());
                    host.Write($"""
                        # Anne

                        ## Interaction with Leo

                        | Trait | Level in the cited scenes |
                        | --- | --- |
                        | Generosity | {level} |
                        | Caution | Moderate |
                        | Suspicion | Unknown |

                        **Motive and limits**  PRIVATE motive from the author.
                        **Reader choices**  PRIVATE editorial proposal.

                        ## Motivation and behaviour
                        [Chapter 2](party.md#later)
                        """);
                }
                var digest = await CastPackage.ValidateAndIndexAsync(file, default);
                if (version == "1.0.0") await CheckStudioAsync(root.FullName, file, digest, original, source);
                var cast = await CastPackage.LoadAsync(file, digest, default);
                var record = cast.RelationshipAt("anne", "leo", 2)!;
                var draft = cast.BindProfiles(original);
                var review = new ResponseReview(cast.Relationships);
                var sites = review.Sites(draft, record);
                var overlap = new ResponseReview(new(1, [record, record with { Period = "Ch. 2", FromChapter = 2, ToChapter = 2 }], []));
                Check.That(!overlap.Sites(draft, record).Any(s => s.InPeriod),
                    "overlapping evidence must be resolved before approving a response");
                var cue = sites.Single(s => s.Order == 1 && s.Choice == 1);
                var reply = sites.Single(s => s.Order == 2 && s.Choice == 1);
                var opportunity = sites.Single(s => s.Order == 2 && s.Choice == 2);
                var repair = sites.Single(s => s.Order == 2 && s.Choice == 4);
                var uncited = draft with { Scenes = [draft.Scenes[0], draft.Scenes[1] with { Participants = [] }] };
                Check.Throws<InvalidDataException>(() => review.Approve(uncited, record, reply, reply, null,
                    null, "caution", cautious, null, false), "presence alone cannot establish attention");
                Check.Throws<InvalidDataException>(() => review.Approve(uncited, record, reply, reply, null,
                    null, "caution", cautious, null, false, observation: first), "an unrelated passage cannot establish attention");
                var explicitCue = review.Approve(uncited, record, reply, reply, null,
                    null, "caution", cautious, null, false, observation: later);
                Check.That(ResponseReview.Compile(explicitCue)!.Single().NoticesCue,
                    "a cited sightline is limited to the approved action");
                Check.Throws<InvalidDataException>(() => review.Approve(draft, record, opportunity, reply, null,
                    null, "caution", cautious, null, false), "an advancing action cannot trigger a later reply in the same scene");
                Check.That(!cue.InPeriod && reply.InPeriod && cast.RelationshipAt("anne", "leo", 1) == null,
                    "an earlier observation cannot extend a cited trait into an earlier chapter");
                Check.Throws<InvalidDataException>(() => review.Approve(draft, record, cue, reply, null,
                    null, "suspicion", generous, null, false), "unknown evidence cannot rank a response");
                Check.Throws<InvalidDataException>(() => review.Approve(draft, record, cue, reply, null,
                    null, "caution", record.MotiveAndLimits, null, false), "the private motive cannot become dialogue");
                draft = review.Approve(draft, record, cue, reply, repair, opportunity, "generosity", generous, null, false);
                draft = review.Approve(draft, record, cue, reply, repair, null, "caution", cautious, null, false);
                draft = JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(draft, StudioWorkspace.Json),
                    StudioWorkspace.Json)!;
                review.Validate(draft);
                Check.Throws<InvalidDataException>(() => review.Validate(draft with
                {
                    ApprovedResponses = [draft.ApprovedResponses[0] with { Strength = 4 }]
                }), "an imported approval cannot overwrite the verified trait rating");
                var output = Path.Combine(folder, "edition");
                EditionCompiler.Write(output, "dinner", version, "Dinner", "Author", draft, source, ["guest"]);
                await cast.ApplyAsync(output, default);
                Check.That(!File.ReadAllText(Path.Combine(output, "book.json")).Contains("PRIVATE"),
                    "only approved responses reach the playable package");
                return new BookCatalog(output).Current("dinner");
            }
            var before = await Compile("1.0.0", "High");
            var after = await Compile("1.0.1", "Low");
            static Reading Cue(PublishedBook book) => StoryEngine.Apply(book.Book, book.StartReading("as-guest"), "role.guest.1.choice.1");
            static Reading Answer(PublishedBook book, Reading cue) => StoryEngine.Apply(book.Book, cue, "role.guest.2.choice.1");
            var previous = Cue(before);
            var current = Cue(after);
            var firstReply = Answer(before, previous);
            var laterReply = Answer(after, current);
            const string offer = "role.guest.2.choice.2";
            Check.That(previous.Turns[^1].Passage == current.Turns[^1].Passage &&
                firstReply.Turns[^1].Passage.Contains(generous) && laterReply.Turns[^1].Passage.Contains(cautious) &&
                StoryEngine.Available(before.Book, firstReply).Any(a => a.Id == offer) &&
                StoryEngine.Available(after.Book, laterReply).All(a => a.Id != offer) &&
                Answer(before, previous).Turns[^1].Passage == firstReply.Turns[^1].Passage,
                "a reviewed rating edit changes the later offer in the new edition only");
            var corrected = StoryEngine.Apply(before.Book, firstReply, "role.guest.2.choice.4");
            Check.That(StoryEngine.Available(before.Book, corrected).All(a => a.Id != offer),
                "clarifying the signal withdraws the offer");
            Console.WriteLine("Passed Studio approval, private evidence, profile-only rebuild, earned offer and correction.");
        }
        finally { root.Delete(recursive: true); }
    }
}
