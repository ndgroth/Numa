using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace Numa.Web.Services;

public sealed record DiscoveredSound(long Id, string Title, string Creator, string SourcePage, string LicensePage, int DurationMs);
public sealed record LibraryRecording(DiscoveredSound Credit, byte[] Audio);

/// <summary>Resolves model-approved physical cues into short CC0 recordings. No public endpoint
/// accepts search terms or remote URLs; the playback endpoint serves only previously validated bytes.</summary>
public sealed partial class OpenSoundLibrary(IHttpClientFactory clients) : IDisposable
{
    private const int MaxAudio = 650_000;
    private const string Cc0 = "https://creativecommons.org/publicdomain/zero/1.0/";
    private readonly MemoryCache audio = new(new MemoryCacheOptions { SizeLimit = 24 * 1024 * 1024 });
    private readonly MemoryCache searches = new(new MemoryCacheOptions { SizeLimit = 256 });
    private readonly SemaphoreSlim capacity = new(3);
    private readonly ConcurrentDictionary<string,byte> inFlight = new();
    private long retryAtUtcTicks;
    private sealed record Candidate(DiscoveredSound Credit, Uri Preview);

    public LibraryRecording? Get(long id) => audio.TryGetValue(id,out LibraryRecording? value) ? value : null;
    public DiscoveredSound[] Credits() => audio.Keys.OfType<long>().Select(Get).OfType<LibraryRecording>()
        .Select(hit=>hit.Credit).OrderBy(c=>c.Title,StringComparer.OrdinalIgnoreCase).ToArray();

