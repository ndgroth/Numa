using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DecisionTraceChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-links-");
        try
        {
            var book = Observatory();
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("observatory"),writer,menus);
            Task<ReadingView> Pick(ReadingView view,string id) =>
                reader.ChooseAsync(view.Id,view.Revision,id,view.SubmissionId);
            var opening = await reader.StartAsync(book.Id);
            var reply = await Pick(await Pick(opening,"a5"),"a1");
            var offer = await Pick(reply,"a9");
            Check.That(offer.Snapshot!.Save.State.Turns[2].OfferRevision == 2,
                "The saved opportunity points to the exact reply that made it possible.");
            var accepted = offer.Snapshot.Save.State;
            var observed = reply.Snapshot!.Save.State;
            var published = catalog.Current(book.Id).Book;
            var lesson = StoryEngine.Available(published,observed).Single(a => a.Id == "a9");
            Check.Throws<InvalidOperationException>(() => StoryEngine.ResolvedTurn(published,observed,lesson,
                accepted with { Turns=[..accepted.Turns.Take(2),accepted.Turns[2] with { OfferRevision=1 }] }),
                "The original decision cannot be substituted for the actual reply that opened the offer.");
            var later = offer;
            for (int i=0;i<64;i++) later = await Pick(later,"b6");
            var threshold = await Pick(later,"d1");
            var ending = await Pick(threshold,"p7");
            var restored = await reader.GetAsync(ending.Id);
            var journal = reader.ReviewDecisions(restored);
            Check.That(journal.HasOlder && journal.Search("",chapter:67).Single().EarlierChoiceTurn == 3,
                "A decision can depend on an earlier journal page outside the short callback window.");
            var trace = journal.Trace(1);
            Check.That(!trace.Truncated && trace.Steps.Select(s => s.Turn).SequenceEqual([1,2,3,69]) &&
                trace.Steps.Select(s => s.Chapter).SequenceEqual([4,12,28,67]) &&
                trace.Steps.Select(s => s.FromTurn).SequenceEqual(new int?[] { null,1,2,3 }) &&
                trace.Steps[^1].Reason.Contains("knowledge"),
                "Only the witnessed reply, accepted offer and resulting knowledge connect the four chapters.");
            var reverse = journal.Trace(69);
            Check.That(reverse.Steps.Select(s => s.Turn).SequenceEqual([1,2,3,68,69]) &&
                reverse.Steps[^1].OtherCauses is [{ Turn:68 }] && journal.Trace(68).Steps.Count == 2 &&
                journal.Trace(0).Steps.Count == 0 && journal.Trace(70).Steps.Count == 0,
                "Two independent requirements remain distinct, without leaking a parallel history into either root.");
            journal.LoadOlder();
            Check.That(journal.Search("",true).Select(d => d.Turn).SequenceEqual([68,3,2,1]) &&
                journal.Search("",true).Single(d => d.Turn == 1).Consequences is [{ Turn:2 }] &&
                journal.Search("Set the lens",true).Select(d => d.Turn).SequenceEqual([68,3]),
                "Reverse indexing keeps both earned links, deduplicates the direct callback and supports search.");
            var serialized = JsonSerializer.Serialize(reverse);
            Check.That(!serialized.Contains("private-") && !serialized.Contains("Mira nods") && !serialized.Contains("unread"),
                "The trace retains public labels and reasons without identifiers, private notes or ending prose.");
            var alternative = await journal.CompareAsync(1,0);
            Check.That(alternative is { Complete:false, ThroughTurn:2, DifferenceTurn:2 } &&
                alternative.Summary.Contains("turn 3"), "The comparison distinguishes a changed reply from a lost opportunity.");
            var skipped = await Pick(await Pick(await reader.ForkAsync(restored.Id,0),"b2"),"a1");
            Check.That(skipped.Choices.All(c => c.Id != "a9") && reader.ReviewDecisions(skipped).Trace(1).Steps.Count == 1,
                "Skipping the opening decision removes the response and its opportunity.");
            var withoutLesson = await Pick(await Pick(skipped,"k4"),"d1");
            Check.That(withoutLesson.Choices.All(c => c.Id != "p7") && !reader.ReviewDecisions(withoutLesson).Search("",true).Any(),
                "Time and the second requirement alone cannot manufacture the learned route.");

            var many = await reader.ForkAsync(restored.Id,68);
            for (int i=0;i<25;i++) many = await Pick(many,"k8");
            var large = reader.ReviewDecisions(await reader.GetAsync(many.Id));
            large.LoadOlder();
            Check.That(large.Trace(1) is { Truncated:true,Steps.Count:24 } &&
                large.Search("",true).Single(d => d.Turn == 3).Consequences.Count == 25,
                "The display limit is explicit and leaves the direct links available for paging.");

            var save = restored.Snapshot!.Save;
            DecisionJournal Alter(int n,Func<Turn,Turn> edit)
            {
                var turns = save.State.Turns.ToList();
                turns[n-1] = edit(turns[n-1]);
                return reader.ReviewDecisions(restored with { Snapshot = restored.Snapshot with
                    { Save = save with { State = save.State with { Turns = turns } } } });
            }
            Check.That(Alter(3,t => t with { OfferRevision = null }).Trace(1).Steps.Count == 2 &&
                Alter(3,t => t with { OfferRevision = 1 }).Trace(1).Steps.Count == 2 &&
                Alter(1,t => t with { Response = null }).Trace(1).Steps.Count == 1 &&
                Alter(3,t => t with { Audit = null }).Trace(1).Steps.Count == 3,
                "Legacy and mismatched receipts stop the chain at the last documented outcome.");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed long decision chains, competing requirements, skipped choices and missing evidence.");
    }

    private static BookEdition Observatory()
    {
        static Scene Site(string id,int chapter,string title,params List<StoryAction> actions) => new()
        {
            Id=id, Chapter=chapter, Title=title, Location=title, ViewpointId="sol", ViewpointName="Sol",
            Passage="Sol is at the observatory.", People=[new() { Id="mira", Name="Mira", ObservesActions=true }],
            Actions=actions
        };
        return new()
        {
            Id="observatory", Edition="1.0", Title="First light", Author="Fixture", Description="A winter watch.",
            FormatVersion=24, Cover="cover.png", StartScene="r9", IncidentalPolicy=new(),
            Characters=[new() { Id="sol", Name="Sol" },new() { Id="mira", Name="Mira" }],
            NarrativeStyle=new() { Tense="Present", Perspective="Third person", Tone="Plain" },
            Facts=[
                new() { Id="private-focus", Kind="knowledge", KnownTo=["sol"], ReaderVisible=true, Label="The correct focus." },
                new() { Id="private-time", Kind="knowledge", KnownTo=["sol"], ReaderVisible=true, Label="The time of dawn." }
            ],
            Responses=[new("private-offer","mira","sol",new("r9","a5"),new("h4","a1"),"Mira nods toward the eyepiece.",2)
                { Opportunity=new("z5","a9") }],
            Scenes=[
                Site("r9",4,"The roof",
                    new() { Id="a5", Label="Help Mira", Passage="Sol holds the ladder.", To="h4" },
                    new() { Id="b2", Label="Watch the sky", Passage="Sol watches the clouds.", To="h4" }),
                Site("h4",12,"The dome",
                    new StoryAction { Id="a1", Label="Ask about the lens", Passage="Sol points at the glass.", To="z5" }),
                Site("z5",28,"The lesson",
                    new() { Id="a9", Label="Accept the lesson", Passage="Mira shows Sol the setting.", Add=["private-focus"], To="g6" },
                    new() { Id="k4", Label="Go downstairs", Passage="Sol takes the stairs.", To="g6" }),
                Site("g6",40,"The clock",
                    new() { Id="b6", Label="Count a beat", Passage="The pendulum swings.", Minutes=1 },
                    new() { Id="d1", Label="Check the almanac", Passage="Sol notes the hour.", Add=["private-time"], To="w9" }),
                Site("w9",67,"The observation",
                    new() { Id="p7", Label="Set the lens", Passage="Sol turns the screw.", Requires=["private-focus","private-time"], To="x1" },
                    new() { Id="k8", Label="Check the focus", Passage="The image is clear.", Requires=["private-focus"] },
                    new() { Id="s6", Label="Close the dome", Passage="The dome closes.", To="x1" }),
                new() { Id="x1", Chapter=68, ViewpointId="sol", ViewpointName="Sol", Title="Daylight",
                    Location="Garden", Passage="An unread ending.", Ending=true }
            ]
        };
    }
}
