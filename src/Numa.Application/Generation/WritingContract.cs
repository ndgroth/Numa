using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

// These fields deliberately cannot contain story text, actor IDs or prompts.
public sealed record WritingDiagnostic(int Attempt,string Stage,string Reason,bool Final);

public static class WritingContract
{
    internal const int MaximumCharacters = 2400;
    internal static readonly string[] LiteraryFields = ["voice","dialogue","emotion","specificity"];
    private static readonly JsonElement Narrative = Draft(false);
    private static readonly JsonElement WithSpeech = Draft(true);
    private static readonly JsonElement Verdict = Review();
    private static readonly JsonElement Connection = ConnectionSelection();
    private static readonly JsonElement Interpretation = JsonSerializer.SerializeToElement(Shape(new()
    {
        ["evidence"] = new { type = "string" }, ["approved"] = new { type = "boolean" },
        ["kind"] = new { type = "string" }, ["basis"] = new { type = "string" }
    }));

    // A provider can constrain these responses without changing the JSON
    // expected for other uses of the same prose or reasoning models.
    public static JsonElement? Schema(StoryTask task,JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return null;
        if (task == StoryTask.Prose && input.TryGetProperty("approvedOutcome",out var outcome) &&
            outcome.ValueKind == JsonValueKind.String && input.TryGetProperty("result",out _))
            return HasSpeech(outcome.GetString()!) ? WithSpeech : Narrative;
        if (task == StoryTask.Reasoning && input.TryGetProperty("candidatePassage",out _) &&
            input.TryGetProperty("resolution",out _) && input.TryGetProperty("literaryRequired",out _))
            return Verdict;
        if (task == StoryTask.Reasoning && input.TryGetProperty("passage",out _))
        {
            if (input.TryGetProperty("considerBehavior",out var flag) && flag.ValueKind == JsonValueKind.True &&
                input.TryGetProperty("candidates",out _)) return Connection;
            if (input.TryGetProperty("earlierAnchor",out _) && input.TryGetProperty("laterAnchor",out _) &&
                input.TryGetProperty("explanation",out _)) return Interpretation;
        }
        return null;
    }

    private static JsonElement ConnectionSelection()
    {
        object text = new { type="string" }, number = new { type="integer" };
        return JsonSerializer.SerializeToElement(Shape(new()
        {
            ["relation"] = new { type="string", @enum = BehaviorReading.Kinds.Concat(MemoryMatch.Relations).Append("unrelated") },
            ["candidate"] = number, ["excerpt"] = number,
            ["basis"] = new { type="string", @enum = new[] { "stated", "inferred", "none" } },
            ["earlierAnchor"] = text, ["laterAnchor"] = text, ["explanation"] = text, ["alternative"] = text
        }));
    }

    internal static bool HasSpeech(string text) => SpeechAttribution.QuotationRanges(text).Any();

    // Resolve attribution from the approved outcome first. A model hint may
    // preserve that attribution but cannot supply an unknown speaker.
    internal static SpokenQuote[] Quotations(string text,SpeakerCandidate[] cast,List<SpokenSpan>? hints = null)
    {
        // Find also recognizes dialogue introduced by a name and a colon,
        // or a dash. Preserve those lines even without quotation marks.
        var quotes = SpeechAttribution.QuotationRanges(text)
            .Select(q => new SpokenSpan(q.Start.Value,q.End.Value - q.Start.Value,""));
        return SpeechAttribution.Find(text,cast).Concat(hints ?? []).Concat(quotes)
            .DistinctBy(s => (s.Start,s.Length)).OrderBy(s => s.Start)
            .Select(s => new SpokenQuote(s.CharacterId,text.Substring(s.Start,s.Length))).ToArray();
    }

    private static object Shape(Dictionary<string,object> fields) => new
    {
        type="object",properties=fields,required=fields.Keys.ToArray(),additionalProperties=false
    };

    private static JsonElement Draft(bool speech)
    {
        // Keep the wire schema structural. Grammar engines vary in their
        // support for length and collection constraints. The writer enforces
        // those limits even on plain JSON and on provider-specific grammars.
        object text = new { type="string" };
        var fields = new Dictionary<string,object> { ["passage"]=text };
        if (speech) fields["speech"]=new { type="array",items=Shape(new()
        {
            ["characterId"]=text,["quote"]=text
        }) };
        return JsonSerializer.SerializeToElement(Shape(fields));
    }

    private static JsonElement Review()
    {
        object flag = new { type="boolean" };
        var fields = new Dictionary<string,object> { ["outcome"]=flag,["continuity"]=flag,["disclosure"]=flag };
        fields["literary"]=Shape(LiteraryFields.ToDictionary(name=>name,_=>flag));
        return JsonSerializer.SerializeToElement(Shape(fields));
    }
}
