using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SourceInterventionChecks
{
    internal static async Task RunAsync()
    {
        const string opening="Ada looked at the seal. Liv held the folded paper.";
        const string ending="The paper changed hands. The ink had barely dried.";
        var source=new ImportedBook("paper.pdf","timing-fixture",1,
            [new(1,"The crossing",[new("p1",1,1,opening),new("p2",1,1,ending)])],[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The crossing","Author","",["Ada"]));
        var actor=draft.Cast.Single(c=>c.Name=="Ada");
        // Earlier imports have markers but no voice profile, so menu ranking would normally call the provider.
        draft=draft with
        {
            Voice=null, VoiceAnalysis=null,
            Scenes=draft.Scenes.Select(s=>s.Viewpoint==actor.Id ? s with { InterventionAfter="p1" } : s).ToList()
        };
        var dir=Directory.CreateTempSubdirectory("numa-intervene-");
        try
        {
            EditionCompiler.Write(dir.FullName,"paper","1.0","The crossing","Author",draft,source,[actor.Id]);
            var branch=new PreparedExploration(new("Feel the seal",["touch the seal"],"The wax warmed."),
                new("Look at the rim",["check the rim"],"The impression was shallow."));
            Check.That(branch.IsValid && PreparedExploration.Usable(branch.Opening with { Passage = "It’s warm.\n\nThe wax bends." }) &&
                !PreparedExploration.Usable(branch.Opening with { Passage = "It\u0003s warm." }) &&
                !PreparedExploration.Usable(branch.Followup with { Aliases = ["check\u0000rim"] }) &&
                !StudioSource.Prose("I\uFFFDll remember.",400),
                "optional text preserves paragraphs and rejects damaged punctuation in responses, aliases and memories");
            var opportunity=new ChapterOpportunity(1,"p1","Note the seal","The wax caught the light.","The seal bore a ring.",
                "The old impression came to mind.","unspecified",true) { Exploration=branch };
            SourceOpportunities.Bind(dir.FullName,source,[opportunity with { OfferIntervention=false }]);
            var viewpointBook=new BookCatalog(dir.FullName).Current("paper");
            var start=PreviewNavigation.Open(viewpointBook,viewpointBook.StartReading("as-source-narrator"));
            var marker=SourceReading.Segments(viewpointBook,start,PassageLayout.Current(viewpointBook.Book,start))[0];
            Check.That(marker.Choices.Count==0 && start.Moments[^1].Menu is { Count:>0 },
                "a viewpoint-only marker precedes a nonempty chapter menu");
            var switchId=marker.Viewpoints.Single().Id;
            Check.That(!ReaderTurn.OffersViewpoint(viewpointBook,start,switchId),
                "Studio does not treat an intervention as an unrestricted section switch");
            await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(viewpointBook,start,
                switchId,null,()=>null,sourcePart:1),"Studio refuses a marker-only viewpoint at the end of the section");
            var switched=await PreviewNavigation.AdvanceAsync(viewpointBook,start,switchId,null,
                ()=>null,intervention:opening.Length,sourcePart:0);
            Check.That(switched.State.Turns[^1].Offered is not { Count:>0 },
                "switching at a viewpoint-only marker records no unseen decisions");
            SourceOpportunities.Bind(dir.FullName,source,[opportunity]);
            SourceOpportunities.Bind(dir.FullName,source,[opportunity]);
            var catalog=new BookCatalog(dir.FullName);
            var book=catalog.Current("paper");
            var store=new MemoryStore();
            using var stub=new ProviderStub();
            using var http=new HttpClient(stub);
            var (writer,menus)=ProviderStub.Services(http,true);
            ReaderLibrary Reader()=>new(catalog,store,new TestIdentity("reader-a"),writer,menus);
            var reader=Reader();
            var run=await reader.StartAsync("paper","as-source-narrator");
            Check.That(run.SourceSegments.Count==2 && run.SourceSegments[0].AfterParagraph==opening.Length &&
                run.SourceSegments[0].Blocks.Single().Text==opening && run.SourceSegments[1].Blocks.Single().Text==ending,
                "the complete original text is separated at the cited paragraph before the source outcome");
            var actorChoice=run.SourceSegments[0].Viewpoints.Single(c=>c.Label=="Ada").Id;
            Check.That(run.SourceSegments[0].Choices.All(c=>!c.Id.StartsWith("enter-",StringComparison.Ordinal)) &&
                run.SourceSegments[1].Viewpoints.Count==0 && run.SectionPersonas.All(p=>p.ActionId!=actorChoice),
                "marker viewpoints are separate from decisions and absent from the section picker");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChoosePersonaAsync(run.Id,run.Revision,actorChoice,sourcePart:1),
                "an ordinary viewpoint switch cannot claim a marker-only role from the final segment");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChoosePersonaAsync(run.Id,run.Revision,actorChoice),
                "omitting the segment cannot bypass a marker-only viewpoint");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.InterveneAsync(run.Id,run.Revision,opening.Length,actorChoice,sourcePart:1),
                "a marker viewpoint cannot be selected from a different part");
            var see=run.SourceSegments[0].Choices.Single(c=>c.Label=="Feel the seal").Id;
            var state=await store.GetAsync("reader-a",run.Id);
            Check.That(StoryEngine.MenuPool(book.Book,state.Save.State).Count>1 && stub.Calls==0,
                "a source menu with multiple choices is prepared locally before the reader reaches the ending");
            var sound=SoundFrame.FromReading(book,state.Save);
            Check.That(!sound.Passage.Contains("changed hands") && sound.Outcome?.Contains("changed hands")!=true,
                "unread story outcomes do not influence sound at the marker");
            var original=run;
            var sealedChoice = run.SourceSegments[0].Choices.Single(c => c.Id == see);
            var slot = Array.IndexOf(run.SourceSegments[0].Choices.ToArray(), sealedChoice) + 1;
            var reference = $"Choix numéro {slot}";
            Check.That(reader.ReviewMenuRequest(run,reference,0)?.Choice == sealedChoice &&
                reader.ReviewMenuRequest(run,reference,2) is { Label: null },
                "numbering follows the marker, and an unknown segment has no fallback menu");
            try
            {
                await reader.CustomAsync(run.Id,run.Revision,reference,run.SubmissionId,sourcePart:0);
                throw new InvalidDataException("A number executed a source action without confirmation.");
            }
            catch (ClarificationNeeded query)
            {
                Check.That(query.Options.SequenceEqual([sealedChoice.Label]) && stub.Calls == 0,
                    "the source clarification includes only the named marker choice");
            }
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseRelatedAsync(run.Id,run.Revision,sealedChoice),
                "unpositioned related choices cannot bypass an intervention");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseRelatedAsync(run.Id,run.Revision,sealedChoice,sourcePart:0),
                "a marker requires its own prepared action channel");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.InterveneAsync(run.Id,run.Revision,1,see),
                "a valid choice cannot be submitted at the wrong offset");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.InterveneAsync(run.Id,run.Revision,opening.Length,"walk-away"),
                "an unrelated action is unavailable from a source marker");
            run=await reader.InterveneAsync(run.Id,run.Revision,opening.Length,see);
            Check.That(stub.Calls==0,"an in-place intervention keeps the unread continuation out of provider requests");
            var reload=await Reader().GetAsync(run.Id);
            Check.That(!reader.ReviewDecisions(reload).Search("").Any(d => d.OtherSuggestions.Count > 0),
                "a marker decision never reveals the undisplayed end-of-section menu");
            var receipt=(await store.GetAsync("reader-a",run.Id)).Save.State.Turns[^1];
            Check.That(receipt.Offered?.SequenceEqual(original.SourceSegments[0].Choices.Select(c=>c.Id))==true,
                "the clicked turn preserves only the marker's displayed decisions after reload");
            Check.That(reload.SourceSegments[0].Blocks.Single().Text=="The wax warmed." &&
                reload.SourceSegments[^1].Blocks.Single().Text==ending &&
                reload.History[0].Text==opening && reload.Passages[0].Value.Single().Text==opening,
                "a resumed in-place intervention has its own outcome, unread suffix and spoiler-free earlier journal entry");
            var follow=reload.SourceSegments[0].Choices.Single(c=>c.Label=="Look at the rim");
            run=await reader.InterveneAsync(run.Id,run.Revision,opening.Length,follow.Id);
            Check.That(run.SourceSegments[0].Choices.All(c=>c.Id!=follow.Id) && run.Minute==original.Minute,
                "the grounded follow-up is earned once without advancing the main clock");
            var fork=await reader.ForkAsync(run.Id,0);
            var asAda=await reader.InterveneAsync(fork.Id,fork.Revision,opening.Length,actorChoice);
            Check.That(asAda.ViewpointName=="Ada" && asAda.History[0].Text==opening &&
                !asAda.History[^1].Text.Contains(ending), "taking the persona branch does not reveal the narrator's ending");
            var preview=PreviewNavigation.Open(book,book.StartReading("as-source-narrator"));
            preview=await PreviewNavigation.AdvanceAsync(book,preview,see,null,()=>null,intervention:opening.Length);
            Check.That(SourceReading.Segments(book,preview,PassageLayout.Current(book.Book,preview))[0].Blocks.Single().Text=="The wax warmed.",
                "Studio and the reader preserve an in-place intervention at the same source paragraph");
            await CheckSingleParagraphAsync(dir.FullName);
        }
        finally { dir.Delete(true); }
    }

    private static async Task CheckSingleParagraphAsync(string parent)
    {
        const string pause="First the wheel turned by hand.";
        const string remainder="Afterward the current turned it.";
        var source=new ImportedBook("wheel.pdf","wheel-fixture",1,[new(1,"The wheel",
            [new("wheel",1,1,pause+" "+remainder)])],[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The wheel","Author","",[]));
        var path=Path.Combine(parent,"one-paragraph");
        EditionCompiler.Write(path,"wheel","1.0","The wheel","Author",draft,source,[FullBookCompiler.BaselineId]);
        var opportunity=new ChapterOpportunity(1,"wheel","Check the spoke","A mark showed on it.","The spoke was marked.",
            "The mark came to mind.","unspecified",true) {InterventionQuote="turned by hand.",OfferIntervention=true};
        SourceOpportunities.Bind(path,source,[opportunity]);
        var book=new BookCatalog(path).Current("wheel");
        var preview=PreviewNavigation.Open(book,book.StartReading("as-source-narrator"));
        var segments=SourceReading.Segments(book,preview,PassageLayout.Current(book.Book,preview));
        Check.That(segments.Count==2 && segments[0].Blocks.Single().Text==pause && segments[1].Blocks.Single().Text==remainder &&
            segments[1].Blocks[0].WordStart==6,"a verified phrase divides a single narrator-only paragraph at its unresolved moment");
        SourceOpportunities.Bind(path,source,[opportunity with {OfferIntervention=false}]);
        var plain = new BookCatalog(path).Current("wheel");
        Check.That(!plain.Book.Scenes.Any(s=>s.Interventions.Count>0),
            "quiet original-text chapters flow uninterrupted");
        var opening = PreviewNavigation.Open(plain, plain.StartReading("as-source-narrator"));
        var action = StoryEngine.Available(plain.Book, opening.State).Single(a => a.Label == opportunity.Label);
        CatalogMetadata WithWindow(ChoiceWindow window) => plain.Metadata with
        {
            ChoiceWindows = new Dictionary<string, IReadOnlyDictionary<string, ChoiceWindow>>
            {
                [opening.State.SceneId] = new Dictionary<string, ChoiceWindow> { [action.Id] = window }
            }
        };
        var timed = plain with { Metadata = WithWindow(new(6, 8)) };
        ChoiceWindow.Validate(timed.Book, timed.Metadata.ChoiceWindows);
        Check.Throws<BookValidationException>(() => ChoiceWindow.Validate(plain.Book, WithWindow(new(8, 6)).ChoiceWindows),
            "an inverted page window cannot be published");
        var turns = new ReaderTurn(() => null, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            (_, _, _) => null);
        var choose = new TurnSubmission(Guid.Empty, opening.State.Revision, action.Id, false, null, null);
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            turns.AdvanceAsync(timed, opening, choose, null, page: new(0, 5)), "before the first eligible word");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            turns.AdvanceAsync(timed, opening, choose with { ActionId = null }, action.Label, page: new(8, 10)),
            "a typed action cannot revive an expired choice");
        var eligible = await turns.AdvanceAsync(timed, opening, choose, null, page: new(5, 6));
        Check.That(eligible.State.Turns[^1].ActionId == action.Id && opening.State.Turns.Count == 0,
            "returning to the first eligible page permits the original choice without committing any page turns");
        var resumed = eligible.Moments[^1];
        var again = ChoicePage.Project(timed, eligible)![action.Id];
        Check.That(eligible.Moments[^2].JournalText == pause && resumed.Text.EndsWith(remainder, StringComparison.Ordinal) &&
            resumed.SourceOffset == pause.Length + 1 &&
            again.LastWord == ChoiceWindow.WordCount(resumed.Text) - ChoiceWindow.WordCount(remainder) + 2,
            "an in-place action preserves the unread passage and rebases decision bounds past the response");
    }
}
