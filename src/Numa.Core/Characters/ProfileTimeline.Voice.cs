using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ProfileTimeline
{
    public static CharacterVoiceProfile Voice(BookEdition book, Reading state, string actorId, string? targetId = null) =>
        BehaviorBaseline(book, state, actorId, targetId).Voice;
}

// A private description of repeatable habits. The observations stay in the
// reading. Neither a phrase bank nor names are stored in the voice profile.
public sealed partial class CharacterVoiceProfile
{
    public int SpeechSamples { get; }
    public int GestureSamples { get; }
    public int Interruptions { get; }
    public int Silences { get; }
    public int? MedianWordLength { get; }
    public int? ExplanationPercent { get; }
    public int? QualificationPercent { get; }
    public int? FormalAddressPercent { get; }
    public int Refusals { get; }
    public int Directives { get; }
    public int? TypicalWords { get; }
    public int? WordsInPrivate { get; }
    public int? WordsInCompany { get; }
    public int? QuestionPercent { get; }
    public IReadOnlyList<string> Patterns { get; }

    private readonly record struct Line(ProfileCadence Features, bool? Company, int Words, AttributedDelivery Tone);
    private readonly record struct Delivery(ProfileCadence Style, int? Words);
    private readonly Delivery ordinary, alone, company;
    private readonly string? movement;

