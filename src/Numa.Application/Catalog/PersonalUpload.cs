namespace Numa.Web.Services;

public static class PersonalUploadInput
{
    public const string CastPackage = "cast.zip";
    public const string ApprovedArtwork = "approved-artwork.zip";
}

public sealed record PersonalUpload(Guid Id, string OwnerId, string OwnerName, string BookId, string Title,
    string Author, string Status, DateTimeOffset Created, string? Reason, int Revision, string Edition = "1.0.0")
{
    public string? Progress { get; init; }
    public DateTimeOffset? Submitted { get; init; }
    public int PriceCents { get; init; }
    public int AiLimitCents { get; init; }
}
