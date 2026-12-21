using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CustodyContinuityChecks
{
    internal static async Task RunAsync()
    {
        const string transfer = "I handed the copper ring to Sen.";
        var book = new BookEdition
        {
            Id="expedition", Edition="1.0", Title="Expedition", Author="Writer", Description="A survey party.",
            Cover="cover.jpg", StartScene="camp", NarrativeStyle=new()
            {
                Perspective="First person", Tense="Past", Tone="Direct",
                PlaceOnTemplate="{surface}に{item}を置いた。",
                StoreTemplate="Ich steckte {item} in {container}."
            },
            Scenes = [new()
            {
                Id="camp",Title="Ridge",Location="A tent",Passage="I counted the specimens. Sen waited beside me.",
                ViewpointName="Del",People=[new() { Id="sen",Name="Sen" },new() { Id="paz",Name="Paz" }],
                Possessions=[new("ring","copper ring","protagonist"),new("pin","copper pin","protagonist"),
                    new("sample","鉱石","protagonist"),new("paper","Blatt 42","protagonist")],
                Surfaces=["folding table"], InitialPlacements=[new("dish","china dish","folding table")],
                Actions=[new() { Id="wait",Label="Wait",Passage="I waited." },
                    new() { Id="pass",Label="Give Sen the ring",Passage=transfer,Handoff=new("ring","protagonist","sen") }]
            }]
        };
        var edition = new PublishedBook(book,new WorldGuide(),"check",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(edition,edition.StartReading(null));
        var scene = edition.Scene(start.State.SceneId);
        var afterTransfer = StoryEngine.Apply(book,start.State,"pass");
        var transferFrame = ItemContinuity.For(scene,start.State,scene.Passage,true,afterTransfer,book.NarrativeStyle);
        var room = ItemContinuity.For(scene,start.State,scene.Passage,true,style:book.NarrativeStyle);
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,_) = ProviderStub.Services(http,true);
        var reviews = 0;
        async Task<SavedRun> TryAsync(string action, string passage)
        {
            provider.Reply = (instruction,input) =>
            {
                if (!input.TryGetProperty("candidatePassage",out _)) return JsonSerializer.Serialize(new{ passage });
                reviews++;
                return WritingQualityChecks.Literary;
            };
            var label=book.Scenes[0].Actions.Single(a=>a.Id==action).Label;
            return await PreviewNavigation.AdvanceAsync(edition,start,null,label,()=>writer);
        }

        foreach (var claim in new[] { "I passed the copper ring to Paz.", "I handed the ring to Sen. I put the pin in the bag.",
            "The china dish stood on the folding table. I laid the copper pin on the ground.",
            "The china dish was on the rock.", "作業台に鉱石を置いた。", "Ich steckte Blatt 42 in die Mappe." })
        {
            Check.That(transferFrame.Contradicts(claim,transfer),
                "a transfer cannot justify a different recipient, object or location: " + claim);
        }
        foreach (var text in new[] { "I laid the copper wire on the mat.", "If I laid the pin on the ground, I might lose it.",
            "I wondered where the pin had gone.", "I could have put the ring in my pocket.",
            "The china dish lay on the folding table." })
            Check.That((await TryAsync("wait",text)).Moments[^1].Text == text,
                $"ambiguous descriptions, hypotheticals and consistent placements can reach review in {text}");

        const string question = "‘Did you put the copper ring in the bag?’";
        Check.That(!room.Contradicts(question) && !room.Contradicts("Did you put the copper ring in the bag?"),
            "a question does not assert a custody change");
        var beforeQuestion = reviews;
        var fallback = await TryAsync("wait",question);
        Check.That(fallback.Moments[^1] is { Source:"authored", Text:"I waited." } && reviews == beforeQuestion,
            "the narrator cannot add a spoken question to a silent action");

        const string valid = "I passed the ring to Sen.";
        var beforeHandoff = provider.Calls;
        var handoff = await TryAsync("pass",valid);
        Check.That(!transferFrame.Contradicts(valid,transfer) &&
            handoff.Moments[^1] is { Source:"authored", Text:transfer } && provider.Calls == beforeHandoff &&
            handoff.State.PersonalItems.Single(i => i.SourceId=="ring").HolderId == "sen" &&
            handoff.State.PersonalItems.Single(i => i.SourceId=="pin").HolderId == "protagonist",
            "a semantically consistent handoff still keeps its exact authored receipt");

        var saved = new ReaderDetour("Listen for the wind","Ridge","The tent stirred.",
            [new("Wait","作業台に鉱石を置いた。"),new("Listen","A gust passed.")]);
        var current = start.Moments[^1] with { Detour=saved, Text=saved.Passage,
            Menu=[new("detour-0","Wait"),new("detour-1","Listen")] };
        var stale = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(start with { Moments=[current] }))!;
        var calls = provider.Calls;
        await Check.ThrowsAsync<InvalidOperationException>(
            () => PreviewNavigation.AdvanceAsync(edition,stale,"detour-0",null,()=>writer),
            "older saved choices must respect the edition's own placement wording on replay");
        var sibling = await PreviewNavigation.AdvanceAsync(edition,stale,"detour-1",null,()=>writer);
        Check.That(sibling.Moments[^1].Text == "A gust passed." && sibling.Moments[^1].Detour!.Choices.Count == 0 &&
            sibling.State.CharacterMemories.Single().Item == "A gust passed." && provider.Calls == calls,
            "a valid sibling still plays offline and the obsolete choice cannot remain on the menu");
        Console.WriteLine("Passed custody assertions, quoted speech boundaries, authored handoffs and saved detour replay.");
    }
}
