using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderProjectionChecks
{
    internal static async Task RunAsync(BookCatalog catalog, PublishedBook book)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        const string owner = "reader-a";
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);
        var run = await reader.StartAsync(book.Book.Id);
        ReadingIllustrationChecks.Run(run);
        var preview = PreviewNavigation.Open(book, book.StartReading(null));
        int Turn() => run.History.Count - 1;
        ViewpointNotes Notes() => run.Notes!.Value;
        Scene Current() => book.Scene(preview.State.SceneId);

        async Task Follow(string id, bool persona = false)
        {
            run = persona
                ? await reader.ChoosePersonaAsync(run.Id, run.Revision, id, run.SubmissionId)
                : await reader.ChooseAsync(run.Id, run.Revision, id, run.SubmissionId);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, id, null, () => null);
            var saved = (await store.GetAsync(owner, run.Id)).Save;
            Check.That(saved.State.SceneId == preview.State.SceneId && saved.State.Minute == preview.State.Minute &&
                saved.Moments[^1].Text == preview.Moments[^1].Text && saved.State.Facts.SequenceEqual(preview.State.Facts) &&
                run.Choices.Count <= StoryEngine.MaximumSuggestions &&
                run.Choices.All(c => c.Id != run.ContinueReading?.Id && c.Id != run.RejoinBook?.Id &&
                    run.SectionPersonas.All(p => p.ActionId != c.Id)),
                $"The reader and Studio agree after {id}, with navigation separate from decisions.");
        }

        Check.That(run.Viewpoint == null && ReaderSubjects.For(run, 0).Count == 0 && Notes().Visits.Count == 0,
            "The character picker reveals no notebook or passage links.");
        var role = run.Personas.Single(p => p.Name == NikaPlaytest.Max);
        await Follow(role.ActionId, persona: true);
        var arrival = Turn();
        var face = run.Viewpoint!.PortraitUrl;
        var encounter = Current();
        var opening = ReaderSubjects.For(run, 0);
        var focus = run.Choices.Single(c => c.Label == "Let the offer hang for a moment");
        Check.That(run.Viewpoint is { Name: NikaPlaytest.Max, PortraitUrl: not null } && run.OpensChapter &&
            Notes().PlayableChapters == role.Coverage.Count && Notes().PlayableChapters > 80 &&
            Notes().Visits.Single().Turn == arrival && run.Artwork!.Page([], 0, null).Count == 0,
            "Max opens with his portrait and only his first visit. The gallery starts empty.");
        Check.That(opening["drink"].Choices.Any(c => c.Label.Contains("coffee", StringComparison.OrdinalIgnoreCase)) &&
            opening.Values.All(subject => subject.Choices.Count <= StoryEngine.MaximumSuggestions) &&
            PassageLayout.VisibleText(book, preview) == encounter.Passage,
            "A visible word links to the choice about the drink. The character's evidence stays local to the encounter.");
        await Follow(focus.Id);
        Check.That(run.Choices.Any(c => c.Label == "Let the offer of drink pass") && run.Choices.All(c => c.Id != focus.Id),
            "Pausing at the offer reveals the specific follow-up once.");
        Check.That(!run.KnownFacts.Contains(encounter.Passage) && !Notes().Discoveries.Any(n => n.Text == encounter.Passage),
            "A pause alone cannot earn the authored decision's private knowledge.");
        var decision = encounter.Actions.Single(a => a.Add.Any(id => book.Book.FactsById[id].Label == encounter.Passage));
        await Follow(run.Choices.Single(c => c.Id == decision.Id).Id);
        var observation = Turn();
        var review = new DiscoveryHistory(run, 0, int.MaxValue);
        var observed = review.Search(encounter.Passage, DiscoveryKind.Learned).Single();
        Check.That(observed.Visit?.Turn == observation && review.Passage(observed).Count > 0,
            "The original discovery opens its recorded passage through the active viewpoint.");
        Check.That(run.KnownFacts.Contains(encounter.Passage) &&
            Notes().Discoveries.Any(n => n.Text == encounter.Passage && n.Turn == observation),
            "The choice that grants the knowledge records its discovery.");
        var gallery = run.Artwork!.Page([new(arrival, "actor", 0), new(Turn() + 1, "scene", 0),
            new(0, "actor", 0), new(arrival, "speaker", int.MaxValue)], 0, null);
        var saved = (await store.GetAsync(owner, run.Id)).Save;
        Check.That(gallery.Count == 1 && gallery[0].Person == role.Name && gallery[0].Url == $"{face}?turn={arrival}" &&
            PassageLayout.AllowsArt(book, saved, encounter.ViewpointPortrait!, arrival, 0),
            "The earlier portrait is authorized at Max's opening. The picker and future turns expose no art.");
        await GalleryBrowserChecks.RunAsync(run, gallery[0]);

        async Task AdvanceAsMax()
        {
            var chapter = run.Chapter;
            var next = run.ContinueReading ?? run.Choices.First(c => Current().Actions.Any(a => a.Id == c.Id &&
                a.To != null && book.Scene(a.To).ViewpointId == encounter.ViewpointId));
            await Follow(next.Id);
            Check.That(run.Chapter == chapter + 1 && run.Viewpoint?.Name == role.Name,
                "The next chapter preserves the selected character.");
        }

        // The discovery can land in a chapter with no other playable character.
        // Require a round trip through another viewpoint by the appointment.
        const int appointmentChapter = 8;
        PersonaCard? OtherViewpoint() => run.SectionPersonas.FirstOrDefault(p => !p.IsManuscript && p.Name != role.Name);
        while (run.Chapter < appointmentChapter && OtherViewpoint() is null) await AdvanceAsMax();
        var chapterOfSwitch = run.Chapter;
        var other = OtherViewpoint() ?? throw new InvalidOperationException("No alternate viewpoint by Max's appointment.");
        await Follow(other.ActionId, persona: true);
        var switchTurn = Turn();
        Check.That(!new DiscoveryHistory(run, 0, int.MaxValue).Search(encounter.Passage).Any(),
            "A discovery search cannot find Max's private observation from another viewpoint.");
        var sound = SoundFrame.FromReading(book, preview);
        Check.That(run.Viewpoint?.Name == other.Name && run.Chapter == chapterOfSwitch && Notes().Visits.Single().Turn == switchTurn &&
            !run.KnownFacts.Contains(encounter.Passage) && Notes().Discoveries.All(n => n.Text != encounter.Passage) &&
            !sound.VisibleFacts.Contains(encounter.Passage) && sound.Outcome == null && sound.Recent.Length == 0,
            "The new viewpoint's first visit, notebook and sound start without Max's private observation.");
        await Follow(run.SectionPersonas.Single(p => p.Name == role.Name).ActionId, persona: true);
        var returned = new DiscoveryHistory(run, 0, int.MaxValue);
        var previous = returned.Search(encounter.Passage, DiscoveryKind.Learned).Single();
        var search = new PassageSearch(run, 0, int.MaxValue, true);
        var openingWords = string.Join("   ", run.Passages[arrival].Value.First().Text
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(3));
        Check.That(previous.Visit?.Turn == observation && returned.Passage(previous).Count > 0 &&
            returned.Passage(observed).Count == 0 &&
            search.Find(openingWords, 1, encounter.ViewpointName!, 0, 32).Any(m => m.Turn == arrival) &&
            search.Find(openingWords, 1, other.Name, 0, 32).All(m => m.Turn != arrival),
            "Reopening an earlier discovery and searching by the opening role preserve the original visit.");
        Check.That(run.KnownFacts.Contains(encounter.Passage) && Notes().Visits.Any(v => v.Turn == arrival) &&
            Notes().Visits.Any(v => v.Turn == Turn()) && Notes().Visits.All(v => v.Turn != switchTurn) &&
            Notes().Discoveries.Any(n => n.Text == encounter.Passage && n.Turn == observation),
            "Returning to Max restores his discoveries and visit history without the intervening visit.");

        // Follow Richard from his own opening to the paired stances toward Karla.
        var richard = NikaPlaytest.Opening(book, NikaPlaytest.Richard);
        run = await reader.StartAsync(book.Book.Id, richard.Id);
        preview = PreviewNavigation.Open(book, book.StartReading(richard.Id));
        var target = book.Scene(richard.Scene).ViewpointId;
        var karla = book.Scene(NikaPlaytest.Opening(book, NikaPlaytest.Karla).Scene).ViewpointId;
        var stances = book.Book.Facts.Where(f => f.Relationship?.From == target && f.Relationship.To == karla)
            .ToDictionary(f => f.Id);
        for (var step = 0; step < 32 && !Current().Actions.Any(a => a.Add.Any(stances.ContainsKey)); step++)
            await Follow(run.ContinueReading?.Id ?? throw new InvalidOperationException($"Richard stopped at chapter {run.Chapter}."));
        var responses = Current().Actions.SelectMany(a => a.Add.Where(stances.ContainsKey)
            .Select(id => (Action: a, Fact: stances[id]))).ToArray();
        var direct = responses.Single(r => r.Fact.Label == "insistent, attentive");
        var careful = responses.Single(r => r.Fact.Label == "measured, permissive");
        Check.That(run.Choices.Any(c => c.Id == direct.Action.Id) && run.Choices.Any(c => c.Id == careful.Action.Id) &&
            Notes().Relationships.All(n => n.Text != direct.Fact.Label && n.Text != careful.Fact.Label),
            "Richard can ask Karla or wait, before either stance has been established.");
        var appointment = Turn();
        await Follow(direct.Action.Id);
        var firstReading = run.Id;
        CheckRelationship(run, direct.Fact.Label, careful.Fact.Label);
        var fork = await reader.ForkAsync(firstReading, appointment);
        fork = await reader.ChooseAsync(fork.Id, fork.Revision, careful.Action.Id, fork.SubmissionId);
        CheckRelationship(await reader.GetAsync(fork.Id), careful.Fact.Label, direct.Fact.Label);
        CheckRelationship(await reader.GetAsync(firstReading), direct.Fact.Label, careful.Fact.Label);
        await Follow(run.RejoinBook!.Id);
        Check.That(run.Viewpoint == null && run.Relationships.Count == 0 &&
            Notes().Relationships.All(n => n.Text != direct.Fact.Label) &&
            !SoundFrame.FromReading(book, preview).VisibleFacts.Contains(direct.Fact.Label),
            "Returning to the complete book excludes Richard's private assessment.");

        await CheckInterventionAsync(reader, book);
        await CheckChapterOutcomeAsync(reader, book, store, owner);
        Check.That(provider.Calls == 0, "Character navigation, discovery and source interventions work offline.");
        Console.WriteLine("Passed Nika prose links, visible art, viewpoints, relationships and source interventions.");

        static void CheckRelationship(ReadingView view, string own, string alternative)
        {
            var notes = view.Notes!.Value;
            Check.That(view.Relationships.Contains(own) && !view.Relationships.Contains(alternative) &&
                notes.Relationships.Any(note => note.Text == own && note.Turn == view.History.Count - 1) &&
                notes.Relationships.All(note => note.Text != alternative) &&
                notes.Discoveries.All(note => note.Text != own && note.Text != alternative),
                $"The conversation records only the {own} stance on this route, separately from discoveries.");
        }
    }

    private static async Task CheckChapterOutcomeAsync(ReaderLibrary reader, PublishedBook book,
        MemoryStore store, string owner)
    {
        var opening = NikaPlaytest.Opening(book, NikaPlaytest.Max);
        var view = await reader.StartAsync(book.Book.Id, opening.Id);
        var scene = book.Scene((await store.GetAsync(owner, view.Id)).Save.State.SceneId);
        var choice = scene.Actions.Single(a => a.Label == "Let Karla come around before you move");
        var alternatives = view.Choices.Where(c => c.Id != choice.Id).Select(c => c.Label).ToArray();
        var preview = PreviewNavigation.Open(book, book.StartReading(opening.Id));
        preview = await PreviewNavigation.AdvanceAsync(book, preview, choice.Id, null, () => null);
        var log = PlaytestTurn.Recent(book, preview).Single();
        Check.That(log.Number == 1 && log.Minutes == preview.Moments[1].Minute - preview.Moments[0].Minute &&
            alternatives.Length > 0 && log.OtherSuggestions.SequenceEqual(alternatives),
            "Studio preserves the actual opening suggestions in order without the chosen action.");
        var next = await reader.ChooseAsync(view.Id, view.Revision, choice.Id, view.SubmissionId);
        var restored = await reader.GetAsync(view.Id);
        var blocks = restored.SourceSegments.FirstOrDefault()?.Blocks ?? restored.Passage;
        var outcome = blocks.TakeWhile(block => !block.BeginsArrival).ToArray();
        Check.That(restored.Chapter == book.Scene(choice.To!).Chapter && restored.Chapter > view.Chapter && restored.OpensChapter &&
            restored.Departure == new ChapterDeparture(view.Chapter, view.SceneTitle, view.Location) &&
            restored.Revision == view.Revision + 1 && restored.Revision == next.Revision &&
            outcome.Any(block => block.Text.Contains("lapel height", StringComparison.Ordinal)) &&
            outcome.Length < blocks.Count,
            "Max's decision and original heading precede the next chapter's opening, even on reload.");
    }

    private static async Task CheckInterventionAsync(ReaderLibrary reader, PublishedBook book)
    {
        const string scenario = "as-source-narrator";
        var manuscript = await reader.StartAsync(book.Book.Id, scenario);
        var preview = PreviewNavigation.Open(book, book.StartReading(scenario));
        var plate = manuscript.ImageUrl;
        for (var chapter = 1; chapter < 13; chapter++)
        {
            var next = manuscript.ContinueReading!;
            manuscript = await reader.ChooseAsync(manuscript.Id, manuscript.Revision, next.Id, manuscript.SubmissionId);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, next.Id, null, () => null);
        }
        var scene = book.Scene(preview.State.SceneId);
        var turn = manuscript.History.Count - 1;
        var early = ReaderSubjects.For(manuscript, 0);
        var first = manuscript.SourceSegments[0];
        var unseen = manuscript.SourceSegments[^1].Blocks.First(b => b.Speaker != null);
        var link = early.Values.First(subject => subject.Choices.Count > 0);
        var intervention = link.Choices.First();
        Check.That(!new DiscoveryHistory(manuscript, 0, int.MaxValue).Search("").Any() &&
            !new PassageSearch(manuscript, 0, int.MaxValue, true).Find(unseen.Text, 0, "", 0, 1).Any(),
            "Neither search can cross an unresolved source intervention.");
        Check.That(manuscript.Chapter == 13 && manuscript.Viewpoint == null && manuscript.SourceSegments.Count > 1 &&
            first.Choices.Contains(intervention) &&
            early.Values.All(s => s.Section == null && s.Choices.Count > 0 && s.Choices.All(first.Choices.Contains)),
            "Only actions from the visible portion of the chapter can be linked before the intervention.");
        var gallery = manuscript.Artwork!.Page([new(0, "scene", 0), new(turn, "scene", 0),
            new(turn, "speaker", unseen.WordStart)], 0, null);
        Check.That(plate != null && gallery.Count == 1 && gallery[0].Url == $"{plate}?plate=true&turn=0" &&
            !PassageLayout.AllowsArt(book, preview, scene.Image!, turn, 0, plate: true),
            "The first chapter plate remains available while unread art and speech stay hidden.");
        var overlap = manuscript with { Choices = [new("later", intervention.Label)] };
        Check.That(ReaderSubjects.For(overlap, 0)[link.Text].Choices.SequenceEqual(link.Choices) &&
            ReaderSubjects.For(manuscript, -1).Count == 0 &&
            ReaderSubjects.For(manuscript, manuscript.SourceSegments.Count).Count == 0,
            "An identical later label or an invalid segment cannot expose an end-of-chapter action.");
        var offset = first.AfterParagraph!.Value;
        var result = await reader.InterveneAsync(manuscript.Id, manuscript.Revision, offset, intervention.Id,
            manuscript.SubmissionId, sourcePart: 0);
        preview = await PreviewNavigation.AdvanceAsync(book, preview, intervention.Id, null, () => null,
            intervention: offset, sourcePart: 0);
        // Studio keeps only the ends of earlier long passages. The final
        // words must match the source cut even after that compaction.
        Check.That(result.History.Count == turn + 2 && result.History[turn].Text.EndsWith(scene.Passage[..offset], StringComparison.Ordinal) &&
            preview.Moments[turn].JournalText.EndsWith(scene.Passage[Math.Max(0, offset - 120)..offset], StringComparison.Ordinal) &&
            result.History[^1].Text == preview.Moments[^1].Text && !result.OpensChapter &&
            result.Artwork!.Page([new(turn, "scene", 0), new(turn, "speaker", unseen.WordStart)], 0, null).Count == 0,
            "Intervening keeps exactly the read portion in both journals and excludes unread images from the historical gallery.");
    }
}
