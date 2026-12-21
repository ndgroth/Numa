using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MarkerInputChecks
{
    private const string First="A chart covers the table.";
    private const string Second="A lantern swings above the steps.";
    private const string Last="The ferry leaves the harbour.";
    private const string Text=First+"\n\n"+Second+"\n\n"+Last;
    private const string Later="Examine the lantern";
    private const string Finish="Leave the quay";
    private static int Middle => First.Length+2+Second.Length;

    private static BookEdition Edition() => new()
    {
        FormatVersion=12,Id="harbour",Edition="1.0",Title="The crossing",Description="A ferry ride.",
        Author="Writer",Cover="cover.png",StartScene="quay",NarrativeStyle=new()
        { Perspective="Third person",Tense="Present",Tone="Quiet" },IncidentalPolicy=new(),
        Facts=[new() { Id="first",Kind="event",Label="The chart has been studied." },
            new() { Id="second",Kind="event",Label="The lantern has been examined." }],
        Situations=[new("stops","source-narrator","Stops")],
        Scenes=[
            new()
            {
                Id="quay",Chapter=1,Title="The quay",Location="Harbour",ViewpointId="source-narrator",ViewpointName="The crossing",Passage=Text,
                Interventions=[new("p1",First.Length,"chart"),new("p2",Middle,"lamp")],
                SourceSituations=[
                    new(First.Length,First,new("stops"){Initialize=1}),
                    new(Middle,Second,new("stops"){Set=2,Follows=1}),
                    new(Text.Length,Last,new("stops"){Set=3,Follows=2})
                ],
                Actions=[
                    new() { Id="chart",Label="Examine the chart",Passage="One corner is torn.",Add=["first"],Forbids=["first"] },
                    new() { Id="lamp",Label=Later,Aliases=["Check the lantern"],Passage="Its glass is cracked.",Add=["second"],Forbids=["second"] },
                    new() { Id="finish",Label=Finish,Passage="A boat sounds its horn.",To="sea" },
                    new() { Id="express",Label="Board the express",Passage="The ferry pulls away.",To="cape" }
                ]
            },
            new() { Id="sea",Chapter=2,Title="Offshore",Location="Sea",ViewpointId="source-narrator",ViewpointName="The crossing",
                Passage="The shore recedes.",Ending=true },
            new() { Id="cape",Chapter=3,Title="The cape",Location="Cape",ViewpointId="source-narrator",ViewpointName="The crossing",
                Passage="The lighthouse is quiet.",Ending=true }
        ]
    };

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-input-marker-");
        try
        {
            var book=Edition();
            var assets=temp.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            await File.WriteAllBytesAsync(Path.Combine(temp.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(temp.FullName,"world.json"),"""{"entries":[]}""");
            var catalog=new BookCatalog(temp.FullName);
            var published=catalog.Current(book.Id);
            var store=new MemoryStore();
            const string owner="marker-input";
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (offline,menu)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),offline,menu);
            var run=await reader.StartAsync(book.Id);
            Check.That(run.SourceSegments.Count==3 && run.SourceSegments[0].AfterParagraph==First.Length &&
                run.SourceSegments[1].AfterParagraph==Middle && run.SourceSegments[2].AfterParagraph==null,
                "two active source cuts and an end-of-section menu are available");
            var start=PreviewNavigation.Open(published,published.StartReading(null));
            Check.That(run.Choices.All(c=>c.Id is not ("chart" or "lamp")) &&
                run.Plans?.RelatedActions.Any(c=>c.Id is "chart" or "lamp")!=true &&
                start.Moments[^1].Menu!.All(c=>c.Id is not ("chart" or "lamp")),
                "marker actions expire after Keep reading in both the reader and Studio");
            Check.That(run.DecisionHints["finish"] is { ChangesChapter:true, ChapterJump:null } &&
                run.DecisionHints["express"].ChapterJump=="Moves to chapter 3",
                "an express route discloses the chapter jump without exposing a later title or passage");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChooseAsync(run.Id,run.Revision,"lamp",sourcePart:2),
                "a button from an earlier paragraph cannot be submitted at the end of the passage");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,run.Revision,"Check the lantern",sourcePart:2),
                "an alias cannot revive a marker after Keep reading");
            await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(published,start,"chart",null,()=>null),
                "an older client omitting its source position cannot revive an earlier decision");
            var available=StoryEngine.Available(published.Book,start.State);
            await Check.ThrowsAsync<InvalidOperationException>(()=>ReaderActions.ResolveAsync(published,start.State,
                available,Later,()=>null),"a direct resolver call cannot omit its source boundary");
            var visible=SourceReading.ForInput(published,start,1,null,null,custom:true,requiresEnd:false);
            Check.That(PassageLayout.VisibleText(published,visible)==Text[..Middle] &&
                PassageLayout.VisibleText(published,start)==First &&
                PassageLayout.VisibleText(published,SourceReading.ForInput(published,start,2,null,null,true,false))==Text,
                "provider evidence can advance without changing the saved reading or seeing past this marker");
            foreach (var request in new[]{ "lamp", Later, "Check the lantern", "I inspect the lantern", Finish })
            {
                await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,run.Revision,request),
                    "a default typed request cannot commit a future choice");
                await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(published,start,null,request,()=>null,
                    sourcePart:0),"a future ID, alias, wording or full-menu action is unavailable on the first segment");
            }
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.InterveneAsync(run.Id,0,Middle,"lamp",sourcePart:0),
                "a valid later offset cannot be paired with the current segment");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,0,Later,sourcePart:3),
                "a fabricated final segment cannot bypass a marker");
            await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(published,start,null,Later,
                ()=>null,sourcePart:-1),"Studio rejects negative segment numbers");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChooseAsync(run.Id,0,"finish",sourcePart:0),
                "an end-of-chapter menu selection cannot skip the displayed marker");
            await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(published,start,"lamp",null,
                ()=>null,intervention:Middle+1,sourcePart:1),"the offset must identify an exact eligible cut");
            try
            {
                await reader.CustomAsync(run.Id,0,"Examine",sourcePart:0);
                throw new InvalidOperationException("The incomplete request was applied without confirmation.");
            }
            catch (ClarificationNeeded e)
            {
                Check.That(e.Options.SequenceEqual(["Examine the chart"]),
                    "a confirmation shows only the current marker's choices");
            }
            Check.That((await reader.GetAsync(run.Id)).Revision==0 && start.State.Revision==0,
                "rejections and requests for clarification do not advance the passage");
            var token=Guid.NewGuid();
            var first=await reader.CustomAsync(run.Id,0,"I inspect the chart",token,sourcePart:0);
            var again=await reader.CustomAsync(run.Id,0,"I inspect the chart",token,sourcePart:0);
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,0,"I inspect the chart",token,sourcePart:1),
                "a submission token cannot be replayed against a different segment");
            var saved=(await store.GetAsync(owner,run.Id)).Save;
            Check.That(saved.State.Turns.Single().Offered is ["chart"] && ReaderPattern.Learn(saved.State).Decisions==0,
                "a retried typed action records its one visible choice without learning a preference from unread choices");
            Check.That(again.Revision==first.Revision && first.History[0].Text==First &&
                saved.State.SituationHistory.Single().Value==1 && saved.Moments[^1].SourceOffset==First.Length &&
                first.SourceSegments.Count==2 && first.SourceSegments[0].AfterParagraph==Middle,
                "typed actions commit only source evidence through their cut and preserve the unread suffix on retry");
            var next=await reader.CustomAsync(run.Id,first.Revision,"Check the lantern",sourcePart:0);
            Check.That(next.History[1].Text.Contains(Second) && !next.History[1].Text.Contains(Last) &&
                (await store.GetAsync(owner,run.Id)).Save.State.SituationHistory.Last().Value==2,
                "returning to a source uses the newly selected cut and skips spent choices");
            var middle=await PreviewNavigation.AdvanceAsync(published,start,null,Later,()=>null,sourcePart:1);
            Check.That(middle.State.Turns.Single().Offered is ["lamp"],
                "Studio records the selected marker's choices even when the first marker is skipped");
            Check.That(middle.State.SituationHistory.Last().Value==2 && middle.Moments[0].JournalText==Text[..Middle] &&
                middle.Moments[^1].SourceOffset==Middle,"a typed choice at the second marker records all and only the prefix");
            await CheckReturnAsync(reader, store, owner, published, run.Id, turn:0, part:1);
            await CheckReturnAsync(reader, store, owner, published, run.Id, turn:1, part:0);
            var fork=await reader.ForkAsync(run.Id,0);
            var complete=await reader.CustomAsync(fork.Id,fork.Revision,"I leave the quay",sourcePart:fork.SourceSegments.Count-1);
            var last=SourceReading.FinalPart(published,start);
            var preview=await PreviewNavigation.AdvanceAsync(published,start,"finish",null,()=>null,sourcePart:last);
            Check.That(preview.State.Turns[^1].Offered?.SequenceEqual(start.Moments[^1].Menu!.Select(c=>c.Id))==true &&
                preview.State.Turns[^1].Offered!.Contains("finish"),
                "the complete section still records its full menu");
            Check.That(complete.Ended && complete.History[0].Text==Text && preview.State.SceneId=="sea" &&
                preview.State.SituationHistory.Last().Value==3 &&
                (await store.GetAsync(owner,fork.Id)).Save.State.SituationHistory.Last().Value==3 && provider.Calls==0,
                "a completed section restores regular typed and menu commands in both reader and Studio");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed marker-scoped typing, confirmation, source continuity, replay and full chapter menus.");
    }

    private static async Task CheckReturnAsync(ReaderLibrary reader, MemoryStore store, string owner, PublishedBook book,
        Guid reading, int turn, int part)
    {
        var fork = await reader.ForkAsync(reading, turn);
        var row = await store.GetAsync(owner, fork.Id);
        var atLamp = SourceReading.ForInput(book, row.Save, part, null, null, custom:true, requiresEnd:false);
        var side = new ReaderDetour("A pause", "Harbour", "One breath, then another.",
            [new("Count the seconds", "Three seconds went by.")]);
        var away = await ReaderDetours.RecordAsync(atLamp, book, (b,r) => Task.FromResult(MenuComposer.Local(b,r)),
            side, side.Title, side.Passage, "Pause for a breath", false);
        await store.WriteAsync(owner, book, away, row.Revision);
        var opened = await reader.GetAsync(fork.Id);
        await reader.CustomAsync(opened.Id, opened.Revision, "return to the story");
        var returned = await reader.GetAsync(fork.Id);
        var save = (await store.GetAsync(owner, fork.Id)).Save;
        Check.That(save.Moments[^1].SourceOffset == Middle && returned.Minute == fork.Minute &&
            returned.SourceSegments is [{ Choices: [{ Id: "lamp" }] }, { AfterParagraph: null }] &&
            !save.Moments[^1].Text.Contains(First) && !save.Moments[^1].Text.Contains(Second) &&
            !PassageLayout.VisibleText(book,save).Contains(Last) && save.Moments[turn].JournalText.EndsWith(Second,StringComparison.Ordinal),
            "returning after reload keeps the unspent second decision without replaying the source or revealing the ending");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.InterveneAsync(fork.Id,returned.Revision,First.Length,"chart",sourcePart:0),
            "a detour cannot reopen an earlier marker");
        var acted = await reader.InterveneAsync(fork.Id, returned.Revision, Middle, "lamp", sourcePart:0);
        Check.That(acted.History[^1].Text.EndsWith(Last,StringComparison.Ordinal) &&
            (await store.GetAsync(owner, fork.Id)).Save.State.SituationHistory.Last().Value == 2,
            "the restored decision still commits the correct source prefix");

        var preview = await PreviewNavigation.AdvanceAsync(book, away, "detour-0", null, () => null);
        var window = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(
            preview with { Moments = [preview.Moments[^1]] }))!;
        var resumed = await PreviewNavigation.AdvanceAsync(book, window, null, "return to the story", () => null);
        Check.That(resumed.Moments[^1].SourceOffset == Middle && SourceReading.FinalPart(book,resumed) == 1,
            "a bounded save window can restore the marker even after the departure scrolls out");
        var older = away with { Moments = [..away.Moments.SkipLast(1), away.Moments[^1] with { ReturnCut = null }] };
        var recovered = await PreviewNavigation.AdvanceAsync(book, older, null, "return to the story", () => null);
        Check.That(recovered.Moments[^1].SourceOffset == Middle, "legacy side scenes retain their original departure marker");
        preview = await PreviewNavigation.AdvanceAsync(book, preview, null, "return to the story", () => null);
        Check.That(preview.Moments[^1].SourceOffset == Middle && SourceReading.FinalPart(book,preview) == 1,
            "Studio preserves the same marker across a side action and preview compaction");
    }
}
