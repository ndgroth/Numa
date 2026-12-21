using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed record SpeechDifference(string Kind, string Expected, string Heard, int Word);

// Retain every word edit, including names with similar sounds. A CTC decoder
// can spell these differently even when the actor pronounced them correctly.
public sealed partial record SpeechComparison(int Words, IReadOnlyList<SpeechDifference> Differences)
{
    public double WordErrorRate => Math.Round((double)Differences.Count / Math.Max(1, Words), 4);
    public int Substantive => Differences.Count(d => d.Kind != "Similar sound or spelling");

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordsInText();

    private static string[] Tokens(string text)
    {
        text = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace("’", "").Replace("'", "")
            .Replace("-", "");
        return WordsInText().Matches(text).Select(m => m.Value).Take(512).ToArray();
    }

    public static SpeechComparison Compare(string expected, string heard) => Compare(expected, heard, null);

    internal static SpeechComparison Compare(string expected, string heard, Func<string,string>? phones)
    {
        var source = Tokens(expected);
        var actual = Tokens(heard);
        int i = source.Length, j = actual.Length;
        var edits = new int[i+1, j+1];
        for (int a = 1; a <= i; a++) edits[a, 0] = a;
        for (int b = 1; b <= j; b++) edits[0, b] = b;
        for (int a = 1; a <= i; a++)
            for (int b = 1; b <= j; b++)
                edits[a,b] = source[a-1] == actual[b-1] ? edits[a-1,b-1] :
                    1 + Math.Min(edits[a-1,b-1], Math.Min(edits[a-1,b], edits[a,b-1]));
        var differences = new List<SpeechDifference>();
        while (i > 0 || j > 0)
        {
            if (i > 0 && j > 0 && source[i-1] == actual[j-1]) { i--; j--; continue; }
            if (i > 0 && j > 0 && edits[i,j] == edits[i-1,j-1]+1)
            {
                var wanted = source[--i];
                var got = actual[--j];
                bool similar = Near(wanted, got) || phones != null && Near(phones(wanted), phones(got));
                differences.Add(new(similar ? "Similar sound or spelling" : "Possible pronunciation or word change",
                    wanted, got, i + 1));
            }
            else if (i > 0 && edits[i,j] == edits[i-1,j]+1)
            {
                differences.Add(new("Possible omission", source[--i], "", i + 1));
            }
            else
            {
                j--;
                int after = j + 1;
                bool repeated = false;
                for (int length = 1; length <= 10 && after + length <= actual.Length && after >= length; length++)
                    if (actual.AsSpan(after-length,length).SequenceEqual(actual.AsSpan(after,length)))
                    { repeated = true; break; }
                differences.Add(new(repeated || j > 0 && actual[j-1] == actual[j] ?
                    "Possible repetition" : "Unexpected word", "", actual[j], i + 1));
            }
        }
        differences.Reverse();
        // A recognizer can insert a boundary inside a place name or a
        // compound, e.g. "Blackwater" becomes "black water". Keep the raw
        // edits for the error rate without scheduling a retake for spacing.
        for (int n = 1; n < differences.Count; n++)
        {
            var a = differences[n-1];
            var b = differences[n];
            if (b.Word - a.Word is < 0 or > 1 || a.Expected + b.Expected != a.Heard + b.Heard) continue;
            differences[n-1] = a with { Kind = "Similar sound or spelling" };
            differences[n] = b with { Kind = "Similar sound or spelling" };
            n++;
        }
        return new(source.Length, differences);
    }

    private static bool Near(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        if (Math.Min(a.Length,b.Length) < 3 || Math.Abs(a.Length-b.Length) > 1) return false;
        int x = 0, y = 0;
        bool mismatch = false;
        while (x < a.Length && y < b.Length)
        {
            if (a[x] == b[y]) { x++; y++; continue; }
            if (mismatch) return false;
            mismatch = true;
            if (a.Length >= b.Length) x++;
            if (a.Length <= b.Length) y++;
        }
        return !mismatch || x == a.Length && y == b.Length;
    }
}
