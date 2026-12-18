using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CorrespondencePresentationChecks
{
    internal static async Task RunAsync(PublishedBook book)
    {
        var start = book.StartReading(null);
        var opening = PreviewNavigation.Open(book, start);
        // The arrival text and Max's reply bracket the expanded recollection.
        CheckPassage(opening, 43, 4, 42);
        var steps = await Follow(opening, "open-gate", "take-room");
        var letter = await Follow(steps, "reach-thursday", "read-letter");
        // The later phone draft is separate from the signed letter.
        CheckPassage(letter, 12, 0, 1, 2, 6);
        CheckPassage(Preview("manuscript-02"), 18, 2, 3, 4, 8);

        // Two separate exchanges, then spoken dialogue about the terminal.
        CheckPassage(Preview("baseline-05-after"), 19, 5, 6, 7, 10, 11);
        CheckPassage(Preview("baseline-37"), 24, 2, 4, 5, 6, 7, 8, 9, 10);
        // The email starts with its salutation and ends before Karla rereads a phrase.
        CheckPassage(Preview("baseline-69-after"), 16, 9, 10, 11, 12);
        // The letter behind the panel alternates with the reader's observations.
        CheckPassage(Preview("baseline-86"), 13, 1, 3, 4, 7);
        Check.That(CorrespondenceLayout.Page("He put the letter away.\n\n“Where is it?”\n\nShe fetched the mail.")
            .All(block => !block.IsCorrespondence), "a nearby reference to mail does not turn dialogue into a message");
        var mail = CorrespondenceLayout.Page("From: The office\n\nSubject: Collection\n\nDear Lee,\n\nYour order is ready.\n\nRegards,\n\nSam\n\nThe bell rang.");
        Check.That(mail.Take(6).All(block => block.IsCorrespondence) && !mail[^1].IsCorrespondence,
            "email headers, salutation, body and signature end before narration resumes");
        var draft = await Follow(steps, "learn-the-gate", "try-latch-yourself", "back-to-back-steps", "prepare-gate-text");
        var typed = PassageLayout.Current(book.Book, draft);
        Check.That(!typed[0].IsCorrespondence && typed.Single(b => b.IsCorrespondence).Text ==
            book.Scene("service-path").Actions.Single(a => a.Id == "prepare-gate-text").Message!.Text,
            "an inline message keeps the introductory sentence outside the inset");

        var received = await Follow(steps, "learn-the-gate", "try-latch-yourself", "back-to-back-steps",
            "prepare-gate-text", "change-gate-text", "send-gate-text", "learn-the-gate",
            "follow-graham-on-drive", "open-gate-text");
        var revised = book.Scene("service-path").Actions.Single(a => a.Id == "change-gate-text").Message!.Text!;
        Check.That(PassageLayout.Current(book.Book, received).All(b => !b.IsCorrespondence && !b.Text.Contains(revised)),
            "opening the gate message does not disclose its contents before the recipient understands it");
        var understood = await Follow(received, "consider-gate-text");
        var blocks = PassageLayout.Current(book.Book, understood);
        Check.That(blocks.Where(b => b.IsCorrespondence).Select(b => b.Text).SequenceEqual([revised]),
            "only the revised gate text is marked when the recipient understands it");
        var replied = await Follow(understood, "send-gate-reply");
        Check.That(PassageLayout.At(book.Book, replied, understood.Moments.Count - 1).SequenceEqual(blocks),
            "replying to the gate message preserves the original presentation in the journal");

        SavedRun Preview(string sceneId) => PreviewNavigation.Open(book, start with { SceneId = sceneId });

        async Task<SavedRun> Follow(SavedRun run, params string[] actions)
        {
            foreach (var action in actions)
                run = await PreviewNavigation.AdvanceAsync(book, run, null, action, () => null);
            return run;
        }

        // Compare original paragraph positions, not rendered block numbers. Dialogue
        // may split a paragraph and an interactive transition can prepend an outcome.
        void CheckPassage(SavedRun run, int paragraphCount, params int[] expected)
        {
            var moment = run.Moments[^1];
            var scene = book.Scene(moment.SceneId);
            var paragraphs = scene.Passage.Split("\n\n");
            var startOffset = moment.Text.IndexOf(scene.Passage, StringComparison.Ordinal);
            Check.That(startOffset >= 0, $"{scene.Id} opens with the authored passage");
            var end = startOffset + string.Join("\n\n", paragraphs.Take(paragraphCount)).Length;
            var marked = PassageLayout.Current(book.Book, run).Where(b => b.TextStart < end && b.IsCorrespondence).ToList();
            Check.That(marked.Select(b => b.Text).SequenceEqual(expected.Select(i => paragraphs[i])),
                $"{scene.Id} distinguishes written words from surrounding narration and spoken dialogue");
            Check.That(marked.All(b => b.Speaker is null && b.Portrait is null && b.VoicedLength == 0 &&
                b.Voice == b.Narrator && moment.Text.AsSpan(b.TextStart, b.Text.Length).SequenceEqual(b.Text) &&
                b.WordStart == moment.Text[..b.TextStart].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length),
                $"{scene.Id} preserves the original words, offsets and narrator voice without adding speakers");
        }
    }
}
