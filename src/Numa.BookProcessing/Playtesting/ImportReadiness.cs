using Numa.Core;
using Numa.Intelligence;

namespace Numa.BookStudio;

// Only bounded aggregate counts belong in the persisted playtest. Both hosts
// derive the same explanations locally, even for an uploaded editorial report.
public sealed record ImportReadiness(int Version, int CharacterOpenings, int SourceOpenings,
    int OpeningsWithChoices, int OpeningsWithAlternatives, int AuthoredDecisions, int EligibleOpeningDecisions,
    int PrincipalRoles, int SupportingRoles, int CameoRoles, int ScenesWithSoundCues, int ScenesWithPlates,
    int InsetAnchors, int SoundRecordings)
{
    public IEnumerable<string> Summary()
    {
        yield return $"Character openings {CharacterOpenings:N0} · Manuscript openings {SourceOpenings:N0}";
        if (CharacterOpenings > 0)
        {
            yield return $"Roles by depth · Principal {PrincipalRoles:N0} · Supporting {SupportingRoles:N0} · Cameo {CameoRoles:N0}";
            yield return $"The engine found a decision in {OpeningsWithChoices:N0} of {CharacterOpenings:N0} character openings. " +
                $"{OpeningsWithAlternatives:N0} offered two or more eligible decisions.";
            yield return $"Opening scenes contain {AuthoredDecisions:N0} authored decisions. The eligible pool at entry totals " +
                $"{EligibleOpeningDecisions:N0} after prerequisites and shared rules. Counts exclude navigation and paragraph prompts. " +
                "Page boundaries can further limit the suggestions shown.";
            if (OpeningsWithAlternatives < CharacterOpenings)
                yield return "Review quiet openings if the reader should have a choice immediately. Later decisions may still be available.";
        }
        else yield return "No character opening was tested. Check the viewpoint selection if the book should offer character routes.";
        yield return $"Edition inventory · Scenes with sound cues {ScenesWithSoundCues:N0} · Packaged recordings {SoundRecordings:N0} · " +
            $"Scenes with illustrations {ScenesWithPlates:N0} · Inset anchors {InsetAnchors:N0}";
        yield return "The reader estimates sound and picture placement from the visible page. Inventory counts include conditional material and do not predict playback.";
    }

    internal sealed class Survey
    {
        private readonly HashSet<string> roles = new(StringComparer.Ordinal);
        private int characters, manuscript, choices, alternatives, authored, eligible;

        // Feed the states that the normal playtest has actually entered. Avoid
        // a second state-space walk and distinguish scene definitions from the
        // engine's wider pool, which may contain rules shared across scenes.
        internal void Observe(Scene scene, IReadOnlyList<StoryAction> available)
        {
            if (scene.Ending) return;
            if (scene.ViewpointId == FullBookCompiler.BaselineId)
            {
                manuscript++;
                return;
            }
            roles.Add(scene.ViewpointId);
            characters++;
            authored += ReadingControls.AfterInterventions(scene, scene.Actions).Count(RouteReview.IsSceneChoice);
            int count = ReadingControls.AfterInterventions(scene, available).Count(RouteReview.IsSceneChoice);
            eligible += count;
            if (count > 0) choices++;
            if (count > 1) alternatives++;
        }

        internal ImportReadiness Report(BookEdition book, CancellationToken token)
        {
            int principal = 0, supporting = 0, cameos = 0, cues = 0, plates = 0, insets = 0;
            foreach (var role in roles)
            {
                token.ThrowIfCancellationRequested();
                switch (ViewpointDepth.For(book, role).Category)
                {
                    case "Principal": principal++; break;
                    case "Supporting": supporting++; break;
                    case "Cameo": cameos++; break;
                }
            }
            foreach (var scene in book.Scenes)
            {
                token.ThrowIfCancellationRequested();
                if (PovChoices.IsPicker(book, scene)) continue;
                if (StorySound.IsAudibleCue(scene.Ambience) || scene.PassageSounds is { Count: > 0 }) cues++;
                if (scene.Image != null || scene.Media?.Images.Any(i => i.PortraitFor == null) == true) plates++;
                insets += scene.Insets?.Count ?? 0;
            }
            return new(1, characters, manuscript, choices, alternatives, authored, eligible, principal, supporting,
                cameos, cues, plates, insets, book.SoundFiles?.Count ?? 0);
        }
    }
}
