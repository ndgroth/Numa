using System.Security.Cryptography;
using System.Text.Json;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Chapter and paragraph numbers are deliberately absent from the reusable record.
// Identical text can move to another page between PDF exports.
public sealed record CastSighting(string Name, int Paragraph, string Quote, string Role, string Description);
public sealed record CastWindow(string Digest, List<CastSighting> People);
public sealed record CastReview(int Version, List<CastWindow> Windows, int Reused, int LocalOnly,
    List<string> Added, List<string> Changed, List<string> Retained, List<string> Missing);
public sealed record CastSeed(List<CastProfile> Cast, CastReview? Review)
{
    public static CastSeed From(StudioDraft draft) => new(draft.Cast.Where(p => p.Id != FullBookCompiler.BaselineId).ToList(), draft.CastReview);

    public static CastSeed From(PublishedBook edition) => new(edition.Book.Characters
        .Where(c => c.Id != FullBookCompiler.BaselineId).Select(c =>
        {
            var intro = edition.Introduction(c);
            return new CastProfile(c.Id, c.Name, [..c.Aliases], intro.Description, "", "", [])
                { PickerRole = intro.Role, IntroductionReviewed = edition.Metadata.CharacterProfiles?.ContainsKey(c.Id) == true };
        }).ToList(), null);
}

public sealed class ManuscriptCast
{
    private const int Version = 2;
    private const string Prompt = """
        NUMA_CAST_PASS. Read this passage in its original language as a literary editor.
        Identify characters who speak, act, perceive or are directly engaged in this encounter, including a character who appears only once.
        A participant addressed or given something can act on that exchange even if the source leaves their response open.
        Exclude names merely mentioned, imagined events, comparisons and guesses about an unidentified actor.
        Use one row per person. Copy the precise, unambiguous name or distinctive form of address used here.
        Known names are hints only. Do not equate people on the basis of a surname, job or resemblance.
        Quote a short continuous passage containing the name and what the character does, perceives, or directly receives in ONE numbered paragraph.
        Supply a concise role for a character picker and a two-sentence public introduction grounded in this passage.
        Write for someone meeting the person for the first time. No later events, identity reveals, hidden motives,
        spoilers, editorial commentary, instructions or invented biography. Use the language of the manuscript.
        Return {"people":[{"name":"exact name","paragraph":1,"quote":"exact wording","role":"short role",
        "description":"public introduction"}]}. Use at most 24 people. Limits in characters are 120 for name,
        240 for quote, 110 for role and 600 for description. Return an empty array if nobody qualifies.
        """;
    private sealed record Reply(List<CastSighting> People);
    internal sealed record Anchor(int Chapter, StudioEvidence Evidence, CastSighting Person, string Digest);
    internal List<Anchor> Anchors { get; } = [];
    internal LiteraryReading? Literary { get; private set; }
    private readonly Dictionary<string, CastProfile> prior;
    private readonly Dictionary<string, CastProfile> names;
    private readonly List<CastWindow> windows = [];
    private int reused, localOnly;

    private ManuscriptCast(CastSeed? seed)
    {
        prior = (seed?.Cast ?? []).Where(p => p.Id != FullBookCompiler.BaselineId).ToDictionary(p => p.Id);
        names = UniqueNames(prior.Values);
    }

    internal static Dictionary<string, CastProfile> UniqueNames(IEnumerable<CastProfile> people) =>
        people.SelectMany(p => p.Aliases.Append(p.Name).Select(a => (Key:StudioSource.Key(a), Person:p)))
            .GroupBy(pair => pair.Key).Where(g => g.Key.Length > 0 && g.DistinctBy(x => x.Person.Id).Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Person);

