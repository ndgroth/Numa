namespace Numa.Web.Services;

// Check the resolved route, including the adapter’s own model and
// consent validation. This performs no inference or network probe.
public static class ReviewWorkerRoute
{
    public static bool Configured(StoryWriter writer) =>
        writer.UsesLocalWriting && !string.IsNullOrWhiteSpace(writer.LocalWritingModel);
}
