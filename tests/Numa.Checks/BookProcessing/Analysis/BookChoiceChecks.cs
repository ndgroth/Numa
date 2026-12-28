using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BookChoiceChecks
{
    internal static async Task RunAsync()
    {
        await CheckAttributedExchangesAsync();
        CheckNewDeclarations();
        var source = new ImportedBook("Crossing.pdf", new string('b', 64), 3, [
            new(1, "The question", [new("p1", 1, 1, "Ada asked Liv about the copper compass. Liv smiled.")]),
            new(2, "The crossing", [new("p2", 2, 2, "Ada watched the river.")]),
            new(3, "The landing", [new("p3", 3, 3, "Ada held the copper compass. Liv nodded.")])], []);
        var request = new StudioRequest("The crossing", "Author", "A rural ferry crossing", ["Ada", "Liv"]);
        var draft = FullBookCompiler.CreateDraft(source, request);
        var lead = draft.Cast.Single(c => c.Name == "Ada").Id;
        var route = draft.Scenes.Where(s => s.Viewpoint == lead).OrderBy(s => s.Order).ToArray();
        var choice = route[0].Choices.Single(c => c.ChoiceEvidence != null);
        Check.That(choice.Label.Contains("Liv") && choice.Label.Contains("the copper compass") &&
            choice.ChoiceEvidence == route[0].Evidence[0] && choice.CallbackTarget == new SceneCallbackTarget(route[2].Order, route[2].Evidence[0]) &&
            route[1].Choices.All(c => c.ChoiceEvidence == null), "the proposal cites the exchange and the next recurrence, leaving a quiet crossing alone");
        var scratch = Directory.CreateTempSubdirectory("numa-book-choices-");
        try
        {
            EditionCompiler.Write(scratch.FullName, "crossing", "1.0", "The crossing", "Author", draft, source, [lead]);
            var package = StoryPackage.Load(scratch.FullName);
            var book = package.Book;
            var start = package.StartReading("as-" + lead);
            Reading Choose(Reading state, string label) =>
                StoryEngine.Apply(book, state, StoryEngine.Available(book, state).Single(a => a.Label == label).Id);
            bool Earned(Reading state) => StoryEngine.Available(book, state).Any(a => a.Label == choice.CallbackLabel);
            var middle = Choose(start, choice.Label);
            var later = Choose(middle, route[1].Choices[0].Label);
            var bypass = Choose(Choose(start, route[0].Choices[0].Label), route[1].Choices[0].Label);
            Check.That(!Earned(middle) && Earned(later) && !Earned(bypass) && !Earned(Choose(later, choice.CallbackLabel)),
                "only taking the choice earns one callback at the cited encounter");

            var quiet = await FullRoleEnrichment.EnrichAsync(draft, new QuietProvider(), scratch.FullName);
            Check.That(quiet.Scenes.SequenceEqual(draft.Scenes),
                "an approved quiet scene preserves the original words, controls and earned decisions");
        }
        finally { scratch.Delete(true); }

        var french = new ImportedBook("Traversée.pdf", new string('c', 64), 1, [
            new(1, "La question", [new("p1", 1, 1, "Ada interrogea Liv sur la boussole de cuivre. Liv montra la boussole de cuivre à Ada.")])], []);
        var translation = FullBookCompiler.CreateDraft(french, request);
        var proposal = translation.Scenes.Single(s => s.Viewpoint == lead).Choices.Single(c => c.ChoiceEvidence != null);
        Check.That(proposal.Label.Contains("Liv") && proposal.Label.Contains("la boussole de cuivre") && proposal.CallbackTarget == null,
            "a French encounter uses the original noun phrase and does not invent a later recurrence");
        var response = translation.Scenes.Single(s => s.Viewpoint == translation.Cast.Single(c => c.Name == "Liv").Id);
        Check.That(response.Choices.Single(c => c.ChoiceEvidence != null).Label.Contains("Ada"),
            "a showing resolves its named recipient and narrated object independently");
        var index = route[0].Choices.IndexOf(choice);
        route[0].Choices[index] = choice with { Label = "Let Liv find the words for the copper compass" };
        var reimport = FullBookCompiler.CreateDraft(source, request, draft);
        var retained = reimport.Scenes.Single(s => s.Viewpoint == lead && s.Chapter == 1).Choices.Single(c => c.ChoiceEvidence != null);
        Check.That(retained.Label == route[0].Choices[index].Label && retained.CallbackTarget == choice.CallbackTarget &&
            retained.CallbackLabel == choice.CallbackLabel, "re-import retains edited choices and their cited later effects");
        var shortened = source with { Chapters = source.Chapters.Take(2).ToList() };
        var partial = FullBookCompiler.CreateDraft(shortened, request, draft);
        var unlinked = partial.Scenes.Single(s => s.Viewpoint == lead && s.Chapter == 1).Choices.Single(c => c.ChoiceEvidence != null);
        Check.That(unlinked.CallbackTarget is null && unlinked.CallbackLabel == "",
            "removing the cited recurrence does not move its consequence to another passage");
        route[0].Choices[index] = choice with { ChoiceEvidence = route[2].Evidence[0] };
        Check.That(EditionCompiler.Check(draft, source, [lead]).Any(s => s.Contains("choice citation")),
            "a later quote cannot serve as evidence of an earlier action");
        Console.WriteLine("Passed cited English and French choices, quiet passages, re-import and earned callbacks.");
    }

    private static void CheckNewDeclarations()
    {
        const string first = "“I intend to chart the silver aurora,” said Rhea.";
        const string reply = "“The spectrum has shifted,” Rhea replied.";
        SceneChoice[] Decisions(string line, string follow)
        {
            var source = new ImportedBook("Sky.md", new string('a', 64), 2, [
                new(1, "Orbit", [new("o1", 1, 1, line)]),
                new(2, "Signals", [new("o2", 2, 2, follow)])], []);
            var draft = FullBookCompiler.CreateDraft(source, new("Sky", "Writer", "", ["Rhea"]));
            return draft.Scenes.SelectMany(s => s.Choices).Where(c => c.AlternateEnding != null).ToArray();
        }
        var choice = Decisions(first, reply).Single();
        Check.That(choice.Label.Contains("silver aurora") && !choice.Label.Contains("spectrum") &&
            choice.AlternateEnding!.Passage == first + "\n\n" + reply,
            "a new setting earns a closing passage from the two actual quotations without revealing later words early");
        Check.That(Decisions(first, reply.Replace("Rhea", "Pol")).Length == 0 &&
            Decisions(first.Replace("I intend to", "Should I").Replace("aurora,", "aurora?"), reply).Length == 0,
            "a different speaker or an open question cannot earn a paired ending");
    }

    private static async Task CheckAttributedExchangesAsync()
    {
        var source = new ImportedBook("Gardens.md", new string('d', 64), 2, [
            new(1, "Early callers", [
                new("a", 1, 1, "“I am certain,” replied Nora; “I have reasons for caution that I cannot disclose.”"),
                new("b", 1, 1, "“I shall ask, Simon,” said Marcel, welcoming the guest at the gate. Simon smiled.")]),
            new(2, "The reply", [
                new("c", 2, 2, "“I would prefer to wait,” Nora wrote, “until spring.”"),
                new("d", 2, 2, "“The patient stayed indoors,” Marcel replied, “and received no callers.”"),
                new("e", 2, 2, "Simon looked at the fountain.")])], []);
        var draft = FullBookCompiler.CreateDraft(source, new("Gardens", "Author", "", ["Nora", "Marcel", "Simon"]));
        SceneChoice[] Proposals(string name) => draft.Scenes.Where(s => s.Viewpoint == draft.Cast.Single(c => c.Name == name).Id)
            .SelectMany(s => s.Choices).Where(c => c.ChoiceEvidence != null).ToArray();
        var confidence = Proposals("Nora").Single();
        var welcome = Proposals("Marcel").Single();
        Check.That(confidence.Label.Contains("reasons for caution") && confidence.CallbackTarget?.Evidence.ParagraphId == "c" &&
            welcome.Label.Contains("Simon") && welcome.CallbackTarget?.Evidence.ParagraphId == "d" &&
            Proposals("Simon").Length == 0, "only the speaker earns an opportunity tied to a later attributed letter or restriction");
        var folder = Directory.CreateTempSubdirectory("numa-endings-");
        try
        {
            var roles = draft.Cast.Where(p => p.Name is "Nora" or "Marcel").Select(p => p.Id).ToArray();
            var provider = new QuietProvider();
            var prepared = await FullRoleEnrichment.EnrichAsync(draft, provider, folder.FullName);
            Check.That(provider.Requested.All(index => !roles.Contains(draft.Scenes[index].Viewpoint)) &&
                prepared.Scenes.SelectMany(s => s.Choices).Count(c => c.AlternateEnding != null) == 2,
                "provider rewrites leave both cited endpoints of each conditional ending intact");
            var edition = Path.Combine(folder.FullName, "edition");
            EditionCompiler.Write(edition, "gardens", "1.0", "Gardens", "Author", prepared, source, roles);
            await CheckEndingsAsync(new BookCatalog(edition), prepared, [confidence, welcome]);
            var report = await EditionPlaytest.RunAsync(StoryPackage.Load(edition), prepared, default, source);
            Check.That(report.AlternateEndingsPlayed == 2 && report.ChoiceComparisons.Count(c =>
                c.EarnedCallbackPlayed && c.Effect == "different endings" && c.Endings is { } pair &&
                pair.Original != pair.Alternative) == 2, "paired playtests follow both earned endings and their original routes");
        }
        finally { folder.Delete(true); }
        var host = draft.Scenes.Single(s => s.Choices.Contains(welcome));
        var index = host.Choices.IndexOf(welcome);
        host.Choices[index] = welcome with { CallbackTarget = null };
        Check.That(EditionCompiler.Check(draft, source, [host.Viewpoint]).Any(p => p.Contains("alternate ending")),
            "an alternate ending cannot silently move to the next chapter when its citation is missing");
        var revision = welcome.AlternateEnding! with { Title = "The open gate" };
        host.Choices[index] = welcome with
        {
            Label = "Offer to ask on Simon's behalf", CallbackLabel = "Explain why Simon must wait outside",
            AlternateEnding = revision
        };
        var rebuilt = FullBookCompiler.CreateDraft(source, new("Gardens", "Author", "", ["Nora", "Simon"]), draft);
        Check.That(rebuilt.Scenes.Where(s => s.Viewpoint == host.Viewpoint).SelectMany(s => s.Choices)
            .Any(c => c.Label == "Offer to ask on Simon's behalf" && c.CallbackLabel == "Explain why Simon must wait outside" &&
                c.AlternateEnding == revision), "a rediscovered role retains its action, later reply and edited ending");
        var shortened = source with { Chapters = source.Chapters.Take(1).ToList() };
        var partial = FullBookCompiler.CreateDraft(shortened, new("Gardens", "Author", "", ["Nora", "Marcel"]), draft);
        Check.That(partial.Scenes.SelectMany(s => s.Choices).All(c => c.AlternateEnding == null),
            "deleting the later passage removes its conditional ending");
        await CheckWorkspaceRevisionAsync(source, host.Choices[index]);
    }

    private sealed class Offline : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("The revision check must stay offline.");
    }

    private static async Task CheckWorkspaceRevisionAsync(ImportedBook fixture, SceneChoice edit)
    {
        var root = Directory.CreateTempSubdirectory("numa-revise-choices-");
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
            builder.Configuration["Numa:Studio:Path"] = root.FullName;
            builder.Services.AddSingleton<IStoryProvider>(new Offline());
            builder.Services.AddSingleton<StudioWorkspace>();
            using var host = builder.Build();
            var studio = host.Services.GetRequiredService<StudioWorkspace>();
            var request = new StudioRequest("Gardens", "Author", "Spring", ["Nora", "Marcel", "Simon"]);
            var text = "# Gardens\n\n" + string.Join("\n\n", fixture.Chapters.Select(ch =>
                $"## Chapter {ch.Number}: {ch.Title}\n\n" + string.Join("\n\n", ch.Paragraphs.Select(p => p.Text))));
            static FormFile Upload(MemoryStream data, string name) => new(data, 0, data.Length, "file", name);
            async Task<StudioProject> Build(StudioProject project, StudioDraft draft)
            {
                using var data = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(draft, StudioWorkspace.Json));
                await studio.UpdateDraftAsync(project.Id, Upload(data, "draft.json"), null, default);
                var built = studio.Project(project.Id);
                Check.That(built.Build != null, "the submitted editorial draft has passed the Studio playtest");
                return built;
            }
            using var markdown = new MemoryStream(Encoding.UTF8.GetBytes(text));
            var project = await studio.ImportAsync(Upload(markdown, "gardens.md"), default);
            await studio.SaveSetupAsync(project.Id, request.Title, request.Author, project.BookId, project.Edition,
                request.PeriodGuidance, "Nora, Marcel, Simon");
            var draft = studio.CreateCompleteDraft(project, studio.Source(project.Id), request);
            var marcel = draft.Cast.Single(p => p.Name == "Marcel").Id;
            var first = draft.Scenes.Single(s => s.Viewpoint == marcel && s.Chapter == 1);
            var index = first.Choices.FindIndex(c => c.AlternateEnding != null);
            first.Choices[index] = first.Choices[index] with { Label = edit.Label, CallbackLabel = edit.CallbackLabel,
                CallbackOutcome = "Marcel checked the latch again.", AlternateEnding = edit.AlternateEnding };
            var original = await Build(project, draft);

            using var patch = new MemoryStream();
            using (var zip = new ZipArchive(patch, ZipArchiveMode.Create, leaveOpen: true))
            using (var writer = new StreamWriter(zip.CreateEntry("marcel/profile.md").Open(), new UTF8Encoding(false)))
                writer.Write("# Marcel\n\n## Motivation\nHe means to keep callers outside.");
            patch.Position = 0;
            var revised = await studio.ImportAsync(null, default, castPackage: Upload(patch, "cast.zip"),
                revisionOf: (original.Id, original.Draft!));
            var rebuilt = studio.CreateCompleteDraft(revised, studio.Source(revised.Id), request);
            var retained = rebuilt.Scenes.SelectMany(s => s.Choices).Single(c => c.Label == edit.Label);
            Check.That(!Directory.Exists(studio.Folder(original.Id)) && retained.CallbackLabel == edit.CallbackLabel &&
                retained.CallbackOutcome == first.Choices[index].CallbackOutcome && retained.AlternateEnding == edit.AlternateEnding &&
                rebuilt.Scenes.SelectMany(s => s.Choices).Count(c => c.RecoveredFromReview) == 1,
                "a profile revision retains only the edited encounter after the prior workspace is retired");
            var current = await Build(revised, rebuilt);
            Check.That(studio.PlaytestReport(current)?.AlternateEndingsPlayed == 2,
                "both conditional endings remain playable after the editorial revision");

            using var changed = new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("The patient stayed indoors", "Our guest stayed upstairs")));
            var latest = await studio.ImportAsync(Upload(changed, "gardens.md"), default,
                revisionOf: (current.Id, current.Draft!));
            var choices = studio.CreateCompleteDraft(latest, studio.Source(latest.Id), request)
                .Scenes.SelectMany(s => s.Choices).ToList();
            Check.That(choices.Count(c => c.AlternateEnding != null) == 2 && choices.All(c => c.Label != edit.Label &&
                c.CallbackLabel != edit.CallbackLabel && c.AlternateEnding != edit.AlternateEnding),
                "a replacement reply at the same location cannot inherit the prior decision or its ending");
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckEndingsAsync(BookCatalog catalog, StudioDraft draft, SceneChoice[] decisions)
    {
        var store = new MemoryStore();
        using var provider = new ProviderStub();
        using var client = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(client, false);
        ReaderLibrary Reader() => new(catalog, store, new TestIdentity("reader-a"), writer, menus);
        var reader = Reader();
        var book = catalog.Current("gardens").Book;
        var endings = new HashSet<string>();
        foreach (var decision in decisions)
        {
            var role = draft.Scenes.Single(s => s.Choices.Contains(decision)).Viewpoint;
            var ending = decision.AlternateEnding!;
            var opening = await reader.StartAsync(book.Id, "as-" + role);
            var branch = await reader.ChooseAsync(opening.Id, opening.Revision, opening.Choices.Single(c => c.Label == decision.Label).Id);
            Check.That(branch.Choices.All(c => c.Label != ending.Label), "the callback must be used before its final decision");
            var response = branch.Choices.Single(c => c.Label == decision.CallbackLabel);
            var earned = await reader.ChooseAsync(branch.Id, branch.Revision, response.Id);
            var resumed = await Reader().GetAsync(earned.Id);
            var finish = resumed.Choices.Single(c => c.Label == ending.Label);
            Check.That(resumed.Choices.SequenceEqual(earned.Choices) && resumed.ContinueReading != null &&
                resumed.Choices.All(c => c.Id != response.Id), "both the earned decision and the original way forward survive reload");

            var alternative = await reader.ChooseAsync(resumed.Id, resumed.Revision, finish.Id);
            var replay = await Reader().GetAsync(alternative.Id);
            var closing = (await store.GetAsync("reader-a", alternative.Id)).Save.State;
            var history = reader.ReviewDecisions(replay);
            var sequence = history.Trace(closing.Revision);
            Check.That(sequence.Steps.Select(s => s.Title).SequenceEqual([decision.Label,decision.CallbackLabel,ending.Label]) &&
                sequence.Steps[1].FromTurn == sequence.Steps[0].Turn && sequence.Steps[2].FromTurn == sequence.Steps[1].Turn &&
                history.Search("",true).Count() == 2 && !JsonSerializer.Serialize(sequence).Contains("Earlier response"),
                "Both imported exchanges connect a decision to its earned reply and ending on the reloaded path.");
            Check.That(replay.Ended && replay.Choices.Count == 0 && replay.History[^1].Text.Contains(ending.Passage) &&
                replay.History[^1].Text == alternative.History[^1].Text && endings.Add(closing.SceneId) &&
                book.FindScene(closing.SceneId) is { Ending: true } scene && scene.ViewpointId == role,
                "each decision leads to a distinct terminal scene and the same visible closing passage on reload");

            var bypass = await reader.ForkAsync(earned.Id, 0);
            var later = await reader.ChooseAsync(bypass.Id, bypass.Revision, bypass.ContinueReading!.Id);
            Check.That(later.Choices.All(c => c.Id != finish.Id && c.Id != response.Id), "bypassing the decision cannot earn the ending");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(later.Id, later.Revision, finish.Id),
                "an unearned ending cannot be forced by sending its action ID");
            var original = await reader.ChooseAsync(later.Id, later.Revision, later.ContinueReading!.Id);
            Check.That(original.Ended && original.History[^1].Text != replay.History[^1].Text &&
                (await store.GetAsync("reader-a", original.Id)).Save.State.SceneId != closing.SceneId,
                "the original character ending remains independent of the changed reading");
        }
        Check.That(book.Scenes.Count(s => s.Ending && s.ViewpointId == FullBookCompiler.BaselineId) == 1 &&
            !book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId).SelectMany(s => s.Actions)
                .Any(a => a.To != null && endings.Contains(a.To)) && provider.Calls == 0,
            "the manuscript keeps its original ending and does not expose a character's alternate ending");
    }

    private sealed class QuietProvider : IStoryProvider
    {
        public bool Enabled => true;
        public HashSet<int> Requested { get; } = [];
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var ids = JsonSerializer.SerializeToElement(input).GetProperty("scenes").EnumerateArray()
                .Select(s => s.GetProperty("id").GetInt32()).ToArray();
            // Enrichment can submit multiple batches to the same test provider at once.
            lock (Requested) Requested.UnionWith(ids);
            return Task.FromResult<JsonElement?>(task == StoryTask.Reasoning
                ? JsonSerializer.SerializeToElement(new { approved = ids })
                : JsonSerializer.SerializeToElement(new { scenes = ids.Select(id => new { id, quiet = true, choices = Array.Empty<object>() }) }));
        }
    }
}
