using Numa.Core;

namespace Numa.Web.Services;

// Small, fixed groups let unrelated editions share evidence. Do not retain a
// book id, free-form genre, language string, passage, reader or viewpoint.
internal static class PredictionDomain
{
    internal static float[] For(PublishedBook book)
    {
        var result=new float[12];
        string language=book.Book.NarrativeStyle?.Voice?.Language?.Trim().ToLowerInvariant()??"";
        var group=language switch
        {
            "english" or "en" or "en-us" or "en-gb"=>0,
            "français" or "french" or "fr"=>1,
            "spanish" or "español" or "es"=>2,
            "german" or "deutsch" or "de"=>3,
            _=>StoryEnvironment.French(book.Book)?1:4
        };
        result[group]=1;
        foreach (var value in book.Metadata.Genres.Take(8)) result[Genre(value)]=1;
        if (result.Skip(5).All(v=>v==0)) result[11]=1;
        return result;
    }

    internal static int Genre(string value)=>value.Trim().ToLowerInvariant() switch
    {
        "fantasy" or "science fiction" or "science-fiction" or "speculative fiction"=>5,
        "adventure" or "action" or "adventure fiction"=>6,
        "historical" or "historical fiction" or "history"=>7,
        "crime" or "thriller" or "mystery" or "detective fiction"=>8,
        "romance" or "drama"=>9,
        "horror" or "gothic" or "gothic fiction"=>10,
        _=>11
    };
}
