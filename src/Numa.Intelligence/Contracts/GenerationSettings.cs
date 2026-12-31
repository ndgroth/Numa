namespace Numa.Web.Services;

public enum GenerationMode { Authored, Hybrid, FullyDynamic }

public sealed record ReadingModelOption(string Id, string Label, bool Local)
{
    public const string LocalId = "local";
}

public sealed record GenerationSettings(GenerationMode Mode, int TurnLimitCents, int ReadingLimitCents)
{
    // Omitted on older saves. Keep their existing task-based routing.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public string? Model { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PrepareChoices { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReviewProfiles { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReconcilePassages { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LiteraryDirector { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CharacterJournal { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Explicit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DiscoverActions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReviewMemories { get; init; }
    public const int MaximumTurnLimitCents = 100;
    public const int MaximumReadingLimitCents = 10_000;
    public static GenerationSettings Authored { get; } = new(GenerationMode.Authored, MaximumTurnLimitCents, 500);

    internal bool Valid() => Enum.IsDefined(Mode) && (!(Explicit || DiscoverActions || ReviewMemories) || Mode == GenerationMode.FullyDynamic) &&
        (Model == null || Mode != GenerationMode.Authored && Model.Length is > 0 and <= 200) &&
        (!PrepareChoices || Mode == GenerationMode.FullyDynamic && Model == ReadingModelOption.LocalId) &&
        (!(ReviewProfiles || ReconcilePassages || LiteraryDirector || CharacterJournal) ||
            Mode == GenerationMode.FullyDynamic && Model != null) &&
        (!Explicit || Model != ReadingModelOption.LocalId) &&
        TurnLimitCents is > 0 and <= MaximumTurnLimitCents &&
        ReadingLimitCents is > 0 and <= MaximumReadingLimitCents;
}
