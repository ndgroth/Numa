using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EditionWalkthroughChecks
{
    public static async Task GoldRushAsync(BookCatalog catalog)
    {
        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var identity = new TestIdentity("reader-a", registered: true);
        var reader = new ReaderLibrary(catalog, store, identity, writer, menus);
        var run = await reader.StartAsync(Program.NikaId);
        var book = catalog.Current(Program.NikaId);
        if (book.Book.FindScene("charts") is null)
        {
            await CharacterOpeningsAsync(reader, store, book);
            if (book.Book.Scenarios.Any(s => s.Id == "as-karla-reich"))
                await KarlaMessageAsync(reader);
            await CheckReadingDeletionAsync(reader, run.Id);
            await CompleteGoldRushAsync(reader, store, book);
            return;
        }
        var fullMainRoute = book.Book.FindScene("baseline-89-close") is not null;
        var chapters = new HashSet<int> { run.Chapter };
        var physicalEdition = book.Scene("charts").PlaceId is not null;
        var manuscript = new Dictionary<int, List<string>>();
        var visited = new HashSet<string>();
        var scored = new HashSet<int>();
        var illustrated = new HashSet<int>();
        var heard = new HashSet<(int Chapter, string Cue)>();
        async Task RecordSource()
        {
            var save = (await store.GetAsync("reader-a", run.Id)).Save;
            if (!visited.Add(save.State.SceneId)) return;
            var scene = book.Scene(save.State.SceneId);
            if (scene.Insets is { Count: > 0 } photos)
            {
                var turn = save.Moments.Count - 1;
                Check.That(run.Insets.Count == photos.Count && run.Insets.All(photo =>
                    PassageLayout.AllowsArt(book, save, photo.File, turn, 0) &&
                    !PassageLayout.AllowsArt(book, save, photo.File, turn + 1, 0) &&
                    save.Moments[turn].Text.AsSpan(0, photo.End).EndsWith(
                        photos.Single(p => p.File == photo.File).AfterText, StringComparison.Ordinal)),
                    $"photographs follow the exact arrival and reading turn in {scene.Id}");
            }
            var actor = DialogueCast.Viewpoint(book.Book, scene.At(save.State));
            Check.That(run.Viewpoint?.Name == actor?.Name,
                $"the active profile follows the scene viewpoint at {scene.Id}");
            if (run.Viewpoint?.PortraitUrl is { } portrait)
            {
                var file = Uri.UnescapeDataString(portrait.Split('/')[^1]);
                Check.That(actor != null && file == DialogueCast.Portrait(scene, save.State, actor.Id, actor.Portrait) &&
                    PassageLayout.AllowsArt(book, save, file, null, 0),
                    $"the active portrait is authorized for this exact appearance at {scene.Id}");
            }
            else if (actor?.Portrait is { } available)
                Check.That(!PassageLayout.AllowsArt(book, save, available, null, 0),
                    $"the reader only uses initials when the portrait is unavailable at {scene.Id}");
            Check.That(save.Moments[^1].Text.Contains(scene.Passage, StringComparison.Ordinal),
                $"the saved reading includes all source text at {scene.Id}");
            if (!manuscript.TryGetValue(scene.Chapter, out var passages)) manuscript.Add(scene.Chapter, passages = []);
            passages.Add(scene.Passage);
            var sound = SoundFrame.FromReading(book, save);
            if (sound.Music is not null) scored.Add(scene.Chapter);
            if (save.Moments[^1].Image is not null) illustrated.Add(scene.Chapter);
            foreach (var cue in sound.PassageSounds) heard.Add((scene.Chapter, cue.Cue));
        }
        if (fullMainRoute) await RecordSource();
        Guid? bookCopy = null;
        async Task Choose(string action)
        {
            run = run.Choices.Any(c => c.Id == action) ? await reader.ChooseAsync(run.Id, run.Revision, action)
                : await reader.CustomAsync(run.Id, run.Revision, action);
            chapters.Add(run.Chapter);
            if (fullMainRoute) await RecordSource();
        }
        foreach (var action in new[] { "open-gate", "take-room", "reach-thursday", "read-letter", "turn-globe",
            "open-globe", "search-shelves", "use-dark-key", "listen", "take-key-back", "open-the-ledger" })
        {
            await Choose(action);
            if (physicalEdition && action == "reach-thursday")
            {
                await Choose("pick up the first book of the shelf");
                bookCopy = (await store.GetAsync("reader-a", run.Id)).Save.State.PersonalItems.Single().Id;
            }
        }
        var labels = catalog.Current(Program.NikaId).Metadata.ChapterLabels!;
        // Edition revisions kept the original action and scene IDs when
        // optional episodes acquired their own printed chapter numbers.
        var inserts = new Dictionary<string,(string Enter,string Exit)>
        {
            ["in-her-own-hand"]=("ask-about-replacing-the-book","keep-the-receipt"),
            ["the-door-stayed-shut"]=("get-cancellations-initialled","keep-the-account-private"),
            ["present-for-the-review"]=("collect-corrected-fare-statement","keep-observation-card"),
            ["the-full-line"]=("ask-to-see-the-hours","keep-the-full-line")
        };
        var sourceRoute = book.Book.Scenes.Where(s => s.ViewpointId == "source-narrator" &&
            s.Id.StartsWith("manuscript-",StringComparison.Ordinal) && !s.Ending)
            .GroupBy(s => s.Chapter).ToDictionary(g => g.Key,g => g.OrderBy(s => s.Id.Length).First());
        var added = inserts.Where(p => book.Book.FindScene(p.Key) is { } entry &&
            sourceRoute.TryGetValue(entry.Chapter,out var source) && entry.Title == source.Title)
            .ToDictionary(p => book.Scene(p.Key).Chapter,p => p.Value);
        for (var ordinal = 4; ordinal <= labels.Count; ordinal++)
        {
            var printed = labels[ordinal-1];
            var sourceId = sourceRoute.GetValueOrDefault(ordinal)?.Id;
            var chapter = sourceId != null && int.TryParse(sourceId["manuscript-".Length..],out int stable) ? stable : ordinal;
            Check.That(run.Chapter == ordinal && run.ChapterLabel(ordinal) == printed,
                $"the continuous reading reaches chapter {printed}, currently {run.SceneTitle}");
            if (added.TryGetValue(ordinal,out var insert))
            {
                await Choose(added.TryGetValue(ordinal+1,out var extra) ? extra.Enter : insert.Exit);
                continue;
            }
            if (chapter == 79)
                Check.That(run.Choices.Any(c => c.Id == "ask-about-thursday"), "Nina has a record of the hours owed");
            if (chapter == 84)
                Check.That(run.Choices.Any(c => c.Id == "refer-the-conflict"), "the earlier warning changed a later request");
            if (chapter == 85)
                Check.That(run.Choices.Any(c => c.Id == "remember-pantry-call"), "the pantry call is known on the final evening");
            if (physicalEdition && chapter == 31)
            {
                await Choose("set the book on the hall table");
                await Choose("inspect the hall table");
                Check.That(run.Paragraphs.Any(p => p.Contains("The first book is on the hall table.")), "an authored inspection includes the copy left on the hall table");
            }
            if (physicalEdition && chapter == 69)
            {
                Check.That(run.ViewpointName == "Karla", "the hall is revisited by a different character");
                await Choose("find the first book");
                Check.That(run.Paragraphs.Any(p => p.Contains("The first book is on the hall table.")), "Karla can see the same book after Max leaves it and the reader resumes");
                await Choose("take the first book from the hall table");
                var reclaimed = (await store.GetAsync("reader-a", run.Id)).Save.State.PersonalItems.Single();
                Check.That(reclaimed.Id == bookCopy && reclaimed.HolderId == "karla-reich" && reclaimed.Placement is null,
                    "Karla acquires Max’s original copy and clears its position on the table");
            }
            var suffix = chapter.ToString("00");
            if (chapter == 12 && book.Scene((await store.GetAsync("reader-a", run.Id)).Save.State.SceneId)
                .Actions.Find(a => a.Id == "observe-12") is { Episode: { } purpose } alternative)
            {
                var previous = (await store.GetAsync("reader-a", run.Id)).Save;
                var branch = await PreviewNavigation.AdvanceAsync(book, previous, null, alternative.Id, () => null);
                Check.That(EpisodeMemory.Find(book.Book, branch.State, alternative.Label)
                    .Any(episode => episode.Purpose == purpose.Purpose),
                    "the chapter 12 detour recalls its cited purpose on its own branch");
            }
            await Choose("act-" + suffix);
            if (fullMainRoute && chapter is 33 or 72 or 74)
            {
                var state = (await store.GetAsync("reader-a", run.Id)).Save.State;
                var privateFinding = book.Book.Facts.Single(f => f.Id == "recognises-max").Label;
                var disclosure = book.Book.Facts.Single(f => f.Id == "identity-disclosed").Label;
                var recognition = CharacterRecall.Assess(book.Book, state, privateFinding);
                var acknowledgment = CharacterRecall.Assess(book.Book, state, disclosure);
                Check.That(recognition.Evidence.Contains(privateFinding) == (chapter == 33) &&
                    acknowledgment.Evidence.Contains(disclosure) == (chapter == 74),
                    $"recall respects the active viewpoint and recognition timeline in chapter {chapter}");
            }
            if (chapter == 37)
            {
                reader = new ReaderLibrary(catalog, store, identity, writer, menus);
                run = await reader.GetAsync(run.Id);
            }
            if (chapter == 62 && run.Choices.Any(c => c.Id == "case17-date")) await Choose("case17-date");
            if (ordinal < labels.Count)
                await Choose(added.TryGetValue(ordinal+1,out var following) ? following.Enter : "continue-" + suffix);
            var followup = chapter switch
            {
                34 => "silk-blouse-1",
                46 => "julian-coat-1",
                59 => "the-weekend-1",
                64 => "leave-collar-followup",
                74 => "the-appointment-card-1",
                _ => null
            };
            if (followup is not null && run.Chapter == ordinal) await Choose(followup);
        }
        if (fullMainRoute)
        {
            await Choose("finish-89");
            for (var chapter = 1; chapter <= labels.Count; chapter++)
            {
                var source = sourceRoute[chapter].Passage;
                if (chapter == labels.Count) source += "\n\n" + book.Scene("manuscript-ending").Passage;
                Check.That(string.Join("\n\n", manuscript[chapter]) == source,
                    $"the interactive Chapter {chapter} retains every manuscript paragraph in sequence");
            }
            Check.That(illustrated.Count == labels.Count && scored.Count == labels.Count &&
                new[] { (1, "keys"), (3, "machine"), (19, "bell"), (book.Scene("baseline-85").Chapter, "thunder"),
                    (book.Scene("baseline-89").Chapter, "thunder") }.All(heard.Contains),
                "the complete main route carries the approved chapter art and score and plays the prepared atmospheric effects");
        }
        Check.That(run.Ended && chapters.SetEquals(Enumerable.Range(1, labels.Count)), "the main reading reaches the canonical ending after a resume");
        Console.WriteLine($"Passed a continuous reading of Nika through all {labels.Count} chapters.");

        if (book.Book.Scenarios.Any(s => s.Id == "as-source-narrator"))
            await CompleteManuscriptAsync(catalog, book);

        if (book.Book.FindScene("view-graham-pike-2")?.Insets is { Count: > 0 } garden)
        {
            var other = await reader.StartAsync(book.Book.Id, "as-graham-pike");
            var first = (await store.GetAsync("reader-a", other.Id)).Save;
            Check.That(!PassageLayout.AllowsArt(book, first, garden[0].File, 0, 0),
                "the gardener cannot see a later photograph before reaching its passage");
            other = await reader.ChooseAsync(other.Id, other.Revision, "view-graham-pike-1-a");
            var second = (await store.GetAsync("reader-a", other.Id)).Save;
            Check.That(other.Insets.Any(photo => photo.File == garden[0].File) &&
                PassageLayout.AllowsArt(book, second, garden[0].File, 1, 0),
                "the alternate viewpoint shows the shared photograph at its own anchor");
            Console.WriteLine("Passed alternate viewpoint photograph checks.");
        }
    }

    private static async Task CheckReadingDeletionAsync(ReaderLibrary reader, Guid id)
    {
        var before = await reader.RunsAsync();
        Check.That(before.Count >= 3 && before.Any(r => r.Id == id), "multiple independent readings appear on the shelf");
        try
        {
            await reader.DeleteAsync(id, new CancellationToken(canceled: true));
            throw new InvalidOperationException("The cancelled deletion completed.");
        }
        catch (OperationCanceledException) { }
        Check.That((await reader.RunsAsync()).Count == before.Count, "cancellation leaves the saved readings intact");
        await reader.DeleteAsync(id);
        var remaining = await reader.RunsAsync();
        Check.That(remaining.Select(r => r.Id).ToHashSet().SetEquals(before.Where(r => r.Id != id).Select(r => r.Id)),
            "only the selected reading disappears from the shelf");
        Check.That((await reader.GetAsync(remaining[0].Id)).Id == remaining[0].Id, "another reading can still be resumed");
        Console.WriteLine("Passed cancellation, single-session deletion and sibling resume.");
    }

    // Both branches make the same intervening decisions. Only Karla's choice
    // at departure should make the later message available.
    private static async Task KarlaMessageAsync(ReaderLibrary reader)
    {
        const string callback = "view-karla-reich-4-recall";
        async Task<ReadingView> Choose(ReadingView view, string action)
        {
            Check.That(view.Choices.Any(c => c.Id == action), $"Karla can choose {action}");
            return await reader.ChooseAsync(view.Id, view.Revision, action, view.SubmissionId);
        }

        async Task<ReadingView> Return(ReadingView start, string opening)
        {
            var hotel = await Choose(start, opening);
            var yard = await Choose(hotel, "view-karla-reich-2-a");
            var arrival = await Choose(yard, "view-karla-reich-3-a");
            var restored = await reader.GetAsync(arrival.Id);
            Check.That(restored.Choices.SequenceEqual(arrival.Choices) && restored.Chapter == 30,
                "Karla's return offers the same choices after reload");
            return restored;
        }

        var departure = await reader.StartAsync(Program.NikaId, "as-karla-reich");
        Check.That(departure.ImageUrl is null, "Karla's separately written airport scene does not inherit the house illustration");
        var joke = await Return(departure, "view-karla-reich-1-a");
        var alternative = await reader.ForkAsync(joke.Id, 0);
        var photo = await Return(alternative, "view-karla-reich-1-b");
        bool RemembersJoke(ReadingView view) => view.Notes!.Value.Perspectives.Any(n =>
            n is { Kind:"knows", Current:true, Topic:"The joke about the house" } &&
            n.Text.Contains("the house eating him",StringComparison.Ordinal));
        Check.That(RemembersJoke(joke) && !RemembersJoke(photo) && !RemembersJoke(departure),
            "Karla's notebook at chapter 30 remembers the earned airport message only on her own route");
        Check.That(joke.Choices.Any(c => c.Id == callback) && !photo.Choices.Any(c => c.Id == callback),
            "only the reading that sent the airport joke can revisit it");
        var earlier = departure.Choices.Single(c => c.Id == "view-karla-reich-1-a").Label;
        Check.That(joke.DecisionHints.TryGetValue(callback,out var hint) && hint.EarlierChoice == $"After you chose “{earlier}”" &&
            !photo.DecisionHints.ContainsKey(callback) && joke.Plans!.Causes.Any(c => c.Contains(earlier,StringComparison.Ordinal)),
            "Karla's earlier decision explains the airport callback only on the route that earned it");
        await Check.ThrowsAsync<InvalidOperationException>(
            () => reader.ChooseAsync(photo.Id, photo.Revision, callback, photo.SubmissionId),
            "a stale action from the other reading cannot recover an unsent message");
        var after = await Choose(joke, callback);
        var reloaded = await reader.GetAsync(after.Id);
        Check.That(after.Chapter == 31 && reloaded.Paragraphs.SequenceEqual(after.Paragraphs) &&
            reloaded.Choices.SequenceEqual(after.Choices) && (await reader.GetAsync(photo.Id)).Revision == photo.Revision,
            "the callback survives reload without changing the other reading");
        await DecisionJournalChecks.GoldRushAsync(reader, departure, reloaded, photo);
        PathComparisonChecks.GoldRush(reloaded, photo, 0);
        Console.WriteLine("Passed Karla's departure fork, chapter 30 callback, rejection and replay.");
    }

    private static void AuditCharacterRoute(PublishedBook book, Scenario scenario)
    {
        var state = book.StartReading(scenario.Id);
        var role = book.Scene(state.SceneId).ViewpointId;
        int scenes = 0, enriched = 0, decisions = 0;
        while (!book.Scene(state.SceneId).Ending && scenes < book.Book.Scenes.Count)
        {
            var scene = book.Scene(state.SceneId);
            var menu = StoryEngine.Suggest(book.Book, state);
            Check.That(menu.Count <= StoryEngine.MaximumSuggestions && menu.All(a => !ReadingControls.Utility(a)),
                "story menu contains decisions only");
            if (menu.Count > 0) decisions++;
            if (menu.Any(EncounterChoices.IsResponse)) enriched++;
            var available = StoryEngine.Available(book.Book, state);
            var onward = available.FirstOrDefault(ReadingControls.Continue) ??
                menu.FirstOrDefault(a => a.To != null && book.Scene(a.To).ViewpointId == role);
            Check.That(onward != null, $"no way forward in {scene.Id}");
            state = StoryEngine.Apply(book.Book, state, onward!.Id);
            scenes++;
        }
        Check.That(book.Scene(state.SceneId).Ending, "Max reaches the ending using chapter controls and decisions");
        Console.WriteLine($"Passed Max route: {scenes} playable scenes, {decisions} with decisions, {enriched} with contextual additions.");
    }

    private static async Task CharacterOpeningsAsync(ReaderLibrary reader, MemoryStore store, PublishedBook book)
    {
        var chapter = book.Book.Scenes.Single(s => s.ViewpointId == "source-narrator" && s.Chapter == 1 && !s.Ending);
        var shared = book.SharedStories.Single(s => s.IsChapterReading);
        if (shared.Roles.Length >= 3)
        {
            var room = SharedReading.Start(shared, false);
            var open = Enumerable.Range(2, shared.Roles.Length - 2).ToArray();
            room = room.Apply(shared, 0, new(SharedMove.Remember, 0, 0), open);
            Check.Throws<InvalidOperationException>(() => room.SwitchRole(shared, 0, 1, open), "cannot take a partner's role");
            var switched = room.SwitchRole(shared, 0, 2, open);
            Check.That(switched.ReaderAt(2) == 0 && switched.ReaderAt(0) == 2 && switched.Section == room.Section &&
                switched.Positions[2] == room.Positions[0] && switched.Marks?.Single().Reader == switched.ReaderAt(2),
                "changing seats keeps the reader's page and private memory");
            Check.Throws<InvalidOperationException>(() => switched.Apply(shared, 2,
                new(SharedMove.Next, 0, 0) { ExpectedSeat = 0 }, [0]), "a stale tab cannot act for a new character");
        }
        foreach (var name in new[] { NikaPlaytest.Max, NikaPlaytest.Karla })
        {
            var picker = await reader.StartAsync(book.Book.Id);
            var role = picker.Personas.Single(p => p.Name == name);
            var selected = await reader.ChoosePersonaAsync(picker.Id, picker.Revision, role.ActionId, picker.SubmissionId);
            var save = (await store.GetAsync("reader-a", selected.Id)).Save;
            var scene = book.Scene(save.State.SceneId);
            var first = role.Aliases.Prepend(name).Select(n => chapter.Passage.IndexOf(n, StringComparison.Ordinal))
                .Where(i => i >= 0).Min();
            var split = chapter.Passage.LastIndexOf("\n\n", first, StringComparison.Ordinal);
            var start = split < 0 ? 0 : split + 2;
            // Shared reading follows the uninterrupted manuscript. A solo opening
            // stops at the next reviewed intervention, including its art boundary.
            var end = chapter.Interventions.Where(c => c.Offset > scene.SourceEntryOffset)
                .Select(c => c.Offset).DefaultIfEmpty(chapter.Passage.Length).Min();
            var expected = chapter.Passage[start..end];
            var seat = Array.IndexOf(shared.Roles, scene.ViewpointId);
            Check.That(seat >= 0, $"{name} can claim a shared role");
            var view = shared.Sections[0].Views[seat];
            var lines = view.Pages.SelectMany((text, page) => view.PageSpeech![page]
                .Select(line => text.Substring(line.Start, line.Length)));
            Check.That(string.Join("\n\n", view.Pages) == chapter.Passage[start..] &&
                lines.SequenceEqual(chapter.Speech.Where(line => line.CharacterId == scene.ViewpointId && line.Start >= start)
                    .Select(line => chapter.Passage.Substring(line.Start, line.Length))),
                $"{name} gets the original opening and only their own dialogue across shared pages");
            Check.That(selected.Viewpoint?.Name == name && selected.Revision == picker.Revision + 1 &&
                save.Moments[^1].Text == expected && selected.Passage.Count > 10 &&
                selected.Passage[0].Text.StartsWith(expected[..30], StringComparison.Ordinal) &&
                selected.Choices.All(c => !c.Label.StartsWith("Continue as ", StringComparison.Ordinal)),
                $"{name} opens the original prose at the first mention without a second selection");
            Check.That(PassageLayout.VisibleText(book, save) == scene.Passage &&
                selected.Insets.All(i => i.End <= expected.Length) &&
                selected.Insets.Count == chapter.Insets!.Count(i => expected.Contains(i.AfterText, StringComparison.Ordinal)),
                "chapter artwork is rebased while character knowledge stays local to the encounter");
            var preview = PreviewNavigation.Open(book, book.StartReading(null));
            preview = await PreviewNavigation.AdvanceAsync(book, preview, role.ActionId, null, () => null);
            var reopened = await reader.GetAsync(selected.Id);
            Check.That(preview.Moments[^1].Text == expected && reopened.Passage.SequenceEqual(selected.Passage) &&
                reopened.Choices.SequenceEqual(selected.Choices), "the opening survives replay and is shared by Studio");
            var plate = chapter.Image ?? throw new InvalidOperationException("The opening chapter needs a plate.");
            var turn = save.Moments.Count - 1;
            var complete = end == chapter.Passage.Length;
            Check.That(selected.ImageUrl == (complete ? book.AssetUrl(plate, selected.Id) : null) &&
                reopened.ImageUrl == selected.ImageUrl && PassageLayout.CurrentIllustration(book, preview) == (complete ? plate : null) &&
                PassageLayout.AllowsArt(book, save, plate, turn, 0, plate: true) == complete,
                $"{name}'s chapter plate stays hidden at a partial opening in the reader, on reload and in Studio");
            if (name != NikaPlaytest.Max) continue;
            Check.That(reopened.ContinueReading?.Label == "Read chapter 2" && reopened.RejoinBook != null &&
                reopened.Choices.All(c => c.Id != reopened.ContinueReading.Id && c.Id != reopened.RejoinBook.Id) &&
                !reopened.Choices.Any(c => c.Label is "Commit this moment to memory" or "Recall the earlier encounter"),
                "only decisions occupy the menu, with a separate chapter link");
            var mark = new PersonalMark(Guid.NewGuid(), reopened.History.Count - 1, 3, 7, PersonalMarkKind.Bookmark, "", "");
            Check.That(AnnotationText.Quote(reopened, mark, 0, 7) == "Max reached the house," &&
                AnnotationText.Quote(reopened, mark, 0, 5) == "Max reached", "remember only visible words from this page");
            var scenario = NikaPlaytest.Opening(book, name);
            await CheckChapterSwitchesAsync(reader, store, book, scenario);
            await CheckOpeningOfferAsync(reader, store, book, scenario, reopened);
            AuditCharacterRoute(book, scenario);
            var forward = reopened.ContinueReading!;
            var second = await reader.ChooseAsync(selected.Id, reopened.Revision, forward.Id, reopened.SubmissionId);
            Check.That(second.Viewpoint?.Name == name && second.Chapter == 2 && second.Passage.Count > 4 &&
                !second.Paragraphs[0].Contains("The moment passes.", StringComparison.Ordinal),
                "the next chapter keeps the selected character without another one-line transition");
        }
        Console.WriteLine("Passed Max and Karla manuscript openings, preserved viewpoint, media, resume and chapter navigation.");
    }

    private static async Task CheckOpeningOfferAsync(ReaderLibrary reader, MemoryStore store, PublishedBook book,
        Scenario scenario, ReadingView reopened)
    {
        var scene = book.Scene(scenario.Scene);
        Check.That(scene.Passage.Contains("another drink", StringComparison.OrdinalIgnoreCase),
            "Max's encounter includes the offer");
        var focus = reopened.Choices.Single(c => c.Label == "Let the offer hang for a moment");
        var coffee = reopened.Choices.Single(c => c.Label == "Decline the drink and stick to coffee");
        var oldMenu = await reader.StartAsync(book.Book.Id, scenario.Id);
        var row = await store.GetAsync("reader-a", oldMenu.Id);
        var controls = scene.Actions.Where(ReadingControls.Utility).Select(a => new ChoiceCard(a.Id, a.Label)).ToList();
        var moments = row.Save.Moments.ToList();
        moments[^1] = moments[^1] with { Menu = controls };
        await store.WriteAsync("reader-a", book, row.Save with { Moments = moments }, row.Revision);
        var refreshed = await reader.GetAsync(oldMenu.Id);
        Check.That(refreshed.Choices.Contains(coffee) && refreshed.Choices.Contains(focus) &&
            !refreshed.Choices.Intersect(controls).Any(), "an existing save refills every utility slot with ranked decisions");
        var declined = await reader.ChooseAsync(refreshed.Id, refreshed.Revision, coffee.Id, refreshed.SubmissionId);
        Check.That(declined.Chapter == 1 && declined.ContinueReading != null &&
            declined.Choices.All(c => c.Id != coffee.Id && c.Id != focus.Id && c.Label != "Let the offer of drink pass") &&
            (await reader.GetAsync(declined.Id)).Paragraphs.SequenceEqual(declined.Paragraphs),
            "declining closes the offer immediately and replay cannot reopen the refusal");
        var fork = await reader.StartAsync(book.Book.Id, scenario.Id);
        var crowded = await store.GetAsync("reader-a", fork.Id);
        var inspections = StoryEngine.Available(book.Book, crowded.Save.State)
            .Where(a => book.Book.Inspections.ContainsKey(a.Id)).Take(3).Select(a => new ChoiceCard(a.Id, a.Label)).ToList();
        Check.That(inspections.Count > 0, "the current encounter has an inspection");
        // A saved menu may contain inspections that are no longer available.
        var stale = book.Book.Inspections.Where(pair => inspections.All(c => c.Id != pair.Key))
            .Take(3 - inspections.Count).Select(pair => new ChoiceCard(pair.Key, "Examine " + pair.Value.Topic)).ToList();
        var crowdedMoments = crowded.Save.Moments.ToList();
        crowdedMoments[^1] = crowdedMoments[^1] with { Menu = [.. inspections, .. stale] };
        await store.WriteAsync("reader-a", book, crowded.Save with { Moments = crowdedMoments }, crowded.Revision);
        fork = await reader.GetAsync(fork.Id);
        Check.That(inspections.Count + stale.Count == 3 && !fork.Choices.Select(c => c.Id).Intersect(stale.Select(c => c.Id)).Any() &&
            fork.Choices.Contains(coffee) && fork.Choices.Contains(focus) &&
            fork.Choices.Count <= StoryEngine.MaximumSuggestions, "an inspection-heavy save also offers both responses");
        var paused = await reader.ChooseAsync(fork.Id, fork.Revision, focus.Id, fork.SubmissionId);
        Check.That(paused.Chapter == 1 && paused.Choices.All(c => c.Id != focus.Id) &&
            !paused.KnownFacts.Contains(scene.Passage) &&
            paused.ContinueReading != null,
            "pausing leaves the route open without granting the unchosen observation");
        var reply = paused.Choices.Single(c => c.Label == "Let the offer of drink pass");
        var answered = await reader.ChooseAsync(paused.Id, paused.Revision, reply.Id, paused.SubmissionId);
        Check.That(answered.ContinueReading != null && !answered.Choices.Any(c => c.Id == reply.Id),
            "a specific follow-up lasts only for the corresponding encounter");
    }

    private static async Task CheckChapterSwitchesAsync(ReaderLibrary reader, MemoryStore store, PublishedBook book, Scenario scenario)
    {
        var current = await reader.StartAsync(book.Book.Id, scenario.Id);
        var preview = PreviewNavigation.Open(book, book.StartReading(scenario.Id));
        bool switchedToKarla = false, checkedGallery = false;
        // The opening is cut short by an intervention. Test the switch and the
        // historical gallery at complete encounters that offer those controls.
        for (int step = 0; step < 12 && !(switchedToKarla && checkedGallery); step++)
        {
            var scene = book.Scene(preview.State.SceneId);
            var next = current.ContinueReading ?? current.Choices.First(c => scene.Actions.Any(a => a.Id == c.Id &&
                a.To is { } to && to != scene.Id && book.Scene(to).ViewpointId == scene.ViewpointId));
            current = await reader.ChooseAsync(current.Id, current.Revision, next.Id, current.SubmissionId);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, next.Id, null, () => null);
            if (!switchedToKarla && current.SectionPersonas.FirstOrDefault(p => p.Name == NikaPlaytest.Karla) is { } karla)
            {
                var fork = await reader.ForkAsync(current.Id, current.Revision);
                var other = await reader.ChoosePersonaAsync(fork.Id, fork.Revision, karla.ActionId, fork.SubmissionId);
                Check.That(other.Chapter == current.Chapter && other.Viewpoint?.Name == NikaPlaytest.Karla &&
                    other.Passage.Count > 10 && other.SectionPersonas.Any(p => p.Name == NikaPlaytest.Max),
                    "switch directly from Max to Karla in the same chapter and offer the return route");
                switchedToKarla = true;
            }
            if (checkedGallery || current.ImageUrl == null || current.SectionPersonas.Count == 0 || !current.UsesChapterNarration ||
                book.Scene(preview.State.SceneId).ViewpointPortrait is not { } portrait) continue;
            var reopened = await reader.GetAsync(current.Id);
            var save = (await store.GetAsync("reader-a", current.Id)).Save;
            var turn = save.Moments.Count - 1;
            var plate = book.Scene(save.Moments[^1].Narration!.SceneId).Image
                ?? throw new InvalidOperationException("The linked chapter needs its plate.");
            var gallery = reopened.Artwork!.Page([new(turn, "scene", 0), new(turn, "actor", 0)], 0, null);
            Check.That(current.ImageUrl == book.AssetUrl(plate, current.Id) && reopened.ImageUrl == current.ImageUrl &&
                PassageLayout.CurrentIllustration(book, preview) == plate &&
                PassageLayout.AllowsArt(book, save, plate, turn, 0, plate: true) &&
                reopened.Viewpoint?.PortraitUrl == book.AssetUrl(portrait, reopened.Id) &&
                gallery.Count == 2 && gallery[0].Url == $"{current.ImageUrl}?plate=true&turn={turn}" &&
                gallery[1].Person == NikaPlaytest.Max && gallery[1].Url == reopened.Viewpoint!.PortraitUrl,
                "Max's linked plate and portrait remain distinct after reload, and the plate agrees with Studio");
            var branch = await reader.ForkAsync(current.Id, current.Revision);
            var switched = await reader.ChoosePersonaAsync(branch.Id, branch.Revision,
                branch.SectionPersonas.First().ActionId, branch.SubmissionId);
            var after = (await store.GetAsync("reader-a", switched.Id)).Save;
            Check.That(switched.ImageUrl == branch.ImageUrl && PassageLayout.AllowsArt(book, after, plate, turn, 0, plate: true) &&
                switched.Artwork!.Page([new(turn, "scene", 0)], 0, null).Single().Url == $"{branch.ImageUrl}?plate=true&turn={turn}",
                "Max's opened chapter plate remains available on his original turn after switching viewpoint");
            checkedGallery = true;
        }
        Check.That(switchedToKarla && checkedGallery, "the route includes Karla and a shared illustrated chapter");
    }

    private static async Task CompleteGoldRushAsync(ReaderLibrary reader, MemoryStore store, PublishedBook book)
    {
        const string baseline = FullBookCompiler.BaselineId;
        const string owner = "reader-a";
        var scenario = book.Book.Scenarios.Single(s => book.Scene(s.Scene).ViewpointId == baseline);
        var source = await reader.StartAsync(book.Book.Id, scenario.Id);
        Check.That(source.Chapter == 1 && source.Insets.Count > 0 && source.Choices.Count <= 4,
            "The complete opening shows its attached illustrations and bounded suggestions.");
        var opening = (await store.GetAsync(owner, source.Id)).Save.State;
        var other = source.SectionPersonas.Single(p => p.Name == NikaPlaytest.Max);
        var changed = await reader.ChoosePersonaAsync(source.Id, source.Revision, other.ActionId, source.SubmissionId);
        Check.That(changed.Viewpoint?.Name == other.Name && changed.Chapter == 1,
            "The reader can enter a chapter-specific viewpoint through the picker.");
        var alternative = (await store.GetAsync(owner, source.Id)).Save.State;
        var rejoin = StoryEngine.Available(book.Book, alternative).Single(ReadingControls.Rejoin);
        var preview = PreviewNavigation.Open(book, opening);
        preview = await PreviewNavigation.AdvanceAsync(book, preview, other.ActionId, null, () => null);
        Check.That(preview.State.SceneId == alternative.SceneId, "Studio can enter the same alternate opening as the reader.");
        preview = await PreviewNavigation.AdvanceAsync(book, preview, rejoin.Id, null, () => null);
        source = await reader.ChooseAsync(changed.Id, changed.Revision, rejoin.Id, changed.SubmissionId);
        Check.That(source.Chapter == 2 && book.Scene(preview.State.SceneId).Chapter == 2,
            "Rejoining returns to the next chapter on both reading surfaces.");
        var check = await reader.StartAsync(book.Book.Id, scenario.Id);
        check = await reader.ChooseAsync(check.Id, check.Revision, check.ContinueReading!.Id, check.SubmissionId);
        var memory = StoryEngine.Available(book.Book, opening).Single(a => ReadingControls.Memory(a) && a.To != null);
        var recall = book.Scene(memory.To!).Actions.Single(a => ReadingControls.Memory(a) && a.Requires.Intersect(memory.Add).Any());
        var control = (await store.GetAsync(owner, check.Id)).Save.State;
        Check.That(!StoryEngine.Available(book.Book, control).Any(action => action.Id == recall.Id),
            "A later recall requires the earlier decision.");
        // Historic saves can still carry the original observations. They no longer
        // consume story suggestion slots or force a turn to inspect a memory.
        var legacy = StoryEngine.Apply(book.Book, opening, memory.Id);
        Check.That(StoryEngine.Available(book.Book, legacy).Any(a => a.Id == recall.Id) &&
            StoryEngine.MenuPool(book.Book, legacy).All(a => !ReadingControls.Utility(a)),
            "older saved consequences remain valid outside the story menu");
        var chapterCount = book.Book.Scenes.Count(scene => scene.ViewpointId == baseline && !scene.Ending);
        for (var i = 2; i <= chapterCount; i++)
        {
            Check.That(source.Chapter == i, $"the complete book visits chapter {i} in sequence");
            var choice = source.ContinueReading?.Id ?? throw new InvalidOperationException($"Chapter {i} has no continuation.");
            source = await reader.ChooseAsync(source.Id, source.Revision, choice, source.SubmissionId);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, choice, null, () => null);
            Check.That(preview.Moments[^1].Text == source.History[^1].Text &&
                preview.Moments[^1].Menu!.SequenceEqual(source.Choices),
                $"the reader and Studio present the same saved passage and choices after chapter {i}");
        }
        var final = (await store.GetAsync(owner, source.Id)).Save.State;
        Check.That(book.Scene(final.SceneId).Ending && source.Chapter == chapterCount, "The complete manuscript route reaches its ending.");
        Console.WriteLine($"Passed Nika {book.Book.Edition} opening, alternate viewpoint, persisted consequences and complete route.");
    }

    private static async Task CompleteManuscriptAsync(BookCatalog catalog, PublishedBook book)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var identity = new TestIdentity("reader-a", registered: true);
        ReaderLibrary NewReader() => new(catalog, store, identity, writer, menus);
        var reader = NewReader();
        var picker = PovChoices.PickerScenario(book.Book);
        var run = await reader.StartAsync(book.Book.Id, picker);
        var preview = PreviewNavigation.Open(book, book.StartReading(picker));

        foreach (var action in new[] { "follow-protagonist", "examine-eight-keys", "open-gate", "call-gardener-from-hall", "do-round" })
            preview = await PreviewNavigation.AdvanceAsync(book, preview, action, null, () => null);
        Check.That(preview.State.SceneId == "service-path", "the Studio household round reaches the service path");

        preview = PreviewNavigation.Open(book, book.StartReading(picker));
        run = await reader.ChoosePersonaAsync(run.Id, run.Revision, "follow-source-narrator");
        preview = await PreviewNavigation.AdvanceAsync(book, preview, "follow-source-narrator", null, () => null);
        var chapterCount = book.Metadata.ChapterLabels!.Count;
        Check.That(book.Coverage("source-narrator").Count == chapterCount, "the picker advertises every chapter of the manuscript");
        for (var chapter = 1; chapter <= chapterCount; chapter++)
        {
            var scene = book.Scene(preview.State.SceneId);
            Check.That(run.Chapter == chapter && scene.Chapter == chapter && run.SceneTitle == scene.Title,
                $"the complete route opens Chapter {chapter} on both reading surfaces");
            Check.That(preview.Moments[^1].Text.EndsWith(scene.Passage, StringComparison.Ordinal),
                $"Studio contains the full Chapter {chapter} passage before an intervention");

            if (chapter == 1 || chapter == chapterCount)
            {
                var action = chapter == 1 ? "remember-hotel-map" : "recall-hotel-map";
                var segment = run.SourceSegments.First();
                var offset = segment.AfterParagraph!.Value;
                if (scene.Insets is { Count: > 0 } photos)
                {
                    var saved = (await store.GetAsync("reader-a", run.Id)).Save;
                    var turn = saved.Moments.Count - 1;
                    foreach (var photo in photos)
                    {
                        var before = scene.Passage.IndexOf(photo.AfterText, StringComparison.Ordinal) + photo.AfterText.Length <= offset;
                        Check.That(PassageLayout.AllowsArt(book, saved, photo.File, turn, 0) == before &&
                            PassageLayout.AllowsArt(book, saved, photo.File, turn, 1) != before,
                            "each photo is available only in its own manuscript segment");
                    }
                }
                Check.That(segment.Choices.Any(choice => choice.Id == action), "the map action is visible at its manuscript anchor");
                run = await reader.InterveneAsync(run.Id, run.Revision, offset, action, sourcePart: 0);
                preview = await PreviewNavigation.AdvanceAsync(book, preview, action, null, () => null, intervention: offset, sourcePart: 0);
                Check.That(preview.Moments[^1].Text.EndsWith(scene.Passage[offset..], StringComparison.Ordinal),
                    "an in-chapter choice retains the unread manuscript text");
            }
            if (chapter == 45)
            {
                reader = NewReader();
                run = await reader.GetAsync(run.Id);
                Check.That(run.Chapter == chapter, "the complete route resumes in the middle of the book");
            }

            var part = Math.Max(0, run.SourceSegments.Count - 1);
            run = await reader.ChooseAsync(run.Id, run.Revision, "continue-manuscript", sourcePart: part);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, "continue-manuscript", null, () => null, sourcePart: part);
        }
        var ending = book.Scene(preview.State.SceneId);
        Check.That(run.Ended && ending is { Id: "manuscript-ending", Ending: true } && run.Paragraphs.Contains(ending.Passage) &&
            preview.Moments[^1].Text.EndsWith(ending.Passage, StringComparison.Ordinal) && provider.Calls == 0,
            "both surfaces display the final manuscript paragraph at the ending without a provider call");
        Console.WriteLine($"Passed the complete {chapterCount}-chapter manuscript in the reader and Studio, including the late map recall.");
    }
}
