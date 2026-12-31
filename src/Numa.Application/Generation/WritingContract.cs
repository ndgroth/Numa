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
    private static readonly JsonElement ExchangeScores = Observations(false);
    private static readonly JsonElement ConductScores = Observations(true);
    private static readonly JsonElement ReplyApproval = JsonSerializer.SerializeToElement(Shape(new()
        { ["approved"]=new { type="boolean" } }));
    private static readonly JsonElement ReplyWording = JsonSerializer.SerializeToElement(Shape(new()
        { ["reply"]=new { type="string" } }));
    private static readonly JsonElement[] ReplySelections = Enumerable.Range(2,3).Select(count=>
        JsonSerializer.SerializeToElement(Shape(new()
            { ["choice"]=new { type="integer",@enum=Enumerable.Range(1,count) } }))).ToArray();
    private static readonly JsonElement Interpretation = JsonSerializer.SerializeToElement(Shape(new()
    {
        ["evidence"] = new { type = "string" }, ["approved"] = new { type = "boolean" },
        ["kind"] = new { type = "string" }, ["basis"] = new { type = "string" }
    }));

    // Reserve room for the schema, response, and chat template on the smaller
    // CPU worker. Larger inputs stay on the reader without any truncation.
    public static bool Classification(string instruction,JsonElement input,int tokens) =>
        tokens is >0 and <=650 && input.ValueKind==JsonValueKind.Object &&
        (input.TryGetProperty("deliveredExchange",out _) || input.TryGetProperty("deliveredConduct",out _) ||
            input.TryGetProperty("considerBehavior",out var flag) && flag.ValueKind==JsonValueKind.True &&
            input.TryGetProperty("candidates",out _) && input.TryGetProperty("passage",out _)) &&
        System.Text.Encoding.UTF8.GetByteCount(instruction)+System.Text.Encoding.UTF8.GetByteCount(input.GetRawText())<=8192;

    // A provider can constrain these responses without changing the JSON
    // expected for other uses of the same prose or reasoning models.
    public static JsonElement? Schema(StoryTask task,JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return null;
        if (AgentContract.Schema(task,input) is { } agent) return agent;
        if (task == StoryTask.Reasoning && input.TryGetProperty("deliveredExchange", out _)) return ExchangeScores;
        if (task == StoryTask.Reasoning && input.TryGetProperty("deliveredConduct", out _)) return ConductScores;
        if (input.TryGetProperty("reachedPassage",out _))
            return task switch
            {
                StoryTask.Prose => PassageReconciliation.ProposalSchema,
                StoryTask.Reasoning => PassageReconciliation.ReviewSchema,
                _ => null
            };
        if (ReplySelection(task,input))
            return task==StoryTask.Reasoning ? ReplyApproval :
                input.TryGetProperty("referenceReply",out _) ? ReplyWording :
                ReplySelections[input.GetProperty("replyChoices").GetArrayLength()-2];
        if (task == StoryTask.Prose && input.TryGetProperty("approvedOutcome",out var outcome) &&
            outcome.ValueKind == JsonValueKind.String && input.TryGetProperty("result",out _))
        {
            if (HasSpeech(outcome.GetString()!)) return WithSpeech;
            if (input.TryGetProperty("availableConsultations",out var options) &&
                options.ValueKind==JsonValueKind.Array && options.GetArrayLength() is >0 and <=4 &&
                options.EnumerateArray().All(item=>item.ValueKind==JsonValueKind.String &&
                    item.GetString() is "memory" or "continuity" or "character" or "direction"))
            {
                var question=Shape(new() { ["ask"]=new { type="string",@enum=options } });
                return JsonSerializer.SerializeToElement(Shape(new()
                {
                    ["passage"]=new { anyOf=new object[] { new {type="string"},question } }
                }));
            }
            return Narrative;
        }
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

    // Both halves of a selection or composition have a local fallback. Recognise
    // their envelope even for models that only support ordinary JSON.
    public static bool ReplySelection(StoryTask task,object input) =>
        input is JsonElement { ValueKind:JsonValueKind.Object } data &&
        data.TryGetProperty("context",out var context) && context.ValueKind==JsonValueKind.Object &&
        context.TryGetProperty("heardRequest",out var heard) && heard.ValueKind==JsonValueKind.String &&
        context.TryGetProperty("reportedSpeech",out var reported) && reported.ValueKind is JsonValueKind.True or JsonValueKind.False &&
        (task==StoryTask.Prose && data.TryGetProperty("referenceReply",out var reference) &&
            reference.ValueKind==JsonValueKind.String ||
         task==StoryTask.Prose && data.TryGetProperty("replyChoices",out var choices) &&
            choices.ValueKind==JsonValueKind.Array && choices.GetArrayLength() is >=2 and <=4 ||
         task==StoryTask.Reasoning && data.TryGetProperty("referenceReply",out _) && data.TryGetProperty("selectedReply",out _));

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

    private static JsonElement Observations(bool conduct)
    {
        var fields = new Dictionary<string, object>
        {
            ["trait"] = new { type = "string", @enum = CommittedProfileReader.Traits },
            ["value"] = new { type = "integer", minimum = 0, maximum = 100 },
            ["confidence"] = new { type = "integer", minimum = 1, maximum = 100 }
        };
        if (conduct)
        {
            fields["performer"] = new { type = "string", minLength = 1, maxLength = 120 };
            fields["line"] = new { type = "integer", minimum = 1, maximum = 16 };
        }
        else
        {
            fields["isReply"] = new { type = "boolean" };
            fields["evidence"] = new { type = "string", minLength = 1, maxLength = 160 };
        }
        return JsonSerializer.SerializeToElement(Shape(new()
        {
            ["scores"] = new { type = "array", maxItems = conduct ? 3 : 4, items = Shape(fields) }
        }));
    }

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
