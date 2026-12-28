using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed partial class OpenRouterClient
{
    private sealed record ExpansionRoutes(ModelTaskSettings Writer,ModelTaskSettings Reviewer,int DeadlineMs,
        decimal? MaximumUsd,decimal? Temperature);
    // Keep an in-progress metered turn on one pair if the model catalogue
    // refreshes between generation and its independent assessment.
    private readonly ConditionalWeakTable<AiCreditAccess.Authorization,ExpansionRoutes> expansionRoutes=new();

    private static bool FixedTextModel(ModelTaskSettings row)
    {
        // AdultText has already checked the identifier alphabet. Require a
        // concrete namespace/model pair, excluding routing aliases and suffixes.
        return !row.Model.Contains(':') && row.Model.Split('/') is [var owner,var name] &&
            owner.Length>0 && name.Length>0 && char.IsAsciiLetterOrDigit(owner[0]) &&
            char.IsAsciiLetterOrDigit(name[0]) && !owner.Equals("openrouter",StringComparison.OrdinalIgnoreCase);
    }

    private bool ExpansionConfigured(bool treatment=false)
    {
        bool Structured(StoryTask task)
        {
            var value=config[$"Numa:Ai:Tasks:{task}:StructuredWriting"] ?? config["Numa:Ai:StructuredWriting"];
            return value==null || bool.TryParse(value,out var enabled) && enabled;
        }
        return configured && apiKey!=null && !ReportPaymentFailure && !WorldRepair && !FocusedReview &&
            !LiteraryCritique.HasValue && Editorial==null && endpoint==DefaultEndpoint &&
            (creditAccess==null || creditStore!=null) &&
            bool.TryParse(config[treatment ? "Numa:Ai:Treatments:Enabled" : "Numa:Ai:Expansion:Enabled"],out var enabled) && enabled &&
            Structured(StoryTask.Prose) && Structured(StoryTask.Reasoning);
    }

    private async Task<ExpansionRoutes?> GetExpansionRoutesAsync(CancellationToken token,bool treatment=false)
    {
        if (!ExpansionConfigured(treatment)) return null;
        var adaptive=config.GetSection("Numa:Ai:Adaptive");
        int deadline=timeoutSeconds*1000;
        decimal? maximum=null;
        if (adaptive["Enabled"] is {} setting)
        {
            if (!bool.TryParse(setting,out bool enabled)) return null;
            if (enabled && adaptive["TargetMs"] is {} ms)
            {
                if (!int.TryParse(ms,out var target) || target<=0) return null;
                deadline=Math.Min(deadline,target);
            }
            if (enabled && adaptive["TargetUsd"] is {} amount)
            {
                if (!decimal.TryParse(amount,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,
                    out var budget) || budget<AdaptiveRouting.Prices.For(StoryTask.Reasoning).Estimate(0,1))
                    return null;
                maximum=budget;
            }
        }

        decimal? temperature=null;
        if (treatment)
        {
            var limits=config.GetSection("Numa:Ai:Treatments");
            if (limits["DeadlineMs"] is {} duration)
            {
                if (!int.TryParse(duration,out int ms) || ms<1) return null;
                deadline=Math.Min(deadline,ms);
            }
            if (limits["MaximumUsd"] is {} price)
            {
                if (!decimal.TryParse(price,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount) ||
                    amount<=0) return null;
                maximum=maximum.HasValue ? Math.Min(maximum.Value,amount) : amount;
            }
            if (limits["Temperature"] is {} sampling)
            {
                if (!decimal.TryParse(sampling,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) ||
                    value is <0 or >1) return null;
                temperature=value;
            }
        }

        async Task<ModelTaskSettings?> SelectAsync(StoryTask task)
        {
            var row=await models.GetAsync(task,token);
            if (treatment)
            {
                var name=(config[$"Numa:Ai:Treatments:{task}"] ?? row.Model).Trim();
                var primary=new ModelTaskSettings(name,row.ReasoningEffort,null);
                return name.Length is >0 and <=180 && AdaptiveRouting.ValidModel(name) && FixedTextModel(primary)
                    ? primary : null;
            }
            return row is { AdultImageQuality:null,ImageQuality:null } &&
                AdaptiveRouting.AdultText(task,row) is {} selected && FixedTextModel(selected) ? selected : null;
        }
        var writer=await SelectAsync(StoryTask.Prose);
        if (writer==null || await SelectAsync(StoryTask.Reasoning) is not {} reviewer ||
            writer.Model.Equals(reviewer.Model,StringComparison.OrdinalIgnoreCase)) return null;
        token.ThrowIfCancellationRequested();
        return new(writer,reviewer,deadline,maximum,temperature);
    }

    // Configuration only. No provider probe, credit hold or story input.
    public async Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try { return await GetExpansionRoutesAsync(timeout.Token)!=null; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is DbException or IOException or InvalidOperationException or
            KeyNotFoundException or TimeoutException or FormatException) { return false; }
    }

    public Task<JsonElement?> AskExpansionAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,CancellationToken cancellationToken=default) =>
        AskReviewedAsync(task,instruction,input,schema,maxTokens,false,cancellationToken);

    public Task<JsonElement?> AskTreatmentAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,CancellationToken cancellationToken=default) =>
        AskReviewedAsync(task,instruction,input,schema,maxTokens,true,cancellationToken);

    private Task<JsonElement?> AskReviewedAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,bool treatment,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (task is not (StoryTask.Prose or StoryTask.Reasoning) || !ExpansionConfigured(treatment) ||
            creditAccess!=null && creditAccess.Current is not {UploadClaimToken:null,ReadingId:not null,ReadingLimitCents:>0} ||
            input==null || string.IsNullOrWhiteSpace(instruction) ||
            maxTokens is <1 or >4096 || !ExpansionShape(task,schema))
            return Task.FromResult<JsonElement?>(null);
        return AskCoreAsync(task,instruction,input,maxTokens,false,cancellationToken,schema,expansion:true,treatment:treatment);
    }

    // The expansion contracts use closed objects containing text or boolean
    // flags. Application checks still decide whether the actual words and
    // verdict are acceptable. A negative flag is a valid provider response.
    private static bool ExpansionShape(StoryTask task,JsonElement schema,JsonElement? response=null)
    {
        if (schema.ValueKind!=JsonValueKind.Object ||
            !schema.TryGetProperty("type",out var type) || type.ValueKind!=JsonValueKind.String ||
            type.GetString()!="object" || !schema.TryGetProperty("properties",out var properties) ||
            properties.ValueKind!=JsonValueKind.Object ||
            !schema.TryGetProperty("required",out var required) || required.ValueKind!=JsonValueKind.Array ||
            required.GetArrayLength()==0 || required.GetArrayLength()!=properties.EnumerateObject().Count() ||
            task==StoryTask.Prose && required.GetArrayLength()!=1 ||
            !schema.TryGetProperty("additionalProperties",out var extra) || extra.ValueKind!=JsonValueKind.False)
            return false;
        if (response is {} reply && (reply.ValueKind!=JsonValueKind.Object ||
            reply.EnumerateObject().Count()!=required.GetArrayLength())) return false;
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in required.EnumerateArray())
        {
            if (key.ValueKind!=JsonValueKind.String || key.GetString() is not {Length:>0} name ||
                !names.Add(name) || !properties.TryGetProperty(name,out var field) || field.ValueKind!=JsonValueKind.Object ||
                !field.TryGetProperty("type",out var kind) || kind.ValueKind!=JsonValueKind.String ||
                kind.GetString()!=(task==StoryTask.Prose ? "string" : "boolean")) return false;
            if (response is not {} data) continue;
            if (!data.TryGetProperty(name,out var value)) return false;
            if (kind.GetString()=="boolean")
            {
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
            }
            else if (value.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()) ||
                FictionRefusal.IsProviderMessage(value.GetString()!)) return false;
        }
        return true;
    }
}
