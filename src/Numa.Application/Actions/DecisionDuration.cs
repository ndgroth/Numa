namespace Numa.Web.Services;

public static class DecisionDuration
{
    // A cross-chapter choice includes the unwritten interval before arrival.
    // Don't present it as thousands of minutes spent performing a small act.
    public static string DurationLabel(this DecisionHint hint) =>
        hint.ChangesChapter && hint.Minutes > 0
            ? $"Next scene in {ReadingContext.Duration(hint.Minutes)}"
            : $"≈ {hint.Minutes} min";
}
