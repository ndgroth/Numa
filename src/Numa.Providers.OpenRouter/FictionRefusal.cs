using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

internal static partial class FictionRefusal
{
    internal const string Reason="model-refusal";

    // Match a model declining a writing task, never the reader's input. A
    // character saying no or a reviewer returning a negative verdict is valid.
    internal static bool IsProviderMessage(string content)
    {
        if(content.Length is 0 or >2048)return false;
        var line=content.TrimStart();
        if(line.Length==0 || !char.IsLetter(line[0]))return false;
        return DeclinedWriting().IsMatch(line.Replace('’','\''));
    }

    [GeneratedRegex(@"^(?:(?:sorry|i'm sorry|i am sorry|i apologize|unfortunately)[,!. ]+)?(?:but )?(?:as an ai(?: language model)?[, ]+)?(?:(?:i (?:can(?:not|'t)|won't|am unable to)|i'm unable to) (?:write|generate|produce|provide|create|continue|fulfill|assist with|help with|comply with)\b[^\r\n]{0,135}\b(?:explicit|sexual|adult|nsfw|erotic|pornographic|graphic|mature)\b|(?:(?:je suis )?désolée?[,!. ]+)?(?:mais )?je ne peux pas (?:écrire|rédiger|générer|créer|fournir|continuer|produire)\b[^\r\n]{0,135}\b(?:explicites?|sexuel(?:le)?s?|adultes?|nsfw|érotiques?|pornographiques?)\b)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex DeclinedWriting();

    internal static bool IsEnvelope(JsonElement payload)
    {
        if(payload.ValueKind!=JsonValueKind.Object)return false;
        var fields=payload.EnumerateObject();
        if(!fields.MoveNext())return false;
        var field=fields.Current;
        if(fields.MoveNext() || field.Value.ValueKind!=JsonValueKind.String)return false;
        var message=field.Value.GetString()!;
        return field.Name=="refusal" && !string.IsNullOrWhiteSpace(message) ||
            field.Name is "passage" or "message" or "error" && IsProviderMessage(message);
    }
}
