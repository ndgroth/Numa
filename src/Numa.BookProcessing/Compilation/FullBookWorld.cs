using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Only an editor's words and their citations may cross a Studio source revision.
// The new draft supplies every scene, rule, destination and action condition.
internal sealed record EncounterWording(string Viewpoint, StudioEvidence Decision, string Label, string Outcome,
    StudioEvidence? Later, string CallbackLabel, string CallbackOutcome, CitedEnding? AlternateEnding)
{
    internal static EncounterWording From(string viewpoint, SceneChoice choice) =>
        new(viewpoint, choice.ChoiceEvidence!, choice.Label, choice.Outcome, choice.CallbackTarget?.Evidence,
            choice.CallbackLabel, choice.CallbackOutcome, choice.AlternateEnding);
}

public static partial class FullBookCompiler
{
    // Match places only when a passage situates someone there. A character talking about
    // a city, letter, or battlefield is not automatically standing in it.
    private sealed record PlaceCue(string Name, string Terms);
    private static readonly (string Name, Regex Pattern)[] Places = new PlaceCue[]
    {
        new("A drawing room", "drawing[- ]room|salon|reception room"),
        new("A ballroom", "ballroom|ball room|dance floor"),
        new("A dining room", "dining[- ]room|supper room"),
        new("A bedroom", "bedroom|bedchamber|sickroom"),
        new("A study", "study|library|writing room"),
        new("A theatre", "theatre|theater|opera house|auditorium"),
        new("A hospital", "hospital|infirmary|field hospital|hospital ward"),
        new("A church", "church|chapel|cathedral|vestry"),
        new("A carriage", "carriage|coach|open cab|sleigh|phaeton|landau"),
        new("A ferry landing", "ferry|landing stage|quay|ferry landing"),
        new("A railway station", "railway station|train platform|station platform"),
        new("A railway carriage", "train carriage|train compartment|railway carriage"),
        new("A ship's deck", "quarterdeck|foredeck|upper deck|ship.s deck"),
        new("A spacecraft cabin", "flight deck|starship bridge|spacecraft cabin"),
        new("An office", "office|countinghouse"),
        new("An apartment", "apartment|lodgings|flat"),
        new("A schoolroom", "schoolroom|classroom"),
        new("A kitchen", "kitchen|scullery"),
        new("A workshop", "workshop|smithy"),
        new("An inn", "inn|tavern|public house|posting station"),
        new("A palace", "palace|palace hall"),
        new("A garden", "garden|orchard"),
        new("A country estate", "country house|manor house|country estate|estate"),
        new("A village", "village|hamlet"),
        new("A hut", "hut|cottage|peasant.s house"),
        new("A courtyard", "courtyard|stable yard"),
        new("A tent", "tent|pavilion"),
        new("A camp", "encampment|camp|bivouac"),
        new("A battlefield", "battlefield|battle field|field of battle|battle line"),
        new("A river crossing", "riverbank|river bank|river.s edge|river crossing"),
        new("A forest", "forest|pine wood|birch wood|woods"),
        new("A country road", "highroad|high road|country road|roadside|road"),
        new("A field", "field|meadow|hillside"),
        new("A city street", "street|boulevard|square"),
        new("A hall", "hallway|corridor|anteroom|vestibule|hall"),
        new("A room", "room|chamber")
    }.Select(entry => (entry.Name, new Regex(@"\b(?:in|inside|into|through|within|from|across|outside|at|along|down|entered|reached|left|on|toward|towards|over)\s+(?:(?:the|his|her|their|a|an|wide|open|empty|dark|little|great|large|small|crowded|muddy|long)\s+){0,3}(?:" + entry.Terms + @")\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToArray();

    private static string Place(IEnumerable<string> paragraphs)
    {
        foreach (var paragraph in paragraphs)
            foreach (var place in Places)
                if (place.Pattern.IsMatch(paragraph)) return place.Name;
        return "The narrator’s account";
    }

    private static string BroaderSetting(string text)
    {
        // These are broad settings for illustration planning when a passage never names a room.
        // Match several independent cues rather than promoting one passing reference to a location.
        (string Name, string[] Cues)[] themes =
        [
            ("An army on campaign", ["regiment", "troops", "soldiers", "officers", "battalion", "staff", "command"]),
            ("A household gathering", ["family", "mother", "father", "guests", "supper", "visitors","servants"]),
            ("A journey", ["road", "carriage", "horses", "driver", "traveler", "coachman"]),
            ("A town", ["street", "shop", "houses", "crowd", "police", "courtyard"]),
            ("The countryside", ["fields", "woods", "trees", "horses", "hay", "forest"]),
            ("An assembly", ["speaker","assembly","meeting","members","committee","audience"])
        ];
        return themes.Select(t => (t.Name, Count:t.Cues.Count(c => text.Contains(c, StringComparison.OrdinalIgnoreCase))))
            .Where(t => t.Count >= 3).OrderByDescending(t => t.Count).Select(t => t.Name).FirstOrDefault() ?? "The narrator’s account";
    }

    private sealed record ObjectCue(string Noun, string Variants, string Label, string Outcome, string Recall);
    private static readonly (ObjectCue Cue, Regex Pattern)[] Objects = new[]
    {
        new ObjectCue("the letter", "letter|envelope", "Return to the letter", "The words can be considered a second time before leaving the letter alone.", "Remember the letter"),
        new ObjectCue("the map", "map|chart", "Trace the route on the map", "Attention follows the route on the paper. Its position is easier to recall.", "Recall the route"),
        new ObjectCue("the book", "book|volume", "Pause over the book", "A moment with the volume fixes its place in the encounter.", "Recall the book"),
        new ObjectCue("the window", "window|windowpane", "Look toward the window", "For a moment attention shifts from the room to the light at the glass.", "Recall the light at the window"),
        new ObjectCue("the candle", "candle|taper", "Watch the candlelight", "The small light holds the eye for a moment before the encounter continues.", "Recall the candlelight"),
        new ObjectCue("the clock", "clock|watch", "Note the timepiece", "The timepiece offers a point by which to remember this moment.", "Recall the timepiece"),
        new ObjectCue("the mirror", "mirror|looking-glass", "Look into the glass", "Attention settles briefly on the reflection.", "Recall the mirror"),
        new ObjectCue("the horse", "horse|mare|gelding", "Watch the horse", "A moment spent watching the animal becomes part of the memory of this place.", "Recall the horse"),
        new ObjectCue("the cup", "teacup|cup|goblet", "Notice the cup", "The small object holds the attention for a moment amid everything else going on.", "Recall the cup"),
        new ObjectCue("the music", "piano|violin|music", "Listen for the music", "For a few moments the sound takes precedence over the other business at hand.", "Recall the music"),
        new ObjectCue("the door", "door|doorway", "Notice the way through", "Attention returns to the opening and how the people here are placed around it.", "Recall the opening"),
        new ObjectCue("the gate", "gate", "Look at the gate", "Attention turns to the gate and the way through.", "Recall the gate"),
        new ObjectCue("the fire", "fireplace|hearth", "Pause beside the hearth", "The place by the hearth gives a moment of stillness before the encounter continues.", "Recall the hearth"),
        new ObjectCue("the screen", "monitor|terminal|display panel", "Study the display", "Attention settles on the display before turning back to the immediate task.", "Recall the display"),
        new ObjectCue("the ticket", "ticket|boarding pass", "Look over the ticket", "One more look fixes the ticket in memory.", "Recall the ticket")
    }.Select(cue => (cue,new Regex(@"\b(?:the|his|her|this|that|my|a|an)\s+(?:(?:folded|sealed|large|small|open|closed|little|dark|white|wooden|silver|old)\s+){0,2}(?:" + cue.Variants + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToArray();

    // Apply this to the lead-in to each candidate. A simile about a book
    // cannot supply a book, but a real object before the comparison is valid.
    [GeneratedRegex(@"\b(?:as if|as though|dream(?:t|ed)?|would(?! (?:keep|hold|retain)\b)|might|could(?! (?:see|feel|touch|hear)\b)|used to|imagined?|pictured|remembered|recalled|a sense of|for example|(?:felt|feels|looked|looks|seemed|seems|sounded|sounds|was|were|is|are) like|(?:photo(?:graph)?|picture|drawing) of|(?:message|question) about|if|unless)\b|\b(?:not|never|without|neither|like)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex NonliteralObject();

    private static (ObjectCue Cue, Line Line)? ObjectIn(IEnumerable<Line> lines)
    {
        foreach (var line in lines)
        {
            if (line.Sentence.Length > 900) continue;
            foreach (var item in Objects)
                foreach (Match match in item.Pattern.Matches(line.Sentence))
                {
                    if (match.Index + match.Length > 420) break;
                    if (!NonliteralObject().IsMatch(line.Sentence.AsSpan(0,match.Index))) return (item.Cue,line);
                }
        }
        return null;
    }
    private static SceneDetail? FindDetail(IEnumerable<Line> lines) => ObjectIn(lines) is { } item ?
        new("object",item.Cue.Noun,Short(item.Line.Sentence,420),"source",[Cite(item.Line)]) : null;

    // Relocate reviewed material by its verbatim quotation, never by a PDF page number from a different file.
    private sealed class SourceRegistry(ImportedBook source)
    {
        private ParticipationImport? participation;
        public ParticipationImport Participation(StudioDraft reference) => participation ??= new(reference, source);
        private readonly (int Section, SourceParagraph Paragraph)[] paragraphs = source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(c.Number,p))).ToArray();
        private readonly Dictionary<string,(int Section, StudioEvidence Evidence)?> matches = new(StringComparer.Ordinal);
        public (int Section, StudioEvidence Evidence)? Locate(StudioEvidence e)
        {
            if(matches.TryGetValue(e.Quote,out var existing)) return existing;
            var found = paragraphs.Where(p => p.Paragraph.Text.Contains(e.Quote,StringComparison.Ordinal)).Take(2).ToArray();
            return matches[e.Quote] = found.Length == 1 ? (found[0].Section,new(found[0].Paragraph.Id,e.Quote)) : null;
        }
        public bool Unique(StudioEvidence evidence)
        {
            if (Locate(evidence)?.Evidence != evidence) return false;
            var text = paragraphs.First(p => p.Paragraph.Id == evidence.ParagraphId).Paragraph.Text;
            return text.IndexOf(evidence.Quote, StringComparison.Ordinal) == text.LastIndexOf(evidence.Quote, StringComparison.Ordinal);
        }
        public IEnumerable<StudioEvidence> Relocate(IEnumerable<StudioEvidence> evidence) =>
            evidence.Select(Locate).OfType<(int Section,StudioEvidence Evidence)>().Select(p=>p.Evidence).Distinct();
        public CastProfile Relocate(CastProfile person) => person with
        {
            Phases = person.Phases.Select(phase=>Locate(phase.Evidence) is { } foundPhase
                ? phase with { Chapter=foundPhase.Section,Evidence=foundPhase.Evidence } : null).OfType<ProfilePhase>().ToList(),
            ReadingVoice = person.ReadingVoice is { } voice && Locate(voice.Evidence) is { } anchor
                ? voice with { Evidence = anchor.Evidence } : null,
            CharacterDetails = person.CharacterDetails.Select(d => Locate(d.Evidence) is { } found
                ? d with { Evidence = found.Evidence } : null).OfType<CitedCharacterDetail>().ToList(),
            Communication = person.Communication.Select(c => Locate(c.Evidence) is { } found
                ? c with { Evidence = found.Evidence } : null).OfType<CitedCommunication>().ToList()
        };
    }

    internal static List<EncounterWording> EditedEncounters(StudioDraft draft, ImportedBook source, CancellationToken token)
    {
        var registry = new SourceRegistry(source);
        var edits = new List<EncounterWording>();
        var flagged = draft.Scenes.Where(s => s.ReviewFindings.Count > 0).Select(s => (s.Viewpoint, s.Order)).ToHashSet();
        FullRoleEnrichment.VisitEncounters(draft.Scenes, draft.Cast, token, s => s.ReviewFindings.Count > 0, (scene, proposal, _) =>
        {
            var choices = scene.Choices.Where(c => c.ChoiceEvidence == proposal.ChoiceEvidence).Take(2).ToArray();
            if (choices is not [var choice] || choice.CallbackTarget != proposal.CallbackTarget ||
                (choice.AlternateEnding == null) != (proposal.AlternateEnding == null)) return;
            var words = EncounterWording.From(scene.Viewpoint, choice);
            if (words == EncounterWording.From(scene.Viewpoint, proposal) || !registry.Unique(words.Decision) ||
                choice.CallbackTarget is { } later && (flagged.Contains((scene.Viewpoint, later.Order)) || !registry.Unique(later.Evidence))) return;
            edits.Add(words);
        });
        return edits;
    }

    internal static void RestoreRevisionWording(ImportedBook source, StudioDraft draft, IReadOnlyList<EncounterWording> edits) =>
        RestoreEncounterWording(edits, draft.Scenes, new SourceRegistry(source), revision: true);

    // Both endpoints must be rediscovered for the same actor. A later scene at
    // the same numeric position is insufficient when the words have changed.
    private static void RestoreEncounterWording(IEnumerable<EncounterWording> entries, IEnumerable<AdaptedScene> scenes,
        SourceRegistry registry, bool revision)
    {
        var old = entries.ToLookup(x => (x.Viewpoint, x.Decision.Quote));
        foreach (var scene in scenes)
        {
            for (int i = 0; i < scene.Choices.Count; i++)
            {
                var now = scene.Choices[i];
                if (now.ChoiceEvidence is not { } proof) continue;
                var matches = old[(scene.Viewpoint, proof.Quote)].Take(2).ToArray();
                if (matches.Length != 1 || !registry.Unique(proof)) continue;
                var prior = matches[0];
                if (prior.Later?.Quote != now.CallbackTarget?.Evidence.Quote ||
                    now.CallbackTarget is { } next && !registry.Unique(next.Evidence) ||
                    (prior.AlternateEnding == null) != (now.AlternateEnding == null)) continue;
                scene.Choices[i] = now with { Label = prior.Label, Outcome = prior.Outcome,
                    CallbackLabel = prior.CallbackLabel, CallbackOutcome = prior.CallbackOutcome,
                    AlternateEnding = prior.AlternateEnding, RecoveredFromReview = revision || now.RecoveredFromReview };
            }
        }
    }

    private static List<AdaptedScene> ReanchorScenes(StudioDraft reference, string role, SourceRegistry registry)
    {
        var result=new List<AdaptedScene>();
        var within=new Dictionary<int,int>();
        var retained = new Dictionary<int, (AdaptedScene Original, AdaptedScene Current)>();
        foreach(var scene in reference.Scenes.Where(s=>s.Viewpoint==role && s.ReviewFindings.Count==0).OrderBy(s=>s.Order))
        {
            var locations=scene.Evidence.Select(registry.Locate).OfType<(int Section, StudioEvidence Evidence)>().ToArray();
            var sections=locations.Select(l=>l.Section).Distinct().ToArray();
            if(sections.Length!=1) continue;
            int chapter=sections[0];
            var details=scene.Details.Select(d=>d with
            {
                Evidence=registry.Relocate(d.Evidence).ToList(),
                WhenAbsent=d.WhenAbsent is { } alternative && registry.Locate(alternative.Evidence) is { } citation &&
                    citation.Section==chapter ? alternative with { Evidence=citation.Evidence } : null
            }).Where(d=>d.Evidence.Count>0).ToList();
            var claims=scene.LocationClaims.Select(c=>registry.Locate(c.Evidence) is { } citation && citation.Section==chapter
                ? c with { Evidence=citation.Evidence } : null).OfType<CitedLocationClaim>().ToList();
            var situations=scene.SituationEvidence?.Select(s=>registry.Locate(s.Evidence) is { } citation && citation.Section==chapter
                ? s with { Evidence=citation.Evidence } : null).OfType<CitedSituation>().ToList();
            var capabilities=scene.Capabilities is { } profile && registry.Locate(profile.Evidence) is { } cited && cited.Section==chapter
                ? profile with { Evidence=cited.Evidence } : null;
            var uses=scene.ItemUses?.Select(s=>registry.Locate(s.Evidence) is { } citation && citation.Section==chapter
                ? s with { Evidence=citation.Evidence } : null).OfType<CitedItemUse>().ToList();
            int sequence=within.GetValueOrDefault(chapter)+1;
            within[chapter]=sequence;
            // A callback written specifically for an excerpt's next scene cannot be assumed to fit a full novel's next encounter.
            var choices=scene.Choices.Select(c=>
            {
                var reaction=c.EmotionalReaction;
                var location=reaction is null ? null : registry.Locate(reaction.Evidence);
                return c with {CallbackLabel="",CallbackOutcome="",CallbackSubject=null,CallbackTarget=null,AlternateEnding=null,
                    ChoiceEvidence=c.ChoiceEvidence is { } proof && registry.Locate(proof) is { } match && match.Section==chapter ? match.Evidence : null,
                    EmotionalReaction=location is { } anchor && anchor.Section==chapter ? reaction! with { Evidence=anchor.Evidence } : null};
            }).ToList();
            var participants=scene.Participants.Where(p => p.ImportedRole == null)
                .Select(p=>p with {Evidence=registry.Relocate(p.Evidence).ToList()})
                .Where(p=>p.Evidence.Count>0).ToList();
            var notes=scene.SocialNotes?.Select(note=>registry.Locate(note.Evidence) is { } found && found.Section==chapter
                ? note with { Evidence=found.Evidence } : null).OfType<SocialNote>().ToList();
            var relocated = scene with {Order=chapter*100+sequence,Chapter=chapter,Evidence=locations.Select(l=>l.Evidence).ToList(),
                SocialNotes=notes,
                World=scene.World?.Reanchor(e => registry.Locate(e) is { } found && found.Section==chapter ? found.Evidence : null),
                Details=details,LocationClaims=claims,SituationEvidence=situations,Capabilities=capabilities,ItemUses=uses,Choices=choices,Participants=participants};
            result.Add(scene.Participants.Any(p => p.ImportedRole != null)
                ? registry.Participation(reference).Recheck(scene, relocated) : relocated);
            retained[scene.Order] = (scene, result[^1]);
        }
        // A cited encounter can keep its own later effect when both ends still
        // exist in order. Never silently move that effect to an unrelated scene.
        foreach (var (original, current) in retained.Values)
        for (int i = 0; i < original.Choices.Count; i++)
        {
            var old = original.Choices[i];
            if (current.Choices[i].ChoiceEvidence == null || old.CallbackTarget is not { } link ||
                !retained.TryGetValue(link.Order, out var destination) || destination.Current.Order <= current.Order ||
                registry.Locate(link.Evidence) is not { } proof || !destination.Current.Evidence.Contains(proof.Evidence)) continue;
            current.Choices[i] = current.Choices[i] with
            {
                CallbackLabel = old.CallbackLabel, CallbackOutcome = old.CallbackOutcome,
                CallbackTarget = new(destination.Current.Order, proof.Evidence), AlternateEnding = old.AlternateEnding
            };
        }
        return result;
    }

    internal static void ConnectViewpoints(BookEdition book)
    {
        var chapters=book.Scenes.Where(s=>s.ViewpointId==BaselineId && !s.Ending).ToDictionary(s=>s.Chapter);
        foreach(var group in book.Scenes.Where(s=>s.ViewpointId!=BaselineId && s.Id!=book.StartScene && !s.Ending).GroupBy(s=>(s.ViewpointId,s.Chapter)))
        {
            var first=group.First();
            var mind=book.Facts.Where(f=>f.Id.StartsWith(first.Id+".mind.",StringComparison.Ordinal)).Select(f=>f.Id).ToList();
            chapters[first.Chapter].Actions.Add(new StoryAction { Id="enter-"+first.Id, Label=$"Follow {first.ViewpointName} in this section",
                To=first.Id,Add=mind,Passage=$"The viewpoint shifts to {first.ViewpointName}." });
            foreach(var episode in group)
            {
                if(!chapters.TryGetValue(episode.Chapter+1,out var next)) continue;
                episode.Actions.Add(new StoryAction { Id="rejoin-"+episode.Id, Label="Rejoin the complete book in the next section",
                    To=next.Id, Remove=book.Facts.Where(f=>f.Id.StartsWith(episode.Id+".mind.",StringComparison.Ordinal)).Select(f=>f.Id).ToList(),
                    Passage="The original narration resumes." });
            }
        }
    }
}
