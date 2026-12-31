using Numa.Core;

namespace Numa.Web.Services;

// The index is shared across readers. Selections themselves use only the
// listener's disclosed frame and the approved recordings for this place.
internal sealed class SoundscapeLibrary
{
    private sealed record Take(SoundClip Clip,SoundscapeTag Tag);
    private readonly ILookup<(string Place,string Layer),Take> byPlace;
    private readonly ILookup<string,Take> continuations;
    private readonly IReadOnlyDictionary<string,string> reviewed;

    internal SoundscapeLibrary(IEnumerable<SoundClip> clips,Func<string,string?>? loopSetting=null)
    {
        var source=clips.ToArray();
        var takes=source.Select(c=>(Clip:c,Tag:SoundscapeTag.Parse(c))).Where(x=>x.Tag!=null)
            .Select(x=>new Take(x.Clip,x.Tag!)).OrderBy(t=>t.Clip.Id,StringComparer.Ordinal)
            .ToArray();
        byPlace=takes.ToLookup(t=>(t.Tag.Setting,t.Tag.Layer));
        var allowed=source.Where(c=>c.Approved && !c.CastSpecific && c.Loop==true && !SoundscapeTag.Tagged(c))
            .Select(c=>c.Id).ToHashSet(StringComparer.Ordinal);
        continuations=takes.Where(t=>t.Tag.Continues!=null && allowed.Contains(t.Tag.Continues))
            .ToLookup(t=>SoundClip.PlaybackUrl(t.Tag.Continues!),StringComparer.Ordinal);
        reviewed=loopSetting==null ? new Dictionary<string,string>() :
            source.Where(c=>c.Loop==true).Select(c=>(c.Url,Kind:loopSetting(c.Id)))
                .Where(x=>x.Kind!=null).ToDictionary(x=>x.Url,x=>x.Kind!,StringComparer.Ordinal);
    }

    private static int? Later(int? a,int? b) => a==null ? b : b==null ? a : Math.Max(a.Value,b.Value);

    // A plausible setting alone cannot start machinery, a fire or travel.
    // Use only the clipped audible anchors and existing continuous sources.
    private static int? TriggerWord(string trigger,SoundFrame frame)
    {
        var cue=trigger switch { "appliance"=>"refrigerator", "fire"=>"hearth", "horse"=>"hoofbeats", _=>null };
        if (cue!=null && frame.Continuing.Contains(cue)) return -1;
        foreach (var a in frame.Anchors)
        {
            if (cue!=null && a.Cue==cue && a.Design?.Mode!="once") return a.Word;
            if (a.Design?.Mode!="continuous" && (a.Cue!="machine" || !frame.Continuing.Contains(a.Cue))) continue;
            var detail=a.Design?.Description ?? a.Evidence;
            bool Has(string term)=>detail.Contains(term,StringComparison.OrdinalIgnoreCase);
            if (trigger switch
            {
                "rail"=>Has("railcar") || Has("train wheels") || Has("rail carriage"),
                "steam"=>Has("steam engine") || Has("locomotive"),
                "sailing"=>Has("under sail") || Has("sailcloth") || Has("sails drawing"),
                "equipment"=>Has("operating room") || Has("surgery equipment"),
                "pump"=>Has("infusion pump"), "oxygen"=>Has("oxygen"), "ventilator"=>Has("ventilator"),
                _=>false
            }) return a.Word;
        }
        return null;
    }

    private string[] Choose(SoundscapeContext context,string layer,string? weather=null,string? adjacent=null,
        string? trigger=null)
    {
        var setting=adjacent ?? context.Setting;
        var preferred=adjacent ?? context.Profile ?? setting;
        foreach(var key in new[]{preferred,setting}.Distinct())
        {
            var eligible=byPlace[(key,layer)].Where(t=>t.Tag.Weather==weather && t.Tag.Trigger==trigger);
            var takes=eligible.Where(t=>t.Tag.Time==context.Daypart).Select(t=>t.Clip.Url).Take(3).ToArray();
            if (takes.Length==0) takes=eligible.Where(t=>t.Tag.Time=="any").Select(t=>t.Clip.Url).Take(3).ToArray();
            if (takes.Length!=0) return takes;
        }
        return [];
    }