    internal CharacterVoiceProfile(BehaviorBaseline baseline, IReadOnlyList<BehaviorEvidence> events)
    {
        SpeechSamples = baseline.SpeechSamples;
        TypicalWords = baseline.TypicalWords;
        WordsInPrivate = baseline.WordsInPrivate;
        WordsInCompany = baseline.WordsInCompany;
        QuestionPercent = baseline.QuestionPercent;
        var habits = new List<string>();
        var speech = events.Where(e => e.Kind is "speech" or "question" or "reply").ToArray();
        var lines = speech.Select(e => Describe(e.Evidence, e.InCompany, e.Delivery)).ToArray();
        Refusals = lines.Count(l => (l.Features & (ProfileCadence.FirmNo | ProfileCadence.PoliteNo)) != 0);
        Directives = lines.Count(l => l.Features.HasFlag(ProfileCadence.Imperative));
        Interruptions = events.Count(e => e.Kind == "interruption");
        Silences = events.Count(e => e.Kind == "silence");
        // A stock answer repeated verbatim is one example of a construction.
        // A known private delivery can never supply the voice in company.
        var distinct = speech.Select((e, i) => (Text: StoryEngine.NormalizeWords(e.Evidence), Signal: lines[i]))
            .DistinctBy(x => (x.Text, x.Signal.Company)).Select(x => x.Signal).ToArray();
        if (distinct.Length >= 3)
        {
            int Share(ProfileCadence flag) => (int)Math.Round(100d * distinct.Count(l =>
                l.Features.HasFlag(flag)) / distinct.Length);
            ExplanationPercent = Share(ProfileCadence.Explanatory);
            QualificationPercent = Share(ProfileCadence.Tentative);
            FormalAddressPercent = Share(ProfileCadence.FormalVoice);
            var lengths = speech.Select(e => StoryEngine.NormalizeWords(e.Evidence)).Distinct()
                .SelectMany(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(w => w.All(char.IsLetter)).Select(w => w.Length).ToArray();
            if (lengths.Length >= 20) MedianWordLength = BehaviorBaseline.Median(lengths);
        }
        ordinary = StyleFor(distinct, habits);
        alone = StyleFor(distinct.Where(s => s.Company != true).ToArray());
        company = StyleFor(distinct.Where(s => s.Company != false).ToArray());
        if (WordsInCompany is int shared && WordsInPrivate is int personal && Math.Abs(shared - personal) >= 3)
            habits.Add(shared < personal ? "Uses fewer words in company." : "Speaks more briefly in private.");
        if (Interruptions >= 2) habits.Add("Cuts in while others are speaking.");
        if (Silences >= 2) habits.Add("Several delivered openings received a recorded silence.");

        var gestures = events.Where(e => e.Kind == "gesture").ToArray();
        GestureSamples = gestures.Length;
        movement = gestures.Select(e => Motion(e.Evidence)).OfType<string>()
            .GroupBy(m => m).Where(g => g.Count() >= 2).MaxBy(g => g.Count())?.Key;
        if (movement != null) habits.Add(movement);
        Patterns = habits.AsReadOnly();
    }

    private Delivery For(bool? inCompany) => inCompany switch { true => company, false => alone, _ => ordinary };
    internal int? Length(bool? inCompany) => For(inCompany).Words;
    internal ProfileCadence Style(bool? inCompany) => For(inCompany).Style;

    private static Delivery StyleFor(Line[] lines, List<string>? habits = null)
    {
        var style = ProfileCadence.Original;
        // A dash, laughter or a quip inferred from the words never supplies
        // a tag. Use only a repeated, clearly predominant attributed mode.
        var tones = lines.Where(l => l.Tone != AttributedDelivery.Unspecified)
            .GroupBy(l => l.Tone).OrderByDescending(g => g.Count()).ToArray();
        if (tones.Length > 0 && tones[0].Count() >= 2 &&
            (tones.Length == 1 || tones[0].Count() > tones[1].Count()))
        {
            var (tone, summary) = tones[0].Key switch
            {
                AttributedDelivery.Dry => (ProfileCadence.Dry, "Several lines are delivered dryly."),
                AttributedDelivery.Playful => (ProfileCadence.Playful, "Jokes or teases in several exchanges."),
                _ => (ProfileCadence.Ironic, "Several lines are explicitly ironic or sarcastic.")
            };
            habits?.Add(summary);
            if (tones[0].Count() * 4 >= lines.Length) style |= tone;
        }
        if (lines.Length < 3) return new(style, null);
        int Count(ProfileCadence signal) => lines.Count(l => (l.Features & signal) != 0);
        bool Frequent(ProfileCadence signal, string summary, int share = 3)
        {
            int count = Count(signal);
            if (count < 2 || count * share < lines.Length) return false;
            style |= signal;
            habits?.Add(summary);
            return true;
        }

        Frequent(ProfileCadence.Explanatory, "Often gives reasons or explains a conclusion.", 2);
        Frequent(ProfileCadence.Tentative, "Often qualifies an opinion or leaves room for doubt.", 2);
        Frequent(ProfileCadence.Elaborate, "Frequently uses longer words and extended sentences.", 2);
        if (!Frequent(ProfileCadence.FormalVoice, "Uses formal address or courteous requests."))
            Frequent(ProfileCadence.ContractedVoice, "Often uses contractions.");
        if (Frequent(ProfileCadence.LeadIn, "Opens with a conversational lead-in."))
        {
            // Only closed function words can recur in an offline answer.
            // Names and subject matter never become generated vocabulary.
            if (Count(ProfileCadence.ConnectiveOpening) > Count(ProfileCadence.LeadIn) / 2)
                style |= ProfileCadence.ConnectiveOpening;
            if (Count(ProfileCadence.ImmediateOpening) > Count(ProfileCadence.LeadIn) / 2)
                style |= ProfileCadence.ImmediateOpening;
        }
        else
            Frequent(ProfileCadence.Imperative, "Often gives direct instructions.");
        if (!Frequent(ProfileCadence.Pauses, "Breaks a phrase with a dash or a pause.") &&
            !Frequent(ProfileCadence.SeparateBeats, "Speaks in short, separate sentences."))
            Frequent(ProfileCadence.LinkedClauses, "Links clauses with connecting words.", 2);
        Frequent(ProfileCadence.Questioning, "Frequently frames a point as a question.", 2);
        // Refusal style is conditional on actual refusals. An abrupt pause or
        // a question alone can never create a refusal or a power imbalance.
        int plain = Count(ProfileCadence.FirmNo), polite = Count(ProfileCadence.PoliteNo);
        if (plain >= 2 && plain > polite)
        {
            style |= ProfileCadence.FirmNo;
            habits?.Add("Declines directly, with little preamble.");
        }
        if (polite >= 2 && polite > plain)
        {
            style |= ProfileCadence.PoliteNo;
            habits?.Add("Pairs a clear refusal with a courtesy.");
        }
        return new(style, BehaviorBaseline.Median(lines.Select(s => s.Words)));
    }

    private static Line Describe(string line, bool? company, AttributedDelivery tone)
    {
        var text = line.Trim().Trim('“', '”', '«', '»', '"', '「', '」', '『', '』').Trim().Replace('’', '\'');
        var flags = ProfileCadence.Original;
        // Asking whether something was the cause does not itself supply a
        // reason. Keep that distinct from an explanation followed by a question.
        if (ReasonGiven().IsMatch(text)) flags |= ProfileCadence.Explanatory;
        if (Hedge().IsMatch(text)) flags |= ProfileCadence.Tentative;
        var terms = StoryEngine.NormalizeWords(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length >= 9 && terms.Count(t => t.Length >= 7 && t.All(char.IsLetter)) * 3 >= terms.Length)
            flags |= ProfileCadence.Elaborate;
        if (Courtesy().IsMatch(text)) flags |= ProfileCadence.FormalVoice;
        if (Contraction().IsMatch(text)) flags |= ProfileCadence.ContractedVoice;
        if (Preface().IsMatch(text))
        {
            flags |= ProfileCadence.LeadIn;
            if (text.StartsWith("So", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Alors", StringComparison.OrdinalIgnoreCase))
                flags |= ProfileCadence.ConnectiveOpening;
            if (text.StartsWith("Now", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Bon", StringComparison.OrdinalIgnoreCase))
                flags |= ProfileCadence.ImmediateOpening;
        }
        if (Order().IsMatch(text)) flags |= ProfileCadence.Imperative;
        if (Refusal().IsMatch(text))
            flags |= Softener().IsMatch(text) ? ProfileCadence.PoliteNo : ProfileCadence.FirmNo;
        if (text.IndexOfAny(['?', '؟', '？']) >= 0) flags |= ProfileCadence.Questioning;
        if (text.IndexOfAny(['—', '…']) >= 0 || text.Contains("...", StringComparison.Ordinal)) flags |= ProfileCadence.Pauses;
        else if (Break().IsMatch(text)) flags |= ProfileCadence.SeparateBeats;
        else if (Connector().IsMatch(text)) flags |= ProfileCadence.LinkedClauses;
        return new(flags, company, ChoiceWindow.WordCount(text), tone);
    }

    // This cue can emphasize an already approved gesture. It supplies no
    // motion, speech or interpretation of its own.
    internal bool RecognizesGesture(string? actor, string outcome)
    {
        if (movement == null || string.IsNullOrWhiteSpace(actor) || !outcome.StartsWith(actor + " ", StringComparison.Ordinal))
            return false;
        var action = outcome[(actor.Length + 1)..];
        var stop = action.IndexOfAny(['.', '!', '?', '\n', ',']);
        if (stop >= 0) action = action[..stop];
        return GestureVerb().IsMatch(action) && Motion(action) == movement;
    }

    private static string? Motion(string line)
    {
        var words = " " + StoryEngine.NormalizeWords(line) + " ";
        if (words.Contains(" nodded ") || words.Contains(" nods ")) return "Often nods.";
        if (words.Contains(" smiled ") || words.Contains(" smiles ")) return "Often smiles.";
        if (words.Contains(" frowned ") || words.Contains(" frowns ")) return "Often frowns.";
        if (words.Contains(" looked away ") || words.Contains(" looked down ")) return "Often lowers or turns away their gaze.";
        if (words.Contains(" shook ") && words.Contains(" head ")) return "Often shakes their head.";
        if (words.Contains(" folded ") && words.Contains(" arms ")) return "Often folds their arms.";
        if (words.Contains(" paused ") || words.Contains(" hesitated ")) return "Frequently pauses before continuing.";
        return null;
    }

    [GeneratedRegex(@"\b(?:because|therefore|in other words|the reason is|which means|which is why|that(?:'s| is) why|for that reason|as a result|consequently|parce que|c'est pourquoi|voilà pourquoi|autrement dit|ce qui signifie|porque|es decir|por eso|deshalb|weil)\b[^?？.!]*(?:[.!]|$)", Options)]
    private static partial Regex ReasonGiven();
    [GeneratedRegex(@"\b(?:perhaps|possibly|i suppose|i suspect|as far as i know|it seems|i could be wrong|peut-être|il me semble|je suppose|quizás|quizá|vielleicht)\b", Options)]
    private static partial Regex Hedge();

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking;

    [GeneratedRegex(@"^(?:please\b|would you (?:kindly|mind)\b|may i\b|if i may\b|je vous (?:prie|en prie)\b|veuillez\b|pourriez-vous\b)|(?:^|, )(?:sir|madam|monsieur|madame|mademoiselle|ma'am)\b|\bs'il vous plaît\b", Options)]
    private static partial Regex Courtesy();
    [GeneratedRegex(@"\b(?:i'm|[a-z]+'(?:ll|re|ve)|[a-z]+n't|that's|it's|what's|let's)\b", Options)]
    private static partial Regex Contraction();
    [GeneratedRegex(@"^(?:well|so|now|look|you see|you know|alors|eh bien|bon|écoutez)[,…—]", Options)]
    private static partial Regex Preface();
    [GeneratedRegex(@"^(?:(?:tell|show|give|bring|hand|pass|read) me|(?:donnez|dites|montrez|passez|apportez|lisez)-moi)\b(?:, |[^?？]*$)|^(?:you (?:must (?:leave|wait|tell|bring|stay|stop|listen)|will (?:obey|do as))|i (?:order|forbid) you|sit down|come here|leave now|do as i say|venez ici|asseyez-vous|vous devez (?:rester|partir|obéir))\b[^?？]*$", Options)]
    private static partial Regex Order();
    [GeneratedRegex(@"^(?:(?:sorry|désolée?),? )?(?:(?:no|non)[.,!…—]\s*(?:thank you|thanks|merci|leave it|i won't|stop|that's enough|ça suffit|restons-en là|please stop)\b|absolutely not\b|i refuse\b|je refuse\b|i won't[.!]?$)", Options)]
    private static partial Regex Refusal();
    [GeneratedRegex(@"\b(?:thank you|thanks|merci|sorry|désolé[e]?|please|s'il vous plaît)\b", Options)]
    private static partial Regex Softener();
    [GeneratedRegex(@"[.!?。！？]\s+\p{L}", Options)]
    private static partial Regex Break();
    [GeneratedRegex(@"\b(?:although|because|unless|however|while|quand|puisque|lorsque|car)\b|, (?:and|but|so|et|mais|donc)\b", Options)]
    private static partial Regex Connector();
    [GeneratedRegex(@"^(?:nodded|nods|smiled|smiles|frowned|frowns|looked away|looked down|folded (?:his|her|their) arms|shook (?:his|her|their) head|paused|hesitated)\b", Options)]
    private static partial Regex GestureVerb();
}
