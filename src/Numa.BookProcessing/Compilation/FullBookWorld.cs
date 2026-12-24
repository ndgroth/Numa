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
    private static SceneDetail? FindDetail(IEnumerable<Line> lines)
    {
        foreach (var line in lines)
        {
            if (line.Sentence.Length > 900) continue;
            var evidence = Cite(line);
            // A partial citation cannot turn the start of a longer phrase into
            // an object. Read the whole sentence and keep the cited match only.
            if (SourcePhrases.Observation(line.Sentence, evidence.Quote.Length) is { } name)
                return new("object", name, evidence.Quote, "source", [evidence]);
        }
        return null;
    }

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
            // A new reading must re-establish interpretation, direction and timing together.
            Study = null,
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
