namespace Numa.Intelligence;

// Offsets are relative to the playable role's published passage. Revision
// numbers identify prior decisions, never unchosen outcomes or future text.
internal sealed record SentenceFocus(int Start, int Length, int Score, int PreparedAt, int[] Revisions);
internal sealed record ChapterFocus(int Version, Guid ReadingId, string EditionDigest, string SceneId,
    string ViewpointId, int Chapter, int Revision, string SourceHash, string EvidenceHash,
    IReadOnlyList<SentenceFocus> Sentences);
