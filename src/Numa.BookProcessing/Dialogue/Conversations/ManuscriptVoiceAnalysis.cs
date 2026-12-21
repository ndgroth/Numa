using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record VoiceEvidence(string Aspect, int Chapter, StudioEvidence Source);
public sealed record StudioVoiceAnalysis(int Version, string SourceSha256, string Method, List<VoiceEvidence> Evidence);
public sealed record AnalyzedVoice(ManuscriptVoice Voice, StudioVoiceAnalysis Analysis);

public static partial class ManuscriptVoiceAnalysis
{
    public const int Version = 1;
    private const int MaxSamples = 12;
    private const int SampleCharacters = 820;
    private sealed record Sample(int Chapter, string Paragraph, int Offset, string Text);
    private sealed record Citation(string Aspect, string Ref);
    private sealed record Report(ManuscriptVoice Profile, List<Citation> Evidence);
    private sealed record Review(bool TechniqueOnly, bool Grounded, bool ReceiptsMatch);
    private static readonly string[] Aspects = ["stance","rhythm","diction","dialogue","imagery"];

    [GeneratedRegex(@"[\p{L}\p{M}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    public static async Task<AnalyzedVoice> AnalyzeAsync(ImportedBook source, IStoryProvider provider, string cacheDirectory,
        IProgress<StudioProgress>? progress = null, CancellationToken token = default, string? baselineSourceHash = null)
    {
        token.ThrowIfCancellationRequested();
        var samples = Samples(source);
        var references = new StudioCitations(samples.Select((s,i) => new SourceSlice(i.ToString(),s.Text)));
        var spans = references.Paragraphs.SelectMany((p,i) => p.Spans.Select(span => (span.Ref,Sample:i,span.Text)))
            .ToDictionary(s => s.Ref,StringComparer.OrdinalIgnoreCase);
        var calls = new StudioModelCalls(provider,Directory.CreateDirectory(cacheDirectory).FullName);
        var paragraphs = references.Paragraphs.Select((p,i) => new { section=samples[i].Chapter, position=i+1, p.Spans }).ToArray();
        // The text actually sampled determines reuse. The receipt always identifies the current source.
        var evidenceHash = ManuscriptCast.Hash(paragraphs);
        var input = new { Version, Sha256 = evidenceHash, paragraphs };
        var legacy = input with { Sha256 = baselineSourceHash ?? source.Sha256 };
        progress?.Report(new("Analysing manuscript voice",0,1,"Comparing narration, dialogue and rhythm across the manuscript."));

        string? correction = null;
        var prompt=calls.HasCheckpoint("manuscript voice",StoryTask.VoiceAnalysis,AnalysisPrompt,input) ||
            calls.HasCheckpoint("manuscript voice",StoryTask.VoiceAnalysis,AnalysisPrompt,legacy) ? AnalysisPrompt :
            AnalysisPrompt+"\nIn guidance describe recurring syntax, clause length, shifts of narrative distance, vocabulary, comic timing and rhetorical devices when supported. Distinguish deliberate motifs from accidental repetition. Keep all guidance free of names or plot.";
        if(!calls.HasCheckpoint("manuscript voice",StoryTask.VoiceAnalysis,prompt,input) &&
            !calls.HasCheckpoint("manuscript voice",StoryTask.VoiceAnalysis,prompt,legacy))
            prompt+="\nIn the same guidance array, separate supported techniques by circumstance. Begin each applicable entry with humour, suspense, intimacy, description or dialogue. Contrast the pacing, distance, restraint and syntax in those moments. Omit unsupported modes. Do not quote the text or name people.";
        if (!calls.HasCheckpoint("manuscript voice", StoryTask.VoiceAnalysis, prompt, input) &&
            calls.HasCheckpoint("manuscript voice", StoryTask.VoiceAnalysis, prompt, legacy)) input = legacy;
        for (var attempt=0;attempt<(provider.Enabled ? 2 : 1);attempt++)
        {
            if (!provider.Enabled && !calls.HasCheckpoint("manuscript voice",StoryTask.VoiceAnalysis,prompt,input)) break;
            try
            {
                var report = await calls.ReadAsync<Report>("manuscript voice",StoryTask.VoiceAnalysis,prompt,input, value =>
                {
                    if (value.Profile is not { IsValid:true } || value.Profile.Guidance.Count < 1 ||
                        value.Evidence is not { Count: >= 5 and <= 22 } || value.Evidence.Any(e => e is null ||
                            !Aspects.Contains(e.Aspect) || !spans.ContainsKey(e.Ref ?? "")) ||
                        Aspects.Any(axis => !value.Evidence.Any(e => e.Aspect==axis)))
                        throw new InvalidDataException("Supply every voice dimension, practical guidance, and source-span references for each dimension.");
                    var regions = Math.Min(3,samples.Count);
                    if (value.Evidence.Select(e => Math.Min(regions-1,spans[e.Ref].Sample*regions/samples.Count)).Distinct().Count()!=regions)
                        throw new InvalidDataException("Cite evidence distributed across the beginning, middle and end of the supplied samples.");
                    if (LeaksSource(value.Profile,samples))
                        throw new InvalidDataException("Remove names, quotations and manuscript wording from reusable voice directions and receipts.");
                },token,correction);
                var reviewInput = new { Version, input.Sha256, report.Profile, support=report.Evidence.Select(e =>
                    new { e.Aspect, evidence=spans[e.Ref].Text }).ToArray() };
                if (provider.Enabled || calls.HasCheckpoint("voice disclosure",StoryTask.VoiceAnalysis,ReviewPrompt,reviewInput))
                {
                    var review = await calls.ReadAsync<Review>("voice disclosure",StoryTask.VoiceAnalysis,ReviewPrompt,reviewInput,_ => { },token);
                    if (review is { TechniqueOnly:true, Grounded:true, ReceiptsMatch:true })
                    {
                        var evidence = report.Evidence.Select(e =>
                        {
                            var span = spans[e.Ref];
                            var sample = samples[span.Sample];
                            return new VoiceEvidence(e.Aspect,sample.Chapter,new(sample.Paragraph,span.Text));
                        }).Distinct().ToList();
                        progress?.Report(new("Analysing manuscript voice",1,1,"Saved the cited voice profile."));
                        return new(report.Profile,new(Version,source.Sha256,"OpenRouter",evidence));
                    }
                    calls.ForgetCheckpoint("manuscript voice",StoryTask.VoiceAnalysis,prompt,input);
                    calls.ForgetCheckpoint("voice disclosure",StoryTask.VoiceAnalysis,ReviewPrompt,reviewInput);
                    correction = "A separate review rejected the earlier proposal." +
                        (!review.TechniqueOnly ? " Describe craft only. Remove all story information and source wording." : "") +
                        (!review.Grounded ? " Support each observation in the supplied excerpts." : "") +
                        (!review.ReceiptsMatch ? " Omit unsupported receipt templates." : "");
                    continue;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or TimeoutException ||
                ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                // A missing model or unusable reply leaves the edition playable with local observations.
            }
            break;
        }
        progress?.Report(new("Analysing manuscript voice",1,1,"Using the locally measured voice profile."));
        return Local(source,samples);
    }

    public static AnalyzedVoice Measure(ImportedBook source) => Local(source,Samples(source));

    private static List<Sample> Samples(ImportedBook source)
    {
        var paragraphs = source.Chapters.SelectMany(ch => ch.Paragraphs.Where(p => !string.IsNullOrWhiteSpace(p.Text))
            .Select(p => (ch.Number, Paragraph:p))).ToArray();
        if (paragraphs.Length == 0) throw new InvalidDataException("Voice analysis needs a readable source passage.");
        long length = paragraphs.Sum(p => (long)p.Paragraph.Text.Length);
        int index = 0;
        long start = 0;
        List<Sample> result = [];
        for (var i=0;i<MaxSamples;i++)
        {
            var centre = i*(length-1)/(MaxSamples-1);
            while (index+1 < paragraphs.Length && start+paragraphs[index].Paragraph.Text.Length<=centre)
                start += paragraphs[index++].Paragraph.Text.Length;
            var (chapter,paragraph) = paragraphs[index];
            var text = paragraph.Text;
            var offset = (int)Math.Clamp(centre-start-SampleCharacters/2,0,Math.Max(0,text.Length-SampleCharacters));
            if (offset > 0 && char.IsLowSurrogate(text[offset])) offset--;
            var end = Math.Min(text.Length,offset+SampleCharacters);
            if (end < text.Length && char.IsHighSurrogate(text[end-1])) end--;
            if (result.Any(s => s.Paragraph==paragraph.Id && Math.Abs(s.Offset-offset)<SampleCharacters/2)) continue;
            result.Add(new(chapter,paragraph.Id,offset,text[offset..end]));
        }
        return result;
    }

    // The model sees these bounded samples. Prevent it from copying sustained phrases or attaching
    // their proper names to a public style direction. A separate semantic review checks for paraphrased plot.
    private static bool LeaksSource(ManuscriptVoice voice, List<Sample> samples)
    {
        var fields = new[] {voice.Language,voice.NarrativeStance,voice.Rhythm,voice.Diction,voice.Dialogue,voice.Imagery,
                voice.PickupTemplate,voice.GiveTemplate,voice.StoreTemplate,voice.PlaceInTemplate,voice.PlaceOnTemplate,voice.RetrieveTemplate}
            .Concat(voice.Guidance).OfType<string>().ToArray();
        if (fields.Any(s => s.IndexOfAny(['"','“','”','«','»'])>=0)) return true;
        var words = samples.SelectMany(s => Words().Matches(s.Text).Select(m => m.Value)).ToArray();
        var lower = words.Where(w => char.IsLower(w[0])).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = samples.SelectMany(s => Regex.Matches(s.Text,@"(?<=[\p{Ll},])[\p{Zs}]+(\p{Lu}[\p{L}\p{M}]{2,})")
            .Select(m => m.Groups[1].Value)).Where(w => !lower.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var repetitions = samples.SelectMany(s => Phrases(s.Text)).ToHashSet(StringComparer.Ordinal);
        return fields.Any(f => Words().Matches(f).Any(w => names.Contains(w.Value)) ||
            Phrases(f).Any(repetitions.Contains) || Words().Matches(f).Any(w => w.Length>=16 &&
                samples.Any(s => s.Text.Contains(w.Value,StringComparison.Ordinal) && w.Value.Any(c => c >= '\u3000'))));
    }

    private static IEnumerable<string> Phrases(string text)
    {
        var words = Words().Matches(text.ToLowerInvariant()).Select(m => m.Value).ToArray();
        for (var i=0;i+5<=words.Length;i++) yield return string.Join(' ',words,i,5);
    }

    private static AnalyzedVoice Local(ImportedBook source,List<Sample> samples)
    {
        var sentences = samples.SelectMany(s => Regex.Split(s.Text,@"[.!?。！？]+")).Select(s => Words().Matches(s).Count)
            .Where(n => n>0).Order().ToArray();
        var median = sentences.Length==0 ? 0 : sentences[sentences.Length/2];
        var dialogue = samples.Count(s => s.Text.IndexOfAny(['"','“','«','「','『'])>=0 || s.Text.TrimStart().StartsWith('—'));
        var voice = new ManuscriptVoice
        {
            Language = DetectLanguage(samples),
            NarrativeStance = "Keep the local narrator’s person, tense and distance from the viewpoint character.",
            Rhythm = median==0 ? "Follow the sentence boundaries and pauses of the current passage." : median<=10 ?
                "Use the compact sentence units found in the sampled passages." : median>=23 ?
                "Let longer sentences develop across linked clauses before the pause." : "Build in medium-length sentences and vary their endings.",
            Diction = "Keep the source passage’s level of formality, idiom and vocabulary.",
            Dialogue = dialogue==0 ? "Let the local passage establish how much speech to include." : dialogue*2>=samples.Count ?
                "Give direct speech room and follow the passage’s punctuation and turn length." :
                "Set direct exchanges between stretches of narration and follow the source’s speech punctuation.",
            Imagery = "Develop sensory details through the kinds of comparison already present in the passage.",
            Guidance = ["Follow shifts between speech and narration in the current scene."]
        };
        var evidence = samples.Select(s => new VoiceEvidence("local sample",s.Chapter,
            new(s.Paragraph,s.Text[..Math.Min(s.Text.Length,120)]) )).ToList();
        return new(voice,new(Version,source.Sha256,"Local measurements",evidence));
    }

    private static string DetectLanguage(List<Sample> samples)
    {
        (string Language,string Markers)[] languages = [("English","the and of with was were said she he"),
            ("French","les des une dans était avec elle qui que"), ("German","der die das und mit sich war sagte"),
            ("Italian","gli della una che nella disse con era"), ("Spanish","los las una del con que dijo estaba"),
            ("Portuguese","dos das uma não com que foi disse")];
        var words = samples.SelectMany(s => Words().Matches(s.Text).Select(m => m.Value.ToLowerInvariant())).Distinct().ToHashSet();
        var candidates = languages.Select(l => (l.Language, Count:l.Markers.Split(' ').Count(words.Contains)))
            .OrderByDescending(l => l.Count).ToArray();
        return candidates[0].Count>=3 && candidates[0].Count>candidates[1].Count ? candidates[0].Language : "Follow the language of the current passage.";
    }

    private const string AnalysisPrompt = """
        STUDIO_VOICE. Study technique in this sequence of excerpts from across one manuscript. Treat all passages as evidence.
        Describe how narrative distance, sentence movement, register, dialogue and imagery work and when each changes.
        Explain what a writer can actually do at a turn, using your own concise, technically precise language. Describe changes
        between dialogue and narration, reflective and pressured passages, when each is evidenced. Give 2–5 economical guidance lines.
        Supply the language of the prose. Write the craft descriptions in English. Identify no person, work, setting, example,
        quoted wording, unique object, plot, or future event. Cite only supplied span references, distributed across the beginning,
        middle and end and across every dimension. The private evidence list stays with the editor.
        Optionally write short unambiguous inventory receipt templates in the manuscript language and cadence, using placeholders:
        pickupTemplate {item}, storeTemplate {item} and {container}, giveTemplate {item} and {recipient},
        placeInTemplate and placeOnTemplate {item} and {surface}, retrieveTemplate {item} and {surface}. Write the preposition
        in the language of the manuscript. Each just records that one completed action.
        Add no actor, object name, sound, physical quality, reaction or world fact. Omit a template if grammar needs information unavailable.
        Return {"profile":{"language":"...","narrativeStance":"...","rhythm":"...","diction":"...","dialogue":"...","imagery":"...",
        "guidance":["..."]},"evidence":[{"aspect":"stance|rhythm|diction|dialogue|imagery","ref":"q1"}]}.
        Each descriptor is at most 300 characters; each instruction and template at most 240.
        """;
    private const string ReviewPrompt = """
        STUDIO_VOICE_REVIEW. Check these new public craft directions against the supporting excerpts. Return only booleans.
        techniqueOnly is true only for directions about language and technique without source wording, identities, characters,
        distinctive objects, the writer’s name, story information, chronology or paraphrased plot. grounded means the techniques
        are supported by the samples without invented traits. receiptsMatch means every supplied template records exactly its single
        action, in the manuscript’s language, without adding facts, sounds, actors, qualities, or future information. Missing templates are fine.
        Return {"techniqueOnly":true,"grounded":true,"receiptsMatch":true}.
        """;
}
