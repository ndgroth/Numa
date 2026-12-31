using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Numa.Core;
using Numa.Web.Services;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Checks;

internal static partial class StudioConversationChecks
{
    private const string Anchor = "Two pilots leaned over the chart.";
    private const string First = "Is the channel clear?";
    private const string Reply = "I promise to check.";
    private const string Dialogue = $"\"{First}\" Rue asked. \"{Reply}\" Jules replied. ";
    private const string Later = "Jules pocketed the compass.";

    private static (StudioDraft Draft, ImportedBook Source) Harbour(string dialogue = Dialogue)
    {
        var cue = new StudioEvidence("chart", Anchor);
        var source = new ImportedBook("harbour.md", "hash", 1,
            [new(1, "The tide", [new("chart", 1, 1, dialogue + Anchor + " " + Later)])], []);
        SceneParticipant Pilot(string id) => new(id, true, null, [cue]) { CanConverse = true, HearsSpeech = true };
        var draft = new StudioDraft(new("1932", "Harbour", ["Tugs leave at high tide."], [], [cue]),
            [new("observer", "Dana", [], "A passenger.", "", "", [cue]),
             new("pilot", "Rowan Cole", ["Rue"], "A pilot.", "", "", [cue]),
             new("mate", "Jules", [], "A navigator.", "", "", [cue])],
            [new(10, 1, "observer", "High water", "Harbour", Anchor, ["pilot", "mate"], [], [cue], [],
                [new("Leave the dock", "Dana left the dock.", "", null, null, "", ""),
                 new("Board the launch", "Dana boarded the launch.", "", null, null, "", "")])
                { Participants = [Pilot("mate"), Pilot("pilot")] }]);
        return (draft, source);
    }

    internal static async Task RunAsync()
    {
        var (draft, source) = Harbour();
        var review = new ConversationReview(source);
        var site = review.Scan(draft).Sites.Single();
        Check.That(site.First.Id == "pilot" && site.Second.Id == "mate" && site.Lines is { Opening: First, Reply: Reply } &&
            !site.Lines.Excerpt.Contains(Later), "resolve local aliases and preserve source order only up through the anchor");
        var scene = draft.Scenes[0];
        ConversationScan With(AdaptedScene edited) => review.Scan(draft with { Scenes = [edited] });
        Check.That(With(scene with { Viewpoint = FullBookCompiler.BaselineId }).Sites.Count == 0 &&
            With(scene with { Present = ["pilot", "observer"] }).Sites.Count == 0 &&
            With(scene with { Participants = [scene.Participants[0], scene.Participants[1] with { CanConverse = false }] }).Gaps.Count == 1,
            "exclude the baseline, the viewpoint, absent and silent participants");
        Check.That(With(scene with { Chapter = 2 }).Sites.Count == 0 &&
            With(scene with { Passage = Later }).Sites.Count == 0 &&
            With(scene with { Participants = [scene.Participants[0], scene.Participants[1] with { Evidence = [new("chart", Later)] }] }).Sites.Count == 0,
            "require an exact shared anchor and locally supported speakers");
        Check.That(With(scene with { Passage = Anchor + " IS THE CHANNEL CLEAR!" }).Sites.Single() is
            { Lines: null, AlreadyVisible: true }, "do not duplicate words already on the page");
        var ambiguous = draft with { Cast = [.. draft.Cast, new("captain", "Rue", [], "Captain.", "", "", scene.Evidence)] };
        var (other, otherSource) = Harbour($"\"{First}\" Rue asked. \"Perhaps.\" \"{Reply}\" Jules replied. ");
        Check.That(review.Scan(ambiguous).Sites.Single().Lines == null &&
            new ConversationReview(otherSource).Scan(other).Sites.Single().Lines == null,
            "ambiguous names and unassigned intervening dialogue cannot supply a pair");
        Console.WriteLine("Passed Studio conversation discovery, citations, presence, attribution and repetition checks.");
        ContextChecks();
        ApprovalChecks();
        ManuscriptChecks();
        await WorkflowAsync();
    }

    private static void ManuscriptChecks()
    {
        var (draft, source) = Harbour();
        var scene = draft.Scenes[0] with { Participants = [] };
        draft = draft with { Scenes = [scene] };
        var full = draft with { IncludesCompleteSource = true };
        var one = new ManuscriptDialogue(full, source).Scan().Single().Reply.Opportunity!;
        var split = source with { Chapters = [new(1, "Tide", [new("question", 1, 1, "“When?” Rue asked."),
            new("answer", 2, 2, "  “At dawn,” Jules replied.")])] };
        var two = new ManuscriptDialogue(full, split).Scan().Single().Reply.Opportunity!;
        Check.That(one.Speaker == "pilot" && one.Respondent == "mate" && Dialogue[one.Start..one.End] == one.Original &&
            one.AfterQuote == "\"Is the channel clear?\" Rue asked." && two.ParagraphId == "question" &&
            two.AfterQuote == null && two.Start == two.Cut + 4 && two.Original == "“At dawn,”" &&
            new ManuscriptDialogue(draft, source).Scan().Single().Reply.Reason != null,
            "identify one exact reply within a paragraph or across an indented paragraph break");
        var cast = draft.Cast;
        var identities = draft with
        {
            Cast = [.. cast, cast[1] with { Id = "title", Name = "Captain Rue", Aliases = [] },
                cast[2] with { Id = "captain", Name = "The captain", Aliases = [] }],
            CastIdentities = new(1, [], [new("title", "Captain Rue", null, "unmatched"),
                new("pilot", "Rowan Cole", "pilot-person", "bound"), new("mate", "Jules", "mate-person", "bound"),
                new("captain", "The captain", null, "scoped", new Dictionary<int, string> {
                    [1] = "pilot-person", [2] = "mate-person" })], [], [])
        };
        var names = new DialogueIdentityIndex(identities);
        Check.That(names.At(1).Identify("Rue") == "pilot" && names.At(1).Identify("The captain") == "pilot" &&
            names.At(2).Identify("The captain") == "mate", "resolve scoped identities without short names from unmatched labels");
        var competitor = identities with { Cast = identities.Cast.Select(p => p.Id == "title" ?
            p with { Name = "Alex Rue" } : p).ToList() };
        Check.That(new DialogueIdentityIndex(competitor).At(1).Identify("Rue") == null &&
            new ParticipationImport(identities, source).AlreadyRepresented(scene, "captain"),
            "a genuine surname collision stays ambiguous and a second label cannot add a duplicate person");
        var later = source with { Chapters = [new(1, "Tide", [new("chart", 1, 1, Anchor + " " + Dialogue)])] };
        Check.That(new ManuscriptDialogue(draft, later).Scan().Single().Placements.Count == 0,
            "later lines appear only as manuscript references");
        var reserved = draft with { Scenes = [scene with { Participants = [
            new("pilot", false, null, scene.Evidence)] }] };
        Check.That(new ManuscriptDialogue(reserved, source).Scan().Single().Placements.Count == 0 &&
            new ManuscriptDialogue(draft with { Scenes = [scene with { Viewpoint = "pilot" }] }, source)
                .Scan().Single().Placements.Count == 0, "protect existing roles and exclude the viewpoint");
        var (_, probable) = Harbour("Rue paused. “When?” she asked. “At dawn,” Jules said. ");
        var match = new ManuscriptDialogue(draft, probable);
        Check.That(new ManuscriptDialogue(full, probable).Scan().Single().Reply.Opportunity == null,
            "inference cannot create a playable reply");
        var row = match.Scan().Single();
        var fixedDraft = match.Confirm(row.Placements.Single());
        Check.That(!row.Pair.Explicit && row.Pair.Opening.Cue == SpeakerCue.Pronoun &&
            fixedDraft.Scenes.Single().Participants.All(p => p.CanConverse && !p.ObservesActions && !p.HearsSpeech &&
                p.Evidence.All(e => !e.Quote.Contains(Later))) && fixedDraft.ApprovedConversations == null &&
            new ConversationReview(probable).Scan(fixedDraft).Sites.Count == 1,
            "only a confirmed local inference supplies a role without disclosing later evidence or approving dialogue");
        Console.WriteLine("Passed chapter identities, future dialogue isolation, protected roles and editorial confirmation.");
    }

