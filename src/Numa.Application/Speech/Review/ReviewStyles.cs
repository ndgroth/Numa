namespace Numa.Web.Services;

// Standalone pages must work without the reader, even from a local file.
public static class ReviewStyles
{
    public static string Css { get; } = Load();

    private static string Load()
    {
        using var reader = new StreamReader(typeof(ReviewStyles).Assembly.GetManifestResourceStream("Numa.Styles")!);
        return reader.ReadToEnd();
    }
}
