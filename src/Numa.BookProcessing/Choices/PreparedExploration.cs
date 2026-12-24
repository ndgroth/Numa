using Numa.Core;

namespace Numa.BookStudio;

// Two optional turns at an existing story moment. The manuscript and the normal
// route remain available at both turns. Only the viewpoint that explored it can follow up.
public sealed record PreparedTurn(string Label, List<string> Aliases, string Passage);
public sealed record PreparedExploration(PreparedTurn Opening, PreparedTurn Followup)
{
    internal bool IsValid => Usable(Opening) && Usable(Followup) &&
        !Keys(Opening).Intersect(Keys(Followup)).Any();

    internal bool ConflictsWith(IEnumerable<string> choiceLabels) =>
        Keys(Opening).Concat(Keys(Followup)).Intersect(choiceLabels.Select(StudioSource.Key)).Any();

    internal IEnumerable<string> Phrases() => Opening.Aliases.Append(Opening.Label)
        .Concat(Followup.Aliases.Append(Followup.Label));

    private static IEnumerable<string> Keys(PreparedTurn turn) => turn.Aliases.Append(turn.Label).Select(StudioSource.Key);

    internal static bool Usable(PreparedTurn? turn) => turn is not null &&
        !string.IsNullOrWhiteSpace(turn.Label) && turn.Label.Length <= 160 &&
        !string.IsNullOrWhiteSpace(turn.Passage) && turn.Passage.Length <= 1800 &&
        turn.Aliases is {Count: >0 and <=3} &&
        turn.Aliases.All(a => !string.IsNullOrWhiteSpace(a) && a.Length <= 160);

    internal List<StoryAction> Bind(string sceneId, string viewpoint, List<FactDefinition> facts)
    {
        var first = sceneId + ".explored";
        var second = sceneId + ".followed-up";
        return [Create(Opening,first,[]),Create(Followup,second,[first])];

        StoryAction Create(PreparedTurn turn,string id,List<string> requires)
        {
            facts.Add(new() { Id=id, Kind="event", Label=turn.Label, ReaderVisible=false, KnownTo=[viewpoint] });
            return new StoryAction { Id=id+".action", Label=turn.Label,
                Aliases=turn.Aliases, Passage=turn.Passage, Requires=requires, Forbids=[id], Add=[id] };
        }
    }

    internal const string Instructions = """
        Add this property to each returned entry:
        "exploration":{"opening":{"label":"...","aliases":["..."],"passage":"..."},"followup":{"label":"...","aliases":["..."],"passage":"..."}}.
        Each turn contains label, aliases (one or two natural
        things the reader might type in the language of this passage), and passage. The opening is a small,
        optional inquiry, conversation or observation licensed by the supplied moment. Its followup depends
        specifically on what the reader just noticed or heard. Write a short paragraph of original narrative for each.
        Both passages use the local source's narrative person and tense. The labels can name actions in the imperative.
        For a discursive chapter the branch can pursue a distinction the narrator is already making.
        Keep the character in the current situation. These branches must not move objects, establish a bargain,
        alter a relationship or disclose a future secret. The reader can go on with the book after either turn.
        """;
}
