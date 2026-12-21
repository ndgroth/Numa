using Numa.Core;

namespace Numa.Checks;

internal static class SpeechAttributionChecks
{
    internal static void Run()
    {
        SpeakerCandidate[] speakers = [new("ada","Ada Finch",["Ada"]), new("liv","Liv Shore",["Liv"])];
        void CheckLines(string text, params (string Id, string Line)[] expected)
        {
            var actual = SpeechAttribution.Find(text,speakers).Select(s => (s.CharacterId,text.Substring(s.Start,s.Length))).ToArray();
            Check.That(actual.SequenceEqual(expected), $"speaker attribution in {text}: {string.Join(" | ",actual)}");
        }

        CheckLines("🌿 “Still here?” Ada asked. Liv said, “Always.”",("ada","“Still here?”"),("liv","“Always.”"));
        CheckLines("Then Ada said, “Hello.” Liv replied, “Hi.”", ("ada","“Hello.”"),("liv","“Hi.”"));
        CheckLines("“Hello,” said Ada. Liv looked down. “Hi.”", ("ada","“Hello,”"),("liv","“Hi.”"));
        CheckLines("‘I can’t,’ Ada said. ‘There’s no time.’ Liv looked at the door Ada had shut. ‘We’ll wait.’",
            ("ada","‘I can’t,’"),("ada","‘There’s no time.’"),("liv","‘We’ll wait.’"));
        CheckLines("Ada said:\n\n“Ready?”\n\nLiv answered:\n\n“Yes.”\n\n“Now?”\n\n“Now.”",
            ("ada","“Ready?”"),("liv","“Yes.”"),("ada","“Now?”"),("liv","“Now.”"));
        CheckLines("Ada: Wait for me.\r\nLiv: I shall.",("ada","Wait for me."),("liv","I shall."));
        CheckLines("She liked “The River” best. A sign said ‘Quiet’. It was a 'small' boat. “Nothing,” said a stranger.");
        CheckLines("« Même ici ? » demanda Liv. « Oui », dit Ada.",("liv","« Même ici ? »"),("ada","« Oui »"));
        CheckLines("Ada turned and said: \"A ship.\"\n\n'I don't see it,' said Liv.",
            ("ada","\"A ship.\""),("liv","'I don't see it,'"));
        CheckLines("“Wait,” said Ada, “I heard ‘Come in’ from next door.”",("ada","“Wait,”"),("ada","“I heard ‘Come in’ from next door.”"));
        CheckLines("“Go!” said Liv.\n\nThe boat moved.\n\n“Come back!”",("liv","“Go!”"));
        Check.That(new[]{"“Wait.”","‘Don’t.’","« Oui. »","'I've waited.'","\"Go!\"","「川へ。」"}.All(SpeechAttribution.IsQuotedLine),
            "whole quoted lines are accepted as speaker evidence");
        Check.That(!new[]{"‘No.”","“A” “B”","“That” she said.","“ ”","“A\nB”"}.Any(SpeechAttribution.IsQuotedLine),
            "mismatched and partial quotations cannot carry a speaker");
        var family = new SpeakerCandidate[] {new("a","Ada Finch",[]),new("b","Liv Finch",[])};
        Check.That(SpeechAttribution.Find("“Now,” said Finch.",family).Count==0,"a shared surname has no single portrait");
    }
}
