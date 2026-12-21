using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class DialogueGrammarChecks
{
    internal static void Run()
    {
        SpeakerCandidate[] cast = [new("mo", "Morgan Trent", ["Mo"]), new("kit", "Kit Trent", []),
            new("jay", "Jay Finch", [])];
        var parser = new DialogueAttribution(new(cast));
        GrammarClue[] Find(string text, params string[] previous)
        {
            var prior = previous.Select((line, i) => new SourceParagraph($"s{i}", 1, 1, line)).ToArray();
            return parser.Read("line", text).SelectMany(t => parser.Grammar(t, prior)).ToArray();
        }

        Check.That(Find("“I am Morgan Trent.”") is [{ Actor: "mo", Kind: "intro", Paragraph: "line" }] &&
            Find("\"This is Jay Finch speaking.\"") is [{ Actor: "jay", Kind: "intro" }] &&
            Find("“I’m Mo.”") is [{ Actor: "mo", Kind: "intro" }] &&
            Find("“My name is Kit.”") is [{ Actor: "kit", Kind: "intro" }], "recognize direct self-introductions");
        foreach (var text in new[] { "“I am Trent.”", "“I am Kit’s friend.”", "“This is Jay and Kit.”",
            "“If I am Jay, who are you?”", "“I am Jay?”", "Morgan recalled, “I am Jay.”",
            "“I am Jay,” Mo quietly said.", "“I am Jay,” Morgan said.", "“I am Jay,” she thought.",
            "“I am Jay,” she said, “or perhaps not.”", "“I am Jay.” “Where is Kit?”" })
            Check.That(Find(text).Length == 0, "avoid ambiguous, interrupted or contradictory introductions");
        Check.That(Find("“Why?” she asked.", "Morgan paused.", "Kit nodded.") is
            [{ Actor: "kit", Kind: "subject", Paragraph: "s1" }] &&
            Find("They softly replied, “Yes.”", "Mo glanced at the clock.") is
            [{ Actor: "mo", Kind: "subject", Paragraph: "s0" }] &&
            Find("“Wait,” he whispered.", "Jay shut the door.", "Kit stepped forward.") is
            [{ Actor: "kit", Kind: "subject", Paragraph: "s1" }], "resolve only the adjacent named action without guessing gender");
        foreach (var action in new[] { "Kit watched Morgan.", "Kit and Jay paused.", "Trent nodded.",
            "Jay nodded. Kit smiled.", "Kit stepped outside.", "Morgan read a letter.", "Minutes later, Kit nodded." })
            Check.That(Find("“Why?” she asked.", action).Length == 0, "avoid unclear prior subjects");
        Check.That(Find("“Why?” she asked.", "Kit nodded.", "A bell rang.").Length == 0 &&
            Find("“Kit, wait!” she said.", "Kit paused.").Length == 0 &&
            Find("“I am Jay.”", "The sign read:").Length == 0, "avoid bridging unrelated prose or contradicting a direct address");
        Check.That(Find("“Wait,” Morgan quietly said.") is [{ Actor: "mo", Kind: "tag" }] &&
            Find("Jay, softly, asked, “When?”") is [{ Actor: "jay", Kind: "tag" }] &&
            Find("“Yes,” softly replied Kit.") is [{ Actor: "kit", Kind: "tag" }] &&
            Find("“Wait,” Trent softly said.").Length == 0 &&
            Find("“Wait,” Kit nearly said.").Length == 0, "resolve actual speech with inserted adverbs");
        var line = parser.Read("line", "“I’m Mo.”").Single();
        Check.That(line.Actor == null && !parser.Grammar(line with { Start = -1 }, []).Any() &&
            !parser.Grammar(line with { End = int.MaxValue }, []).Any() &&
            !parser.Grammar(line with { Words = "I am Jay." }, []).Any() &&
            !parser.Grammar(line with { Actor = "kit", Cue = SpeakerCue.Alternation }, []).Any() &&
            line == parser.Read("line", "“I’m Mo.”").Single(), "reject stale bounds and preserve parser output");
        Console.WriteLine("Passed English introductions, adjacent subjects, delivery tags, source bounds and ambiguous roles.");
    }
}
