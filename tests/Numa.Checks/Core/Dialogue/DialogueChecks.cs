using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DialogueChecks
{
    internal static async Task RunAsync()
    {
        SpeechAttributionChecks.Run();
        await SourceSpeechChecks.RunAsync();
        var scene = new Scene
        {
            Id="desk", Title="The desk", Location="Office", Passage="A clerk is waiting.",
            People=[new(){Id="clerk",Name="Ari",CanConverse=true,HearsSpeech=true}]
        };
        var memories = new List<CharacterMemory>
        {
            new CharacterMemory("protagonist", "clerk", "said-to", "indigo tally", scene.Id, 1, "Ari"),
            new CharacterMemory("clerk", "protagonist", "observed-detail", "secret ledger contents", scene.Id, 2),
            new CharacterMemory("protagonist", "other", "heard-from", "someone else's confidence", scene.Id, 3)
        };
        for (var i = 0; i < 100; i++)
        {
            memories.Add(new CharacterMemory("protagonist", "clerk", "heard-from", $"Conversation {i}", scene.Id, i + 4));
        }
        var target = new Reading { CharacterMemories = memories };
        var recall = CharacterRecall.For(scene, target, "indigo tally", "clerk").ToList();
        Check.That(recall.Count <= 8 && recall.Any(m => m.Contains("indigo tally")) && !recall.Any(m => m.Contains("secret ledger") || m.Contains("else's confidence")),
            "an older relevant line survives intervening conversations and both parties' other confidences stay private");
    }
}
