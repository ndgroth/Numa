using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DialogueChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        SpeechAttributionChecks.Run();
        await SourceSpeechChecks.RunAsync();
        var book = catalog.Current("gold-rush");
        if (!book.Scene("gate-lesson").People.Any(p => p.CanConverse))
        {
            return;
        }
        await CorrespondencePresentationChecks.RunAsync(book);
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var writer = ProviderStub.Services(http, enabled: true).Writer;
        var (offline, menu) = ProviderStub.Services(http, enabled: false);
        var store = new MemoryStore();
        var identity = new TestIdentity("reader-a", null, registered: true);
        var reader = new ReaderLibrary(catalog, store, identity, offline, menu);
        var lydia = book.Book.Characters.SingleOrDefault(person => person.Id == "lydia-han")?.Portrait;
        if (lydia != null && lydia.EndsWith("-full-length.png", StringComparison.Ordinal))
        {
            var lines = (await reader.StartAsync("gold-rush", "visit-58")).Passage.Where(block => block.Speaker == "Lydia Han").ToArray();
            Check.That(lines.Length != 0 && lines.All(block => block.Portrait == lydia && block.FullLengthPortrait),
                "the authored appointment uses Lydia’s current cast portrait in the dialogue viewport");
        }
        var run = await reader.StartAsync("gold-rush");
        foreach (var action in new[] { "open-gate", "take-room", "ask Graham about the latch" })
        {
            run = await reader.CustomAsync(run.Id, run.Revision, action);
        }
        Check.That(run.DialoguePartners.Any((DialoguePartner p) => p.Id == "graham-pike"),
            "the named and approachable gardener can be addressed");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.SpeakAsync(run.Id, run.Revision, "absent", "Hello"), "cannot address an absent character");
        var before = run.Revision;
        run = await reader.CustomAsync(run.Id, run.Revision, "Tell Graham, “The tally was seven.”");
        var after = await store.GetAsync("reader-a", run.Id);
        Check.That(after.Save.State.CharacterMemories.Any(m => m.CharacterId == "graham-pike" &&
            m.Kind == "heard-from" && m.Item == "The tally was seven.") && after.Save.State.SceneId == "gate-lesson" &&
            after.Save.State.Turns[^1].ActionId == "speak-to-character" &&
            after.Save.State.Facts.SequenceEqual(after.Save.Moments[before].Facts),
            "spoken claims persist without changing world facts or advancing the arc");
        run = await reader.CustomAsync(run.Id, run.Revision, "back-to-back-steps");
        provider.Reply = (instruction, input) => input.TryGetProperty("proposedReply", out _) ? "{\"approved\":true}" :
            input.TryGetProperty("words", out _) ? "{\"reply\":\"You said seven.\"}" : "{}";
        reader = new ReaderLibrary(catalog, store, identity, writer, menu);
        run = await reader.SpeakAsync(run.Id, run.Revision, "graham-pike", "What did I say about the tally?");
        Check.That(provider.LastInput.GetProperty("sharedMemories").ToString().Contains("tally was seven") &&
            run.Paragraphs[^1] == "“You said seven.”", "the later reply uses shared speech after reload");
        var export = ReaderLibrary.Export((await store.GetAsync("reader-a", run.Id)).Save);
        Check.That(export.Contains($"reader dialogue · turn {before + 1}") && export.Contains($"reader dialogue + AI reply · turn {run.Revision}"),
            "the reading export distinguishes the reader's own words from a conversation with a generated reply");
        var gate = book.Scene("gate-lesson");
        if (gate.ViewpointPortrait != null)
        {
            var spoken = run.Passage.Where(block => block.Speaker != null).ToArray();
            Check.That(spoken.Length == 2 && spoken[0].Portrait == book.Scene("service-path").ViewpointPortrait && spoken[1].Portrait == book.Book.Characters.Single(c => c.Id == "graham-pike").Portrait && spoken[0].Text == run.Paragraphs[0] && spoken[1].Text == run.Paragraphs[1] && spoken[0].WordStart == 0 && spoken[1].WordStart == run.Paragraphs[0].Split(' ').Length,
                "spoken question and reply use different faces, preserving the original page and sound text");
            var reloaded = await reader.GetAsync(run.Id);
            var question = PassageVoiceChecks.Directions(spoken[0]);
            var answer = PassageVoiceChecks.Directions(spoken[1]);
            Check.That(question.Key != answer.Key && spoken.All(b => b.VoicedLength == b.Text.Length) && PassageVoiceChecks.Directions(reloaded.Passages[before + 1].Value.Single()).Key == question.Key,
                "a recurring reader voice survives reload and stays distinct from the generated reply");
            Check.That(reloaded.Passage.SequenceEqual(run.Passage) && reloaded.Passages[before + 1].Value.Single().Portrait == gate.ViewpointPortrait,
                "dialogue attribution survives resume and journal replay");
            var older = (await store.GetAsync("reader-a", run.Id)).Save;
            older.State.Turns[^1] = older.State.Turns[^1] with { Speech = null };
            Check.That(PassageLayout.Current(book.Book, older).SequenceEqual(run.Passage),
                "old conversations can recover both speakers from the stored speech receipts");
            var beforeSpeech = await reader.ForkAsync(run.Id, before);
            var exchange = await reader.CustomAsync(beforeSpeech.Id, beforeSpeech.Revision, "try-latch-yourself");
            exchange = await reader.CustomAsync(exchange.Id, exchange.Revision, "thank him for waiting");
            var rows = exchange.Passage.Where(p => p.Speaker != null).ToArray();
            Check.That(rows.Length == 3 && rows.All(r => r.Portrait != null) && rows[0].Portrait == rows[1].Portrait && rows[1].Portrait != rows[2].Portrait && exchange.Passage.Any(p => p.Speaker == null && p.Text.Contains("looked")),
                "a mixed authored exchange preserves intervening narration");
            Check.That(rows[0].Voice == rows[1].Voice && rows[1].Voice != rows[2].Voice && exchange.Passage.Where(b => b.Speaker == null).All(b => b.VoicedLength == 0 && b.Voice == b.Narrator),
                "a forked authored exchange keeps each speaker's voice and hands prose back to the narrator");
        }
        var fork = await reader.ForkAsync(run.Id, before);
        Check.That((await store.GetAsync("reader-a", fork.Id)).Save.State.CharacterMemories.All(m => m.Kind != "said-to" && m.Kind != "heard-from"),
            "forking before the conversation restores both sides' memories");
        var scene = book.Scene("gate-lesson");
        var memories = new List<CharacterMemory>
        {
            new CharacterMemory("protagonist", "graham-pike", "said-to", "indigo tally", scene.Id, 1, "Graham"),
            new CharacterMemory("graham-pike", "protagonist", "observed-detail", "secret ledger contents", scene.Id, 2),
            new CharacterMemory("protagonist", "other", "heard-from", "someone else's confidence", scene.Id, 3)
        };
        for (var i = 0; i < 100; i++)
        {
            memories.Add(new CharacterMemory("protagonist", "graham-pike", "heard-from", $"Conversation {i}", scene.Id, i + 4));
        }
        var target = new Reading { CharacterMemories = memories };
        var recall = CharacterRecall.For(scene, target, "indigo tally", "graham-pike").ToList();
        Check.That(recall.Count <= 8 && recall.Any(m => m.Contains("indigo tally")) && !recall.Any(m => m.Contains("secret ledger") || m.Contains("else's confidence")),
            "an older relevant line survives intervening conversations and both parties' other confidences stay private");
    }
}
