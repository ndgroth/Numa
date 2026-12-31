using Numa.Core;

namespace Numa.Web.Services;

// Keep all assessment inputs within the clipped sound frame. Raw cue keys,
// object descriptions, locations, recording files and prose never enter the receipt.
internal static class SoundEstimator
{
    private sealed record EstimateMix : IAgentQuestion<SoundEstimate>;
    private const int MaximumSuggestions=8;

    internal static SoundEstimate Preview(SoundFrame frame,PublishedBook edition,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Silent(frame)) return SilentEstimate(frame);
        var direction=SoundDirector.Local(frame);
        var plan=SoundPlayback.LocalPreview(frame,direction,cue=>edition.Book.SoundFile(cue,frame.Chapter),token);
        return Measure(frame,plan,direction,token);
    }

    internal static SoundEstimate Evaluate(SoundFrame frame,SoundPlaylist plan,CancellationToken token) =>
        Measure(frame,plan,null,token);

    // Evaluate the final playlist even when the approved recording came from a
    // cache. The receipt belongs to this reader visit, never the reusable plan.
    internal static async ValueTask ObserveAsync(SoundFrame frame,SoundPlaylist plan,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReadingWork.Current is not { } work) return;
        using var bus=work.OpenAgents(token);
        bus.Handle<EstimateMix,SoundEstimate>(AgentDirectory.EstimateMix,
            (_,_,ct)=>ValueTask.FromResult(Evaluate(frame,plan,ct)));
        try
        {
            var estimate=await bus.AskAsync(AgentRole.Media,new EstimateMix(),token,frame.Chapter>0 ? frame.Chapter : null);
            token.ThrowIfCancellationRequested();
            work.RecordSoundEstimate(estimate);
        }
        catch (AgentDeclinedException) { /* An optional review cannot invalidate approved playback. */ }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
    }

    private static bool Silent(SoundFrame frame) =>
        frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentKind=="quiet";

    private static SoundEstimate SilentEstimate(SoundFrame frame)=>new(frame.Chapter,0,0,0,0,0,false,[]);

    // A replacement may have lost its trigger while retaining the exact
    // source key. Never move a timed performance or restart a continuing bed.
    internal static SoundLayer Align(SoundFrame frame,SoundLayer layer,SoundAnchor? anchor) =>
        !Silent(frame) && !frame.EnvironmentChange && layer is { Kind:"effect",Word:null,Performance:null } &&
        anchor is { Word:>=0 } && anchor.Key==layer.Key && anchor.Cue==SoundDirector.CueId(layer.Key)
            ? layer with {Word=anchor.Word} : layer;

    private static SoundEstimate Measure(SoundFrame frame,SoundPlaylist plan,ReadingSound? direction,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Silent(frame)) return SilentEstimate(frame);
        var layers=plan.Layers.Take(SoundPlayback.MaximumLayers)
            .Where(l=>l.Kind is "effect" or "background" && l.Repeat is "once" or "loop" or "random" &&
                (l.Files.Length>0 || l.Performance is {Length:>0}))
            .DistinctBy(l=>l.Key,StringComparer.Ordinal).ToArray();
        var anchors=frame.Anchors.Take(StorySound.MaximumPassageSounds).ToArray();
        var stopped=plan.StoppedCues.Take(SoundPlayback.MaximumLayers).ToHashSet(StringComparer.Ordinal);
        var onsets=layers.Where(l=>l is { Kind:"effect",Word:>=0 }).GroupBy(l=>l.Word!.Value)
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        bool truncated=plan.Layers.Count>SoundPlayback.MaximumLayers || frame.Anchors.Count>anchors.Length;
        var placements=new List<SoundPlacement>(SoundPlayback.MaximumLayers+MaximumSuggestions);
        foreach (var layer in layers)
        {
            token.ThrowIfCancellationRequested();
            var cue=Cue(layer);
            var anchor=anchors.FirstOrDefault(a=>a.Key==layer.Key && a.Cue==cue);
            var item=Placement(layer,cue);
            if (anchor!=null && layer.Kind=="effect" && layer.Word!=anchor.Word)
                item=item with { Action="Update", Reason=$"Check onset against word {anchor.Word+1}." };
            else if (layer.Kind=="effect" && layer.Word is int word && onsets.Contains(word))
                item=item with { Action="Review",Reason="Effects share a word. Check the balance against narration." };
            else if (item.Pulses>1 && item.MinRate==item.MaxRate && layer.Files.Length==1 && layer.Performance==null)
                item=item with { Action="Review",Reason="Repeated contacts use one take at fixed pitch. Check for an approved variation." };
            placements.Add(item);
        }

        // A missing anchor is a suggestion only after the local director's
        // masking rules. No provider, catalogue search or generation is involved.
        int missing=0;
        if (!frame.Restrained && !frame.EnvironmentChange && !truncated)
        foreach (var anchor in anchors)
        {
            token.ThrowIfCancellationRequested();
            if (anchor.Word<0 || anchor.ContactContinues || stopped.Contains(anchor.Cue) ||
                !(StorySound.IsAudibleCue(anchor.Cue) || anchor.Cue==StorySound.Custom && anchor.Design is {IsValid:true}) ||
                layers.Any(l=>Matches(l,anchor)) || !SoundDirector.WeatherAllows(frame,anchor.Cue)) continue;
            if (anchor.Design is { } design && (!design.IsValid ||
                SoundDirector.ContradictsObject(design.Description,anchor.Evidence))) continue;
            if (anchor.Cue!=StorySound.Custom)
            {
                direction??=SoundDirector.Local(frame);
                if (direction.Cues is { } cues ? !cues.Any(c=>c.Key==anchor.Key || c.Key==anchor.Cue) :
                    direction.Ambient!=anchor.Cue && direction.Effect!=anchor.Cue) continue;
            }
            else if (frame.Changes.Any(c=>c.Hush==true && c.Word<=anchor.Word)) continue;
            if (missing==MaximumSuggestions) { truncated=true; break; }
            var basis=StorySound.Ambiences.Contains(anchor.Cue) ? SoundDirector.Background(anchor.Cue,false) :
                SoundDirector.Effect(anchor.Cue,.65);
            var repeat=anchor.Design?.Mode switch
            {
                "continuous"=>"loop","intermittent"=>"random","once"=>"once",_=>basis.Repeat
            };
            var candidate=new SoundLayer(anchor.Key,[],repeat=="loop" ? "background" : basis.Kind,repeat,basis.Gain,true)
            {
                Word=anchor.Word,Variation=basis.Variation,Space=frame.Positions?.GetValueOrDefault(anchor.Cue)
            };
            placements.Add(Placement(candidate,anchor.Cue) with
            {
                Action="Add",Reason="No matching layer. Check the visible cue and available recordings."
            });
            missing++;
        }
        return new(frame.Chapter,layers.Length,layers.Count(l=>l is { Kind:"background",Repeat:"loop" }),missing,
            placements.Count(p=>p.Action is "Update" or "Review"),onsets.Count,truncated,placements.AsReadOnly());
    }

    private static string Cue(SoundLayer layer)
    {
        var name=SoundDirector.CueId(layer.Key);
        return StorySound.IsAudibleCue(name) ? name : layer.Atmosphere ? "atmosphere" : StorySound.Custom;
    }

    private static bool Matches(SoundLayer layer,SoundAnchor anchor)
    {
        if (layer.Key==anchor.Key) return true;
        if (layer.Texture || !SoundDirector.SameSound(Cue(layer),anchor.Cue)) return false;
        return layer.Word==anchor.Word || layer.Kind=="background" && anchor.Cue!=StorySound.Custom;
    }

    private static SoundPlacement Placement(SoundLayer layer,string cue)
    {
        var parts=layer.Performance is {Length:>0 and <=SoundPerformanceSheet.MaximumParts} sheet &&
            layer is { Kind:"effect",Repeat:"once" } ? sheet.OrderBy(p=>p.AtMs).ToArray() : [];
        int pulses=parts.Length>0 ? parts.Length : layer.Repeat=="once" && layer.Pulses is >=2 and <=4 ? layer.Pulses : 1;
        // Use the browser's nominal values before device volume, room
        // attenuation, automatic headroom and the per-contact envelopes.
        var gain=double.IsFinite(layer.Gain) ? Math.Clamp(layer.Gain,layer.Kind=="background" ? .01 : .1,1) : 1;
        var variation=layer.Variation is {MinRate:>=.6,MaxRate:<=1.4,MinGap:>=1,MaxGap:<=120,
            MinIntensity:>=.15,MaxIntensity:<=1.5} v && v.MinRate<=v.MaxRate && v.MinGap<=v.MaxGap &&
            v.MinIntensity<=v.MaxIntensity ? v : null;
        var from=layer.Space?.From;
        var to=layer.Space?.To;
        double? min=null,max=null;
        if (parts.Length>0)
        {
            // Different tracks may be intentionally simultaneous. Only compare
            // successive onsets within one track.
            var gaps=parts.GroupBy(p=>p.Track).SelectMany(g=>g.Zip(g.Skip(1),(a,b)=>(b.AtMs-a.AtMs)/1000d)).ToArray();
            if (gaps.Length>0) { min=gaps.Min(); max=gaps.Max(); }
        }
        else if (layer.Repeat=="random")
        {
            min=variation?.MinGap ?? (layer.Kind=="effect" ? 10 : 2);
            max=variation?.MaxGap ?? (layer.Kind=="effect" ? 32 : 8);
        }
        else if (pulses>1)
        {
            // Match the browser's counted-contact pause, not the longer
            // random recurrence interval attached to some effects.
            if (variation is { MinGap:>=1,MaxGap:<=2.5 }) { min=variation.MinGap; max=variation.MaxGap; }
            else { min=.14; max=.34; }
        }
        return new(cue,layer.Kind,layer.Repeat,layer.Word,pulses,gain,
            parts.Length>0 ? parts.Min(p=>p.Rate) : variation?.MinRate ?? 1,
            parts.Length>0 ? parts.Max(p=>p.Rate) : variation?.MaxRate ?? 1,min,max,"Keep",
            parts.Length>0 ? "Prepared performance." : layer.Texture ? "Supporting texture." :
            layer.Repeat=="loop" ? "Continuous background." : layer.Repeat=="random" ? "Intermittent cue." :
            layer.Word!=null ? "Aligned to the visible words." : "Page onset.")
        {
            Tracks=parts.Length>0 ? parts.DistinctBy(p=>p.Track).Count() : 1,Texture=layer.Texture,
            Pan=parts.Length>0 ? parts[0].Pan : from?.Pan,ToPan=parts.Length>0 ? parts[^1].ToPan : to?.Pan,
            Metres=parts.Length>0 ? parts[0].Distance : from?.Metres,ToMetres=parts.Length>0 ? parts[^1].ToDistance : to?.Metres
        };
    }
}
