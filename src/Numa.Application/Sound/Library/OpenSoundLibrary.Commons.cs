using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed partial class OpenSoundLibrary
{
    // Freesound IDs have at most ten digits. Reserve a disjoint range for
    // Commons page IDs while retaining existing numeric cache and credit URLs.
    private const long CommonsOffset=10_000_000_000L;
    public static bool IsCommons(long id) => id>=CommonsOffset;
    public static string PreviewUrl(long id) => IsCommons(id)
        ? $"/sound-library/commons-{id}.mp3" : $"/sound-library/freesound-{id}.mp3";

    private static string CommonsSearch(string terms) =>
        "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2"+
        "&prop=videoinfo&viprop=url%7Csize%7Cmime%7Cmediatype%7Cderivatives%7Cextmetadata%7Cuser"+
        "&viextmetadatafilter=LicenseShortName%7CLicenseUrl%7CArtist%7CImageDescription%7CRestrictions%7CLicense"+
        "&generator=search&gsrnamespace=6&gsrlimit=8&gsrsearch="+Uri.EscapeDataString(terms+" filetype:audio");

    private static Candidate[]? ParseCommons(JsonElement root,LibraryCue cue)
    {
        if (root.ValueKind!=JsonValueKind.Object || root.TryGetProperty("error",out _)) return null;
        if (!root.TryGetProperty("query",out var query)) return root.TryGetProperty("batchcomplete",out _) ? [] : null;
        if (query.ValueKind!=JsonValueKind.Object || !query.TryGetProperty("pages",out var pages) ||
            pages.ValueKind!=JsonValueKind.Array) return null;
        return pages.EnumerateArray().Take(8).Select(p=>CommonsCandidate(p,cue)).OfType<Candidate>().ToArray();
    }

    private static Candidate? CommonsCandidate(JsonElement page,LibraryCue cue)
    {
        if (page.ValueKind!=JsonValueKind.Object || !SmallInt(page,"pageid",out var id) || id<=0 ||
            !SmallInt(page,"ns",out var ns) || ns!=6 || Read(page,"imagerepository")!="local" ||
            !page.TryGetProperty("videoinfo",out var info) || info.ValueKind!=JsonValueKind.Array ||
            info.GetArrayLength()!=1) return null;
        var audio=info[0];
        if (Read(audio,"mediatype")!="AUDIO" || Read(audio,"mime") is not ("application/ogg" or "audio/ogg" or "audio/wav" or "audio/flac" or "audio/mpeg") ||
            !SmallInt(audio,"size",out var size) || size is <128 or >64_000_000 ||
            !audio.TryGetProperty("duration",out var value) || value.ValueKind!=JsonValueKind.Number ||
            !value.TryGetDouble(out var seconds) || seconds*1000<cue.MinimumDuration ||
            seconds*1000>cue.MaximumDuration || !audio.TryGetProperty("extmetadata",out var metadata) ||
            metadata.ValueKind!=JsonValueKind.Object || !audio.TryGetProperty("derivatives",out var derivatives) ||
            derivatives.ValueKind!=JsonValueKind.Array) return null;

        string Field(string key) => metadata.TryGetProperty(key,out var item) ? Read(item,"value") : "";
        // Commons frequently uses an HTTP deed URL in the license metadata.
        // No request is made to that URL. Credits always use the HTTPS deed.
        var license=Field("LicenseUrl").Replace("http://","https://",StringComparison.Ordinal);
        if (Field("License")!="cc0" || Field("LicenseShortName")!="CC0" || Field("Restrictions").Length>0 ||
            (license!=Cc0 && license!=Cc0+"deed.en")) return null;

        var title=Read(page,"title");
        if (!title.StartsWith("File:",StringComparison.Ordinal) || title.Length is <=5 or >205 ||
            !Trusted(Read(audio,"descriptionurl"),"commons.wikimedia.org",out var landing)) return null;
        var filename=title[5..].Replace(' ','_');
        if (filename.IndexOfAny(['/','\\'])>=0 || Uri.UnescapeDataString(landing!.AbsolutePath)!="/wiki/File:"+filename)
            return null;
        var creator=PlainText(Field("Artist"));
        if (creator.Length==0) creator=Read(audio,"user").Trim();
        if (creator.Length is 0 or >100) return null;
        var name=filename.Replace('_',' ');
        var descriptors=(name+" "+PlainText(Field("ImageDescription"))).Trim();
        if (!AcceptMetadata(cue,descriptors,descriptors)) return null;
        foreach (var derivative in derivatives.EnumerateArray())
        {
            if (Read(derivative,"type")!="audio/mpeg" || Read(derivative,"transcodekey")!="mp3" ||
                !Trusted(Read(derivative,"src"),"upload.wikimedia.org",out var preview)) continue;
            var path=CommonsPreview().Match(Uri.UnescapeDataString(preview!.AbsolutePath));
            if (!path.Success || path.Groups[1].Value[0]!=path.Groups[2].Value[0] ||
                path.Groups[3].Value!=filename || path.Groups[4].Value!=filename) continue;
            return new(new(CommonsOffset+id,name,creator,landing.AbsoluteUri,Cc0,(int)Math.Round(seconds*1000)),
                preview,descriptors[..Math.Min(descriptors.Length,420)],cue.Matches(Tokens(name)));
        }
        return null;
    }

    private static string PlainText(string html) => WebUtility.HtmlDecode(
        Regex.Replace(html,"<[^>]*>"," ",RegexOptions.NonBacktracking)).Trim();

    [GeneratedRegex(@"^/wikipedia/commons/transcoded/([a-f0-9])/([a-f0-9]{2})/([^/]+)/([^/]+)\.mp3\z")]
    private static partial Regex CommonsPreview();
}