    internal SoundPlaylist Mix(SoundFrame frame,SoundPlaylist plan,bool directed,Func<string,string?> recording)
    {
        if (byPlace.Count==0 || frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentKind=="quiet" ||
            plan.StoppedCues.Length!=0 || frame.Restrained || frame.EnvironmentChange) return plan;
        var layers=plan.Layers.ToList();
        DirectActions(frame,layers,recording);
        if (SoundDirector.IntentionalPause(frame))
        {
            // Withdraw incidental room tone. Explicitly placed sounds and
            // ongoing weather remain under the book's control.
            layers.RemoveAll(l=>l.Atmosphere && l.Key is "room" or "room:continuous" &&
                l.Switches==null && l.Files.All(f=>f.StartsWith("/sound-library/atmo",StringComparison.Ordinal)));
        }
        else ContinueLoops(frame,layers);
        if (SoundscapeContext.From(frame) is {} context)
            AddLocation(context,frame,layers,directed,recording);
        if (layers.SequenceEqual(plan.Layers)) return plan;
        return plan with
        {
            Layers=layers,
            Ambient=layers.FirstOrDefault(l=>l.Kind=="background")?.Files ?? [],
            Effect=layers.FirstOrDefault(l=>l.Kind=="effect")?.Files ?? plan.Effect
        };
    }

    // An approved continuation is linked to one specific recording. It is
    // offered only after the original starts, including inside a timed change.
    // The browser keeps the authored onset, stop, position and gain.
    private void ContinueLoops(SoundFrame frame,List<SoundLayer> layers)
    {
        string[] Extend(string[] files)
        {
            if (files is not [var file]) return files;
            var next=continuations[file].FirstOrDefault(t=>t.Tag.Time=="any" || t.Tag.Time==frame.Daypart);
            return next==null ? files : [file,next.Clip.Url];
        }
        for(var i=0;i<layers.Count;i++)
        {
            var bed=layers[i];
            if (bed is not {Kind:"background",Repeat:"loop"}) continue;
            var files=Extend(bed.Files);
            var switches=bed.Switches?.Select(s=>s with {Files=Extend(s.Files)}).ToArray();
            if (files!=bed.Files || switches!=null && !switches.SequenceEqual(bed.Switches!))
                layers[i]=bed with {Files=files,Switches=switches,Atmosphere=true};
        }
    }

