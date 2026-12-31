namespace Numa.Web.Services;

public enum ReadingStage
{
    Connecting, Opening, Loading, CheckingKnowledge, Understanding, CheckingItem, WritingProse,
    WritingDialogue, CheckingContinuity, RevisingProse, ChoosingActions, Saving,
    Bookmarking, Forking, ConsideringConsequences, FinishingPassage, Directing
}

public static class ReadingStageText
{
    public static string Label(ReadingStage stage) => stage switch
    {
        ReadingStage.Connecting => "Connecting to your library…",
        ReadingStage.Opening => "Opening the book…",
        ReadingStage.Loading => "Loading your reading…",
        ReadingStage.CheckingKnowledge => "Checking memories and relationships…",
        ReadingStage.Understanding => "Interpreting your action…",
        ReadingStage.CheckingItem => "Checking the item…",
        ReadingStage.WritingProse => "Writing the next passage…",
        ReadingStage.FinishingPassage => "Finishing the next passage…",
        ReadingStage.Directing => "Checking the rhythm of the story…",
        ReadingStage.WritingDialogue => "Writing a reply…",
        ReadingStage.CheckingContinuity => "Checking story continuity…",
        ReadingStage.RevisingProse => "Revising the passage…",
        ReadingStage.ChoosingActions => "Choosing your next options…",
        ReadingStage.Saving => "Saving your progress…",
        ReadingStage.Bookmarking => "Saving your bookmark…",
        ReadingStage.Forking => "Creating a new reading…",
        ReadingStage.ConsideringConsequences => "Exploring consequences…",
        _ => throw new ArgumentOutOfRangeException(nameof(stage))
    };
}
