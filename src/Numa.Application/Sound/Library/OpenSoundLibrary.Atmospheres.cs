using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace Numa.Web.Services;

public sealed partial class OpenSoundLibrary
{
    private static bool ValidMp3(byte[] bytes,int limit) => bytes.Length>=128 && bytes.Length<=limit &&
        (bytes.AsSpan().StartsWith("ID3"u8) || bytes[0]==0xff && (bytes[1]&0xe0)==0xe0);

    // An index can report the original duration even for an abbreviated preview.
    // Count complete MPEG Layer III frames, including VBR, without decoding PCM.
    private static bool LongRecording(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith("ID3"u8))
        {
            if (data.Length<10 || (data[6]|data[7]|data[8]|data[9])>=128) return false;
            var start=10+(data[6]<<21)+(data[7]<<14)+(data[8]<<7)+data[9];
            if (start>data.Length) return false;
            data=data[start..];
        }
        ReadOnlySpan<int> mpeg1=[0,32,40,48,56,64,80,96,112,128,160,192,224,256,320,0];
        ReadOnlySpan<int> mpeg2=[0,8,16,24,32,40,48,56,64,80,96,112,128,144,160,0];
        ReadOnlySpan<int> rates=[44100,48000,32000];
        double seconds=0;
        while (data.Length>=4)
        {
            if (data.Length==128 && data.StartsWith("TAG"u8)) break;
            if (data[0]!=255 || (data[1]&0xe6)!=0xe2) return false;
            var version=(data[1]>>3)&3;
            var index=(data[2]>>2)&3;
            if (version==1 || index==3) return false;
            var rate=rates[index]>>(version==3 ? 0 : version==2 ? 1 : 2);
            var kbps=(version==3 ? mpeg1 : mpeg2)[data[2]>>4];
            var samples=version==3 ? 1152 : 576;
            var length=samples*125*kbps/rate+((data[2]>>1)&1);
            if (kbps==0 || length>data.Length) return false;
            seconds+=(double)samples/rate;
            if (seconds>180.15) return false; // allow encoder padding
            data=data[length..];
        }
        return seconds>=60;
    }

    private sealed record StoredAtmosphere(string Query,string Metadata,LibraryRecording Recording);

    // Only IDs from the built-in catalog become filenames. One replaceable
    // entry per profile, independent of how many editions use that profile.
    private string? CacheFile(LibraryCue cue) => atmosphereCache is null ? null :
        Path.Combine(atmosphereCache,Atmosphere.Queries[cue.Query].Id+".json");

    private async Task PersistAsync(LibraryCue cue,Candidate candidate,CancellationToken token)
    {
        if (CacheFile(cue) is not { } path || Get(candidate.Credit.Id) is not { } clip) return;
        var pending=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(atmosphereCache!);
            await using (var stream=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None,8192,true))
                await JsonSerializer.SerializeAsync(stream,new StoredAtmosphere(cue.Query,candidate.Description,clip),cancellationToken:token);
            File.Move(pending,path,true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(pending); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<long?> RestoreAsync(LibraryCue cue,CancellationToken token)
    {
        if (CacheFile(cue) is not { } path) return null;
        try
        {
            if (File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddDays(-30)) return null;
            await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,8192,true);
            if (stream.Length>7_000_000) return null;
            var entry=await JsonSerializer.DeserializeAsync<StoredAtmosphere>(stream,cancellationToken:token);
            if (entry?.Query!=cue.Query || entry.Metadata is not { Length:>0 and <=420 } ||
                entry.Recording is not { Credit:{ } credit,Audio:{ } bytes } ||
                credit.Id<=0 || credit.LicensePage!=Cc0 || credit.Creator is not {Length:>0 and <=100} ||
                credit.Title is not {Length:>0 and <=200} || credit.DurationMs<cue.MinimumDuration ||
                credit.DurationMs>cue.MaximumDuration || !AcceptMetadata(cue,entry.Metadata,entry.Metadata) ||
                !ValidMp3(bytes,MaxAtmosphere) || !LongRecording(bytes)) return null;
            if (IsCommons(credit.Id))
            {
                if (!commons || !Trusted(credit.SourcePage,"commons.wikimedia.org",out var page) ||
                    Uri.UnescapeDataString(page!.AbsolutePath)!="/wiki/File:"+credit.Title.Replace(' ','_')) return null;
            }
            else
            {
                if (!freesound || !Trusted(credit.SourcePage,"freesound.org",out var page) ||
                    LandingPath().Match(page!.AbsolutePath).Groups[1].Value!=credit.Id.ToString()) return null;
            }
            audio.Set(credit.Id,entry.Recording,new MemoryCacheEntryOptions().SetSize(bytes.Length+1024)
                .SetSlidingExpiration(TimeSpan.FromHours(4)));
            return credit.Id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        { return null; }
    }
}
