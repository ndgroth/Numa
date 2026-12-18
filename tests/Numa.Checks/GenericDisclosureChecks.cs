using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GenericDisclosureChecks
{
    private const string First = "The river ran under a stone arch.";
    private const string Reveal = "An otter carried the sunstone.";
    private const string FirstChoice = "Study the stone arch";
    private const string LaterChoice = "Follow the otter";

    internal static async Task RunAsync()
    {
        CheckEventTopics();
        CheckUnsegmentedText();
        await CheckSourceBoundariesAsync(prepared:false);
        await CheckSourceBoundariesAsync(prepared:true);
        Console.WriteLine("Passed event topic privacy, unsegmented text and disclosure at successive source markers.");
    }

    private static void CheckEventTopics()
    {
        const string privateId = "steward-forged-register";
        const string visibleText = "The ink was wet.";
        const string topic = "the luggage";
        StoryEventRule Occurrence(string id,string text,string? subject = null) =>
            new(id,null,"protagonist","platform","Examine what was left behind.")
            {
                OnEntry=["platform"], Discoveries=[new("platform",text)], Topic=subject
            };
        var book = new BookEdition
        {
            Id="timetable", Edition="1.0", Title="The timetable", Author="Writer", Description="A late train.",
            Cover="cover.jpg", StartScene="platform",
            Scenes=[new()
            {
                Id="platform", Title="Platform", Location="Station", Passage="The train had gone.",
                People=[new() { Id="aide", Name="Sofia", CanConverse=true },new() { Id="steward",Name="The steward" }],
                Actions=[new() { Id="wait",Label="Wait",Passage="A clock ticked." }]
            }],
            EventRules=[Occurrence(privateId,visibleText) with { ActorId="steward" },
                Occurrence("bags-left","A blue bag stood by the bench.",topic),
                Occurrence("tags-torn","The labels were torn.",topic)]
        };
        var state = StoryEngine.Start(book);
        var memory = state.CharacterMemories.Single(m => m.CharacterId=="protagonist" && m.Item == visibleText);
        Check.That(memory.Topic is null && memory.EventId == privateId && memory.SubjectId == "protagonist",
            "an internal cause is kept apart from the public subject of a conversation");
        var legacy = state with
        {
            CharacterMemories=state.CharacterMemories.Select(m => m with { EventId=null, Topic=m.Topic ?? m.EventId }).ToList()
        };
        foreach (var run in new[] { state,legacy })
        {
            var replay = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(run))!;
            var next = StoryEngine.Apply(book,replay,"wait");
            var actions = StoryEngine.Available(book,next);
            Check.That(next.CharacterMemories.Count == 4 && actions.All(a =>
                !a.Id.Contains(privateId) && !a.Label.Contains(privateId) && !a.Passage.Contains(privateId)) &&
                actions.Single(a => a.Label.Contains(topic)).Passage.Contains("labels were torn"),
                "reloaded discoveries stay distinct and only explicit topics reach the menu in both save formats");
        }
    }

    private static void CheckUnsegmentedText()
    {
        var observer = new Scene
        {
            Id="observer", Title="駅", Location="駅", Passage="風が吹いた。",
            Actions=[new() { Id="follow", Label="駅員の視点へ", Passage="風が止んだ。", To="keeper" }]
        };
        var keeper = new Scene { Id="keeper",Title="駅員",Location="駅",ViewpointId="keeper",ViewpointName="駅員",Passage="静かだった。",Ending=true };
        var book = new BookEdition
        {
            Id="station", Edition="1.0", Title="駅", Author="Writer", Description="A station.",
            Cover="cover.jpg", StartScene=observer.Id, Scenes=[observer,keeper],
            Facts=[
                new() { Id="origin", Kind="knowledge", Label="北港", ReaderVisible=true, KnownTo=["keeper"] },
                new() { Id="parcel", Kind="knowledge", Label="青い封筒", ReaderVisible=true, KnownTo=["keeper"] }
            ],
            Scenarios=[new() { Id="night",Title="夜",Scene=observer.Id,InitialFacts=["origin","parcel"] }]
        };
        var unknown = StoryEngine.Start(book);
        var known = StoryEngine.Apply(book,unknown,"follow");
        foreach (var claim in new[] { "その船は北港から来た。", "朝、青い封筒を見た。" })
            Check.That(PassageSafety.Check(book,observer,unknown,claim) == PassageIssue.Disclosure &&
                PassageSafety.Allows(book,keeper,known,claim),
                "short private labels and longer phrases inside an unspaced sentence respect the actual viewpoint");
        Check.That(PassageSafety.Allows(book,observer,unknown,"その朝は海が青い。"),
            "a shared part of a phrase alone does not disclose the hidden fact");
    }

    private static async Task CheckSourceBoundariesAsync(bool prepared)
    {
        var second = First + "\n\n" + Reveal;
        var scene = new Scene
        {
            Id="bank", Chapter=1, Title="Upstream", Location="Riverbank", ViewpointId="source-narrator",ViewpointName="The complete book",
            Passage=second + "\n\nA fisherman put down his net.",
            Interventions=[new("one",First.Length,"study"),new("two",second.Length,"follow")],
            Actions=[
                new() { Id="study",Label=FirstChoice,Passage="The mortar was damp.",Add=["seen"],Forbids=["seen"] },
                new() { Id="follow",Label=LaterChoice,Passage="The animal swam away." },
                new() { Id="continue",Label="Keep reading",Passage="The current quickened." }
            ]
        };
        var book = new BookEdition
        {
            Id="upstream",Edition="1.0",Title="Upstream",Author="Writer",Description="A folktale.",
            Cover="cover.jpg",StartScene=scene.Id,Scenes=[scene],
            NarrativeStyle=new()
            {
                Perspective="Third person",Tense="Past",Tone="Quiet",
                Voice=prepared ? new()
                {
                    Language="English",NarrativeStance="Third person",Rhythm="Brief sentences",
                    Diction="Plain speech",Dialogue="Very little",Imagery="Natural details"
                } : null
            },
            Facts=[
                new() { Id="seen",Kind="event",Label="The arch was studied." },
                new() { Id="unread",Kind="knowledge",Label=Reveal,ReaderVisible=true,KnownTo=["fisherman"] }
            ]
        };
        var guide = new WorldGuide
        {
            Entries=[new()
            {
                Id="river-detail",Name="The otter",Description=Reveal,Kind="animal",Status="established",
                Source="Paragraph two",Tags=["scene:bank"],Chapters=[1],PublicFrom=1
            }]
        };
        var edition = new PublishedBook(book,guide,"fixture",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(edition,edition.StartReading(null));
        var provider = new SourceProvider();
        var writer = new StoryWriter(provider);
        const string prompt = "Pause beside the stream and listen";
        var local = await PreviewNavigation.AdvanceAsync(edition,start,null,prompt,()=>writer);
        Check.That(local.Moments[^1].Text == SourceProvider.Quiet &&
            provider.Inputs.Any(s => s.Contains(FirstChoice)) && provider.Inputs.Any(s => s.Contains(First)) &&
            provider.Inputs.All(s => !s.Contains("otter",StringComparison.OrdinalIgnoreCase) && !s.Contains("sunstone")),
            "the first marker keeps current evidence and excludes later choices, observations and source text");

        provider.Inputs.Clear();
        provider.Passage = Reveal;
        Check.That(await writer.ImagineDetourAsync(edition,start,prompt) is null && provider.Inputs.All(s => !s.Contains("sunstone")),
            "a later paragraph cannot authorize an early disclosure to the reader or the reviewer");
        var advanced = await PreviewNavigation.AdvanceAsync(edition,start,"study",null,()=>null,intervention:First.Length);
        provider.Inputs.Clear();
        var after = await PreviewNavigation.AdvanceAsync(edition,advanced,null,prompt,()=>writer);
        Check.That(after.Moments[^1].Text == Reveal && provider.Inputs.Any(s => s.Contains(LaterChoice)),
            "the same source evidence and the second choice become available at the next marker");
    }

    private sealed class SourceProvider : IStoryProvider
    {
        internal const string Quiet = "Water whispered under the arch.";
        internal List<string> Inputs { get; } = [];
        internal string Passage { get; set; } = Quiet;
        public bool Enabled => true;

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Inputs.Add(data.GetRawText());
            object answer;
            if (task == StoryTask.Prose)
                answer = new { accepted=true,title="Pause",location="Riverbank",passage=Passage,objectChanges=Array.Empty<string>(),
                    choices=new[] { new { label="Listen again",outcome="The water murmured." } } };
            else if (data.TryGetProperty("request",out _)) answer = new { action="none" };
            else answer = new { opening=true,choices=new[] { true } };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
        }
    }
}