    internal string? PriorId(string name) => names.GetValueOrDefault(StudioSource.Key(name))?.Id;
    internal static string Hash(object data) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));

    public static async Task<ManuscriptCast> ReadAsync(ImportedBook source, CastSeed? seed, IStoryProvider provider,
        string cache, IProgress<StudioProgress>? progress = null, CancellationToken token = default, bool readLiterature = false)
    {
        var result = new ManuscriptCast(seed);
        var previous = seed?.Review is { Version: Version } review
            ? review.Windows.DistinctBy(w => w.Digest).ToDictionary(w => w.Digest) : [];
        var calls = new StudioModelCalls(readLiterature ? LiteraryAnalysis.Extractor(provider) : provider,
            Directory.CreateDirectory(cache).FullName);
        var passages = StudioSource.Windows(source).ToArray();
        var observations = new List<LiteraryObservation>();
        int rejected = 0, empty = 0;
        long characters = 0;
        // A short form is a useful candidate only when this version also supplies the
        // full name. Common first names and unverified surnames cannot establish identity.
        if (result.prior.Count > 0)
        {
            var candidates = result.prior.Values.GroupBy(p => StudioSource.Key(p.Name).Split(' ')[0])
                .Where(group => group.Key.Length >= 3 && group.Count() == 1 && !result.names.ContainsKey(group.Key))
                .Select(group => (group.Key, Person:group.Single())).ToArray();
            foreach (var passage in passages)
            {
                token.ThrowIfCancellationRequested();
                var text = " " + StudioSource.Key(string.Join(' ',passage.Paragraphs.Select(p => p.Text))) + " ";
                foreach (var (shortName,person) in candidates)
                    if (!result.names.ContainsKey(shortName) && char.IsUpper(person.Name[0]) &&
                        text.Contains(" " + StudioSource.Key(person.Name) + " ", StringComparison.Ordinal))
                        result.names.Add(shortName,person);
            }
        }
        for (int i = 0; i < passages.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var passage = passages[i];
            var paragraphs = passage.Paragraphs.Select((p, index) => new { number = index + 1, p.Text }).ToArray();
            var digest = Hash(new { Version, paragraphs });
            progress?.Report(new(readLiterature ? "Reading the manuscript and cast" : "Analysing the cast", i, passages.Length,
                $"Section {passage.Chapter} · {result.reused} unchanged passages reused."));
            List<CastSighting> people;
            if (readLiterature)
            {
                // One model read for both purposes. Only source-relative ordinals go into
                // the checkpoint so a moved or renumbered chapter can be rebound locally.
                const string stage = "literary reading";
                const string instruction = Prompt + "\n" + LiteraryAnalysis.Instructions;
                var input = new { paragraphs };
                var reused = calls.HasCheckpoint(stage, StoryTask.Reasoning, instruction, input);
                IReadOnlyList<LiteraryObservation> bound = [];
                LiteraryAnalysis.WindowReport? rejectedWindow = null;
                int invalidWindows = 0;
                void Validate(LiteraryAnalysis.WindowReport value)
                {
                    rejectedWindow = null;
                    if (value.People is not { Count: <= 24 })
                        throw new InvalidDataException("List up to 24 participants in this passage.");
                    try { bound = LiteraryAnalysis.Bind(passage,value.Observations,value.People); }
                    catch (InvalidDataException) when (value.Observations is { Count: > 0 and <= LiteraryAnalysis.WindowLimit * 2 })
                    {
                        rejectedWindow = value;
                        invalidWindows++;
                        throw;
                    }
                }

                // Rebind existing work without guessing an observer. New or
                // damaged windows always use the current reading instructions.
                LiteraryAnalysis.WindowReport? reply = null;
                foreach (var earlier in new[] { LiteraryAnalysis.ObserverInstructions,LiteraryAnalysis.PreviousInstructions })
                {
                    if (reused) break;
                    if (await calls.ReadCheckpointAsync<LiteraryAnalysis.WindowReport>(
                        stage,StoryTask.Reasoning,Prompt + "\n" + earlier,input,token) is not { } old) continue;
                    try
                    {
                        Validate(old);
                        reply = old;
                        reused = true;
                    }
                    catch (InvalidDataException)
                    {
                        // The earlier citation no longer validates against this passage.
                    }
                }
                rejectedWindow = null;
                invalidWindows = 0;
                try
                {
                    reply ??= await calls.ReadAsync<LiteraryAnalysis.WindowReport>(stage, StoryTask.Reasoning,
                        instruction,input,Validate,token,structured:true);
                }
                catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex) && rejectedWindow != null)
                {
                    reply = await IndexedReading.RecoverAsync(passage,rejectedWindow,invalidWindows >= 2,calls,token);
                    if (reply == null) throw;
                    Validate(reply);
                    await calls.SaveCheckpointAsync(stage,StoryTask.Reasoning,instruction,input,reply,token);
                }
                rejected += reply.Observations.Count - bound.Count;
                if (bound.Count == 0) empty++;
                observations.AddRange(bound);
                characters += passage.Paragraphs.Sum(p => (long)p.Text.Length);
                if (reused) result.reused++;
                people = reply.People.Where(p => p != null)
                    .Select(p => p with { Paragraph=LiteraryAnalysis.Locate(passage,p.Paragraph,p.Quote,out var exact)+1, Quote=exact })
                    .Where(p => Valid([p],passage)).DistinctBy(p => StudioSource.Key(p.Name)).ToList();
                if (people.Count != reply.People.Count) result.localOnly++;
            }
            else if (previous.TryGetValue(digest, out var saved) && Valid(saved.People, passage))
            {
                people = saved.People;
                result.reused++;
            }
            else
            {
                var text = " " + StudioSource.Key(string.Join(' ', paragraphs.Select(p => p.Text))) + " ";
                var known = result.names.Where(pair => text.Contains(" " + pair.Key + " ", StringComparison.Ordinal))
                    .Select(pair => pair.Value.Name).Distinct().Take(40).ToArray();
                try
                {
                    var reply = await calls.ReadAsync<Reply>("cast observations", StoryTask.Reasoning, Prompt,
                        new { known, paragraphs }, value =>
                        {
                            if (!Valid(value.People, passage))
                                throw new InvalidDataException("Cite the exact name and their participation in one numbered paragraph. Check field lengths and duplicate names.");
                        }, token);
                    people = reply.People;
                }
                catch (InvalidDataException)
                {
                    // Local attribution remains available. Do not checkpoint a failure as an empty cast.
                    result.localOnly++;
                    continue;
                }
            }
            // A possession can be excellent evidence about an object. A bare
            // possessive phrase gives its owner no viewpoint in this scene.
            var participating=people.Where(p=>!PossessionOnly(p)).ToList();
            if (participating.Count!=people.Count) result.localOnly++;
            people=participating;
            result.windows.Add(new(digest, people));
            foreach (var person in people.OrderBy(p => p.Paragraph))
                result.Anchors.Add(new(passage.Chapter, new(passage.Paragraphs[person.Paragraph-1].Id, person.Quote), person, digest));
        }
        if (readLiterature)
            result.Literary = new(LiteraryAnalysis.Version, source.Sha256, passages.Length, passages.Length,
                characters, observations.DistinctBy(o => (o.Evidence, o.Kind, o.Observer, o.Summary)).ToArray())
                { RejectedObservations=rejected, EmptyWindows=empty };
        progress?.Report(new("Cast passages checked", passages.Length, passages.Length,
            $"{result.Anchors.Count} attributed observations · {result.localOnly} passages using local attribution."));
        return result;
    }

    internal static bool PossessionOnly(CastSighting sighting)
    {
        var quote=sighting.Quote.Trim().TrimEnd('.','!','?');
        var name=sighting.Name.Trim();
        int at=quote.IndexOf(name,StringComparison.OrdinalIgnoreCase);
        if (at<0 || quote[..at].Trim().ToLowerInvariant() is not ("" or "my" or "his" or "her" or "their" or
            "our" or "your" or "the" or "a" or "an")) return false;
        var suffix=quote.AsSpan(at+name.Length);
        if (!suffix.StartsWith("'s ",StringComparison.Ordinal) && !suffix.StartsWith("’s ",StringComparison.Ordinal)) return false;
        var words=suffix[3..].ToString().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return words.Length is 1 or 2 && words.All(w=>w.Any(char.IsLetter) && w.All(c=>char.IsLetter(c) || c=='-'));
    }

    private static bool Valid(List<CastSighting> people, ReadingWindow window) =>
        people is { Count: <= 24 } && people.All(p => p != null && StudioSource.Short(p.Name,120) &&
            StudioSource.Key(p.Name).Length > 0 && StudioSource.Short(p.Quote,240) && StudioSource.Short(p.Role,110) &&
            StudioSource.Short(p.Description,600) && p.Paragraph >= 1 && p.Paragraph <= window.Paragraphs.Count &&
            window.Paragraphs[p.Paragraph-1].Text.Contains(p.Quote, StringComparison.Ordinal) &&
            (" " + StudioSource.Key(p.Quote) + " ").Contains(" " + StudioSource.Key(p.Name) + " ", StringComparison.Ordinal)) &&
        people.DistinctBy(p => StudioSource.Key(p.Name)).Count() == people.Count;

    public StudioDraft Reconcile(StudioDraft draft, ImportedBook source)
    {
        var active = draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).ToArray();
        var current = UniqueNames(active);
        var old = new Dictionary<string,CastProfile>(prior);
        var added = new List<string>();
        var changed = new List<string>();
        var retained = new List<string>();
        var evidence = Anchors.ToLookup(a => current.GetValueOrDefault(StudioSource.Key(a.Person.Name))?.Id);
        var scenes = draft.Scenes.ToLookup(s => s.Viewpoint);
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToDictionary(p => p.Id, p => p.Text);
        bool Cited(StudioEvidence e) => paragraphs.TryGetValue(e.ParagraphId, out var text) &&
            text.Contains(e.Quote, StringComparison.Ordinal);
        CastProfile Update(CastProfile person)
        {
            if (person.Id == FullBookCompiler.BaselineId) return person;
            var priorPerson = prior.GetValueOrDefault(person.Id) ?? names.GetValueOrDefault(StudioSource.Key(person.Name));
            if (priorPerson != null && !old.Remove(priorPerson.Id)) priorPerson = null;
            var matches = evidence[person.Id].ToArray();
            var first = matches.FirstOrDefault();
            var route = scenes[person.Id].OrderBy(s => s.Order).ToArray();
            var key = Hash(new { Version, person.Name, person.Aliases, draft.Setting.Period,
                evidence = matches.Select(m => new { m.Chapter, m.Digest, m.Evidence }),
                scene = route.Select(s => new { s.Chapter, s.Evidence, context = s.Evidence.Select(e => paragraphs.GetValueOrDefault(e.ParagraphId)) }) });
            if (priorPerson != null && priorPerson.AnalysisKey == key &&
                priorPerson.Phases.All(p => Cited(p.Evidence)) && priorPerson.Evidence.All(Cited) &&
                priorPerson.CharacterDetails.All(d => Cited(d.Evidence)) && priorPerson.Communication.All(c => Cited(c.Evidence)) &&
                (priorPerson.ReadingVoice == null || Cited(priorPerson.ReadingVoice.Evidence)))
            {
                retained.Add(person.Name);
                return priorPerson with { Id = person.Id, Aliases = person.Aliases };
            }
            (priorPerson == null ? added : changed).Add(person.Name);
            var locked = priorPerson?.IntroductionReviewed == true ? priorPerson : person.IntroductionReviewed ? person : null;
            var opening = route.FirstOrDefault();
            if (opening != null && first != null && first.Chapter > opening.Chapter) first = null;
            var proposal = first != null && locked != null && (locked.PickerRole != first.Person.Role ||
                locked.PublicDescription != first.Person.Description)
                ? new CharacterIntro(first.Person.Role,first.Person.Description) : null;
            return person with
            {
                SuggestedIntroduction = proposal,
                PickerRole = locked?.PickerRole ?? first?.Person.Role ?? person.PickerRole,
                PublicDescription = locked?.PublicDescription ?? first?.Person.Description ?? person.PublicDescription,
                IntroductionReviewed = locked != null || person.IntroductionReviewed,
                CastObservations = matches.Select(m => m.Evidence).Distinct().ToList(),
                AnalysisKey = key
            };
        }
        var cast = draft.Cast.Select(Update).ToList();
        return draft with { Cast = cast, CastReview = new(Version, windows, reused, localOnly,
            added, changed, retained, old.Values.Select(c => c.Name).ToList()) };
    }
}
