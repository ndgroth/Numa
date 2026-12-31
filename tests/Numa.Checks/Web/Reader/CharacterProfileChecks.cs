using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacterProfileChecks
{
    private sealed class TestAuthors : IProfileAuthorStore
    {
        private ProfileAuthorSettings current = new(0, []);
        public Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token) =>
            Task.FromResult(current);
        public Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
            IReadOnlyList<ProfilePoint> points, CancellationToken token)
        {
            if (expected != current.Revision) throw new InvalidOperationException("Stale settings.");
            new ProfilePointValidator(book.Book).ValidateAuthorPoints(points);
            return Task.FromResult(current = new(expected + 1, points));
        }
    }

    private sealed class EditorialFiles(string directory) : IEditionEditorialFiles
    {
        internal int Calls { get; private set; }
        public async Task<byte[]?> EditorialFileAsync(string bookId, string edition, string name, CancellationToken token)
        {
            Calls++;
            var file = Path.Combine(directory, name);
            return File.Exists(file) ? await File.ReadAllBytesAsync(file, token) : null;
        }
    }

    internal static async Task RunAsync(BookCatalog catalog, string directory)
    {
        const string owner = "profile-preview";
        var store = new MemoryStore();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var identity = new ChapterJumpChecks.Developer(owner);
        var files = new EditorialFiles(directory);
        var authors = new TestAuthors();
        var profiles = new ProfileEditions(files, authors);
        ReaderLibrary Library(AuthenticationStateProvider who) =>
            new(catalog, store, who, writer, menus, profiles: profiles);
        CharacterProfileService Editor(AuthenticationStateProvider who) =>
            new(new(Library(who), store, catalog, who), store, catalog, profiles);
        var reader = Library(identity);
        var editor = Editor(identity);
        var edition = catalog.Current(Program.NikaId);
        var original = await reader.StartAsync(edition.Book.Id, PovChoices.PickerScenario(edition.Book));
        var id = original.Id;
        var before = (await store.GetAsync(owner, id)).Save;
        var openingReads = files.Calls;
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            Editor(new TestIdentity(owner)).LoadAsync(id, null, null, default), "private scores require a developer session");
        await Check.ThrowsAsync<KeyNotFoundException>(() =>
            Editor(new ChapterJumpChecks.Developer("another")).LoadAsync(id, null, null, default), "another user's reading is private");
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            editor.LoadAsync(id, null, null, new(true)), "cancelled requests never analyse an edition");
        Check.That(openingReads > 0 && files.Calls == openingReads,
            "a normal reading loads the baseline and unauthorized requests cannot fetch editorial files");
        var opening = await editor.LoadAsync(id, null, null, default);
        var karla = opening.People.Single(p => p.Name == NikaPlaytest.Karla).Id;
        var max = opening.People.Single(p => p.Name == NikaPlaytest.Max).Id;
        var physical = await editor.LoadAsync(id, max, null, default);
        var mobility = physical.Tracks.Single(t => t.Key == "mobility").Baseline;
        Check.That(mobility.DistinctBy(p => (p.Chapter, p.Minute)).Count() == mobility.Count &&
            mobility.Any(p => p is { Minute: > 0, IsObservation: true, Value: 50 } && p.Evidence?.Contains("walk") == true),
            "a recovery described later in a chapter has a timed citation and overlapping viewpoints share one anchor");
        Check.That(CharacteristicCurve.TrendIntervals(mobility).Any() &&
            !CharacteristicCurve.TrendIntervals(physical.Tracks.Single(t => t.Key == "attention").Baseline).Any(),
            "observed mobility has a visual trend while attention remains chapter-specific");
        var pair = await editor.LoadAsync(id, karla, max, default);
        Check.That(opening.TargetId == null && physical.Tracks.Any(t => t.Key == "beauty") &&
            !physical.Tracks.Any(t => t.Key == "contempt") && pair.Tracks.Any(t => t.Key == "contempt") &&
            pair.Tracks.All(t => t.Key is not ("strength" or "intelligence" or "beauty" or "femininity" or "endurance")),
            "Personal and directed traits are distinct and the profile opens on Personal.");
        await Check.ThrowsAsync<InvalidOperationException>(() => editor.SaveAsync(id, pair.Revision,
            new(karla, max, "strength", 1, 0, 100), false, default), "a new personal trait can't be assigned to a pair");
        var baseline = pair.Tracks.Single(t => t.Key == "haughtiness").Baseline;
        var chapters = edition.Book.Scenes.Select(s => s.Chapter).Distinct().Order().ToArray();
        var conversation = ChapterReplay.Targets(edition.Book).Where(s => s.ViewpointId == max &&
            s.People.Any(p => p.Id == karla && p.CanConverse && p.HearsSpeech)).MaxBy(s => s.Chapter)
            ?? throw new InvalidOperationException("Max has no playable conversation with Karla.");
        Check.That(pair.Chapters.SequenceEqual(chapters) && pair.RatedTargets.Contains(max) &&
            ProfileTimeline.Evaluate(baseline, chapters[0], 0) == 50 &&
            ProfileTimeline.Evaluate(baseline, conversation.Chapter, 0) == 100 &&
            pair.UseBaseline && edition.Book.ProfileBaseline.Count == 0,
            "registered assessments appear in the private profile without changing the catalog");
        var readCount = files.Calls;
        var edit = new ProfilePoint(karla, max, "studioTest", pair.Chapter, 10, 0, true, "unverified", "fake", 3);
        foreach (var invalid in new[] {edit with { Value = 101 }, edit with { Chapter = -1 }, edit with { Minute = -1 },
            edit with { Minute = ProfileTimeline.MinutesPerChapter }, edit with { Trait = "bad trait" },
            edit with { TargetId = karla }, edit with { ActorId = "unknown" }})
            await Check.ThrowsAsync<InvalidOperationException>(() =>
                editor.SaveAsync(id, pair.Revision, invalid, false, default), "invalid points cannot be committed");
        var saved = await editor.SaveAsync(id, pair.Revision, edit, false, default);
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            editor.SaveAsync(id, pair.Revision, edit, true, default), "stale writes cannot discard an edit");
        var active = await editor.SetInfluenceAsync(id, saved.Revision, karla, max, false, default);
        var reload = await Editor(identity).LoadAsync(id, karla, max, default);
        var track = reload.Tracks.Single(t => t.Key == "studioTest");
        Check.That(!reload.UseBaseline && reload.Revision == active.Revision &&
            track.Edits is [{ Step: true, Value: 0, Evidence: null, SceneId: null, ThroughChapter: null }] &&
            ProfileTimeline.Evaluate(track.Reading, pair.Chapter, 9) == null &&
            ProfileTimeline.Evaluate(track.Reading, pair.Chapter, 10) == 0 &&
            (await editor.LoadAsync(id, max, karla, default)).Tracks.All(t => t.Key != edit.Trait),
            "directional adjustments survive a reload, never invent a citation and preserve explicit zero");
        var after = (await store.GetAsync(owner, id)).Save;
        Check.That(JsonSerializer.Serialize(before) == JsonSerializer.Serialize(after with
            { State = after.State with { ProfileEdits = null, ProfileInfluences = null } }) &&
            !ReaderLibrary.Export(after).Contains("studioTest", StringComparison.Ordinal) &&
            files.Calls == readCount && readCount > 0 && provider.Calls == 0,
            "the editor leaves the story, suggestions, prior prose and exports intact without repeating analysis");
        var cleared = await editor.SaveAsync(id, reload.Revision, edit, true, default);
        await editor.SetInfluenceAsync(id, cleared.Revision, karla, max, true, default);
        var restored = (await store.GetAsync(owner, id)).Save;
        Check.That(JsonSerializer.Serialize(before) == JsonSerializer.Serialize(restored),
            "removing the final setting restores the legacy save shape");
        var other = new ChapterJumpChecks.Developer("another");
        var alternate = await Library(other).StartAsync(edition.Book.Id, PovChoices.PickerScenario(edition.Book));
        var shared = new ProfilePoint(karla, max, "studioTest", 1, 0, 68, true);
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            Editor(new TestIdentity(owner)).SaveAuthorAsync(id, 0, shared, false, default), "readers cannot change shared settings");
        var author = await editor.SaveAuthorAsync(id, 0, shared, false, default);
        var independent = await Editor(other).LoadAsync(alternate.Id, karla, max, default);
        var personal = await editor.SaveAsync(id, author.Revision, shared with { Value = 0 }, false, default);
        var rechecked = await Editor(other).LoadAsync(alternate.Id, karla, max, default);
        ProfileTrack Custom(ProfileSnapshot view) => view.Tracks.Single(t => t.Key == shared.Trait);
        Check.That(Custom(personal).Reading.Single().Value == 0 &&
            Custom(personal).Baseline.Single().Value == 68 && Custom(independent).Reading.Single().Value == 68 &&
            Custom(rechecked).Edits.Count == 0 && Custom(rechecked).Reading.Single().Value == 68 &&
            rechecked.AuthorRevision == 1 && rechecked.Revision == alternate.Revision,
            "a shared author decision is available across readings while an individual override stays with its owner");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            editor.SaveAuthorAsync(id, 0, shared, true, default), "stale author edits fail separately from reading edits");
        var removed = await editor.SaveAuthorAsync(id, author.AuthorRevision, shared, true, default);
        Check.That(Custom(removed).Reading.Single().Value == 0 && Custom(removed).Baseline.Count == 0 &&
            (await Editor(other).LoadAsync(alternate.Id, karla, max, default)).Tracks.All(t => t.Key != shared.Trait),
            "removing an author point never removes private edits");
        // Use the ordinary library and a real late conversation. Test settings
        // live entirely in memory. Neither reader opens the profile editor.
        var jump = new ChapterJumpService(reader, store, catalog, identity, profiles);
        var live = await reader.OpenAsync(await jump.StartAsync(id, conversation.Chapter, max, default));
        var originalState = (await store.GetAsync(owner, live.Id)).Save.State;
        var fork = await reader.ForkAsync(live.Id, originalState.Revision);
        var question = StoryEngine.Available(edition.Book, originalState)
            .First(a => a.Interaction is { Mode.Signal: false } speech && speech.Target == karla).Interaction!;
        await reader.SpeakAsync(live.Id, live.Revision, karla, question.Words, mode: question.Mode.Id);
        var receipt = (await store.GetAsync(owner, live.Id)).Save;
        var firstReply = SocialDynamics.Transcript(receipt.State);
        var activeBook = (await profiles.ForReadingAsync(edition, default)).Book;
        var beforeAsk = (await store.GetAsync(owner, fork.Id)).Save.State;
        var afterAsk = ProfileTimeline.Active(activeBook, receipt.State, max).Personal("curiosity");
        var prior = ProfileTimeline.Active(activeBook, beforeAsk, max).Personal("curiosity");
        Check.That(prior == ProfileTimeline.Active(activeBook, originalState, max).Personal("curiosity") &&
            afterAsk == (prior is int rating ? Math.Min(100, rating + 2) : 55) &&
            ProfileTimeline.Resolve(activeBook, receipt.State, max, null, "curiosity").Any(p =>
                p.Chapter == live.Chapter && p.SceneId == originalState.SceneId && p.Value == afterAsk),
            "A delivered question affects the speaker in the active reading and leaves the earlier fork untouched.");
        var warmth = new ProfilePoint(karla, max, "kindness", live.Chapter, 0, 98, true);
        await authors.SaveAuthorProfilesAsync(edition, removed.AuthorRevision, [warmth], default);
        await reader.SpeakAsync(fork.Id, fork.Revision, karla, question.Words, mode: question.Mode.Id);
        var otherReply = SocialDynamics.Transcript((await store.GetAsync(owner, fork.Id)).Save.State);
        var replay = await reader.OpenAsync(live.Id);
        var report = await editor.InspectAsync(live.Id, replay.Revision, default);
        var second = await reader.OpenAsync(fork.Id);
        var otherReport = await editor.InspectAsync(fork.Id, second.Revision, default);
        var recorded = report.Exchanges.First();
        Check.That(recorded.Actor == karla && recorded.Target == max && recorded.Chapter == conversation.Chapter &&
            recorded.Outcome == "Refusal" && recorded.Reaction is { Rule: "dismiss", Factors.Count: > 0 } &&
            recorded.Reaction.Factors.All(f => f.Trait != "kindness") &&
            otherReport.Exchanges.First().Reaction is { Rule: "conflict" } mix &&
            mix.Factors.Any(f => f is { Trait: "kindness", Value: 98, Directed: true }) &&
            report.Suggestions.Count <= StoryEngine.MaximumSuggestions &&
            report.Effects.Any(e => e.Revision == receipt.State.Revision && e.ActorId == max &&
                e.Trait == "curiosity" && e.Current == afterAsk) &&
            !ReaderLibrary.Export(receipt).Contains("ProfileReaction") &&
            !ReaderLibrary.Export(receipt).Contains(recorded.Reaction.Summary),
            "The private inspector keeps the delivered decision separate from new scores, later readings and public exports.");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            Editor(new TestIdentity(owner)).InspectAsync(live.Id, replay.Revision, default), "the inspector requires local access");
        await Check.ThrowsAsync<KeyNotFoundException>(() =>
            Editor(other).InspectAsync(live.Id, replay.Revision, default), "the inspector checks the reading owner");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            editor.InspectAsync(live.Id, replay.Revision - 1, default), "the inspector rejects stale revisions");
        Check.That(originalState.ProfileEdits == null && originalState.ProfileInfluences == null &&
            firstReply is { DeliberateReply: true, Response: "refused" } &&
            otherReply is { DeliberateReply: true } && firstReply.Detail != otherReply.Detail &&
            replay.Snapshot!.Save.Moments[^1].Text == receipt.Moments[^1].Text &&
            replay.Snapshot.Save.Moments[^1].Menu!.SequenceEqual(receipt.Moments[^1].Menu!) &&
            SocialDynamics.Transcript(replay.Snapshot.Save.State)?.Detail == firstReply.Detail && provider.Calls == 0,
            "The library consults the current baseline for a new conversation and keeps a former answer and menu on reload.");
        Console.WriteLine($"Nika chapter {live.Chapter} · same question to Karla as Max · {firstReply?.Response} / {otherReply?.Response}.");
        Console.WriteLine("Passed private profile access, source binding, persistence, invalid edits, concurrency and undo.");
    }
}