    private static void ContextChecks()
    {
        var (draft, source) = Harbour();
        var later = new StudioEvidence("chart", Later);
        var current = new ProfilePhase(1, "Wary", new("chart", First))
        {
            Outlook = new(Objective: "Keep the channel open.", Intention: "Consult the mate.",
                Boundary: "Never sail blind.", Secret: "PRIVATE cargo.", Commitment: "Return by noon.")
        };
        var pilot = draft.Cast[1] with { Phases = [
            new(1, "Unsure", new("chart", "Is the channel")), current,
            new(1, "Convinced", later), new(1, "Invalid", new("chart", "No such words.")),
            new(2, "Future", new("harbour", "The tow arrived."))] };
        var guided = draft with { Cast = [draft.Cast[0], pilot, draft.Cast[2]] };
        var review = new ConversationReview(source with { Chapters = [.. source.Chapters,
            new(2, "The tow", [new("harbour", 1, 1, "The tow arrived.")])] });
        var site = review.Scan(guided).Sites.Single();
        Check.That(site.First.Context is { Disposition: "Wary", Objective: "Keep the channel open.",
            Intention: "Consult the mate.", Boundary: "Never sail blind.", Commitment: "Return by noon." }
            && site.Second.Context == null && !site.First.Context.ToString().Contains("PRIVATE"),
            "only the latest verified phase through this point guides each participant");
        var conflict = pilot with { Phases = [current, current with { Disposition = "Certain" }] };
        Check.That(review.Scan(guided with { Cast = [draft.Cast[0], conflict, draft.Cast[2]] })
            .Sites.Single().First.Context == null, "do not settle incompatible readings at the same citation");
        Check.That(site.Hints.SequenceEqual(["Question and reply", "Possible promise"]) &&
            ConversationReview.Hints("I won't sail.", "I never said I promise.").SequenceEqual(["Possible refusal or disagreement"]) &&
            ConversationReview.Hints("He said 'I promise.'", "Very well.").Count == 0,
            "separate direct editorial cues from reported speech");
        var scene = draft.Scenes[0];
        var ordered = review.Scan(guided with { Scenes = [scene with { Order = 1, Passage = Dialogue + Anchor }, scene] });
        Check.That(ordered.Sites.Count == 2 && ordered.Sites[0].Scene.Order == 10 && ordered.Sites[1].AlreadyVisible,
            "put fresh attributed exchanges ahead of repeats even if the repeated scene comes first");
        Console.WriteLine("Passed phase timing, evidence conflicts, private guidance, speech hints and review order.");
    }

