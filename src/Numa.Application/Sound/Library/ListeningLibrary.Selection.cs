namespace Numa.Web.Services;

internal sealed partial class ListeningLibrary
{
    internal SoundClip[] Shortlist(FoleyNeed need,SoundAnchor anchor) =>
        index.CompatibleTakes(need).Where(c=>FoleyLibraryIndex.CompatibleContext(anchor.Cue,
            anchor.Evidence+" "+anchor.Design?.Description,c.Keywords,c.Prompt)).ToArray();

    // Do not touch the edition, the sound sheet or the reader's saved text.
    // Rebuild only the visible page's overrides. Explicit performances, cast
    // reactions, layered sequences and chapter files keep their own direction.
    internal SoundFrame Select(SoundFrame frame,string edition,Func<string,string?> recording,bool feedback,
        CancellationToken token)
    {
        if (frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentChange ||
            frame.EnvironmentKind=="quiet" || frame.SourceSceneId is not {} scene || frame.Anchors.Count==0)
            return frame;
        Dictionary<string,SoundPerformance>? edits=null;
        var earlier=PreviousTakes(frame);
        var count=0;
        foreach(var anchor in frame.Anchors.OrderBy(a=>a.Word))
        {
            token.ThrowIfCancellationRequested();
            var cue=anchor.Cue;
            if (cue is not ("footsteps" or "heels" or "heeltap" or "shuffle" or "paper" or "bell"
                or "door" or "drawer" or "keys" or "glass" or "pour" or "custom") ||
                anchor.ContactContinues || recording(cue)!=null) continue;
            var saved=frame.Prepared?.GetValueOrDefault(anchor.Key);
            if (saved!=null && (cue=="custom" || saved.Parts is not [{Mode:null}] ||
                !clips.ContainsKey(saved.Parts[0].RecordingId))) continue;
            var need=SoundDirector.TakeRequest(scene,anchor);
            var context=anchor.Evidence+" "+anchor.Design?.Description;
            string? approved=null;
            if (saved!=null)
            {
                var clip=clips[saved.Parts[0].RecordingId];
                if (FoleyLibraryIndex.CompatibleContext(cue,context,clip.Keywords,clip.Prompt))
                    approved=clip.Id;
                else
                {
                    edits??=new(frame.Prepared!);
                    edits.Remove(anchor.Key);
                }
            }

            // Match only visible, actionable descriptions with a bounded
            // shortlist. A missing match leaves the normal bundled selection.
            if (need is not {Loop:false,Voice:null,Performer:null} || ++count>SoundPlayback.MaximumLayers) continue;
            var candidates=Shortlist(need,anchor);
            var selected=preferences.Choose(edition,need,candidates,earlier,feedback ? approved : null);
            if (approved!=null)
            {
                earlier[approved]=earlier.GetValueOrDefault(approved)+1;
                continue;
            }
            if (selected==null) continue;
            edits??=frame.Prepared==null ? new(StringComparer.Ordinal) : new(frame.Prepared);
            edits[anchor.Key]=FoleyPreparation.Place(need,selected);
            earlier[selected.Id]=earlier.GetValueOrDefault(selected.Id)+1;
        }
        return edits==null ? frame : frame with {Prepared=edits};
    }

    private static Dictionary<string,int> PreviousTakes(SoundFrame frame)
    {
        var uses=new Dictionary<string,int>(StringComparer.Ordinal);
        if (frame is not {Prepared.Count:>0,SourceWindow:{From:>0} window}) return uses;
        var prior=window with { From=0,Through=window.From };
        foreach(var sound in window.Parts.Scene.PassageSounds ?? [])
        {
            if (frame.Prepared.GetValueOrDefault($"{sound.Cue}:{sound.Start}") is not {Parts:[var part]} ||
                prior.Range(sound)==null) continue;
            uses[part.RecordingId]=uses.GetValueOrDefault(part.RecordingId)+1;
        }
        return uses;
    }
}