    public async Task<IReadOnlyList<long>> FindAsync(LibraryCue cue, CancellationToken token)
    {
        if (LibraryCue.Parse(cue.Query,cue.Layer) is null) return [];
        var key=cue.Layer+"/"+cue.Query;
        if (searches.TryGetValue(key,out long[]? recovered) && recovered is not null)
        {
            var hot=recovered.Where(id=>Get(id) is not null).ToArray();
            if(hot.Length>0 || recovered.Length==0)return hot;
        }
        if(DateTime.UtcNow.Ticks < Interlocked.Read(ref retryAtUtcTicks) || !await capacity.WaitAsync(0,token))return [];
        var acquired=false;
        try
        {
            acquired=inFlight.TryAdd(key,0);
            if(!acquired)return [];
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            using var http=clients.CreateClient("numa-sound-library");
            using var search=await http.GetAsync(new Uri("https://api.openverse.org/v1/audio/?license=cc0&source=freesound&page_size=8&q="+Uri.EscapeDataString(cue.Query)), HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            if(!search.IsSuccessStatusCode)
            {
                if(search.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                {
                    var delay=search.Headers.RetryAfter?.Delta?.TotalSeconds??60;
                    Interlocked.Exchange(ref retryAtUtcTicks,DateTime.UtcNow.AddSeconds(Math.Clamp(delay,15,3600)).Ticks);
                }
                Cache(key,[],TimeSpan.FromMinutes(3));
                return [];
            }
            await search.Content.LoadIntoBufferAsync(180_000,timeout.Token);
            using var json=JsonDocument.Parse(await search.Content.ReadAsByteArrayAsync(timeout.Token));
            if(!json.RootElement.TryGetProperty("results",out var results)||results.ValueKind!=JsonValueKind.Array)return [];
            var matches=new List<long>();
            foreach(var value in results.EnumerateArray())
            {
                if(matches.Count==2)break;
                if(Parse(value,cue) is not {} candidate || matches.Contains(candidate.Credit.Id))continue;
                if(Get(candidate.Credit.Id) is null)
                {
                    using var response=await http.GetAsync(candidate.Preview,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                    if(!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > MaxAudio ||
                        response.Content.Headers.ContentType?.MediaType is not ("audio/mpeg" or "audio/mp3"))continue;
                    await response.Content.LoadIntoBufferAsync(MaxAudio,timeout.Token);
                    var bytes=await response.Content.ReadAsByteArrayAsync(timeout.Token);
                    if(bytes.Length is <128 or >MaxAudio || !(bytes.AsSpan().StartsWith("ID3"u8)||bytes[0]==0xff&&(bytes[1]&0xe0)==0xe0))continue;
                    audio.Set(candidate.Credit.Id,new LibraryRecording(candidate.Credit,bytes),new MemoryCacheEntryOptions().SetSize(bytes.Length+1024).SetSlidingExpiration(TimeSpan.FromHours(4)));
                }
                matches.Add(candidate.Credit.Id);
            }
            var accepted=matches.ToArray();
            Cache(key,accepted,accepted.Length==0?TimeSpan.FromMinutes(15):TimeSpan.FromHours(2));
            return accepted;
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){Cache(key,[],TimeSpan.FromMinutes(2));return [];}
        catch(Exception ex) when(ex is HttpRequestException or IOException or JsonException or InvalidOperationException or FormatException)
        { Cache(key,[],TimeSpan.FromMinutes(2)); return []; }
        finally { if(acquired)inFlight.TryRemove(key,out _); capacity.Release(); }
    }

    private void Cache(string key,long[] ids,TimeSpan ttl)=>searches.Set(key,ids,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(ttl));

    private static Candidate? Parse(JsonElement e,LibraryCue cue)
    {
        static string Read(JsonElement e,string key)=>e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
        if(e.ValueKind!=JsonValueKind.Object || Read(e,"source")!="freesound" || Read(e,"provider")!="freesound" ||
            Read(e,"license")!="cc0"||Read(e,"license_version")!="1.0"||Read(e,"license_url")!=Cc0 ||
            !e.TryGetProperty("mature",out var mature)||mature.ValueKind!=JsonValueKind.False||Read(e,"filetype")!="mp3" ||
            !SmallInt(e,"duration",out var time) || time is <300 or >30000 || cue.Layer=="effect" && time>10000 ||
            !SmallInt(e,"filesize",out var bytes) || bytes is <128 or >MaxAudio)return null;
        var title=Read(e,"title");
        var creator=Read(e,"creator");
        if(title.Length is 0 or >200 || creator.Length is 0 or >100)return null;
        var tags=e.TryGetProperty("tags",out var listed)&&listed.ValueKind==JsonValueKind.Array
            ? listed.EnumerateArray().Where(t=>t.ValueKind==JsonValueKind.Object).Take(100).Select(t=>Read(t,"name")).ToArray() : [];
        var descriptors=title+" "+string.Join(" ",tags);
        if(Unsuitable().IsMatch(descriptors+" "+Read(e,"category")+" "+Read(e,"description")))return null;
        var terms=cue.Query.Split(' ');
        // The sound source and the action must both appear in the searchable metadata.
        var metadata=Regex.Matches(descriptors.ToLowerInvariant(),@"[a-z]+").Select(t=>Stem(t.Value)).ToHashSet(StringComparer.Ordinal);
        if(!metadata.Contains(Stem(terms[^1]))||!terms.Take(terms.Length-1).Any(t=>metadata.Contains(Stem(t))))return null;
        if(!Trusted(Read(e,"url"),"cdn.freesound.org",out var preview) ||
            !Trusted(Read(e,"foreign_landing_url"),"freesound.org",out var page))return null;
        var media=PreviewPath().Match(preview!.AbsolutePath);
        var landing=LandingPath().Match(page!.AbsolutePath);
        if(!media.Success||!landing.Success||media.Groups[1].Value!=landing.Groups[1].Value||!long.TryParse(media.Groups[1].Value,out var id))return null;
        return new(new(id,title,creator,page.AbsoluteUri,Cc0,time),preview);
    }
    private static bool Trusted(string url,string host,out Uri? uri) => Uri.TryCreate(url,UriKind.Absolute,out uri) &&
        uri.Scheme=="https" && uri.Host.Equals(host,StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Query.Length==0 && uri.Fragment.Length==0;
    private static bool SmallInt(JsonElement e,string key,out int n)
    {
        n=0;return e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetInt32(out n);
    }
    private static string Stem(string word)
    {
        if(word.Length>5 && word.EndsWith("ing",StringComparison.Ordinal))word=word[..^3];
        if(word.Length>3 && word.EndsWith('s'))word=word[..^1];
        return word.TrimEnd('e');
    }
    [GeneratedRegex(@"^/previews/[0-9]{1,6}/([0-9]{1,10})_[0-9]+-(?:hq|lq)\.mp3$")]
    private static partial Regex PreviewPath();
    [GeneratedRegex(@"^/people/[A-Za-z0-9_.~%\-]+/sounds/([0-9]{1,10})/?$")]
    private static partial Regex LandingPath();
    [GeneratedRegex(@"\b(?:music|melody|melodic|song|sung|singer|singing|speech|voice|voices|vocal|narration|dialogue|talking|spoken|words|guitar|drums|beatbox|synth|looped beat|gunshots?|weapons?|explosions?|screams?|screaming|siren|loud|deafening|distorted|clipping|jumpscare|nsfw)\b", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Unsuitable();

    public void Dispose(){audio.Dispose();searches.Dispose();capacity.Dispose();}
}
