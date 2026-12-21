using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Numa.Web.Services;

public sealed record DiscoveredSound(long Id, string Title, string Creator, string SourcePage, string LicensePage, int DurationMs)
{
    public string Provider => OpenSoundLibrary.IsCommons(Id) ? "Wikimedia Commons" : "Freesound";
}
public sealed record LibraryRecording(DiscoveredSound Credit, byte[] Audio);

/// <summary>Resolves physical cues into short CC0 recordings. No public endpoint
/// accepts search terms or remote URLs; the playback endpoint serves only previously validated bytes.</summary>
public sealed partial class OpenSoundLibrary(IHttpClientFactory clients, IStoryMemoryRanker? ranker = null,
    bool enabled = true, bool freesound = true, bool commons = true, string? atmosphereCache = null,
    bool atmosphereDiscovery = true) : IDisposable
{
    private const int MaxAudio = 650_000;
    private const int MaxAtmosphere = 5_000_000;
    private const string ClientName = "numa-sound-library";
    public static IHttpClientBuilder RegisterClient(IServiceCollection services) =>
        services.AddHttpClient(ClientName,http=>
        {
            http.Timeout=TimeSpan.FromSeconds(7);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NumaReader/1.0");
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler
        {
            AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        });
    private const string Cc0 = "https://creativecommons.org/publicdomain/zero/1.0/";
    private readonly MemoryCache audio = new(new MemoryCacheOptions { SizeLimit = 24 * 1024 * 1024 });
    private readonly MemoryCache searches = new(new MemoryCacheOptions { SizeLimit = 256 });
    private readonly SemaphoreSlim capacity = new(3);
    private readonly ConcurrentDictionary<string,byte> inFlight = new();
    private enum Source { Freesound, Commons }
    private readonly long[] retryAtUtcTicks = new long[2];
    public bool Enabled => enabled && (freesound || commons);
    public bool DiscoverAtmospheres => Enabled && atmosphereDiscovery;
    private sealed record Candidate(DiscoveredSound Credit, Uri Preview, string Description, bool TitleMatch);

    internal long? Cached(LibraryCue cue)
    {
        if (Enabled && searches.TryGetValue(cue.Layer+"/"+cue.Query,out long[]? ids) && ids is not null)
            foreach (var id in ids) if (Get(id) is not null) return id;
        return null;
    }

    public LibraryRecording? Get(long id) => audio.TryGetValue(id,out LibraryRecording? value) ? value : null;
    public DiscoveredSound[] Credits() => audio.Keys.OfType<long>().Select(Get).OfType<LibraryRecording>()
        .Select(hit=>hit.Credit).OrderBy(c=>c.Title,StringComparer.OrdinalIgnoreCase).ToArray();

    public async Task<IReadOnlyList<long>> FindAsync(LibraryCue cue, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Enabled || cue.Layer=="atmosphere" && !DiscoverAtmospheres ||
            LibraryCue.Parse(cue.Query,cue.Layer) is not { } parsed) return [];
        cue=parsed;
        var key=cue.Layer+"/"+cue.Query;
        if (searches.TryGetValue(key,out long[]? recovered) && recovered is not null)
        {
            var hot=recovered.Where(id=>Get(id) is not null).ToArray();
            if(hot.Length>0 || recovered.Length==0)return hot;
        }
        if(!await capacity.WaitAsync(0,token))return [];
        var acquired=false;
        try
        {
            acquired=inFlight.TryAdd(key,0);
            if(!acquired)return [];
            if (cue.Layer=="atmosphere" && await RestoreAsync(cue,token) is { } restored)
            {
                Cache(key,[restored],TimeSpan.FromHours(2));
                return [restored];
            }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var http=clients.CreateClient(ClientName);
            var matches=new List<long>();
            var attempted=new HashSet<long>();
            var unavailable=new HashSet<Source>();
            foreach(var (source,terms) in SearchesFor(cue,unavailable))
            {
                token.ThrowIfCancellationRequested();
                if (matches.Count>0 || attempted.Count>=4 || timeout.IsCancellationRequested) break;
                if (unavailable.Contains(source) || CoolingDown(source)) continue;
                try
                {
                    var candidates=await SearchAsync(http,source,terms,cue,timeout.Token);
                    if (candidates is null) { unavailable.Add(source); continue; }
                    var fresh=candidates.Where(c=>!attempted.Contains(c.Credit.Id)).DistinctBy(c=>c.Credit.Id).ToArray();
                    foreach(var candidate in await RankAsync(cue,fresh,timeout.Token))
                    {
                        if(matches.Count==2 || attempted.Count>=4 || CoolingDown(source)) break;
                        attempted.Add(candidate.Credit.Id);
                        if (Get(candidate.Credit.Id) is not null || await DownloadAsync(http,candidate,source,cue,timeout.Token))
                        {
                            matches.Add(candidate.Credit.Id);
                            if (cue.Layer=="atmosphere")
                            {
                                await PersistAsync(cue,candidate,token);
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { unavailable.Add(source); }
                catch (Exception ex) when(ex is HttpRequestException or IOException or JsonException or InvalidOperationException or FormatException)
                { unavailable.Add(source); }
            }
            token.ThrowIfCancellationRequested();
            var accepted=matches.ToArray();
            var incomplete=unavailable.Count>0 || timeout.IsCancellationRequested ||
                CoolingDown(Source.Freesound) || CoolingDown(Source.Commons);
            Cache(key,accepted,accepted.Length>0 ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(incomplete ? 2 : 15));
            return accepted;
        }
        finally { if(acquired)inFlight.TryRemove(key,out _); capacity.Release(); }
    }

    private void Cache(string key,long[] ids,TimeSpan ttl)=>searches.Set(key,ids,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(ttl));

    private bool CoolingDown(Source source) => DateTime.UtcNow.Ticks < Interlocked.Read(ref retryAtUtcTicks[(int)source]);

    private IEnumerable<(Source Source,string Terms)> SearchesFor(LibraryCue cue,HashSet<Source> unavailable)
    {
        var terms=cue.SearchTerms().Take(5).ToArray();
        bool Ready(Source source) => !unavailable.Contains(source) && !CoolingDown(source) &&
            (source==Source.Freesound ? freesound : commons);
        // Try the narrow search on both indexes before alternating repairs.
        if (Ready(Source.Freesound)) yield return (Source.Freesound,terms[0]);
        if (Ready(Source.Commons)) yield return (Source.Commons,terms[0]);
        for (var i=1;i<terms.Length;i++)
        {
            if (Ready(Source.Freesound) && (!Ready(Source.Commons) || i%2==1))
                yield return (Source.Freesound,terms[i]);
            else if (Ready(Source.Commons)) yield return (Source.Commons,terms[i]);
        }
    }

    private void RespectBackoff(Source source,HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)) return;
        var now=DateTimeOffset.UtcNow;
        var retry=response.Headers.RetryAfter;
        var delay=retry?.Delta ?? retry?.Date-now ?? TimeSpan.FromMinutes(1);
        var deadline=delay>TimeSpan.FromDays(365) ? DateTime.MaxValue.Ticks :
            now.AddSeconds(Math.Max(15,delay.TotalSeconds)).UtcTicks;
        ref var slot=ref retryAtUtcTicks[(int)source];
        long prior;
        do { prior=Interlocked.Read(ref slot); }
        while (deadline>prior && Interlocked.CompareExchange(ref slot,deadline,prior)!=prior);
    }

    private async Task<Candidate[]?> SearchAsync(HttpClient http,Source source,string terms,LibraryCue original,CancellationToken token)
    {
        var url=source==Source.Commons ? CommonsSearch(terms) :
            "https://api.openverse.org/v1/audio/?license=cc0&source=freesound&page_size=8&q="+Uri.EscapeDataString(terms);
        using var search=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
        if(!search.IsSuccessStatusCode) { RespectBackoff(source,search); return null; }
        await search.Content.LoadIntoBufferAsync(180_000,token);
        using var json=JsonDocument.Parse(await search.Content.ReadAsByteArrayAsync(token));
        if(source==Source.Commons) return ParseCommons(json.RootElement,original);
        if(!json.RootElement.TryGetProperty("results",out var results)||results.ValueKind!=JsonValueKind.Array)return null;
        return results.EnumerateArray().Take(8).Select(value=>Parse(value,original)).OfType<Candidate>().ToArray();
    }

    private async Task<bool> DownloadAsync(HttpClient http,Candidate candidate,Source source,LibraryCue cue,CancellationToken token)
    {
        using var response=await http.GetAsync(candidate.Preview,HttpCompletionOption.ResponseHeadersRead,token);
        if(!response.IsSuccessStatusCode) { RespectBackoff(source,response); return false; }
        var limit=cue.Layer=="atmosphere" ? MaxAtmosphere : MaxAudio;
        if(response.Content.Headers.ContentLength>limit ||
            response.Content.Headers.ContentType?.MediaType is not ("audio/mpeg" or "audio/mp3"))return false;
        await response.Content.LoadIntoBufferAsync(limit,token);
        var bytes=await response.Content.ReadAsByteArrayAsync(token);
        if(!ValidMp3(bytes,limit))return false;
        if (cue.Layer=="atmosphere" && !LongRecording(bytes)) return false;
        audio.Set(candidate.Credit.Id,new LibraryRecording(candidate.Credit,bytes),
            new MemoryCacheEntryOptions().SetSize(bytes.Length+1024).SetSlidingExpiration(TimeSpan.FromHours(4)));
        return true;
    }

    // Use the reader's local embedding service and its pgvector cache only on
    // eligible metadata. A similarity score cannot restore a rejected result.
    private async Task<Candidate[]> RankAsync(LibraryCue cue, Candidate[] matches, CancellationToken token)
    {
        if (matches.Length<2) return matches;
        var ranks = new Dictionary<int,int>();
        if (ranker is not null)
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            // A cold shortlist needs a query embedding and a separate batch
            // of missing candidates. Both share the overall search deadline.
            budget.CancelAfter(TimeSpan.FromMilliseconds(3500));
            try
            {
                var order = await ranker.RankAsync(
                    (cue.Layer=="effect" ? "Isolated sound effect of " : "Continuous background sound of ")+cue.Query,
                    matches.Select(x=>x.Description).ToArray(),matches.Length,budget.Token);
                foreach (var index in order.Take(matches.Length))
                    if ((uint)index<matches.Length) ranks.TryAdd(index,ranks.Count);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException) { }
        }
        token.ThrowIfCancellationRequested();
        return matches.Select((hit,i)=>(hit,i)).OrderByDescending(x=>x.hit.TitleMatch)
            .ThenBy(x=>ranks.GetValueOrDefault(x.i,int.MaxValue))
            .ThenBy(x=>cue.Layer=="effect" ? x.hit.Credit.DurationMs : -x.hit.Credit.DurationMs)
            .ThenBy(x=>x.hit.Credit.Id).Select(x=>x.hit).ToArray();
    }

    private static string Read(JsonElement e,string key) =>
        e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString()! : "";

    private static bool AcceptMetadata(LibraryCue cue,string descriptors,string details)
    {
        if (Unsuitable().IsMatch(details) || cue.Query=="clock ticking" &&
            Regex.IsMatch(descriptors,@"\b(?:alarm|chime|ringing)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)) return false;
        var tokens=Tokens(descriptors);
        if (cue.Query.StartsWith("single ",StringComparison.Ordinal) &&
            (!tokens.Contains("single") || Multiple().IsMatch(details))) return false;
        return cue.Matches(tokens);
    }

    private static Candidate? Parse(JsonElement e,LibraryCue cue)
    {
        if(e.ValueKind!=JsonValueKind.Object || Read(e,"source")!="freesound" || Read(e,"provider")!="freesound" ||
            Read(e,"license")!="cc0"||Read(e,"license_version")!="1.0"||Read(e,"license_url")!=Cc0 ||
            !e.TryGetProperty("mature",out var mature)||mature.ValueKind!=JsonValueKind.False||
            Read(e,"filetype") is not ("mp3" or "wav" or "ogg" or "flac") ||
            !SmallInt(e,"duration",out var time) || time<cue.MinimumDuration || time>cue.MaximumDuration ||
            !SmallInt(e,"filesize",out var bytes) || bytes is <128 or >64_000_000)return null;
        var title=Read(e,"title");
        var creator=Read(e,"creator");
        if(title.Length is 0 or >200 || creator.Length is 0 or >100)return null;
        var tags=e.TryGetProperty("tags",out var listed)&&listed.ValueKind==JsonValueKind.Array
            ? listed.EnumerateArray().Where(t=>t.ValueKind==JsonValueKind.Object).Take(100).Select(t=>Read(t,"name")).ToArray() : [];
        var descriptors=(title+" "+string.Join(" ",tags)).Replace('_',' ').Trim();
        var details=descriptors+" "+Read(e,"category")+" "+Read(e,"description");
        if(!AcceptMetadata(cue,descriptors,details))return null;
        if(!Trusted(Read(e,"url"),"cdn.freesound.org",out var preview) ||
            !Trusted(Read(e,"foreign_landing_url"),"freesound.org",out var page))return null;
        var media=PreviewPath().Match(preview!.AbsolutePath);
        var landing=LandingPath().Match(page!.AbsolutePath);
        if(!media.Success||!landing.Success||media.Groups[1].Value!=landing.Groups[1].Value||!long.TryParse(media.Groups[1].Value,out var id))return null;
        if (id<=0) return null;
        return new(new(id,title,creator,page.AbsoluteUri,Cc0,time),preview,descriptors[..Math.Min(descriptors.Length,420)],
            cue.Matches(Tokens(title)));
    }
    private static bool Trusted(string url,string host,out Uri? uri) => Uri.TryCreate(url,UriKind.Absolute,out uri) &&
        uri.Scheme=="https" && uri.Host.Equals(host,StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Query.Length==0 && uri.Fragment.Length==0;
    private static bool SmallInt(JsonElement e,string key,out int n)
    {
        n=0;return e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetInt32(out n);
    }
    private static HashSet<string> Tokens(string text) => Regex.Matches(text.ToLowerInvariant(),@"[a-z]+")
        .Select(t=>LibraryCue.Root(t.Value)).ToHashSet(StringComparer.Ordinal);
    [GeneratedRegex(@"\b(?:sequence|multiple|double|twice|repeated|several|two|three|four|loop)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Multiple();
    [GeneratedRegex(@"^/previews/[0-9]{1,6}/([0-9]{1,10})_[0-9]+-(?:hq|lq)\.mp3$")]
    private static partial Regex PreviewPath();
    [GeneratedRegex(@"^/people/[A-Za-z0-9_.~%\-]+/sounds/([0-9]{1,10})/?$")]
    private static partial Regex LandingPath();
    [GeneratedRegex(@"\b(?:LL-Q[0-9]+|Lingua Libre|pronunciation|Wiktionary|music|melody|melodic|song|sung|singer|singing|speech|voice|voices|vocals?|narration|dialogue|talking|spoken|words|guitar|drums|beatbox|synth|looped beat|gunshots?|weapons?|explosions?|screams?|screaming|sirens?|loud|deafening|distorted|clipping|jumpscare|nsfw)\b", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Unsuitable();

    public void Dispose(){audio.Dispose();searches.Dispose();capacity.Dispose();}
}
