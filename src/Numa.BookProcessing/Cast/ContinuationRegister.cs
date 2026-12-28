using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static class ContinuationRegister
{
    public const string FileName = "numa-continuations.json";
    private sealed record Register(int Version, string BookId, string Edition, string Digest, StoryContinuation[] Choices);

    public static BookEdition Apply(PublishedBook edition, ReadOnlyMemory<byte> data, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var register = EncounterCoverage.Parse<Register>(data, 1024 * 1024);
        var book = edition.Book;
        if (register is not { Version: 1, Choices.Length: > 0 and <= 512 } ||
            string.IsNullOrWhiteSpace(register.Digest) || register.Digest != edition.Digest ||
            register.BookId != book.Id || register.Edition != book.Edition)
            throw new InvalidDataException("The continuations must match this publication.");
        return book.WithContinuations(register.Choices);
    }
}
