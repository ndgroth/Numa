using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

/// <summary>Compiles a full reading immediately from the imported source. A reference adaptation can
/// contribute character aliases and reviewed scenes when their quotations can be relocated in this source.</summary>
public static partial class FullBookCompiler
{
    public const string BaselineId = "source-narrator";
    internal const string UnspecifiedLocation = "The narrator’s account";
    private const string Speech = SpeechAttribution.SpeechVerb;
    private const string AgencyAct = CapabilityPreparation.SensoryAct + "|" + CapabilityPreparation.Opportunity;
    private const string DecisionAct = SourcePhrases.Handling + "|" + SourceHandling.Verbs +
        @"|wrote|handed|gave|heard|decided|chose|accepted|declined|refused|sent|received|recognized|recognised|showed|montra|interrogea|questionna";
    // Reported contact can establish the speaker's own scene without
    // attributing a quotation or supplying the words of the exchange.
    private const string AddressAct = "addressed|spoke to";
    private const string Act = Speech + "|" + CastEvidence.ResponseVerb + "|" + AgencyAct + "|" + DecisionAct + "|" + AddressAct +
        @"|walked|smiled|turned|stood|sat|entered|approached|rose|went|looked|held|listened|leaned|felt|thought|remembered|laughed|nodded|stepped|watched|drew|ran|met|came|followed|returned|frowned|started|passed|burst|arrived|picked|waited|considered|wanted|remained|began";
    // Markdown cells are separated by pipes in source and middle dots after import.
    // A status in one of these cells does not establish a speaking or acting character.
    private static readonly Regex SpeechOrAction = new(@"(?<![|·][ \t]{0,8})\b(?<name>(?:(?:Prince|Princess|Countess|Count|Sir|Lady|Dr\.|Doctor|General|Mrs\.|Mr\.|Miss)\s+)?\p{Lu}[\p{L}’'\-]+(?:\s+\p{Lu}[\p{L}’'\-]+)?)" +
        CapabilityPreparation.Apposition + @"\s+(?<verb>" + Act + @")\b(?![ \t]*[|·])", RegexOptions.CultureInvariant);
    private static readonly Regex SentenceBreak = new(@"(?<!\bDr\.)(?<!\bMr\.)(?<!\bMrs\.)(?<!\bMs\.)(?<!\bSt\.)(?<!\bM\.)(?<!\bMme\.)(?<=[.!?…])\s+(?=[“""‘\p{Lu}])", RegexOptions.CultureInvariant);
    // Exclusions specific to a manuscript belong in the cast register's IgnoredNames.
    private static readonly HashSet<string> NotNames = new((
        "A An The I He She It We They You There Je Tu Il Elle On Nous Vous Ils Elles That This What Who No Yes One But " +
        "And As When How If Now Here These Those God Lord Providence Almighty Monsieur Madame Mr Mrs Mother Father Mama Mamma Papa " +
        "Count Countess Prince Princess Emperor Officer General Captain Colonel Sergeant Aunt Uncle Grandpa Grandfather " +
        "Grandmother Son Daughter Everyone Someone Nobody Everybody Something Nothing People Man Woman Boy Girl Men Women " +
        "Then Soon Some All Both Neither Having Being So His Its Several Sometimes Grandma Tsar Guards Guard Emperors Army " +
        "Each Whoever Whenever Also Two Three First Last Book Chapter Why Please Come Well Ah Oh Let Just My Your Her Their At In To Of From"
    ).Split(' '), StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Honorifics = ["prince", "princess", "count", "countess", "doctor", "dr", "sir", "lady", "captain", "general", "colonel", "mr", "mrs", "miss"];
    internal static string[] Sentences(string passage) => SentenceBreak.Split(passage);
    internal static bool PossibleName(string word) => !NotNames.Contains(word);
    private sealed record Line(SourceParagraph Paragraph, string Sentence, string Key)
    {
        internal string Narrative { get; init; }=Sentence;
        internal string NarrativeKey { get; init; }=Key;
    }

    // Locate quotations across the paragraph before splitting sentences.
    // This also masks a named action in the middle of a long speech.
    private static IEnumerable<Line> SourceLines(SourceParagraph paragraph)
    {
        var text=paragraph.Text;
        var narration=SceneEvidenceIndex.Narration(text,0,text.Length);
        int start=0;
        foreach (Match boundary in SentenceBreak.Matches(text))
        {
            if (boundary.Index>start) yield return Extract(boundary.Index);
            start=boundary.Index+boundary.Length;
        }
        if (start<text.Length) yield return Extract(text.Length);

        Line Extract(int end)
        {
            var sentence=text[start..end];
            var narrative=narration[start..end];
            var line=new Line(paragraph,sentence,Fold(sentence));
            return sentence==narrative ? line : line with { Narrative=narrative,NarrativeKey=Fold(narrative) };
        }
    }
    private sealed record Section(ImportedChapter Chapter, List<Line> Lines, string Text, string Location);
    private sealed record Focus(int Chapter, Line Line, int Score, string? AddressedBy = null);

    internal static string? OpeningLocation(string paragraph)
    {
        var firstBreak = SentenceBreak.Match(paragraph);
        return SourcePhrases.Location(firstBreak.Success ? paragraph[..firstBreak.Index] : paragraph);
    }

    public static StudioDraft CreateDraft(ImportedBook source, StudioRequest request, StudioDraft? reference = null,
        CancellationToken token = default, SourceCastRegister? register = null, ManuscriptCast? analysis = null)
    {
        if (source.Chapters.Count == 0 || source.Chapters.Any(c => c.Paragraphs.Count == 0))
            throw new InvalidDataException("A complete reading needs text in every imported section.");
        var sections = new List<Section>();
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            var text = string.Join("\n\n", chapter.Paragraphs.Select(p => p.Text));
            var lines = chapter.Paragraphs.SelectMany(SourceLines).ToList();
            // The chapter opens before any later move or destination has been revealed.
            var location = SourcePhrases.Location(lines[0].Sentence) ?? UnspecifiedLocation;
            sections.Add(new(chapter, lines, text, location));
        }

        var first = sections[0].Lines[0];
        var atStart = Cite(first);
        var setting = new SettingProfile(string.IsNullOrWhiteSpace(request.PeriodGuidance) ? "As established by the manuscript" : Short(request.PeriodGuidance,270),
            "Locations in " + Short(request.Title,180),
            ["Follow the material culture and forms of address of the current source passage.", "Keep another character's unspoken thoughts private."],
            [], [atStart]);
        var registry = new SourceRegistry(source);
        var cast = new List<CastProfile> { new(BaselineId, "The complete book", [], "The original narration.", "Follow the manuscript in order.",
            "The original narrative perspective is preserved for every section.", [atStart]) };
        var scenes = new List<AdaptedScene>();
        var reviewedScenes = new HashSet<(string Viewpoint, int Order)>();
        var identities = register?.Characters ?? [];
        var ignored = (register?.IgnoredNames ?? []).Select(Fold).ToHashSet(StringComparer.Ordinal);
        var scoped = identities.SelectMany(c=>c.AliasesByChapter.Keys).Select(Fold).ToHashSet(StringComparer.Ordinal);
        string CastId(string name) => analysis?.PriorId(name) ?? Identifier(name);
        var candidates = Discover(sections, token, out var uncertain);
        // Ambiguity only affects automatic discovery. A requested or reviewed
        // identity and an explicitly attributed speaker take precedence.
        uncertain.ExceptWith(identities.SelectMany(c => c.Aliases.Append(c.Name)).Concat(request.Viewpoints).Select(Fold));
        var subjects = candidates.Where(n => !ignored.Contains(Fold(n)) && !scoped.Contains(Fold(n)) &&
            !uncertain.Contains(Fold(n))).ToList();
        var requested = request.Viewpoints.Count == 0 ? subjects.Take(3).ToArray() : request.Viewpoints.ToArray();
        foreach (var name in requested)
        {
            token.ThrowIfCancellationRequested();
            var key=Fold(name);
            var matches=reference?.Cast.Where(c=>Fold(c.Name)==key).Take(2).ToArray() ?? [];
            if (matches.Length==0)
                matches=reference?.Cast.Where(c=>c.Aliases.Any(a=>Fold(a)==key)).Take(2).ToArray() ?? [];
            if (matches.Length>1)
            {
                if (request.Viewpoints.Count==0) continue;
                throw new InvalidDataException($"The name '{name}' matches multiple profiles. Choose an unambiguous cast name.");
            }
            var previous = matches.SingleOrDefault();
            var id = previous?.Id ?? CastId(name);
            if (cast.Any(c => c.Id == id)) continue;
            var linked = identities.FirstOrDefault(c=>c.Aliases.Append(c.Name).Any(a=>Fold(a)==Fold(name)));
            var aliases = CharacterNames(name, previous?.Aliases ?? [], previous?.Name)
                .Concat(linked?.Aliases ?? []).Where(a=>!scoped.Contains(Fold(a)) && !ignored.Contains(Fold(a)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var matcher = new ActorMatcher(aliases);
            var anchors = new List<Focus>();
            foreach (var section in sections)
            {
                var localAliases = linked?.AliasesByChapter.Where(a=>a.Value.Contains(section.Chapter.Number)).Select(a=>a.Key).ToList();
                var current = localAliases is { Count: > 0 } ? new ActorMatcher(aliases.Concat(localAliases)) : matcher;
                var best = section.Lines.Select(line => (line, score: current.Score(line)))
                    .Where(x => x.score > 0).OrderByDescending(x => x.score).FirstOrDefault();
                if (best.line is not null) anchors.Add(new(section.Chapter.Number,best.line,best.score));
            }
            var reviewed = previous is null || reference is null ? [] : ReanchorScenes(reference, previous.Id, registry);
            if (anchors.Count == 0 && reviewed.Count == 0)
            {
                if (analysis?.Anchors.Any(a => aliases.Any(n => Fold(n) == Fold(a.Person.Name))) == true) continue;
                // Titles without attributed dialogue/actions can still be read in their entirety.
                if (request.Viewpoints.Count == 0) continue;
                throw new InvalidDataException($"No attributed action or dialogue was found for {name}. Use their name as it appears in the translation or supply a reviewed character profile with aliases.");
            }
            var anchor = anchors.Count > 0 ? Cite(anchors[0].Line) : reviewed[0].Evidence[0];
            var priorEvidence = previous is null ? [] : registry.Relocate(previous.Evidence).ToList();
            cast.Add(previous is not null && priorEvidence.Count > 0
                ? registry.Relocate(previous) with { Name = name, Aliases = aliases, Evidence = priorEvidence }
                : new(id, name, aliases, $"The character named {name} in the manuscript.",
                    "Follow the concerns expressed in this character's own dialogue and actions.",
                    $"The route begins with this source observation: {anchor.Quote}", [anchor]));
            var reviewedChapters = reviewed.Select(s => s.Chapter).ToHashSet();
            foreach (var focus in anchors.Where(a => !reviewedChapters.Contains(a.Chapter)))
            {
                var section = sections.First(s => s.Chapter.Number == focus.Chapter);
                scenes.Add(CharacterScene(id, name, focus, section));
            }
            scenes.AddRange(reviewed);
            foreach (var scene in reviewed) reviewedScenes.Add((scene.Viewpoint, scene.Order));
        }

        if (reference is not null)
        {
            var needed = scenes.SelectMany(s => s.Present.Concat(s.Choices.Select(c => c.RelationshipTo).OfType<string>())).ToHashSet();
            foreach (var person in reference.Cast.Where(c => needed.Contains(c.Id) && cast.All(p => p.Id != c.Id)))
            {
                var evidence = registry.Relocate(person.Evidence).ToList();
                if (evidence.Count > 0) cast.Add(registry.Relocate(person) with { Evidence = evidence });
            }
        }
        var existingNames = cast.SelectMany(c => c.Aliases.Append(c.Name)).Select(Fold).ToHashSet(StringComparer.Ordinal);
        int discovered = 0;
        foreach (var name in subjects)
        {
            if (discovered >= 12) break;
            var key = Fold(name);
            var unranked = string.Join(' ', key.Split(' ').Where(w => !Honorifics.Contains(w)));
            if (unranked.Length < 2 || existingNames.Contains(key) || existingNames.Any(a => a == unranked || a.EndsWith(" " + unranked,StringComparison.Ordinal))) continue;
            var matcher = new ActorMatcher([name]);
            var appearances = sections.Select(section => section.Lines.FirstOrDefault(l => matcher.Score(l)>0)).Where(l=>l is not null).Take(3).ToArray();
            if (appearances.Length < 2) continue;
            var line = appearances[0]!;
            if (cast.Any(c => c.Id == CastId(name))) continue;
            cast.Add(new(CastId(name),name,[], $"A recurring participant named {name}.",
                "Follow the intentions expressed in the current encounter.", "First attributed action: " + Short(line.Sentence,210), [Cite(line)]));
            existingNames.Add(key);
            existingNames.Add(unranked);
            discovered++;
        }
        var sourceIndex = new SceneEvidenceIndex(source);
        var witnesses = new LocalWitnesses(cast, sourceIndex);
        for (var i=0;i<scenes.Count;i++)
        {
            var scene=scenes[i];
            if (reviewedScenes.Contains((scene.Viewpoint, scene.Order)) || scene.SourceContext is not { Length: >0 and <=2000 }) continue;
            var present = witnesses.At(scene).Take(4).ToList();
            if(present.Count==0) continue;
            var companion=cast.Single(c=>c.Id==present[0]);
            scenes[i]=scene with { Present=present, Choices=[..scene.Choices,
                new($"Give {companion.Name} time to respond","There is a pause before the encounter continues.",
                "",null,null,"","")] };
        }
        AddCastRoutes(sections, cast, scenes, token, identities, ignored, uncertain, CastId, sourceIndex);
        AddDescriptiveRoles(sections, cast, scenes, ignored, CastId);
        if (analysis != null) AddObservedRoles(sections, cast, scenes, analysis, identities, ignored, scoped, CastId);
        if(identities is {Count:>0}) MergeIdentities(cast,scenes,identities);
        if (register?.Encounters is { Count: > 0 } notes) ApplyEncounterNotes(sections,cast,scenes,notes);
        CastEvidence.ReadLocal(source, cast, token);
        for (var i = 0; i < cast.Count; i++)
        {
            if (cast[i].ReadingVoice is null && StudioCasting.Local(cast[i]) is { } voice)
                cast[i] = cast[i] with { ReadingVoice = voice };
        }
        foreach (var section in sections)
        {
            token.ThrowIfCancellationRequested();
            scenes.Add(NarrativeScene(section));
        }
        var castById = cast.ToDictionary(c => c.Id);
        var castIds = castById.Keys.ToHashSet();
        scenes = scenes.Select(s => s.Viewpoint == BaselineId ? s : CapabilityPreparation.Local(s,castById[s.Viewpoint]))
            .Select(s => s with
        {
            Present = s.Present.Where(castIds.Contains).ToList(),
            Participants = s.Participants.Where(p => castIds.Contains(p.PersonId)).ToList(),
            Choices = s.Choices.Select(c =>
            {
                if (c.EmotionalReaction is { } r && !castIds.Contains(r.Effect.CharacterId)) c = c with { EmotionalReaction = null };
                return c.RelationshipTo is not null && !castIds.Contains(c.RelationshipTo)
                    ? c with { RelationshipTo = null, RelationshipState = null } : c;
            }).ToList()
        }).OrderBy(s => s.Chapter).ThenBy(s => s.Order).ToList();
        FullRoleEnrichment.ProposeEncounters(scenes, cast, reviewedScenes, token);
        if (reference != null)
        {
            var wording = reference.Scenes.Where(s => s.ReviewFindings.Count == 0)
                .SelectMany(s => s.Choices.Where(c => c.ChoiceEvidence != null), (s, c) => EncounterWording.From(s.Viewpoint, c));
            RestoreEncounterWording(wording, scenes.Where(s => !reviewedScenes.Contains((s.Viewpoint, s.Order))), registry, revision: false);
        }
        foreach (var route in scenes.GroupBy(s => s.Viewpoint))
        {
            var final = route.MaxBy(s => s.Order)!;
            ClearFinalCallbacks(final);
        }
        var localVoice = request.Voice is null ? ManuscriptVoiceAnalysis.Measure(source) : null;
        // A selected-section reference can also supply explicitly authored conditions
        // for its retained scenes. Unused initial balances belong to that reference.
        var referenced = scenes.SelectMany(s => (s.SituationChanges ?? []).Select(change => change.SituationId)
            .Concat(s.Choices.SelectMany(c => (c.SituationRequires ?? []).Select(r => r.SituationId)
                .Concat((c.SituationChanges ?? []).Select(change => change.SituationId))))).ToHashSet(StringComparer.Ordinal);
        var result = new StudioDraft(setting, cast, scenes) { AuthorPolicy=request.AuthorPolicy ?? reference?.AuthorPolicy,
            IncludesCompleteSource = true, Voice=request.Voice ?? localVoice!.Voice, VoiceAnalysis=localVoice?.Analysis,
            Situations=reference?.Situations.Where(d => referenced.Contains(d.Id)).ToList() ?? [], Threads=request.Threads ?? [] };
        BindSourcePlacements(result, sections, reviewedScenes, reference, token);
        return request.DeferParticipation ? result : ParticipationImport.Prepare(result, source, token, reviewedScenes);
    }

    [GeneratedRegex(@"^(?:" + DecisionAct + @"|returned|followed|approached|entered|met|waved)$", RegexOptions.CultureInvariant)]
    private static partial Regex AmbiguousAct();

    // A name inside a location or possessive phrase need not be the
    // subject of the following verb. Directly tagged speakers are separate.
    [GeneratedRegex(@"\b(?:of|at|from|by|towards?|near|across|along|upon|beyond|into|through|over|under|above|below|behind|beside)\s+(?:the\s+)?$",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,100)]
    private static partial Regex Modifier();

    [GeneratedRegex(@"\b\p{Ll}{2,80}\b", RegexOptions.CultureInvariant)]
    private static partial Regex LowercaseWord();

    // A single sentence-initial capital can be an ordinary word. Consult this
    // manuscript's usage before inferring a person from an ambiguous verb.
    private static string[] Discover(List<Section> sections, CancellationToken token, out HashSet<string> uncertain)
    {
        var subjects = sections.SelectMany(c => c.Lines).SelectMany(l => SubjectMatches(l.Narrative, true)
            .Where(s=>!Modifier().IsMatch(l.Narrative[..s.Offset])))
            .GroupBy(m => Fold(m.Name)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToArray();
        var counts = subjects.Where(g => g.Count() == 1 && g.First().Offset == 0 &&
                !g.First().Name.Contains(' ') && AmbiguousAct().IsMatch(g.First().Verb))
            .ToDictionary(g => g.First().Name, _ => 0, StringComparer.OrdinalIgnoreCase);
        var words = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var section in sections)
        {
            token.ThrowIfCancellationRequested();
            foreach (var match in LowercaseWord().EnumerateMatches(section.Text))
            {
                var word = section.Text.AsSpan(match.Index, match.Length);
                if (words.TryGetValue(word, out var count) && count < 2) words[word] = count + 1;
            }
        }
        uncertain = counts.Where(pair => pair.Value >= 2).Select(pair => Fold(pair.Key)).ToHashSet(StringComparer.Ordinal);
        return subjects.Select(g => g.First().Name).ToArray();
    }

    internal static IEnumerable<(string Name,int Offset)> NamedSubjects(string text, bool playable = false) =>
        SubjectMatches(text, playable).Select(m => (m.Name, m.Offset));

    private static IEnumerable<(string Name, int Offset, string Verb)> SubjectMatches(string text, bool playable)
    {
        foreach (Match match in SpeechOrAction.Matches(text))
        {
            var group = match.Groups["name"];
            var s = group.Value;
            var verb = match.Groups["verb"].Value;
            if (SourcePhrases.PlacementVerb().IsMatch(verb) && (playable || verb != "stood") &&
                SourcePhrases.Placement(text)?.Actor != s) continue;
            if ((!playable || EncounterAction.IsMatch(match.Groups["verb"].Value)) &&
                s.Length is >= 2 and <= 80 && !s.Split(' ').Where(w => !Honorifics.Contains(Fold(w))).Any(NotNames.Contains) &&
                !NotNames.Contains(s) && !s.Contains('’') && !s.Contains('\'') && s.Any(char.IsLower))
                yield return (s,group.Index,match.Groups["verb"].Value);
        }
    }

    private static IEnumerable<string> CharacterNames(string name, IEnumerable<string> aliases, string? other)
    {
        var names = aliases.Append(name).Append(other ?? "").Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Honorifics.Contains(Fold(w))).ToArray();
        if (words.Length > 1 && words[0].Length >= 3 && !NotNames.Contains(words[0])) names.Add(words[0]);
        return names.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ActorMatcher
    {
        private readonly Regex subject;
        private readonly Regex attribution;
        private readonly Regex recipient;
        private readonly Regex addressed;
        public bool DirectAddress(Line line) => addressed.IsMatch(line.NarrativeKey);
        public ActorMatcher(IEnumerable<string> names, bool reviewed = false)
        {
            var aliases = string.Join("|", names.Select(Fold).Where(n => n.Length >= 2 && !Honorifics.Contains(n)).OrderByDescending(n => n.Length).Select(Regex.Escape));
            var actor = $@"(?<![\p{{L}}\p{{N}}])(?:{aliases})(?![\p{{L}}\p{{N}}])";
            addressed = new Regex(@"\b(?:said to|spoke to|told|asked|showed|interrogea|questionna|addressed|replied to|waved to|signalled to|signaled to|gestured to|turned to|met|greeted|embraced|beside|listened to|looked at|faced)\s+" + actor, RegexOptions.CultureInvariant);
            var actions = reviewed ? Act + @"|grew|fell|was filled|called out|climbed|wept|hid|caught|wished" : Act;
            subject = new Regex(actor + CapabilityPreparation.Apposition + @"\s+(?:suddenly\s+|quietly\s+|now\s+|again\s+)?(?<verb>" + Fold(actions) + @")\b", RegexOptions.CultureInvariant);
            attribution = new Regex(@"[”""’»]\s*[,—]?\s*(?<verb>" + Fold(Speech) + @")\s+" + actor, RegexOptions.CultureInvariant);
            recipient = new Regex(@"\b(?:asked|told|addressed)\s+" + actor + "(?![’'])", RegexOptions.CultureInvariant);
        }
        public int Score(Line line)
        {
            if (line.Sentence.Length > 2000) return 0;
            var action = subject.Match(line.NarrativeKey);
            if (!action.Success)
            {
                action = attribution.Match(line.Key);
                if (action.Success)
                {
                    int tag=action.Groups["verb"].Index;
                    if (tag>=line.NarrativeKey.Length ||
                        !line.NarrativeKey.AsSpan(tag).StartsWith(line.Key.AsSpan(tag,action.Index+action.Length-tag),
                            StringComparison.Ordinal)) return 0;
                }
            }
            if (!action.Success) action = recipient.Match(line.NarrativeKey);
            if (!action.Success) return 0;
            // Do not turn a reported memory, comparison, or imagined action into a fresh encounter.
            var before = line.NarrativeKey[..action.Index];
            if (Regex.IsMatch(before, @"\b(?:as if|as though|dreamt|dreamed|imagined|supposed|remembered (?:how|that|when)|used to|in a dream|heard that|recalled how|(?:said|says|claimed|reported|wrote) (?:that|he|she|they|i|we))\b", RegexOptions.CultureInvariant))
                return 0;
            if (!action.Groups["verb"].Success) return 1;
            var verb = action.Groups["verb"].Value;
            if (SourcePhrases.PlacementVerb().IsMatch(verb))
            {
                if (action.Index == 0 && SourcePhrases.Placement(line.Sentence, line.Paragraph.Text) != null) return 8;
                // Standing at a location was already evidence for a requested viewpoint.
                if (verb != "stood") return 0;
            }
            var perception = action.Groups["verb"].Value is "felt" or "thought" or "noticed" or "decided" or "remembered" or "heard" or "saw";
            var dialogue = action.Groups["verb"].Value is "said" or "asked" or "answered" or "replied";
            if (Regex.IsMatch(action.Groups["verb"].Value,"^(?:" + CapabilityPreparation.Opportunity + ")$")) return 9;
            return (perception ? 6 : dialogue ? 4 : 3) + (line.Sentence.Length is >= 45 and <= 550 ? 2 : 0);
        }
    }

    private static AdaptedScene NarrativeScene(Section section)
    {
        var anchor = section.Lines[0];
        var detail = FindDetail(section.Lines);
        var choices = new List<SceneChoice> { Continue("Continue reading", "The account continues.") };
        if (detail is not null)
            choices.Add(Remember(detail.Name, detail.Description, true));
        return new(section.Chapter.Number * 100, section.Chapter.Number, BaselineId, section.Chapter.Title,
            section.Location, section.Text, [], [], [Cite(anchor)],
            detail is null ? [] : [detail], choices);
    }

    private static AdaptedScene CharacterScene(string id, string name, Focus focus, Section section) =>
        CharacterScene(id,name,focus.Line,section.Chapter);

    private static void ClearFinalCallbacks(AdaptedScene scene)
    {
        for (var i=0;i<scene.Choices.Count;i++) scene.Choices[i]=scene.Choices[i] with
            { CallbackLabel="",CallbackOutcome="",CallbackTarget=null,CallbackSubject=null,AlternateEnding=null };
    }

    // Narrow the recovery path to a pristine, generated excerpt in this very
    // paragraph. Reconstruct the compiler's defaults for comparison only.
    // An editorial change to even one choice or local detail disqualifies it.
    internal static bool IsAutomaticExcerpt(CastProfile actor,ImportedChapter chapter,SourceParagraph paragraph,
        AdaptedScene scene,bool final)
    {
        if (scene.RoleEnriched || scene.SourceContext!=paragraph.Text || scene.Evidence is not [var cue] ||
            cue.ParagraphId!=paragraph.Id || !Sentences(paragraph.Text).Contains(scene.Passage) ||
            paragraph.Text.IndexOf(scene.Passage,StringComparison.Ordinal)!=
                paragraph.Text.LastIndexOf(scene.Passage,StringComparison.Ordinal)) return false;
        var line=new Line(paragraph,scene.Passage,Fold(scene.Passage));
        var expected=CharacterScene(actor.Id,actor.Name,line,chapter);
        if (final) ClearFinalCallbacks(expected);
        return ManuscriptCast.Hash(scene)==ManuscriptCast.Hash(expected);
    }

    internal static AdaptedScene ReviewedSourceScene(CastProfile actor,ImportedChapter chapter,SourceParagraph paragraph)
    {
        var line=new Line(paragraph,paragraph.Text,Fold(paragraph.Text));
        var local=CharacterScene(actor.Id,actor.Name,line,chapter);
        // A newly recovered observation has only the ordinary forward move.
        // It must not attach an unreviewed callback to an existing encounter.
        return CapabilityPreparation.Local(local with
        {
            Evidence=[new(paragraph.Id,paragraph.Text)],Choices=[local.Choices[0]]
        },actor);
    }

    private static AdaptedScene CharacterScene(string id,string name,Line line,ImportedChapter chapter)
    {
        var evidence = Cite(line);
        var quote = Short(line.Sentence,185);
        var excerpt = line.Sentence;
        var label = Short(chapter.Title,180);
        var detail = FindDetail([line]);
        var choices = new List<SceneChoice> { Continue($"Continue as {name}", "The moment passes.") };
        if (detail is not null)
            choices.Add(Remember(detail.Name, detail.Description, false) with { CallbackSubject = detail.Name });
        else
        {
            var speech = excerpt.Contains('“') || excerpt.Contains('"');
            choices.Add(new(speech ? "Remember the words" : "Commit this moment to memory", $"One part of the encounter stays with {name}.",
                quote, null, null, "Recall the earlier encounter", quote));
        }
        return new AdaptedScene(chapter.Number * 100 + 1,chapter.Number,id,label,SourcePhrases.Location(excerpt) ?? UnspecifiedLocation,excerpt,[],
            [], [evidence],detail is null ? [] : [detail],choices)
        { SourceContext = line.Paragraph.Text };
    }

    private static SceneChoice Continue(string label, string outcome) => new(label,outcome,"",null,null,"","");
    private static SceneChoice Remember(string name, string description, bool narrator) =>
        new($"Remember {name}", narrator ? $"The detail is recorded: {description}" : $"One detail stands out: {description}",description,null,null,
            $"Recall {name}",description);

    private static string Identifier(string name) => "cast-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Fold(name))))[..12];
    private static string Fold(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
    private static string Short(string value,int length)
    {
        if (value.Length <= length) return value.Trim();
        var end = value.LastIndexOf(' ', length);
        return value[..(end >= length / 2 ? end : length)].Trim();
    }
    private static StudioEvidence Cite(Line line) => new(line.Paragraph.Id,Short(line.Sentence,190));
}