    private void AddLocation(SoundscapeContext context,SoundFrame frame,List<SoundLayer> layers,
        bool directed,Func<string,string?> recording)
    {
        var start=context.Word;
        int? end=null;
        if (directed)
        {
            var guide=layers.FirstOrDefault(l=>l.Key==AuthoredSoundPage.BackgroundKey);
            // No content after a stop, underneath an unknown private loop,
            // or across the next change of authored atmosphere.
            if (guide?.Files is not [var file,..] || reviewed.GetValueOrDefault(file)!=context.Setting) return;
            start=Later(start,guide.Word);
            end=guide.Switches?.FirstOrDefault()?.Word;
        }
        if (context.Signature.Length==0 || end!=null && end<=start.GetValueOrDefault()) return;
        var existing=layers.Where(l=>l.Kind=="background").ToArray();
        if (existing.Any(l=>recording(SoundDirector.CueId(l.Key))!=null)) return;
        var substitute=existing.FirstOrDefault(l=>l.Key is "room" or "room:continuous" or "coast" or "garden" &&
            l is {Atmosphere:true,Repeat:"loop",Switches:null} && l.Files.Length>0 &&
            l.Files.All(f=>f.StartsWith("/sound-library/atmo",StringComparison.Ordinal)) &&
            (start==null || l.Word>=start));
        bool canAddBed=!directed && (existing.Length==0 || substitute!=null ||
            existing.All(l=>SoundDirector.IsWeatherCue(SoundDirector.CueId(l.Key))));
        var possible=new[]{context.Profile,context.Setting}.OfType<string>().Distinct();
        var active=possible.SelectMany(place=>byPlace[(place,"bed")].Concat(byPlace[(place,"texture")]))
            .Select(t=>t.Tag.Trigger).OfType<string>().Distinct()
            .Select(id=>(Id:id,Word:TriggerWord(id,frame))).FirstOrDefault(t=>t.Word!=null);
        var onset=active.Word>=0 ? Later(start,active.Word) : start;
        var weatherWord=existing.Where(l=>SoundDirector.IsWeatherCue(SoundDirector.CueId(l.Key)))
            .Select(l=>l.Word).Min();
        var takes=Choose(context,"bed",context.Weather,trigger:active.Id);
        if (context.Weather!=null && takes.Length!=0) onset=Later(onset,weatherWord);
        if (takes.Length==0) takes=Choose(context,"bed",trigger:active.Id);
        if (takes.Length==0) { takes=Choose(context,"bed"); onset=start; }
        if (canAddBed && takes.Length!=0)
        {
            var bed=Layer(context,"bed","base",takes,.62*context.Level,Later(onset,substitute?.Word),end);
            if (substitute!=null)
                layers[layers.IndexOf(substitute)]=bed with { FallbackFiles=substitute.Files };
            else if (layers.Count<SoundPlayback.MaximumLayers) layers.Add(bed);
        }
        int textures=0;
        void Texture(string lane,string[] files,double gain,int? word,bool exterior=false)
        {
            if (textures>=2 || gain<.012 || files.Length==0 || end<=word.GetValueOrDefault() ||
                layers.Count>=SoundPlayback.MaximumLayers) return;
            var layer=Layer(context,"texture",lane,files,gain,word,end);
            if (exterior)
            {
                var surface=context.Opening=="closed" ? context.Material : "open";
                layer=layer with { Outdoors=true,IndoorBed=false,Space=new(new(.17,
                    Math.Clamp(1+context.Metres/24,1,20),surface)){RoomBoundary=context.Indoors} };
            }
            layers.Add(layer);
            textures++;
        }
        // Do not anticipate a weather change identified later in this passage.
        if (context.Weather is {} weather)
        {
            Texture("weather",Choose(context,"texture",weather),.32*context.Level,Later(start,weatherWord));
        }
        if (context.Neighbour is {} adjacent)
            Texture("near",Choose(context,"texture",adjacent:adjacent),.51*context.NeighbourLevel,
                Later(start,context.NeighbourWord),true);
        if (active.Id!=null)
            Texture("activity",Choose(context,"texture",trigger:active.Id),.26*context.Level,Later(start,active.Word>=0 ? active.Word : null));
        if (textures<2 && existing.Length<3)
            Texture("room",Choose(context,"texture"),(directed ? .19 : .31)*context.Level,start);
        if (!directed && !context.Moving && layers.Count<SoundPlayback.MaximumLayers &&
            Choose(context,"detail") is {Length:>0} details)
            layers.Add(Layer(context,"detail","grain",details,.21*context.Level,start,end));
    }

    private static SoundLayer Layer(SoundscapeContext site,string role,string lane,string[] files,double gain,
        int? start,int? end) =>
        new("soundscape:"+AcousticSite.Fingerprint(site.Signature,lane),files,"background",
            role=="detail" ? "random" : "loop",gain,role=="bed")
        {
            Signature=site.Signature,Soundscape=role,Word=start,EndWord=end,Atmosphere=role!="detail",
            Outdoors=!site.Indoors,IndoorBed=site.Indoors
        };

    private void DirectActions(SoundFrame frame,List<SoundLayer> layers,Func<string,string?> recording)
    {
        // These are alternative performances of already grounded actions.
        // Never start a character gesture from a setting or the clock.
        for(int i=0;i<layers.Count;i++)
        {
            var layer=layers[i];
            if (layer is not { Kind:"effect",Performance:null,Word:not null,Pulses:<=1 } ||
                frame.Anchors.FirstOrDefault(a=>a.Key==layer.Key) is not {} anchor ||
                anchor.ContactContinues || recording(anchor.Cue)!=null ||
                layer.Files.Any(s=>!s.StartsWith("/sound-library/",StringComparison.Ordinal) ||
                    s.StartsWith("/sound-library/generated-",StringComparison.Ordinal))) continue;
            var trigger=SoundDirector.RecordingGesture(anchor,out var material);
            if (trigger==null) continue;
            var matches=byPlace[("action","detail")].Where(t=>t.Tag.Trigger==trigger &&
                t.Tag.Time=="any" && t.Tag.Weather==null && t.Tag.Material==material)
                .Take(4).Select(t=>t.Clip.Url).ToArray();
            if (matches.Length!=0)
                layers[i]=layer with { Files=matches,FallbackFiles=layer.Files };
        }
    }
}
