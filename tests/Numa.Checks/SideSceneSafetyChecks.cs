using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SideSceneSafetyChecks
{
    internal static async Task RunAsync()
    {
        const string privateClaim = "The seal is inside the clock.";
        const string impossible = "I opened the door.";
        const string question = "What did you hear?";
        var book = new BookEdition
        {
            Id="archive", Edition="1.0", Title="The archive", Description="A closed room", Author="Writer",
            Cover="cover.jpg", StartScene="hall",
            Facts=[
                new() { Id="locked", Kind="condition", Fixture="door", Label="The door is locked." },
                new() { Id="secret", Kind="knowledge", KnownTo=["lin"], ReaderVisible=true, Label=privateClaim }
            ],
            Scenarios=[new() { Id="night", Title="Night", Scene="hall", InitialFacts=["locked","secret"] }],
            Scenes=[
                new() { Id="hall", Title="Outside the archive", Location="Hall", ViewpointName="Ada",
                    Fixtures=["door"], Passage="Lin listened by the door.",
                    People=[
                        new() { Id="lin", Name="Lin", CanConverse=true, ObservesActions=true, SubjectName="Ada" },
                        new() { Id="kit", Name="Kit", HearsSpeech=true }
                    ],
                    Actions=[new() { Id="leave", Label="Leave", Passage="Ada turned away.", To="street" }] },
                new() { Id="street", Title="Outside", Location="Street", Passage="The street was empty.", Ending=true }
            ]
        };
        var published = new PublishedBook(book,new WorldGuide(),"fixture",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(published,published.StartReading(null));
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,_) = ProviderStub.Services(http,true);
        var reply = impossible;
        var verdict = """{"approved":true}""";
        var reviews = 0;
        provider.Reply = (instruction,input) =>
        {
            Check.That(!input.GetRawText().Contains(privateClaim) && input.GetProperty("sharedMemories").GetArrayLength() == 0,
                "dialogue sends no private knowledge or historical copy of the just-spoken line");
            if (!input.TryGetProperty("proposedReply",out _)) return JsonSerializer.Serialize(new { reply });
            Check.That(provider.LastModel == "test/reasoning","a separate reasoning check evaluates the spoken reply");
            reviews++;
            return verdict;
        };
        Task<SavedRun> Speak() => PreviewNavigation.AdvanceAsync(published,start,null,question,()=>writer,"lin");
        foreach (var rejected in new[] { impossible,privateClaim })
        {
            reply = rejected;
            var spoken = await Speak();
            Check.That(spoken.Moments[^1].Text == $"“{question}”" && spoken.Moments[^1].Source == "reader" &&
                spoken.State.CharacterMemories.All(m => m.Item == question) && reviews == 0,
                "a forbidden reply never reaches review, prose, attribution or listener memories");
        }
        reply = "Only the clock.";
        verdict = """{"approved":false}""";
        var declined = await Speak();
        Check.That(declined.Moments[^1].Text == $"“{question}”" && reviews == 1,"review can decline a structurally valid reply");
        verdict = """{"approved":true,"add":["key"]}""";
        Check.That((await Speak()).State.Turns.Single().Speech is { Count: 1 },"review cannot add an effect to a dialogue turn");
        verdict = """{"approved":true}""";
        var accepted = await Speak();
        Check.That(accepted.State.Turns.Single().Speech is { Count: 2 } &&
            accepted.State.CharacterMemories.Single(m => m.CharacterId=="kit" && m.SubjectId=="lin").Item == reply &&
            accepted.State.CharacterMemories.Count == 6 && accepted.State.Revision == 1 && start.State.Revision == 0,
            "an approved reply and its listeners share the single resolved speech turn");

        var prose = impossible;
        const string quiet = "A pipe ticked behind the wall.";
        provider.Reply = (instruction,input) =>
        {
            Check.That(!input.GetRawText().Contains(privateClaim),"an unapproved private choice stays off the review request");
            if (instruction.Contains("Check continuity of a proposed side scene",StringComparison.Ordinal))
            {
                Check.That(input.GetProperty("choices").GetArrayLength() == 1,"only consistent follow-ups reach independent review");
                return """{"opening":true,"choices":[true]}""";
            }
            if (!instruction.Contains("optional side scene",StringComparison.Ordinal)) return """{"action":"none"}""";
            return JsonSerializer.Serialize(new
            {
                accepted=true, title="Listen at the wall", location="Along the wall", passage=prose, objectChanges=Array.Empty<string>(),
                choices=new[] { new { label="Look closer", outcome=privateClaim }, new { label="Listen again", outcome=quiet } }
            });
        };
        Task<SavedRun> Listen() => PreviewNavigation.AdvanceAsync(published,start,null,"Listen by the wall",()=>writer);
        await Check.ThrowsAsync<InvalidOperationException>(Listen,"a proposed side scene cannot open a locked door");
        prose = "There was a sound against the plaster.";
        var local = await Listen();
        Check.That(local.Moments[^1].Detour?.Choices.Single().Label == "Listen again",
            "an unsafe generated option cannot enter the saved menu");
        var calls = provider.Calls;
        var reloaded = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(local))!;
        var old = reloaded.Moments[^1];
        var incompatible = old.Detour! with { Choices=[new("Listen again",impossible)] };
        var stale = reloaded with { Moments=[..reloaded.Moments.SkipLast(1),old with { Detour=incompatible }] };
        await Check.ThrowsAsync<InvalidOperationException>(
            () => PreviewNavigation.AdvanceAsync(published,stale,"detour-0",null,()=>writer),
            "an older, unchecked choice cannot put an invalid outcome into memory");
        var next = await PreviewNavigation.AdvanceAsync(published,reloaded,"detour-0",null,()=>writer);
        Check.That(next.Moments[^1].Text == quiet && provider.Calls == calls &&
            next.State.CharacterMemories.Single().Item == quiet && next.State.Facts.Contains("locked"),
            "the approved option commits without further generation and preserves the physical state");

        const string quote = "“Listen.”";
        var speaker = "unavailable";
        provider.Reply = (instruction,input) =>
        {
            if (input.TryGetProperty("context",out _))
            {
                var speech = input.GetProperty("dialogue")[0];
                Check.That(speech.GetProperty("speaker").GetString() == "Lin" && speech.GetProperty("quote").GetString() == quote,
                    "the independent review receives the real local speaker and actual quotation");
                return """{"opening":true,"choices":[true]}""";
            }
            return JsonSerializer.Serialize(new
            {
                accepted=true, title="Look to Lin", location="Hall", passage=quote, objectChanges=Array.Empty<string>(),
                speech=new[] { new { characterId=speaker, quote } }, choices=new[] { new { label="Listen", outcome=quiet } }
            });
        };
        Check.That(await writer.ImagineDetourAsync(published,start,"See what Lin says") is null,
            "an unknown speech assignment cannot be saved");
        speaker = "speaker-2";
        var attributed = await writer.ImagineDetourAsync(published,start,"See what Lin says");
        Check.That(attributed?.Speech is [{ CharacterId: "lin", Start: 0 }],"the reviewed quote retains Lin's ID and offset");
    }
}