    private static void ApprovalChecks()
    {
        var (draft, source) = Harbour();
        var site = new ConversationReview(source).Scan(draft).Sites.Single();
        var ask = new ReviewedLine("pilot", First);
        var answer = new ReviewedLine("mate", Reply, "whisper", "support");
        StudioDraft Approve(int delay, ReviewedLine first, ReviewedLine reply) =>
            ConversationReview.Approve(draft, site, "The channel", delay, first, reply);
        var approved = Approve(3, ask, answer);
        var saved = JsonSerializer.Deserialize<StudioDraft>(
            JsonSerializer.Serialize(approved, StudioWorkspace.Json), StudioWorkspace.Json)!;
        var rule = ConversationReview.Compile(saved, source).Single();
        Check.That(rule is { Delay: 3, Permanent: true, ActorId: "pilot", Evidence: Anchor, OnEntry: ["role.observer.1"],
            Exchange: [{ ToId: "mate", Intent: null }, { ToId: "pilot", Intent: "support", Form: "whisper" }] } &&
            saved.ApprovedConversations!.Single().SourceWording, "save reviewed words, timing, delivery and intent with the correct pair");
        var revised = ConversationReview.Approve(saved, site, "Depth", 5, answer, ask with { Text = "Is it deep enough?" });
        Check.That(revised.ApprovedConversations!.Single().SourceWording == false &&
            ConversationReview.Compile(revised, source).Single().ActorId == "mate" &&
            ConversationReview.Compile(ConversationReview.Withdraw(revised, site.Id), source).Count == 0,
            "reversing or rewriting lines updates the existing proposal and records editorial wording");
        Check.Throws<InvalidDataException>(() => Approve(0, ask, answer), "delay must be positive");
        Check.Throws<InvalidDataException>(() => Approve(1, ask, answer with { SpeakerId = "observer" }), "reject a substituted speaker");
        Check.Throws<InvalidDataException>(() => Approve(1, ask with { Text = Anchor }, answer), "reject repeated passage text");
        Check.Throws<InvalidDataException>(() => Approve(1, ask, answer with { Intent = "unknown" }), "reject unknown effects");
        Check.Throws<InvalidDataException>(() => Approve(1, ask, answer with { Text = new string('x', 301) }), "enforce engine line limits");
        Check.Throws<InvalidDataException>(() => ConversationReview.Compile(saved, source with { Sha256 = "new" }),
            "a stale manuscript invalidates approval");
        Check.Throws<InvalidDataException>(() => ConversationReview.Compile(saved with
            { Scenes = [saved.Scenes[0] with { Passage = Anchor + " The bell rang." }] }, source),
            "reconfirm changed local wording");
        Check.Throws<InvalidDataException>(() => ConversationReview.Compile(saved with
            { EventRules = [rule with { Id = "another" }] }, source), "prevent duplicates with existing authored events");
        var root = Directory.CreateTempSubdirectory("harbour-");
        try
        {
            var path = Path.Combine(root.FullName, "edition");
            EditionCompiler.Write(path, "harbour", "1.0", "At high tide", "Writer", saved, source, ["observer"]);
            var book = StoryPackage.Load(path).Book;
            var data = File.ReadAllText(Path.Combine(path, "book.json"));
            Check.That(book.FormatVersion == 25 && book.EventRules.Single().Id == site.Id &&
                !data.Contains(site.Fingerprint) && !data.Contains("approvedConversations") && !data.Contains(Later),
                "build a validated exchange without leaking private review data");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed conversation approval, revision, withdrawal, validation, compilation and privacy.");
    }

    private sealed class Offline : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task, string prompt, object input, int maxTokens,
            CancellationToken token = default) => throw new InvalidOperationException("The harbour fixture runs offline.");
    }

    internal static async Task InventoryAsync(string studioRoot, bool showChanges = false)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["Numa:Studio:Path"] = Path.GetFullPath(studioRoot);
        builder.Services.AddSingleton<StudioWorkspace>();
        using var host = builder.Build();
        var workspace = host.Services.GetRequiredService<StudioWorkspace>();
        var count = 0;
        foreach (var book in workspace.Projects().Where(p => p.Draft != null))
        {
            var page = new ConversationsModel(workspace);
            Check.That(await page.OnGetAsync(book.Id, default) is PageResult, "review an existing draft");
            var filtered = new ConversationsModel(workspace) { Kind = "evidence" };
            Check.That(await filtered.OnGetAsync(book.Id, default) is PageResult && filtered.Total == page.Gaps,
                "evidence filter matches review totals");
            Console.WriteLine($"{book.Title} {book.Edition} · {page.Total - page.Gaps} eligible pairs, {page.Gaps} scenes missing evidence, {page.Suggested} speaker suggestions.");
            var source = StudioSections.Select(workspace.Source(book.Id), book.Sections);
            var draft = workspace.Draft(book);
            SourceDialogueChecks.Report(draft, source);
            var analysis = new ParticipationImport(draft, source);
            var changes = analysis.Find();
            var revised = analysis.Apply(changes);
            var review = new ConversationReview(source);
            var before = review.Scan(draft);
            var after = review.Scan(revised);
            var resolved = before.Gaps.Count(g => after.Sites.Any(s => s.Scene.Viewpoint == g.Scene.Viewpoint &&
                s.Scene.Order == g.Scene.Order));
            var preview = new ParticipationModel(workspace);
            Check.That(await preview.OnGetAsync(book.Id, default) is PageResult && preview.Proposed == changes.Count &&
                preview.NewPairs == after.Sites.Count - before.Sites.Count && workspace.Project(book.Id) == book,
                "read-only participation review agrees with the actual candidates");
            Check.That(new ParticipationImport(revised, source).Find().Count == 0 &&
                after.Sites.Count >= before.Sites.Count, "the preview is idempotent and preserves existing candidates");
            Console.WriteLine($"Preview · {changes.Count} roles, {changes.Count(c => c.Role.CanConverse)} speakers, " +
                $"{changes.Count(c => c.AddPresence)} added to scene, {after.Sites.Count} pairs, {resolved} gaps resolved.");
            if (showChanges)
                foreach (var change in changes.Take(100))
                    Console.WriteLine($"  Ch.{change.Chapter} {change.Name} {(change.AddPresence ? "+" : "")}" +
                        $"{(change.Role.CanConverse ? "speaker" : change.Role.HearsSpeech ? "listener" : "present")} " +
                        $"{change.Role.Evidence[0].Quote[..Math.Min(change.Role.Evidence[0].Quote.Length, 90)]}");
            count++;
        }
        Check.That(count > 0, "the selected Studio workspace contains at least one draft");
        Console.WriteLine($"Reviewed {count} saved drafts without writing changes.");
    }

    private static async Task RenderAsync(StudioWorkspace workspace, Guid id, string key, bool reply = false, bool speakers = false,
        bool batch = false, string? decision = null, string? policyScene = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(ManuscriptDialogueModel).Assembly.GetName().Name
        });
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorPages();
        builder.Services.AddSingleton(workspace);
        if (policyScene!=null)
        {
            // ProjectModel also serves publication actions. The permissions
            // handlers need only this disposable workspace and local build.
            builder.Services.AddMemoryCache();
            builder.Services.AddSingleton(_=>new PostgresReadingStore(
                "Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
            builder.Services.AddSingleton(new PlaytestEdition(builder.Configuration,
                new BookReviewChecks.StoredEditorial(new Dictionary<string,byte[]>())));
        }
        await using var app = builder.Build();
        IApplicationBuilder pipeline = app;
        pipeline.UseRouting().UseEndpoints(endpoints => endpoints.MapRazorPages());
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = "GET";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = policyScene!=null ? $"/manuscripts/{id}" :
            $"/manuscripts/{id}/" + (speakers || batch ? "speakers" : "dialogue");
        context.Request.QueryString = new QueryString(policyScene!=null ? "?handler=AuthorPolicy" :
            batch ? "?Kind=supported&Chapter=1" : speakers ? "?Kind=beat&Chapter=1" :
            reply ? "?Kind=approved&Chapter=1" : "?Kind=scene&Chapter=1");
        using var body = new MemoryStream();
        context.Response.Body = body;
        var send=pipeline.Build();
        await send(context);
        var html = System.Text.Encoding.UTF8.GetString(body.ToArray());
        if (policyScene!=null)
        {
            Check.That(context.Response.StatusCode==200 && context.Response.GetTypedHeaders().CacheControl?.NoStore==true &&
                html.Contains("Narrative intelligence") && html.Contains("data-author-policy") &&
                html.Contains("handler=AuthorPolicy") && html.Contains("handler=PolicyReferences") &&
                html.Contains("Save permissions and validate") && html.Contains("data-manuscript-coverage") &&
                html.Contains("data-dependency-suggestions") && html.Contains("Physical continuity"),
                "Render the private Studio permissions editor and coverage from its matching revision.");
            var cookies=string.Join("; ",context.Response.Headers.SetCookie.Select(h=>h!.Split(';')[0]));
            await PolicyFormAsync(workspace,id,key,policyScene,html,cookies,app.Services,send);
            return;
        }
        if (batch)
        {
            Check.That(context.Response.StatusCode == 200 && html.Contains(key) && html.Contains("handler=Batch") &&
                html.Contains("Confirm selected pairs") && html.Contains("selected=\"selected\"") &&
                html.Contains("name=\"selections\"") && html.Contains("__RequestVerificationToken") &&
                !html.Contains("checked=\"checked\""), "prefill supported names while leaving all confirmations unselected");
            return;
        }
        if (speakers)
        {
            Check.That(context.Response.StatusCode == 200 && html.Contains(key) && html.Contains("glanced at the clock") &&
                html.Contains("Possible pair") && html.Contains("acts just before") && html.Contains("#p2") &&
                html.Contains("Can we leave?") && html.Contains("Only at noon.") && html.Contains("Choose a character") &&
                html.Contains("Confirm speakers") && html.Contains("#p1") && html.Contains("#p3") &&
                html.Contains("__RequestVerificationToken") && context.Response.GetTypedHeaders().CacheControl?.NoStore == true,
                "render protected speaker assignment form, source context, blank selector and both citations");
            var route = workspace.LocalSpeakerReview
                ? html.Contains("Ask the local model") && html.Contains("name=\"localOnly\" value=\"true\"") && !html.Contains("provider may charge")
                : html.Contains("provider may charge");
            Check.That(html.Contains("Eligible for a second opinion") && (decision == null
                ? html.Contains("handler=Opinion") && route && !html.Contains("handler=UseOpinion")
                : html.Contains("handler=UseOpinion") && html.Contains(decision) && html.Contains("agrees with the local suggestion") &&
                  html.Contains("Confirm Morgan then Kit") && !html.Contains("checked=\"checked\"")),
                "render optional anonymous request or two cited names with a separate confirmation");
            return;
        }
        if (reply)
        {
            Check.That(context.Response.StatusCode == 200 && html.Contains(key) && html.Contains("handler=Reply") &&
                html.Contains("At dusk,") && html.Contains("At noon,") && html.Contains("Kit replied.") &&
                html.Contains("Withdraw reply") && html.Contains("reply-preview.js") &&
                html.Contains("originalEffect") && html.Contains("alternativeEffect") &&
                html.Contains("data-preview-text") && html.Contains("No later chapter") &&
                html.Contains("__RequestVerificationToken") && context.Response.GetTypedHeaders().CacheControl?.NoStore == true,
                "render both replies, unchanged narration and a protected withdrawal form");
            return;
        }
        Check.That(context.Response.StatusCode == 200 && html.Contains(First) && html.Contains(Reply) &&
            html.Contains(key) && html.Contains("__RequestVerificationToken") && html.Contains("#chart") &&
            !html.Contains(Later) && context.Response.GetTypedHeaders().CacheControl?.NoStore == true,
            "render the manuscript dialogue form with exact source links and a protected confirmation");
    }

    private static async Task PolicyFormAsync(StudioWorkspace workspace,Guid id,string revision,string scene,
        string html,string cookies,IServiceProvider services,RequestDelegate send)
    {
        string Field(string name) => Regex.Match(html,$"name=\"{name}\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var fields=new Dictionary<string,string> { ["expected"]=Field("expected"),
            ["Policy.ClosingCount"]=Field("Policy.ClosingCount"),["Policy.Rules[0].Kind"]="epilogue" };
        var inputs=Regex.Matches(html,"<input\\b[^>]+>").Select(m=>m.Value).ToArray();
        foreach (var key in new[] { "PreserveProse","AdditionalDialogue","AutonomousBehaviour","NewCharacters",
            "HistoricalChanges","NewRelationships","CentralDeaths","AlternativeSequences","AlternativeEndings",
            "Epilogue","Reconvergence","PersonalityChanges" })
        {
            var name="Policy."+key;
            var control=inputs.Single(input=>input.Contains($"name=\"{name}\"") && input.Contains("type=\"checkbox\""));
            fields[name]=control.Contains("checked=\"checked\"") ? "true" : "false";
        }
        foreach (var key in new[] { "ProtectedCharacters","ProtectedScenes","ProtectedFacts","RoutePurposes","EpiloguePassages","Dependencies" })
        {
            var name="Policy."+key;
            var area=Regex.Match(html,$"<textarea[^>]*name=\"{Regex.Escape(name)}\"[^>]*>([^<]*)</textarea>");
            Check.That(area.Success,$"The permissions form omitted {name}.");
            fields[name]=System.Net.WebUtility.HtmlDecode(area.Groups[1].Value).Trim();
        }
        var token=Field("__RequestVerificationToken");
        Check.That(cookies.Length>0 && token.Length>0 && fields["expected"]==revision &&
            fields["Policy.AdditionalDialogue"]=="false" && fields["Policy.Epilogue"]=="true" &&
            fields["Policy.ProtectedScenes"]==scene,"The protected editor must reopen the saved policy and draft.");

        async Task<string> Request(string query,int expected,HttpContent? form=null)
        {
            await using var scope=services.CreateAsyncScope();
            var context=new DefaultHttpContext { RequestServices=scope.ServiceProvider };
            var request=context.Request;
            request.Method=form==null ? "GET" : "POST";
            request.Scheme="https";
            request.Host=new HostString("localhost");
            request.Path=$"/manuscripts/{id}";
            request.QueryString=new(query);
            if (form!=null)
            {
                request.Headers.Cookie=cookies;
                request.Headers.Accept="application/json";
                request.Body=await form.ReadAsStreamAsync();
                request.ContentType=form.Headers.ContentType!.ToString();
                request.ContentLength=request.Body.Length;
            }
            using var body=new MemoryStream();
            context.Response.Body=body;
            await send(context);
            var result=System.Text.Encoding.UTF8.GetString(body.ToArray());
            Check.That(context.Response.StatusCode==expected &&
                (expected==400 || context.Response.GetTypedHeaders().CacheControl?.NoStore==true),
                $"Expected a private {expected} policy response, received {context.Response.StatusCode}.");
            return result;
        }

        var list=await Request($"?handler=PolicyReferences&expected={revision}&kind=scene&q={Uri.EscapeDataString(scene)}",200);
        Check.That(list.Contains($"<code>{scene}</code>") && !list.Contains("data-author-policy"),
            "Reference search must use the matching compiled revision.");
        var map=await Request($"?handler=Consequences&expected={revision}",200);
        Check.That(map.Contains("data-consequence-map") && map.Contains("Evidence dimension") &&
            map.Contains("Routes to review") && map.Contains("Literary voice"),
            "Studio could not open the compiled manuscript evidence.");
        await Request("?handler=Consequences&expected=stale",409);
        await Request($"?handler=Consequences&expected={revision}&dimension=made-up",400);
        await Request($"?handler=Consequences&expected={revision}&rehearse=4096",400);
        const string endpoint="?handler=AuthorPolicy";
        using (var missing=new FormUrlEncodedContent(fields)) await Request(endpoint,400,missing);
        fields["__RequestVerificationToken"]=token;
        fields["Policy.RoutePurposes"]="missing separator";
        using (var malformed=new FormUrlEncodedContent(fields)) await Request(endpoint,422,malformed);
        Check.That(workspace.Project(id).Draft==revision,"An invalid policy submission modified the workspace.");
        fields["Policy.RoutePurposes"]="";
        fields["Policy.Approvals"]="unreviewed";
        using (var forged=new FormUrlEncodedContent(fields)) await Request(endpoint,422,forged);
        Check.That(workspace.Project(id).Draft==revision,"An unknown recommendation altered the draft.");
        fields.Remove("Policy.Approvals");
        fields["Policy.PreserveProse"]="true";
        using (var valid=new FormUrlEncodedContent(fields))
            Check.That((await Request(endpoint,200,valid)).Contains("handler=AuthorPolicy"),"Expected the updated editor URL.");
        var current=workspace.Project(id);
        using (var stale=new FormUrlEncodedContent(fields)) await Request(endpoint,422,stale);
        Check.That(current.Published==null && current.Draft!=revision && current.Draft==current.Build &&
            workspace.Project(id).Draft==current.Draft && workspace.Draft(current).AuthorPolicy is
                { PreserveProse:true, AdditionalDialogue:false, Epilogue:true, ProtectedScenes:[var saved] } && saved==scene,
            "Saving permissions should rebuild only the disposable draft while preserving its references and earlier limits.");
        Console.WriteLine("Passed Studio narrative permissions, reference lookup, antiforgery, form validation and stale replay.");
    }

    private static async Task ReplyWorkflowAsync(StudioWorkspace workspace)
    {
        var (draft, source) = ReplySceneChecks.Pier();
        var id = Guid.NewGuid();
        var project = new StudioProject(id, "The pier", "Author", "pier", "1.0", "", "",
            "pier.md", 1, 1, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(workspace.Folder(id)).FullName;
        File.WriteAllBytes(Path.Combine(folder, "project.json"), JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
        File.WriteAllBytes(Path.Combine(folder, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
        File.WriteAllBytes(workspace.DraftPath(project), JsonSerializer.SerializeToUtf8Bytes(draft, StudioWorkspace.Json));
        var page = new ManuscriptDialogueModel(workspace) { Kind = "reply", Q = "noon", Chapter = 1 };
        Check.That(await page.OnGetAsync(id, default) is PageResult && page.Total == 1,
            "filter opportunities by answer and chapter");
        var place = new ManuscriptDialogue(draft, source).Scan().First().Reply.Opportunity!;
        Task<IActionResult> Save(string revision, string hash, string op, string words = "At dusk,", string effect = "rebuff") =>
            page.OnPostReplyAsync(id, revision, place.Id, hash, op, "Delay departure", words, true, default, "remember", effect);
        Check.That(await Save(project.Draft!, "stale", "approve") is ObjectResult { StatusCode: 409 } &&
            await Save(project.Draft!, place.Fingerprint, "approve", "At noon.") is PageResult &&
            page.Error != null && workspace.Project(id).Draft == project.Draft, "reject stale and identical answers");
        Check.That(await Save(project.Draft!, place.Fingerprint, "approve", effect: "offer") is PageResult &&
            page.Error?.Contains("unconditional offer") == true && workspace.Project(id).Draft == project.Draft,
            "an ambiguous offer keeps the current revision");
        Check.That(await Save(project.Draft!, place.Fingerprint, "approve") is RedirectToPageResult,
            "approve and rebuild a reply through Studio. " + page.Error);
        var approved = workspace.Project(id);
        var view = new ManuscriptDialogueModel(workspace) { Kind = "approved" };
        Check.That(approved.Published == null && approved.Build != null && await view.OnGetAsync(id, default) is PageResult &&
            view.Total == 1 && workspace.Draft(approved).ApprovedReplies!.Single() is
                { Words: "At dusk,", Consequences: { Original: "remember", Alternative: "rebuff" } } &&
            StoryPackage.Load(workspace.BuildPath(approved)).Book.Scenes.Single(s => s.ReplyReturn != null)
                .ReplyReturn!.Consequences == new ReplyConsequences("remember", "rebuff"), "reopen approved draft replies");
        await RenderAsync(workspace, id, place.Fingerprint, reply: true);
        Check.That(await Save(project.Draft!, place.Fingerprint, "withdraw") is ObjectResult { StatusCode: 409 },
            "refuse withdrawal from an older tab");
        await Check.ThrowsAsync<InvalidDataException>(() => workspace.EditAsync(id, approved.Draft!, current =>
            current with { ApprovedReplies = [..current.ApprovedReplies!, current.ApprovedReplies!.Single()] }, default),
            "conflicting approvals must fail the rebuild");
        Check.That(workspace.Project(id).Build == approved.Build && workspace.Project(id).Draft == approved.Draft &&
            await Save(approved.Draft!, place.Fingerprint, "withdraw") is RedirectToPageResult,
            "keep the prior build on conflict, then withdraw and rebuild. " + page.Error);
        var restored = workspace.Project(id);
        Check.That(restored.Build != null && restored.Build != approved.Build && workspace.Draft(restored).ApprovedReplies == null &&
            StoryPackage.Load(workspace.BuildPath(restored)).Book.Scenes.All(s => s.ReplyReturn == null),
            "remove the reply and restore the original reading");
        Console.WriteLine("Passed Studio reply filtering, approval, preview, stale data, conflict rollback and withdrawal.");
        var pier=StoryPackage.Load(workspace.BuildPath(restored)).Book;
        var policy=new AuthorPolicy {ProtectedScenes=[pier.StartScene],AdditionalDialogue=false,Epilogue=true};
        await Check.ThrowsAsync<InvalidDataException>(()=>workspace.UpdateAuthorPolicyAsync(id,restored.Draft!,
            policy with {ProtectedScenes=["absent-scene"]},default),"Studio accepted an unknown scene lock.");
        Check.That(workspace.Project(id).Draft==restored.Draft,"A rejected policy advanced the authoring revision.");
        await workspace.UpdateAuthorPolicyAsync(id,restored.Draft!,policy,default);
        var revised=workspace.Project(id);
        var rebuilt=StoryPackage.Load(workspace.BuildPath(revised)).Book;
        Check.That(revised.Published==null && revised.Build==revised.Draft && revised.Draft!=restored.Draft &&
            rebuilt.AuthorPolicy is {AdditionalDialogue:false,Epilogue:true} &&
            rebuilt.AuthorPolicy.ProtectedScenes.SequenceEqual(policy.ProtectedScenes) &&
            workspace.Draft(revised).AuthorPolicy?.AdditionalDialogue==false &&
            rebuilt.Scenes.Select(s=>s.Passage).SequenceEqual(pier.Scenes.Select(s=>s.Passage)),
            "The reviewed policy must round-trip with the same manuscript and without publishing.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>workspace.UpdateAuthorPolicyAsync(id,restored.Draft!,
            new(),default),"An outdated Studio tab cleared a policy.");
        await RenderAsync(workspace,id,revised.Draft!,policyScene:pier.StartScene);
    }

    private static async Task SpeakerWorkflowAsync(StudioWorkspace workspace)
    {
        var (draft, source) = SpeakerReviewChecks.Clock();
        var id = Guid.NewGuid();
        var project = new StudioProject(id, "The pier", "Author", "clock", "1.0", "", "",
            "clock.md", 1, 1, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(workspace.Folder(id)).FullName;
        File.WriteAllBytes(Path.Combine(folder, "project.json"), JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
        File.WriteAllBytes(Path.Combine(folder, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
        File.WriteAllBytes(workspace.DraftPath(project), JsonSerializer.SerializeToUtf8Bytes(draft, StudioWorkspace.Json));
        string Actor(string name) => draft.Cast.Single(p => p.Name == name).Id;
        var (morgan, kit, jay) = (Actor("Morgan"), Actor("Kit"), Actor("Jay"));
        var page = new SpeakerAssignmentsModel(workspace) { Kind = "beat", Q = "clock", Chapter = 1 };
        var possible = new SpeakerAssignmentsModel(workspace) { Kind = "possible", Q = "Kit" };
        Check.That(await possible.OnGetAsync(id, default) is PageResult && possible.Total >= 1 &&
            possible.Possible == possible.Total, "filter by suggested actor and evidence strength");
        var asks = new SpeakerAssignmentsModel(workspace) { Kind = "question" };
        Check.That(await asks.OnGetAsync(id, default) is PageResult && asks.Total == 2 && asks.Questions == 2 &&
            asks.Pending == 3, "use the opening question mark to narrow pending review");
        Check.That(await page.OnGetAsync(id, default) is PageResult && page.Total == 1 && page.Pending == 1,
            "filter action beats by surrounding words");
        var row = new SpeakerReview(draft, source).Scan().Single(r => r.HasBeat);
        await RenderAsync(workspace, id, row.Key, speakers: true);
        var offline = new SpeakerAssignmentsModel(workspace) { Kind = "second" };
        Check.That(await offline.OnPostOpinionAsync(id, project.Draft!, row.Key, default) is PageResult &&
            offline.Error?.Contains("check the source") == true && workspace.Project(id).Draft == project.Draft,
            "offline AI review preserves the original revision and manual assignment");
        Task<IActionResult> Assign(string expected, string key, string who, bool check = true) =>
            page.OnPostAsync(id, expected, key, "confirm", morgan, who, check, default);
        Check.That(await Assign(project.Draft!, row.Key, kit, false) is BadRequestResult &&
            await Assign(project.Draft!, "stale", kit) is ObjectResult { StatusCode: 409 } &&
            await Assign(project.Draft!, row.Key, morgan) is PageResult && workspace.Project(id).Draft == project.Draft &&
            await Assign(project.Draft!, row.Key, kit) is RedirectToPageResult { PageName: "/ManuscriptDialogue" },
            "confirm an exact visible exchange with two speakers. " + page.Error);
        var assigned = workspace.Project(id);
        var target = new ManuscriptDialogueModel(workspace) { Kind = "reviewed", Exchange = row.Position.Id };
        Check.That(assigned.Build != null && assigned.Published == null &&
            StoryPackage.Load(workspace.BuildPath(assigned)).Book.Scenes.All(s => s.ReplyReturn == null) &&
            await target.OnGetAsync(id, default) is PageResult && target.Total == 1 &&
            new ManuscriptDialogue(workspace.Draft(assigned), source).Scan().Single().Reply.Opportunity?.Respondent == kit &&
            await Assign(project.Draft!, row.Key, jay) is ObjectResult { StatusCode: 409 },
            "confirming a speaker makes an opportunity without introducing a reader decision");
        var next = new SpeakerAssignmentsModel(workspace) { Kind = "confirmed", Q = "Kit" };
        Check.That(await next.OnGetAsync(id, default) is PageResult && next.Confirmed == 1 &&
            await next.OnPostAsync(id, assigned.Draft!, row.Key, "confirm", morgan, jay, true, default) is RedirectToPageResult,
            "correct a confirmed assignment through the review queue. " + next.Error);
        var corrected = workspace.Project(id);
        next.Q = "Jay";
        Check.That(workspace.Draft(corrected).SpeakerReviews!.Single().Respondent == jay &&
            await next.OnPostAsync(id, corrected.Draft!, row.Key, "withdraw", null, null, true, default) is RedirectToPageResult &&
            workspace.Draft(workspace.Project(id)).SpeakerReviews == null, "withdraw and return to unassigned state");
        Console.WriteLine("Passed Studio speaker queue, rendered evidence, confirmation, correction, handoff and withdrawal.");
    }

    private static async Task BatchWorkflowAsync(StudioWorkspace workspace)
    {
        string[] lines = ["The ferry waited at the pier. Morgan took the rope. Kit took the chart. Jay waited.",
            "“Kit, stay here.”", "“Of course, Morgan!”", "“Why, Jay?”", "The wind picked up.",
            "“Jay, come here.”", "“Sure, Kit!”", "The bell rang.", "“Morgan, hurry!”", "“Why, Kit?”",
            "The wind blew.", "“Jay, stop.”", "“All right, Morgan.”", "The boat left.",
            "“Morgan, wait!”", "“Fine, Jay.”", "The sun set.", "“Kit, ready?”", "“Ready, Jay.”", "They left."];
        var source = new ImportedBook("ferry.md", "hash", 1, [new(1, "The pier", lines.Select((line, i) =>
            new SourceParagraph($"f{i}", 1, 1, line)).ToList())], []);
        var draft = FullBookCompiler.CreateDraft(source, new("The pier", "Author", "", ["Morgan", "Kit", "Jay"]));
        var id = Guid.NewGuid();
        var project = new StudioProject(id, "The pier", "Author", "ferry", "1.0", "", "",
            "ferry.md", 1, 1, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(workspace.Folder(id)).FullName;
        File.WriteAllBytes(Path.Combine(folder, "project.json"), JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
        File.WriteAllBytes(Path.Combine(folder, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
        File.WriteAllBytes(workspace.DraftPath(project), JsonSerializer.SerializeToUtf8Bytes(draft, StudioWorkspace.Json));
        var page = new SpeakerAssignmentsModel(workspace) { Kind = "supported" };
        var keys = new SpeakerReview(draft, source).Advise().Where(s => s.CanSelect).Select(s => s.AdviceKey).ToArray();
        Check.That(await page.OnGetAsync(id, default) is PageResult && page.Supported == 7 && page.Pages == 2,
            "page seven supported pairs in groups of five");
        await RenderAsync(workspace, id, keys[0], batch: true);
        Task<IActionResult> Save(params string[] selected) =>
            page.OnPostBatchAsync(id, project.Draft!, selected, true, default);
        Check.That(await Save(keys) is BadRequestResult && await Save(keys[0], keys[0]) is BadRequestResult &&
            await Save(keys[5]) is ObjectResult { StatusCode: 409 } && await Save("stale") is ObjectResult { StatusCode: 409 } &&
            await page.OnPostBatchAsync(id, project.Draft!, [keys[0]], false, default) is BadRequestResult,
            "reject excessive, duplicate, hidden, stale and unchecked submissions");
        Check.That(await Save(keys[0], keys[1]) is PageResult && page.Error?.Contains("another", StringComparison.OrdinalIgnoreCase) == true &&
            workspace.Project(id).Draft == project.Draft, "roll back conflicts between neighboring exchanges. " + page.Error);
        Check.That(await Save(keys[0], keys[2], keys[3], keys[4]) is RedirectToPageResult,
            "save a selection together. " + page.Error);
        var saved = workspace.Project(id);
        var edited = workspace.Draft(saved);
        Check.That(edited.SpeakerReviews?.Count == 4 && saved.Published == null &&
            new ManuscriptDialogue(edited, source).Scan().Count(s => s.Reply.Opportunity != null) == 4 &&
            StoryPackage.Load(workspace.BuildPath(saved)).Book.Scenes.All(s => s.ReplyReturn == null) &&
            await Save(keys[0]) is ObjectResult { StatusCode: 409 }, "one revision with no unreviewed reader choices");
        var five = new SpeakerAssignmentsModel(workspace) { Kind = "supported", Q = "Morgan" };
        var suggestions = new SpeakerReview(draft, source).Advise().Where(s => s.CanSelect).ToList();
        var group = new SpeakerReview(draft, source).ConfirmSelected([suggestions[0], ..suggestions.Skip(2).Take(4)]);
        Check.That(new SpeakerReview(group, source).Resolve().Count == 5 &&
            await five.OnGetAsync(id, default) is PageResult, "validate a full batch of five independent suggestions");
        Console.WriteLine("Passed batch screen, page bounds, explicit selection, stale replay and atomic conflict rollback.");
    }

    private static SpeakerDecision Opinion(SpeakerInput evidence)
    {
        var first = evidence.Clues.First(c => c.Side == "opening" && c.Kind == "Named");
        var second = evidence.Clues.First(c => c.Side == "reply" && c.Kind == "PriorAction");
        return new(first.Person, second.Person, first.Number, second.Number);
    }

    private sealed class OpinionProvider : IStoryProvider
    {
        internal int Calls;
        public bool Enabled => true;
        public async Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(20, cancellationToken);
            return JsonSerializer.SerializeToElement(Opinion((SpeakerInput)input), JsonSerializerOptions.Web);
        }
    }

    private sealed class LocalOpinionServer : HttpMessageHandler, IHttpClientFactory
    {
        internal const string Tag = "speaker-test";
        internal int Calls;
        internal int Generations;
        internal JsonElement Body;
        internal SpeakerDecision Answer = new(1, 2, 1, 99);

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false)
            { BaseAddress = new("http://127.0.0.1:18180/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/v1/models")
                return new() { Content = JsonContent.Create(LlamaFixture.Catalog(Tag)) };
            Check.That(request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/v1/chat/completions",
                "speaker opinions only use local inference");
            Generations++;
            Body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var response = JsonSerializer.Serialize(Answer, JsonSerializerOptions.Web);
            return new() { Content = JsonContent.Create(LlamaFixture.Completion(Tag, response)) };
        }
    }

    private static async Task LocalOpinionsAsync(string root, StudioProject project, SpeakerQuestion row, string hostedKey)
    {
        using var server = new LocalOpinionServer();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["Numa:Studio:Path"] = root;
        builder.Configuration["Numa:Ai:LocalModels:Enabled"] = "true";
        builder.Configuration["Numa:Ai:LocalModels:SpeakerReview"] = LocalOpinionServer.Tag;
        builder.Services.AddSingleton<IHttpClientFactory>(server);
        builder.Services.AddSingleton<LlamaTextClient>();
        builder.Services.AddSingleton<StudioWorkspace>();
        using var host = builder.Build();
        var workspace = host.Services.GetRequiredService<StudioWorkspace>();
        var id = project.Id;
        var page = new SpeakerAssignmentsModel(workspace) { Kind = "second", Chapter = 1, Exchange = row.Position.Id };
        Task<IActionResult> Ask() => page.OnPostOpinionAsync(id, project.Draft!, row.Key, default, localOnly: true);
        await RenderAsync(workspace, id, row.Key, speakers: true);
        Check.That(server.Calls == 0 && await Ask() is PageResult && page.Error != null &&
            page.Opinions.Count == 0 && server.Generations == 1, "reject a fabricated local clue without a paid retry");
        var body = server.Body;
        var input = row.Advice.Review!.Input;
        var prompt = JsonSerializer.Deserialize<SpeakerInput>(body.GetProperty("messages")[1].GetProperty("content").GetString()!, StudioModelCalls.Options);
        Check.That(body.GetProperty("model").GetString() == LocalOpinionServer.Tag &&
            body.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("required").GetArrayLength() == 4 &&
            body.GetProperty("max_tokens").GetInt32() is > 0 and <= 160 &&
            JsonSerializer.Serialize(prompt) == JsonSerializer.Serialize(input),
            "local speaker review receives only the anonymous clues and a bounded decision schema");
        server.Answer = Opinion(input);
        Check.That(await Ask() is PageResult && page.Opinions[row.Key].Suggestion?.Evidence.Count == 2 &&
            server.Generations == 2 && workspace.Project(id).Draft == project.Draft,
            "retry an invalid local answer without saving a speaker or requiring a hosted provider");
        var localKey = page.Opinions[row.Key].Key;
        var calls = server.Calls;
        await RenderAsync(workspace, id, row.Key, speakers: true, decision: localKey);
        Check.That(localKey != hostedKey && server.Calls == calls &&
            await page.OnPostUseOpinionAsync(id, project.Draft!, row.Key, hostedKey, true, default)
                is ObjectResult { StatusCode: 409 }, "preserve manual confirmation and isolate local and hosted decisions");
    }

    private static async Task OpinionWorkflowAsync(string root)
    {
        var provider = new OpinionProvider();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["Numa:Studio:Path"] = root;
        builder.Services.AddSingleton<IStoryProvider>(provider);
        builder.Services.AddSingleton<StudioWorkspace>();
        using var host = builder.Build();
        var workspace = host.Services.GetRequiredService<StudioWorkspace>();
        var (draft, source) = SpeakerReviewChecks.Clock();
        var id = Guid.NewGuid();
        var project = new StudioProject(id, "The pier", "Author", "clock", "1.0", "", "",
            "clock.md", 1, 1, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(workspace.Folder(id)).FullName;
        File.WriteAllBytes(Path.Combine(folder, "project.json"), JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
        File.WriteAllBytes(Path.Combine(folder, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
        File.WriteAllBytes(workspace.DraftPath(project), JsonSerializer.SerializeToUtf8Bytes(draft, StudioWorkspace.Json));
        var row = new SpeakerReview(draft, source).Advise().Single(r => r.HasBeat);
        SpeakerAssignmentsModel Tab() => new(workspace) { Kind = "second", Chapter = 1, Exchange = row.Position.Id };
        var tab = Tab();
        var revision = project.Draft!;
        await RenderAsync(workspace, id, row.Key, speakers: true);
        Check.That(await Tab().OnPostOpinionAsync(id, revision, row.Key, default, localOnly: true) is PageResult &&
            provider.Calls == 0, "a stale local form cannot start a paid speaker request");
        Check.That(await tab.OnGetAsync(id, default) is PageResult && tab.Eligible == 1 && tab.Total == 1 &&
            await tab.OnPostOpinionAsync(id, "old", row.Key, default) is ObjectResult { StatusCode: 409 } &&
            await tab.OnPostOpinionAsync(id, revision, "wrong", default) is ObjectResult { StatusCode: 409 } &&
            provider.Calls == 0, "filter and reject stale exchanges before any model requests");
        var replies = await Task.WhenAll(tab.OnPostOpinionAsync(id, revision, row.Key, default),
            Tab().OnPostOpinionAsync(id, revision, row.Key, default));
        var saved = await workspace.SpeakerOpinionAsync(project, row, false, default);
        Check.That(replies.All(r => r is PageResult) && provider.Calls == 1 && workspace.Project(id).Draft == revision &&
            saved?.Suggestion?.Evidence.Count == 2, "two tabs share a single cited answer without editing the draft. " + tab.Error);
        var decision = saved!.Key;
        await RenderAsync(workspace, id, row.Key, speakers: true, decision: decision);
        await LocalOpinionsAsync(root, project, row, decision);
        Task<IActionResult> Apply(string key, bool check = true) =>
            Tab().OnPostUseOpinionAsync(id, revision, row.Key, key, check, default);
        Check.That(await Apply(decision, false) is BadRequestResult && await Apply("changed") is ObjectResult { StatusCode: 409 } &&
            await Apply(decision) is RedirectToPageResult { PageName: "/ManuscriptDialogue" } &&
            await Apply(decision) is ObjectResult { StatusCode: 409 }, "require consent and current server-side evidence");
        var after = workspace.Project(id);
        var edited = workspace.Draft(after);
        var review = edited.SpeakerReviews!.Single();
        Check.That(provider.Calls == 1 && after.Published == null && after.Build != null && edited.ApprovedReplies is not { Count: > 0 } &&
            draft.Cast.Single(p => p.Name == "Morgan").Id == review.Speaker && draft.Cast.Single(p => p.Name == "Kit").Id == review.Respondent &&
            await workspace.SpeakerOpinionAsync(after, row, false, default) == null, "save only confirmed names and isolate the old revision");
        var book = await ReplySceneChecks.RehearseAsync(edited, source, edited.Scenes.Select(s => s.Viewpoint).Distinct().ToArray(),
            Path.Combine(folder, "playback"));
        Check.That(book.Scenes.Count(s => s.ReplyReturn != null) == 1, "play both replies after separate editorial approval");
        Console.WriteLine("Passed Studio AI speaker request, cache, comparison, stale edits, separate approval and playback.");
    }

    private static async Task WorkflowAsync()
    {
        var root = Directory.CreateTempSubdirectory("harbour-studio-");
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
            builder.Configuration["Numa:Studio:Path"] = root.FullName;
            builder.Services.AddSingleton<IStoryProvider>(new Offline());
            builder.Services.AddSingleton<StudioWorkspace>();
            using var host = builder.Build();
            var workspace = host.Services.GetRequiredService<StudioWorkspace>();
            await ReplyWorkflowAsync(workspace);
            await SpeakerWorkflowAsync(workspace);
            await OpinionWorkflowAsync(root.FullName);
            await BatchWorkflowAsync(workspace);
            var id = Guid.NewGuid();
            var folder = Directory.CreateDirectory(workspace.Folder(id)).FullName;
            var project = new StudioProject(id, "High tide", "Writer", "harbour", "1.0", "1932", "Dana",
                "harbour.md", 1, 1, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));
            var (draft, source) = Harbour();
            var scene = draft.Scenes[0];
            var voice = new ManuscriptVoice { Language = "English", NarrativeStance = "Third person", Rhythm = "Short sentences",
                Diction = "Plain words", Dialogue = "Direct speech", Imagery = "The open sea" };
            draft = draft with { Voice = voice, Scenes = [scene with { Participants = [scene.Participants[0]] }] };
            void Save(string name, object value) => File.WriteAllBytes(Path.Combine(folder, name),
                JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
            Save("project.json", project);
            Save("source.json", source);
            Save(Path.GetFileName(workspace.DraftPath(project)), draft);
            var stagedId = Guid.NewGuid();
            var staged = project with { Id = stagedId, Draft = Guid.NewGuid().ToString("N") };
            var folder2 = Directory.CreateDirectory(workspace.Folder(stagedId)).FullName;
            var incomplete = draft with { Scenes = [scene with { Participants = [] }] };
            File.WriteAllBytes(Path.Combine(folder2, "project.json"), JsonSerializer.SerializeToUtf8Bytes(staged, StudioWorkspace.Json));
            File.WriteAllBytes(Path.Combine(folder2, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
            File.WriteAllBytes(workspace.DraftPath(staged), JsonSerializer.SerializeToUtf8Bytes(incomplete, StudioWorkspace.Json));
            var proposals = new ParticipationImport(incomplete, source).Find();
            var preview = new ParticipationModel(workspace)
            {
                Q = "Rowan", Chapter = 1, Capability = "speaker", Viewpoint = "observer", Presence = "existing",
                Evidence = proposals.Single(c => c.Role.PersonId == "pilot").Role.ImportedRole!.FromExchange ? "exchange" : "scene"
            };
            Check.That(await preview.OnGetAsync(stagedId, default) is PageResult && preview.Proposed == 2 &&
                preview.NewPairs == 1 && preview.Total == 1 && workspace.Project(stagedId).Draft == staged.Draft,
                "preview two roles and one available pair without saving a change");
            preview.Selected = [proposals.Single(c => c.Role.PersonId == "mate").Key];
            Check.That(await preview.OnPostAsync(stagedId, staged.Draft!, default) is ObjectResult { StatusCode: 409 },
                "reject an off-page participation key");
            preview.Selected = [proposals.Single(c => c.Role.PersonId == "pilot").Key];
            Check.That(await preview.OnPostAsync(stagedId, staged.Draft!, default) is RedirectToPageResult { RouteValues: { } route } &&
                route["Applied"] is true && route["Capability"] is "speaker" && route["Presence"] is "existing" &&
                route["Viewpoint"] is "observer" && route["Evidence"] as string == preview.Evidence,
                "apply just the selected participant. " + preview.Error);
            var partial = workspace.Project(stagedId);
            Check.That(partial.Build != null && partial.Published == null &&
                workspace.Draft(partial).Scenes.Single().Participants is [{ PersonId: "pilot", ImportedRole: not null }] &&
                await preview.OnPostAsync(stagedId, staged.Draft!, default) is ObjectResult { StatusCode: 409 },
                "selective application rebuilds a draft and rejects stale submissions");
            var remaining = new ParticipationModel(workspace) { Selected = [proposals.Single(c => c.Role.PersonId == "mate").Key] };
            Check.That(await remaining.OnPostAsync(stagedId, partial.Draft!, default) is RedirectToPageResult,
                "a second review can independently enable the reply");
            var applied = new ParticipationModel(workspace) { Applied = true };
            var talks = new ConversationsModel(workspace) { Kind = "source" };
            Check.That(await applied.OnGetAsync(stagedId, default) is PageResult && applied.Imported == 2 &&
                applied.Total == 2 && applied.Proposed == 0 && await talks.OnGetAsync(stagedId, default) is PageResult &&
                talks.Total == 1 && workspace.Project(stagedId).Published == null,
                "review both citations and offer their exchange without publishing");
            Console.WriteLine("Passed participation preview, filters, selected roles, stale review and handoff to conversation approval.");
            var missing = new ConversationsModel(workspace) { Kind = "evidence", Chapter = 1, Q = "Rowan", Number = 40 };
            Check.That(await missing.OnGetAsync(id, default) is PageResult && missing.Number == 1 &&
                missing.Total == 1 && missing.Gaps == 1, "show and filter unconfirmed roles in older drafts");
            var gap = new ConversationReview(source).Scan(draft).Gaps.Single();
            Check.That(gap.Suggestion?.Actor == "pilot" && !gap.Suggestion.Evidence.Quote.Contains(Later) &&
                draft.Scenes[0].Participants.Count == 1, "suggest named dialogue through the citation without granting a speaking role");
            Check.Throws<InvalidDataException>(() => ConversationReview.ConfirmSpeaker(draft, gap, "pilot", Later),
                "cannot cite a later action");
            Check.Throws<InvalidDataException>(() => ConversationReview.ConfirmSpeaker(draft, gap, "pilot", "Jules replied."),
                "another person's words cannot establish a speaking role");
            missing.Input = new() { Actor = "pilot", Citation = "Rue asked.", Confirmed = true };
            Check.That(await missing.OnPostAsync(id, project.Draft!, gap.Id, "confirm", null, default)
                is RedirectToPageResult, "confirm a named speaker in the scene. " + missing.Error);
            var ready = workspace.Project(id);
            Check.That(workspace.Draft(ready).Scenes[0].Participants.Single(p => p.PersonId == "pilot")
                is { CanConverse: true, HearsSpeech: false, ObservesActions: false },
                "confirming speech cannot grant sight or hearing");
            var page = new ConversationsModel(workspace) { Kind = "source", Input = new() {
                Actor = "pilot", Topic = "Channel", Opening = First, Reply = Reply, ReplyIntent = "support", Minutes = 2 } };
            await page.OnGetAsync(id, default);
            var site = new ConversationReview(source).Scan(workspace.Draft(ready)).Sites.Single();
            Check.That(await page.OnPostAsync(id, ready.Draft!, site.Id, "approve", "changed", default)
                is ObjectResult { StatusCode: 409 }, "reject a stale evidence form");
            Check.That(await page.OnPostAsync(id, ready.Draft!, site.Id, "approve", site.Fingerprint, default)
                is RedirectToPageResult, "approve through Studio. " + page.Error);
            var built = workspace.Project(id);
            var edition = BookCatalog.LoadEditionFolder(workspace.BuildPath(built)).Edition;
            Check.That(built.Published == null && built.Build != ready.Build && edition.Book.EventRules.Count == 1,
                "approval commits a validated unpublished revision");
            var initial = PreviewNavigation.Open(edition, edition.StartReading("as-observer"));
            var early = await PreviewNavigation.AdvanceAsync(edition, initial, null, "wait 1 minute", () => null);
            var reload = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(early))!;
            var heard = await PreviewNavigation.AdvanceAsync(edition, reload, null, "wait 2 minutes", () => null);
            Check.That(!early.Moments[^1].Text.Contains(First) && heard.Moments[^1].Text.Contains(First) &&
                heard.Moments[^1].Text.Contains(Reply) && SocialDynamics.Attitude(heard.State, "pilot", "mate").Trust == 1 &&
                heard.State.Events.Single().Outcome == EventOutcome.Applied,
                "a reviewed conversation survives a reload, runs at the chosen time and changes trust");
            var quiet = await PreviewNavigation.AdvanceAsync(edition, heard, null, "wait 3 minutes", () => null);
            Check.That(!quiet.Moments[^1].Text.Contains(First) && quiet.State.Events.Count == 1,
                "waiting again does not repeat the exchange");
            var approved = new ConversationsModel(workspace) { Kind = "approved", Q = "Channel" };
            Check.That(await approved.OnGetAsync(id, default) is PageResult && approved.Total == 1 &&
                workspace.Draft(built).ApprovedConversations!.Single().SourceWording,
                "find approvals by topic");
            Check.That(await approved.OnPostAsync(id, ready.Draft!, site.Id, "withdraw", site.Fingerprint, default)
                is ObjectResult { StatusCode: 409 }, "a stale tab cannot withdraw an approval");
            await Check.ThrowsAsync<InvalidDataException>(() => workspace.EditAsync(id, built.Draft!, current =>
                current with { Scenes = [current.Scenes[0] with { Passage = Anchor + " The bell rang." }] }, default),
                "changing evidence must not commit an invalid draft");
            Check.That(workspace.Project(id).Build == built.Build && workspace.Project(id).Draft == built.Draft,
                "a failed replacement keeps the last reviewed draft and build");
            Check.That(await approved.OnPostAsync(id, built.Draft!, site.Id, "withdraw", site.Fingerprint, default)
                is RedirectToPageResult, "withdraw through Studio. " + approved.Error);
            var restored = workspace.Project(id);
            Check.That(restored.Build != built.Build && restored.Published == null &&
                StoryPackage.Load(workspace.BuildPath(restored)).Book.EventRules.Count == 0,
                "withdrawal removes the exchange from a fresh build");
            Console.WriteLine("Passed Studio speaker review, filters, stale form rejection, approval, playback, save, rollback and withdrawal.");
            var dialogueId = Guid.NewGuid();
            var dialogueProject = project with { Id = dialogueId, Draft = Guid.NewGuid().ToString("N") };
            var reviewFolder = Directory.CreateDirectory(workspace.Folder(dialogueId)).FullName;
            File.WriteAllBytes(Path.Combine(reviewFolder, "project.json"), JsonSerializer.SerializeToUtf8Bytes(dialogueProject, StudioWorkspace.Json));
            File.WriteAllBytes(Path.Combine(reviewFolder, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
            File.WriteAllBytes(workspace.DraftPath(dialogueProject), JsonSerializer.SerializeToUtf8Bytes(incomplete, StudioWorkspace.Json));
            var search = new ManuscriptDialogueModel(workspace) { Q = "channel", Kind = "named", Chapter = 1 };
            Check.That(await search.OnGetAsync(dialogueId, default) is PageResult && search.Total == 1 &&
                search.Explicit == 1 && search.Available == 1, "search by chapter, spoken words and named turns");
            var target = new ManuscriptDialogue(incomplete, source).Scan().Single().Placements.Single();
            await RenderAsync(workspace, dialogueId, target.Key);
            search.Q = "Rowan";
            Check.That(await search.OnPostAsync(dialogueId, dialogueProject.Draft!, target.Key, false, default) is BadRequestResult &&
                await search.OnPostAsync(dialogueId, dialogueProject.Draft!, "invalid", true, default) is ObjectResult { StatusCode: 409 } &&
                await search.OnPostAsync(dialogueId, dialogueProject.Draft!, target.Key, true, default) is RedirectToPageResult,
                "confirmation needs a current source match on the visible page. " + search.Error);
            var saved = workspace.Project(dialogueId);
            Check.That(saved.Build != null && saved.Published == null &&
                StoryPackage.Load(workspace.BuildPath(saved)).Book.EventRules.Count == 0 &&
                new ConversationReview(source).Scan(workspace.Draft(saved)).Sites.Single().Lines is { Opening: First, Reply: Reply } &&
                await search.OnPostAsync(dialogueId, dialogueProject.Draft!, target.Key, true, default) is ObjectResult { StatusCode: 409 },
                "hand off to conversation approval, keep publication unchanged and reject stale tabs");
            Console.WriteLine("Passed manuscript dialogue filters, confirmation, stale posts, draft rebuild and review handoff.");
        }
        finally { root.Delete(true); }
    }
}
