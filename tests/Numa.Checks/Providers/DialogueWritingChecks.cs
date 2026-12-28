using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DialogueWritingChecks
{
    private const string Question = "I lose my place every time I read a proof. What would you ask me first?";
    private const string Answer = "Where do you lose your place?";
    private const string Private = "The unsent report from the next chapter.";

    private sealed record Call(StoryTask Task, string Instruction, JsonElement Data, int Limit);

    private sealed class Provider(object draft, object? verdict = null) : IStoryProvider
    {
        public bool Enabled => true;
        internal List<Call> Calls { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new(task, instruction, JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web), maxTokens));
            var result = task == StoryTask.Prose ? draft : verdict ?? new { approved = true };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result));
        }
    }

    internal static async Task RunAsync()
    {
        var book = CommunicationChecks.Book();
        var dock = book.Scenes[0];
        dock.People.RemoveAll(p => p.Id != "echo");
        var initial = StoryEngine.Start(book);
        var echo = dock.People.Single();
        var edition = new PublishedBook(book, new(), "landing", new Dictionary<string, string>());
        var moment = new Moment(dock.Title, dock.Id, dock.Location, dock.Chapter, initial.Minute,
            initial.Facts, dock.Passage, null, null, "authored", ViewpointId: dock.ViewpointId);
        Reading Tune(string key) => initial with
        {
            ProfileEdits = [new(echo.Id, null, key, dock.Chapter, 0, 97, true, Private)]
        };
        Task<(StoryAction Action, Reading State)> Speak(Provider? provider, string trait = "attention") =>
            ReaderActions.SpeakAsync(edition, new(Tune(trait), edition.Digest, [moment], []), echo.Id, Question,
                () => provider == null ? null : new StoryWriter(provider));

        var first = new Provider(new { reply = Answer });
        var second = new Provider(new { reply = Answer });
        var (action, state) = await Speak(first);
        await Speak(second, "recklessness");
        Check.That(action.HasGeneratedReply && action.Passage == $"“{Question}”\n\n“{Answer}”" &&
            action.Speech is [{ } request, { } response] && request.CharacterId == dock.ViewpointId &&
            response.CharacterId == echo.Id && state.Turns.Single().Passage == action.Passage &&
            state.CharacterMemories.Any(m => m.Kind == "heard-from" && m.CharacterId == dock.ViewpointId &&
                m.SubjectId == echo.Id && m.Item == Answer) && state.Facts.SequenceEqual(initial.Facts),
            "A reviewed clarification appends one attributed line to the same turn without establishing a fact.");
        foreach (var provider in new[] { first, second })
        {
            Check.That(provider.Calls is [{ Task: StoryTask.Prose, Limit: 850 }, { Task: StoryTask.Reasoning, Limit: 100 }] &&
                provider.Calls[1].Data.GetProperty("proposedReply").GetString() == Answer &&
                !provider.Calls[0].Instruction.Contains("\"signal\"", StringComparison.Ordinal),
                "Spoken dialogue offers only speech or silence and independently reviews the exact line once.");
            foreach (var call in provider.Calls)
            {
                var data = call.Data;
                var outgoing = call.Instruction + data.GetRawText();
                Check.That(data.GetProperty("words").GetString() == Question &&
                    data.GetProperty("speaker").GetString() == "Ari" && data.GetProperty("addressee").GetString() == "Echo" &&
                    data.GetProperty("sharedMemories").GetArrayLength() == 0 &&
                    !new[] { Private, dock.Passage, "recklessness", "profileEdits", "97%", "Lume", "Tun" }
                        .Any(term => outgoing.Contains(term, StringComparison.OrdinalIgnoreCase)),
                    "Both requests keep the roles and delivered words separate from private notes and viewpoint prose.");
            }
        }
        Check.That(first.Calls[0].Instruction != second.Calls[0].Instruction &&
            first.Calls[1].Instruction == second.Calls[1].Instruction &&
            first.Calls.Select(c => c.Data.GetRawText()).SequenceEqual(second.Calls.Select(c => c.Data.GetRawText())),
            "Only the composing voice varies. The listener's evidence and the independent review stay fixed.");

        var pending = CharacterDialogue.Speak(book, initial, echo.Id, Question, null).State;
        var never = new Provider(new { reply = Answer });
        var writer = new StoryWriter(never);
        Reading Alter(Func<CharacterMemory, CharacterMemory> change) => pending with
        {
            CharacterMemories = pending.CharacterMemories.Select(m => m.Kind == "heard-from" ? change(m) : m).ToList()
        };
        Check.That(await writer.ReplyAsync(edition, pending, echo, Private) == null &&
            await writer.ReplyAsync(edition, Alter(m => m with { Confidential = true }), echo, Question) == null &&
            await writer.ReplyAsync(edition, Alter(m => m with { Kind = "unfamiliar-speech" }), echo, Question) == null &&
            await writer.ReplyAsync(edition, Alter(m => m with { ReceivedAt = pending.Minute + 1 }), echo, Question) == null &&
            never.Calls.Count == 0, "A sent utterance alone cannot disclose substituted, withheld or unheard words.");

        var offline = await Speak(null);
        var fallback = SocialDynamics.Transcript(offline.State)?.Detail;
        async Task Rejected(Provider provider, int calls)
        {
            var refused = await Speak(provider);
            Check.That(provider.Calls.Count == calls && !refused.Action.HasGeneratedReply &&
                refused.Action.Passage == offline.Action.Passage && fallback is { Length: > 0 } &&
                SocialDynamics.Transcript(refused.State)?.Detail == fallback,
                "A rejected draft preserves the original speech and the same eligible local answer as offline play.");
        }
        await Rejected(new(new { reply = Answer, silent = false }), 1);
        await Rejected(new(new { signal = true }), 1);
        await Rejected(new(new { reply = "Echo: " + Answer }), 1);
        await Rejected(new(new { reply = "Ari: " + Answer }), 1);
        await Rejected(new(new { reply = "Echo, " + Answer }), 1);
        await Rejected(new(new { reply = "You already told me that." }), 1);
        await Rejected(new(new { reply = "What about the plans we discussed for the project?" }), 1);
        await Rejected(new(new { reply = "Why are you afraid of the proof?" }, new { approved = false }), 2);
        await Rejected(new(new { reply = Answer }, new { approved = true, extra = true }), 2);
        var silent = new Provider(new { silent = true });
        var pause = await Speak(silent);
        Check.That(silent.Calls.Count == 1 && !pause.Action.HasGeneratedReply &&
            pause.Action.Passage == $"“{Question}”" && SocialDynamics.Transcript(pause.State) == null,
            "Deliberate silence never acquires a fallback line.");
    }
}
