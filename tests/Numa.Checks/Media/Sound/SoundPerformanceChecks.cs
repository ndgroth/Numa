using System.Security.Cryptography;
using Numa.Web.Services;

namespace Numa.Checks;

// Runs only in the disposable database created for the edition replacement check.
internal static class SoundPerformanceChecks
{
    internal static async Task RunAsync(PostgresReadingStore db, PublishedBook book, SoundClip take)
    {
        var anchors = (from scene in book.Book.Scenes
                       from sound in scene.PassageSounds ?? []
                       where string.Equals(sound.Design?.Description, take.Prompt, StringComparison.OrdinalIgnoreCase)
                       select (Scene: scene.Id, Key: $"{sound.Cue}:{sound.Start}"))
            .DistinctBy(anchor => anchor.Scene).Take(2).ToArray();
        Check.That(anchors.Length == 2, "the approved effect has authored anchors in two scenes");
        var left = new SoundPart(0, 0, take.Id, .8, 1, -.3, -.1, 2, 1, "wood");
        var right = new SoundPart(1, 280, take.Id, .7, .95, .3, .1, 2, 1, "carpet");
        var first = new SoundPerformance(anchors[0].Scene, anchors[0].Key, [left, right]);
        var second = new SoundPerformance(anchors[1].Scene, anchors[1].Key, [left]);
        var sheet = new SoundPerformanceSheet(1, book.Book.Id, book.Book.Edition, book.Digest, [first, second]);
        sheet.Validate(book);
        await db.SavePerformancesAsync(sheet, default);
        var saved = (await db.PerformancesAsync(book.Digest, first.SceneId, default)).Single();
        Check.That(saved.SceneId == first.SceneId && saved.Key == first.Key && saved.Parts.SequenceEqual(first.Parts),
            "a scene lookup preserves timing, track order, motion and material at one exact anchor");

        var otherDigest = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Check.That((await db.PerformancesAsync(otherDigest, first.SceneId, default)).Count == 0,
            "another edition cannot read the same scene's performance");
        await Check.ThrowsAsync<InvalidOperationException>(
            () => db.SavePerformancesAsync(sheet with { Digest = otherDigest }, default),
            "the edition digest is checked again inside the replacement transaction");

        // Make a distinct, unapproved candidate from the test bytes without
        // requesting new audio or changing the approved take.
        var audio = await db.ApprovedAudioAsync(Convert.FromHexString(take.Id), default)
            ?? throw new InvalidOperationException("The approved test recording is missing.");
        var candidate = await db.ResolveSoundAsync(RandomNumberGenerator.GetBytes(32), "Test candidate",
            (_, _) => Task.FromResult<GeneratedSound?>(new(take.Model, audio)), default)
            ?? throw new InvalidOperationException("The test candidate was not stored.");
        foreach (var id in new[] { candidate, RandomNumberGenerator.GetBytes(32) })
        {
            var invalid = second with { Parts = [left, right with { RecordingId = Convert.ToHexStringLower(id) }] };
            await Check.ThrowsAsync<InvalidOperationException>(
                () => db.SavePerformancesAsync(sheet with { Events = [invalid] }, default),
                "one missing or unapproved part rejects the entire replacement");
        }
        Check.That((await db.PerformancesAsync(book.Digest, first.SceneId, default)).Single().Parts.SequenceEqual(first.Parts) &&
            (await db.PerformancesAsync(book.Digest, second.SceneId, default)).Single().Parts.SequenceEqual(second.Parts),
            "a rejected replacement preserves every previous scene");

        var replacement = sheet with { Events = [second] };
        replacement.Validate(book);
        await db.SavePerformancesAsync(replacement, default);
        Check.That((await db.PerformancesAsync(book.Digest, first.SceneId, default)).Count == 0 &&
            (await db.PerformancesAsync(book.Digest, second.SceneId, default)).Single().Key == second.Key,
            "a complete replacement retires omitted events and keeps the selected anchor");
        Console.WriteLine("Passed edition-specific sound performance storage and approved recording checks.");
    }
}
