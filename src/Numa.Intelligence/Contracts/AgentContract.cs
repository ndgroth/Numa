using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Web.Services;

namespace Numa.Intelligence;

// A role receives a bounded task sender, never credentials, a database
// connection or the authority to change the reading.
internal delegate Task<JsonElement?> AgentRequest(StoryTask task, string instruction, object input, int tokens);

internal static class AgentContract
{
    private static readonly JsonSerializerOptions Strict=new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive=false, AllowDuplicateProperties=false, MaxDepth=8,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        NumberHandling=JsonNumberHandling.Strict, RespectRequiredConstructorParameters=true, RespectNullableAnnotations=true
    };

    internal static JsonElement Object(Dictionary<string,object> fields) => JsonSerializer.SerializeToElement(new
    {
        type="object",additionalProperties=false,required=fields.Keys.ToArray(),properties=fields
    });

    internal static JsonElement Verdict(string[] keys) => Object(keys.ToDictionary(k=>k,_=>(object)new {type="boolean"}));

    internal static T? Read<T>(JsonElement? reply,int limit) where T:class
    {
        if (reply is not {ValueKind:JsonValueKind.Object} obj) return null;
        var raw=obj.GetRawText();
        if (raw.Length>limit) return null;
        try { return JsonSerializer.Deserialize<T>(raw,Strict); }
        catch (JsonException) { return null; }
    }

    internal static bool Approved(JsonElement? reply, string[] fields) =>
        reply is { ValueKind:JsonValueKind.Object } obj && obj.EnumerateObject().Count()==fields.Length &&
        fields.All(k=>obj.TryGetProperty(k,out var value) && value.ValueKind==JsonValueKind.True);

    internal static JsonElement? Schema(StoryTask task,JsonElement input)
    {
        if (task==StoryTask.Prose)
        {
            if (input.TryGetProperty("literaryDirection",out _)) return LiteraryDirector.Schema;
            if (input.TryGetProperty("characterJournal",out _)) return JournalWriter.Schema;
        }
        if (task==StoryTask.Reasoning)
        {
            if (input.TryGetProperty("literaryCheck",out _)) return LiteraryDirector.ReviewSchema;
            if (input.TryGetProperty("journalCheck",out _)) return JournalWriter.ReviewSchema;
        }
        return null;
    }
}
