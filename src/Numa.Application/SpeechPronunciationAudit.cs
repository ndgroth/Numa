using System.Text.Json;
using System.Text.RegularExpressions;
using MisakiSharp;
using Numa.Core;

namespace Numa.Web.Services;

// Inspect the actual respelled text and local English G2P output. This predicts
// what the model received. Only listening can verify the sound it produced.
internal sealed partial class SpeechPronunciationAudit
{
    internal sealed record Term(string Word, string Spoken, string? Phones, string Reason)
    {
        public int Takes { get; set; }
        public string? Example { get; set; }
    }

    private readonly Dictionary<(string,string,string?),Term> terms = [];
    private readonly HashSet<string> unused;
    private readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<char>? alphabet;
    private readonly Lazy<EnglishG2P> american = new(() => LocalReadingSpeech.EnglishPronunciation(false));
    private readonly Lazy<EnglishG2P> british = new(() => LocalReadingSpeech.EnglishPronunciation(true));
    internal bool AlphabetChecked => alphabet != null;
    internal IEnumerable<Term> Terms => terms.Values.OrderBy(t => t.Word, StringComparer.Ordinal);
    internal IEnumerable<string> Unused => unused.Order(StringComparer.Ordinal);

    [GeneratedRegex(@"[\p{L}]+(?:-[\p{L}]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    internal SpeechPronunciationAudit(string folder, BookEdition book)
    {
        unused = [.. book.Pronunciations?.Keys ?? []];
        foreach (var actor in book.Characters.Where(c => c.Id is not ("source-narrator" or "director")))
            foreach (Match word in Words().Matches(actor.Name))
                if (word.Length >= 3 && char.IsUpper(word.Value[0]) && word.Value != "The") names.Add(word.Value);
        var tokenizer = Path.Combine(folder, "tokenizer.json");
        if (File.Exists(tokenizer))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(tokenizer));
            alphabet = [.. json.RootElement.GetProperty("model").GetProperty("vocab").EnumerateObject()
                .Select(p => p.Name.Single())];
        }
    }

    internal string? Inspect(ReadingSpeechRequest request, IReadOnlyDictionary<string,string>? replacements,
        string? example, HashSet<string> issues)
    {
        void Record(string original, string spoken, string? phones, string reason)
        {
            if (!terms.TryGetValue((original, spoken, phones), out var term))
            {
                term = new(original, spoken, phones, reason);
                terms.Add((original, spoken, phones), term);
            }
            term.Takes++;
            term.Example ??= example;
        }

        string? phones = null;
        List<EnglishG2P.MToken> tokens = [];
        if (example != null && NeuralVoice.Select(request)?.Language is "en-us" or "en-gb")
        {
            try
            {
                var g2p = request.Locale?.ToLowerInvariant() == "en-gb" ? british.Value : american.Value;
                (phones, tokens) = g2p.Phonemize(request.Text.ReplaceLineEndings(" ").Trim());
                if (alphabet != null && phones.Any(c => char.IsLetter(c) && !alphabet.Contains(c)))
                    issues.Add("Unsupported phoneme");
                if (!phones.Any(char.IsLetter)) issues.Add("No predicted pronunciation");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                issues.Add("Pronunciation analysis unavailable");
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Words().Matches(request.Text))
        {
            var spoken = match.Value;
            if (!seen.Add(spoken)) continue;
            var word = replacements?.FirstOrDefault(pair => pair.Value == spoken).Key;
            var tok = tokens.Find(t => string.Equals(t.Text.TrimEnd('’', '\''), spoken, StringComparison.OrdinalIgnoreCase));
            if (word != null)
            {
                unused.Remove(word);
                Record(word, spoken, tok?.Phonemes, "Check dictionary pronunciation");
            }
            else if (char.IsUpper(spoken[0]) && names.Contains(spoken))
            {
                Record(spoken, spoken, tok?.Phonemes, "Check cast name");
            }
            else if (tok?.Rating is <= 2 && tok.Tag?.StartsWith("NNP", StringComparison.Ordinal) == true &&
                     spoken.Length >= 4 && char.IsUpper(spoken[0]))
            {
                Record(spoken, spoken, tok.Phonemes, "Check uncommon name");
            }
        }
        return phones;
    }
}
