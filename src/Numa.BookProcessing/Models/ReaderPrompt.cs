using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Numa.BookStudio;

// Only the documented optional context of an action draft has omission
// semantics. Keep the approved result, ordered evidence and every other
// contract intact, including empty inventories and explicit negative facts.
internal static class ReaderPrompt
{
    internal static string Serialize(object input,JsonSerializerOptions wire)
    {
        if (input is not JsonElement { ValueKind:JsonValueKind.Object } root)
            return JsonSerializer.Serialize(input,wire);
        bool review = root.TryGetProperty("candidatePassage",out _) && root.TryGetProperty("literaryRequired",out _);
        var frame = root;
        if (review && !root.TryGetProperty("resolution",out frame) || frame.ValueKind != JsonValueKind.Object ||
            !frame.TryGetProperty("approvedOutcome",out var outcome) || outcome.ValueKind != JsonValueKind.String ||
            !frame.TryGetProperty("result",out var result) || result.ValueKind != JsonValueKind.Object)
            return JsonSerializer.Serialize(input,wire);

        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer,new() { Encoder=wire.Encoder });
        if (review)
        {
            writer.WriteStartObject();
            foreach (var field in root.EnumerateObject())
            {
                if (!field.NameEquals("resolution")) { field.WriteTo(writer); continue; }
                writer.WritePropertyName(field.Name);
                Context(writer,field.Value);
            }
            writer.WriteEndObject();
        }
        else Context(writer,frame);
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void Context(Utf8JsonWriter writer,JsonElement frame)
    {
        writer.WriteStartObject();
        foreach (var field in frame.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Null && field.Name is
                "currentPublishedPassage" or "sceneFocus" or "environment" or "capabilities" or "senses") continue;
            if (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() == 0 &&
                field.Name is "storyBeats" or "traits" or "context" or "known" or "situations" or "memories" or "beliefs")
                continue;
            field.WriteTo(writer);
        }
        writer.WriteEndObject();
    }
}
