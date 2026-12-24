using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReplySceneChecks
{
    internal static (StudioDraft Draft, ImportedBook Source) Pier()
    {
        string[] lines = ["The ferry waited at the pier. Morgan took the rope. Kit checked the tide.",
            "“Can we leave?” Morgan asked.", "“At noon,” Kit replied. A bell rang.",
            "The wind picked up.", "\"Which way?\" Kit asked. \"Head north,\" Morgan said. The ferry left."];
        var source = new ImportedBook("pier.md", "hash", 1, [new(1, "The pier", lines.Select((line, i) =>
            new SourceParagraph($"p{i}", 1, 1, line)).ToList())], []);
        var draft = FullBookCompiler.CreateDraft(source, new("The pier", "Author", "", ["Morgan", "Kit"]));
        return (draft, source);
    }

    internal static async Task RunAsync()
    {
        SpeakerReviewChecks.Run();
        SpeakerAdviceChecks.Run();
        await SpeakerModelChecks.RunAsync();
        var root = Directory.CreateTempSubdirectory("numa-replies-");
        try
        {
            var (draft, source) = Pier();
            var routes = draft.Scenes.Select(s => s.Viewpoint).Distinct().ToArray();
            var target = new ManuscriptDialogue(draft, source).Scan().First().Reply.Opportunity!;
            var approved = ReplyScenes.Approve(draft, target, "Delay departure", "At dusk,");
            Check.Throws<InvalidDataException>(() => ReplyScenes.Approve(draft, target, "Again", "At noon!"),
                "punctuation alone does not make an alternate line");
            Check.Throws<InvalidDataException>(() => ReplyScenes.Approve(draft, target, "Break", "No.\nAnother line."),
                "reject multiline replies");
            Check.Throws<InvalidDataException>(() => EditionCompiler.Write(Path.Combine(root.FullName, "stale"), "pier",
                "1.0", "Pier", "Author", approved, source with { Sha256 = "changed" }, routes), "reject stale evidence");
            Check.That(ReplyScenes.Withdraw(approved, target.Id).ApprovedReplies == null && draft.ApprovedReplies == null,
                "withdraw without changing an older revision");
            var overlap = source with { Chapters = [new(1, "The pier", [.. source.Chapters[0].Paragraphs.Take(2),
                new("p2", 1, 1, "“At noon,” Kit replied."), new("p3", 1, 1, "“Be ready,” Morgan said.")])] };
            var pairDraft = FullBookCompiler.CreateDraft(overlap, new("The pier", "Author", "", ["Morgan", "Kit"]));
            foreach (var item in new ManuscriptDialogue(pairDraft, overlap).Scan())
                pairDraft = ReplyScenes.Approve(pairDraft, item.Reply.Opportunity!, "Pause", "Let's wait,");
            Check.That(pairDraft.ApprovedReplies?.Count == 2, "locate overlapping exchanges");
            Check.Throws<BookValidationException>(() => EditionCompiler.Write(Path.Combine(root.FullName, "overlap"), "pier",
                "1.0", "Pier", "Author", pairDraft, overlap, routes), "prevent an edited answer becoming a stale opening");
            var path = Path.Combine(root.FullName, "before");
            EditionCompiler.Write(path, "reply-trial", "1.0", "Reply trial", "Author", draft, source, routes);
            var prior = StoryPackage.Load(path).Book;
            SourceDialogueChecks.Report(draft, source);
            var compiled = await RehearseAsync(draft, source, routes, Path.Combine(root.FullName, "after"));
            // Restoring media can carry a newer format into an otherwise
            // unchanged edition. Exercise the same return paths after that step.
            var combined = await RehearseAsync(draft,source,routes,Path.Combine(root.FullName,"combined"),
                prepare:async directory =>
                {
                    var path = Path.Combine(directory,"book.json");
                    var data = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllBytesAsync(path))!;
                    data["formatVersion"] = BookEdition.PerspectiveFormat;
                    await File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(data));
                });
            Check.That(combined.FormatVersion == BookEdition.PerspectiveFormat && compiled.FormatVersion == ReplyConsequences.Format,
                "reply requirements survive a newer package format without changing standalone reply compilation");
            Check.That(prior.FormatVersion < DialogueReturn.Format && compiled.Scenes.Count == prior.Scenes.Count + 2 &&
                prior.Scenes.All(old => compiled.FindScene(old.Id) is { } updated && updated.Passage == old.Passage &&
                    old.Actions.Select(a => a.Id).SequenceEqual(updated.Actions.Take(old.Actions.Count).Select(a => a.Id))),
                "add two optional decisions without replacing existing actions, routes or manuscript passages");
            Console.WriteLine("Passed reply compilation, stale evidence, withdrawal and existing route stability.");
            await ReadAsync(Path.Combine(root.FullName, "after"));
            await SpeakerReviewChecks.PlaybackAsync(root.FullName);
            await ReplyConsequenceChecks.RunAsync(root.FullName);
            ConversationChoiceChecks.Run();
            await ConversationHistoryChecks.RunAsync();
        }
        finally { root.Delete(true); }
    }

    internal static async Task<BookEdition> RehearseAsync(StudioDraft draft, ImportedBook source, string[] routes, string output,
        StudioProject? project = null, Func<string, Task>? prepare = null)
    {
        // Simulate up to two editorial decisions in the disposable import only.
        // Do not assume which chapter, character or book supplies the example.
        if (project != null)
        {
            var occupied = new ManuscriptDialogue(draft, source).Scan().Where(r => r.Reply.Opportunity != null)
                .Select(r => r.Pair.Chapter).ToHashSet();
            var identities = new ParticipationImport(draft, source);
            var review = new SpeakerReview(draft, source, identities);
            var selections = new List<SpeakerQuestion>();
            foreach (var row in review.Advise().Where(r => r.CanSelect).OrderByDescending(r => r.Advice.Strength))
            {
                if (!occupied.Add(row.Pair.Chapter)) continue;
                selections.Add(row);
                Console.WriteLine($"Simulated {row.Advice.Label} speaker confirmation in chapter {row.Pair.Chapter}.");
                if (selections.Count == 2) break;
            }
            if (selections.Count > 0) draft = review.ConfirmSelected(selections);
        }
        var places = new ManuscriptDialogue(draft, source).Scan().Select(e => e.Reply.Opportunity)
            .OfType<ReplyOpportunity>().Take(5).ToArray();
        foreach (var place in places)
            draft = project == null ? ReplyScenes.Approve(draft, place, "Ask for time", "Give me a moment,")
                : ReplyScenes.Approve(draft, place, "Offer support", "I’ll stand by you,", new("rebuff", "support"));
        EditionCompiler.Write(output, project?.BookId ?? "reply-trial", "1.0", project?.Title ?? "Reply trial", "Author", draft, source, routes);
        if (prepare != null) await prepare(output);
        var (edition, package) = BookCatalog.LoadEditionFolder(output);
        var book = package.Book;
        var scenes = book.Scenes.Where(s => s.ReplyReturn != null).ToArray();
        Check.That(scenes.Length == places.Length && book.FormatVersion >= ReplyConsequences.Format &&
            scenes.All(s => s.Actions.Count == 2 && s.Actions.All(a => a.To == s.ReplyReturn!.SourceId)),
            "compile optional answers with a common return point");
        var state = package.StartReading("as-" + FullBookCompiler.BaselineId);
        SavedRun? resumed = null;
        foreach (var scene in scenes.OrderBy(s => s.Chapter).ThenBy(s => s.SourceEntryOffset))
        {
            var link = scene.ReplyReturn!;
            var chapter = edition.Scene(link.SourceId);
            while (edition.Scene(state.SceneId).Chapter < scene.Chapter)
            {
                var forward = StoryEngine.Available(book, state).Single(ReadingControls.Continue);
                state = StoryEngine.Apply(book, state, forward.Id);
                resumed = null;
            }
            Check.That(state.SceneId == chapter.Id, "narrator route reaches the reply chapter");
            var prior = resumed ?? PreviewNavigation.Open(edition, state);
            var segments = SourceReading.Segments(edition, prior, PassageLayout.Current(book, prior));
            var marker = segments.Single(s => s.Viewpoints.Any(v => v.Id == link.EntryAction));
            Check.That(marker.AfterParagraph == scene.SourceEntryOffset && marker.Reply?.Id == link.EntryAction &&
                !SourceReading.SectionViewpoints(book, chapter).Any(role => role.Action.Id == link.EntryAction) &&
                marker.Blocks.All(b => b.TextStart + b.Text.Length <= prior.Moments[^1].Text.Length -
                    (chapter.Passage.Length - scene.SourceEntryOffset)), "stop before the original answer");
            await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(edition, prior,
                link.EntryAction, null, () => null), "the answer cannot be entered through a chapter shortcut");
            var question = Reload(await PreviewNavigation.AdvanceAsync(edition, prior, link.EntryAction, null, () => null,
                intervention: marker.AfterParagraph, sourcePart: segments.ToList().IndexOf(marker)));
            if (draft.SpeakerReviews?.Any(r => scene.Id == "role." + r.Id) == true)
            {
                var previous = question.Moments[^2];
                var through = chapter.Passage[link.OpeningStart..scene.SourceEntryOffset!.Value];
                // Studio stores a shortened journal for earlier moments in a preview.
                Check.That(previous.JournalText.TrimEnd().EndsWith(through[Math.Max(0, through.Length - 450)..], StringComparison.Ordinal),
                    "the visible history ends at the decision with the intervening prose intact after reload");
            }
            Check.That(question.State.SceneId == scene.Id && PassageLayout.VisibleText(edition, question) == scene.Passage &&
                question.Moments[^1].Menu is { Count: 2 } menu && scene.Actions.All(a => menu.Any(c => c.Id == a.Id)),
                "enter the respondent's viewpoint with only the opening and both decisions");
            var branches = new List<Reading>();
            foreach (var action in scene.Actions)
            {
                var result = Reload(await PreviewNavigation.AdvanceAsync(edition, question, action.Id, null, () => null));
                var last = result.Moments[^1];
                var listener = scene.Speech.Single().CharacterId;
                var previous = SocialDynamics.Attitude(question.State, listener, scene.ViewpointId);
                var after = SocialDynamics.Attitude(result.State, listener, scene.ViewpointId);
                Check.That(project == null ? after == previous : action == scene.Actions[1] ?
                    after.Trust == previous.Trust + 1 && after.Loyalty == previous.Loyalty + 1 :
                    after.Trust == previous.Trust - 1 && after.Resentment == previous.Resentment + 1,
                    "the selected reply alone determines how the listener reacts");
                var heard = result.State.CharacterMemories.Where(m => m.SceneId == scene.Id && m.Kind == "heard-from").ToList();
                Check.That(heard.Count == 2 && heard[0].CharacterId == scene.ViewpointId && heard[0].SubjectId == listener &&
                    heard[0].Item == scene.Passage[1..^1].Trim() && heard[1].CharacterId == listener &&
                    heard[1].SubjectId == scene.ViewpointId && heard[1].Item == action.Passage[1..^1].Trim() &&
                    heard[1].TriggerActionId == action.Id && heard[1].ReceivedAt == result.State.Minute &&
                    heard[1].Revision == result.State.Revision, "each participant hears just the other person's words");
                Check.That(result.State.SceneId == chapter.Id && last.SourceOffset == link.End &&
                    last.Text == action.Passage + chapter.Passage[link.End..], "retain the tag and continuation");
                var block = PassageLayout.Current(book, result).First();
                Check.That(block.Text.StartsWith(action.Passage, StringComparison.Ordinal) && block.VoicedLength == action.Passage.Length,
                    $"voice the exact chosen answer ({block.VoicedLength}/{action.Passage.Length})");
                Check.That(result.State.Facts.Contains(action.Id) && scene.Actions.Count(a => result.State.Facts.Contains(a.Id)) == 1 &&
                    StoryEngine.Available(book, result.State).All(a => a.Id != link.EntryAction),
                    "save the exact spoken line and retire only this decision");
                resumed = result;
                branches.Add(result.State);
            }
            if (project != null) await CompareMeetingsAsync(edition, scene, branches);
            state = resumed!.State;
        }
        Console.WriteLine($"Passed both answers and reloads in {scenes.Length} reply scenes across chapters " +
            string.Join(", ", scenes.Select(s => s.Chapter).Distinct()) + ".");
        return book;
    }

    private static async Task CompareMeetingsAsync(PublishedBook edition, Scene scene, List<Reading> branches)
    {
        var book = edition.Book;
        var listener = scene.Speech.Single().CharacterId;
        var future = book.Scenes.Where(s => s.Chapter > scene.Chapter && s.ReplyReturn == null && !s.Ending &&
            (s.ViewpointId == listener && s.People.Any(p => p.Id == scene.ViewpointId && p.CanConverse) ||
             s.ViewpointId == scene.ViewpointId && s.People.Any(p => p.Id == listener && p.CanConverse)))
            .OrderBy(s => s.Chapter).Take(4).ToList();
        Console.WriteLine($"Chapter {scene.Chapter} · checking {future.Count} later speaking scenes for this pair.");
        foreach (var meeting in future)
        {
            for (int i = 0; i < branches.Count; i++)
            {
                var state = branches[i];
                while (edition.Scene(state.SceneId).Chapter < meeting.Chapter)
                {
                    var forward = StoryEngine.Available(book, state).Single(ReadingControls.Continue);
                    state = StoryEngine.Apply(book, state, forward.Id);
                }
                branches[i] = state;
                var entry = StoryEngine.Available(book, state).FirstOrDefault(a => a.To == meeting.Id);
                if (entry == null) { Console.WriteLine($"No direct narrator entry to {meeting.Id}."); break; }
                var cut = edition.Scene(state.SceneId).Interventions.Find(m => m.ActionId == entry.Id)?.Offset;
                var arrived = StoryEngine.Apply(book, state, entry.Id, cut);
                var expected = meeting.ViewpointId == listener ? "reciprocate" : "apologize";
                var action = StoryEngine.Available(book, arrived).FirstOrDefault(a => a.IsReplyFollowUp &&
                    a.Id.EndsWith("." + expected) && a.Id.Contains(scene.Id, StringComparison.Ordinal));
                Check.That((action != null) == (meeting.ViewpointId == listener ? i == 1 : i == 0),
                    $"only the matching branch unlocks {expected} in chapter {meeting.Chapter}");
                if (action == null) continue;
                var preview = PreviewNavigation.Open(edition, arrived);
                var chosen = Reload(await PreviewNavigation.AdvanceAsync(edition, preview, action.Id, null, () => null));
                Check.That(chosen.Moments[^1].Text.Contains(action.Passage) &&
                    !StoryEngine.Available(book, chosen.State).Any(a => a.Id == action.Id),
                    "the later response is playable exactly once");
                Console.WriteLine($"Passed {expected} from chapter {scene.Chapter} to {meeting.Chapter}, as {meeting.ViewpointName}.");
            }
        }
    }

    private static async Task ReadAsync(string path)
    {
        var catalog = new BookCatalog(path);
        var store = new MemoryStore();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menu) = ProviderStub.Services(http, true);
        const string owner = "reader-pier";
        ReaderLibrary Reader() => new(catalog, store, new TestIdentity(owner), writer, menu);
        var start = await Reader().StartAsync("reply-trial", "as-source-narrator");
        var (part, marker) = start.SourceSegments.Index().First(x => x.Item.Reply != null);
        var cut = marker.AfterParagraph!.Value;
        var entry = marker.Reply!.Id;
        Check.That(marker.Blocks.All(b => !b.Text.Contains("At noon")) && start.SourceSegments[part + 1].Blocks
            .Any(b => b.Text.Contains("At noon")), "Keep reading preserves the manuscript answer");
        var question = await Reader().InterveneAsync(start.Id, start.Revision, cut, entry, start.SubmissionId, part);
        Check.That(question.ViewpointName == "Kit" && question.Choices.Count == 2 &&
            question.History.All(h => !h.Text.Contains("At noon") && !h.Text.Contains("Give me a moment")),
            "neither answer leaks into the respondent's journal");
        var original = question.Choices.Single(c => c.Label == ReplyScenes.OriginalLabel);
        var alternate = question.Choices.Single(c => c.Id != original.Id);
        var chosen = await Reader().ChooseAsync(question.Id, question.Revision, alternate.Id, question.SubmissionId);
        var fork = await Reader().ForkAsync(chosen.Id, question.Revision);
        var other = await Reader().ChooseAsync(fork.Id, fork.Revision, original.Id, fork.SubmissionId);
        var reloaded = await Reader().GetAsync(chosen.Id);
        Check.That(reloaded.History[^1].Text.StartsWith("“Give me a moment,” Kit replied.") &&
            reloaded.History.All(h => !h.Text.Contains("At noon")) &&
            other.History[^1].Text.StartsWith("“At noon,” Kit replied.") &&
            other.History.All(h => !h.Text.Contains("Give me a moment")) &&
            reloaded.SourceSegments.Single(s => s.Reply != null).Reply!.Id != entry,
            "the two readers retain separate histories and can reach the next decision");
        await Check.ThrowsAsync<InvalidOperationException>(() => Reader().InterveneAsync(chosen.Id, chosen.Revision, cut,
            entry), "a previously answered question cannot be reopened on the current branch");
        Check.That(provider.Calls == 0, "source reply choices and branch replay are fully local");
        Console.WriteLine("Passed reader branch isolation, journal privacy, optional skip, replay protection and offline decisions.");
    }

    private static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(run))!;
}
