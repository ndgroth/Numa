using System.Security.Cryptography;
using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    // Called after package validation and before the staged build is committed.
    // Never publish the contents of the review folder wholesale.
    private static void CopyReviewedImages(BookEdition book,string destination,string? folder)
    {
        foreach (var image in book.ReviewedImages().DistinctBy(i=>i.File))
        {
            if (folder == null || !Directory.Exists(folder) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Choose the local folder containing the approved illustrations.");
            var path = Path.Combine(folder,image.File);
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is < 12 or > ReviewedImage.MaximumBytes || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Missing or invalid reviewed image {image.File}.");
            using var input = File.OpenRead(path);
            if (!Convert.ToHexString(SHA256.HashData(input)).Equals(image.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The file {image.File} does not match the reviewed illustration.");
            input.Position = 0;
            using var output = new FileStream(Path.Combine(destination,image.File),FileMode.CreateNew,FileAccess.Write);
            input.CopyTo(output);
        }
    }
}
