using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Numa.Core;

namespace Numa.Web.Services;

// Only an editor can request conversion. Inputs are approved one-person
// performances. Character identifiers are resolved before any provider call.
public sealed class FoleyCasting(string modelDirectory,LocalReadingSpeech speech,ElevenLabsCasting voices,
    SoundCatalogue catalogue,IGeneratedSoundCache cache,ILogger<FoleyCasting> log) : IDisposable
{
    private readonly SemaphoreSlim capacity = new(1);
    private LocalToneConverter? converter;
    private const int MaximumBatch=128;
    private const string Reference="Oh, there you are. I thought I heard you coming. Well, how are you today? I am glad you came.";
    private sealed record Request(string CharacterId,int Chapter,string RecordingId);
    private sealed record Batch(int Version,string BookId,string Digest,Request[] Requests);
    private static readonly JsonSerializerOptions Strict=new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=5
    };

    public async Task<int> PrepareAsync(PublishedBook edition,string input,string output,bool remote,CancellationToken token)
    {
        if (edition.UploadStatus!=null || File.Exists(output)) throw new InvalidOperationException("Use an editorial title and new output path.");
        await using var file=File.OpenRead(input);
        if (file.Length is <1 or >262144) throw new InvalidDataException("Invalid cast request size.");
        var batch=await JsonSerializer.DeserializeAsync<Batch>(file,Strict,token);
        if (batch is not {Version:1,Requests.Length:>0 and <=MaximumBatch} || batch.BookId!=edition.Book.Id ||
            batch.Digest!=edition.Digest || remote && batch.Requests.Length>8)
            throw new InvalidDataException("Select this exact edition and a bounded cast request.");
        var actors=edition.Book.Characters.Select(c=>c.Id).Concat(edition.Book.Scenes.SelectMany(s=>s.Speakers.Select(p=>p.Id))).ToHashSet();
        var chapters=edition.Book.Scenes.Select(s=>s.Chapter).ToHashSet();
        if (batch.Requests.Any(r=>r is null || !actors.Contains(r.CharacterId) || !chapters.Contains(r.Chapter) ||
            !SoundSearch.IsRecordingId(r.RecordingId))) throw new InvalidDataException("Unknown cast, chapter or recording.");
        var results=new List<object>();
        await capacity.WaitAsync(token);
        try
        {
            var targets=new Dictionary<ReadingSpeechRequest,LocalToneConverter.Reference>();
            foreach (var request in batch.Requests)
            {
                var profile=ReadingCast.For(edition.Book).Profile(request.CharacterId,request.Chapter);
                var voice=remote ? voices.VoiceFor(edition,request.CharacterId) ??
                    throw new InvalidOperationException("No mapping for this role.") : null;
                var id=await MatchAsync(profile,request.RecordingId,targets,voice,true,token);
                results.Add(new { voiceKey=profile.Key,source=request.RecordingId,recordingId=id });
            }
        }
        finally { capacity.Release(); }
        await using var saved=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
        await JsonSerializer.SerializeAsync(saved,new {version=1,batch.BookId,batch.Digest,remote,results},Strict,token);
        return results.Count;
    }

    // Name evidence is evaluated within the source scene only. Unattributed
    // pronouns, group laughter and disputed aliases keep their library audio.
    internal async Task<FoleyPreparationResult> CastAsync(PublishedBook edition,FoleyPreparationResult plan,
        IReadOnlyList<FoleyNeed> needs,bool render,CancellationToken token)
    {
        if (plan.Additions.Count==0 || !await capacity.WaitAsync(0,token)) return plan;
        try
        {
            var targets=new Dictionary<ReadingSpeechRequest,LocalToneConverter.Reference>();
            var indexed=needs.Where(n=>n.Performer!=null).ToDictionary(n=>(n.SceneId,n.Key));
            var additions=plan.Additions.ToArray();
            var matched=new Dictionary<(ReadingSpeechRequest,string),string>();
            for (var i=0;i<additions.Length && matched.Count<64;i++)
            {
                var e=additions[i];
                if (!indexed.TryGetValue((e.SceneId,e.Key),out var need) || need.Performer is not { } role ||
                    e.Parts is not [var part]) continue;
                var profile=ReadingCast.For(edition.Book).Profile(role,edition.Scene(e.SceneId).PresentationChapter);
                if (profile.Age is "child" or "teen") continue;
                var key=(profile,part.RecordingId);
                if (!matched.TryGetValue(key,out var recording))
                {
                    try { recording=await MatchAsync(profile,part.RecordingId,targets,null,render,token); }
                    catch (Exception ex) when (FoleyImporter.Unavailable(ex) || ex is Microsoft.ML.OnnxRuntime.OnnxRuntimeException
                        or System.ComponentModel.Win32Exception or DllNotFoundException)
                    {
                        log.LogWarning("Local casting unavailable ({Reason}). Retaining unconverted performances.",ex.GetType().Name);
                        render=false;
                        recording=part.RecordingId;
                    }
                    matched.Add(key,recording);
                }
                additions[i]=e with { Parts=[part with { RecordingId=recording }] };
            }
            return plan with { Additions=additions };
        }
        finally { capacity.Release(); }
    }

    private async Task<string> MatchAsync(ReadingSpeechRequest profile,string source,
        Dictionary<ReadingSpeechRequest,LocalToneConverter.Reference> targets,string? voiceId,bool render,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var take=(await catalogue.ListAsync(source,true,0,1,token)).SingleOrDefault();
        if (take is not { Loop:false,Seconds:>=1 and <=12 } || take.CastSpecific)
            throw new InvalidDataException("Use an approved base performance of 12 seconds or less.");
        var terms=SoundSearch.Terms(take.Keywords).Select(w=>w.Word).ToHashSet();
        if (terms.Overlaps(["group","pair","crowd","chorus","duo","several"]) ||
            !terms.Overlaps(["solo","laugh","laughter","giggle","sigh","gasp","breath","moan","groan","purr"]))
            throw new InvalidDataException("An isolated solo performance is required.");
        var remote=voiceId!=null;
        if (remote && take.Model!=ContextSoundEffects.DefaultModel)
            throw new InvalidDataException("Only a generated ElevenLabs effect can be used for a remote audition.");
        var model=SoundClip.CastModel+(remote ? "eleven_multilingual_sts_v2" : "openvoice-v2-envelope");
        var identity=voiceId ?? JsonSerializer.Serialize(profile);
        var key=SHA256.HashData(Encoding.UTF8.GetBytes($"{model}\nv1\n{identity}\n{source}"));
        var prompt=$"Cast performance {Convert.ToHexStringLower(key.AsSpan(0,10))}. Source {source}. {take.Prompt}";
        prompt=prompt[..Math.Min(prompt.Length,1000)];
        var format=new SoundFormat(take.Seconds.Value,false);
        var cached=await cache.ResolveSoundAsync(key,prompt,null,token,format);
        if (cached!=null)
        {
            var found=Convert.ToHexStringLower(cached);
            // Never promote a previously rejected audition on the next import.
            if ((await catalogue.ListAsync(found,true,0,1,token)).Count==1) return found;
            return source;
        }
        if (!render) return source;
        var original=await catalogue.ApprovedAudioAsync(source,token);
        GeneratedSound? prepared=null;
        if (!remote)
        {
            converter ??= new(modelDirectory);
            if (!targets.TryGetValue(profile,out var target))
            {
                var result=await speech.RenderAsync(profile with { Text=Reference },token,offline:true);
                if (result.Wave is null) throw new InvalidOperationException("Local reference voice unavailable.");
                target=converter.Encode(await FoleyAudioCodec.DecodeAsync(result.Wave,token),token);
                targets.Add(profile,target);
            }
            var samples=await FoleyAudioCodec.DecodeAsync(original,token);
            var audio=converter.Convert(samples,target.Tone,token);
            var peak=audio.Max(Math.Abs);
            if (peak<.0001f || Math.Abs(audio.Length-samples.Length)>512)
                throw new InvalidDataException("Unusable cast performance.");
            var treatment=converter.Treatment(samples,audio,target,terms.Overlaps(["male","man"]),token);
            prepared=new(model,await FoleyAudioCodec.EncodeAsync(samples,treatment,token));
        }
        var resultId=await cache.ResolveSoundAsync(key,prompt,async (_,ct)=>
            prepared ?? new GeneratedSound(model,await voices.ChangeAsync(original,format.Seconds,voiceId!,ct)),token,format)
            ?? throw new InvalidOperationException("The cast performance could not be saved.");
        var id=Convert.ToHexStringLower(resultId);
        var keywords="cast, "+take.Keywords;
        await catalogue.SetKeywordsAsync(id,keywords[..Math.Min(240,keywords.Length)],token);
        await catalogue.ApproveAsync(id,token);
        return id;
    }

    public void Dispose()
    {
        converter?.Dispose();
        capacity.Dispose();
    }
}
