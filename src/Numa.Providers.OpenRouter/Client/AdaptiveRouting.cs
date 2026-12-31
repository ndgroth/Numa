using System.Text.Json;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

// A route can only substitute an explicitly configured variant of the same
// task. No user-supplied prompt or manuscript can name a model or raise a cap.
internal static class AdaptiveRouting
{
    internal sealed record Route(ModelTaskSettings Settings,string Tier)
    {
        internal bool CanSimplify { get; init; }
    }

    internal sealed record Prices(decimal Input,decimal Output)
    {
        internal decimal Estimate(int bytes,int tokens) => ((bytes+1024)*Input + tokens*Output)/1_000_000m;
        internal static Prices For(StoryTask task) => task switch
        {
            StoryTask.ActionSelection => new(2m,10m),
            StoryTask.Reasoning => new(8m,40m),
            _ => new(5m,25m)
        };
    }

    internal sealed record Alternate(ModelTaskSettings Settings,Prices Prices,int DeadlineMs,int PrimaryMs,int ExpectedMs);

    private static bool Price(string? text,out decimal value) =>
        decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value) && value>=0;

    internal static bool ValidModel(string model) =>
        model.All(c=>char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '-' or '.' or ':');

    internal static decimal EditorialBudget(IConfiguration config)
    {
        var root=config.GetSection("Numa:Ai:Adaptive");
        return bool.TryParse(root["Enabled"],out var enabled) && enabled &&
            bool.TryParse(root["LiteraryAnalysis"],out var literary) && literary &&
            Price(root["Editorial:MaximumUsd"],out var maximum) ? maximum : 0m;
    }

    internal sealed record Specialist(StoryTask Task,string Model,string? Effort,Prices Prices,decimal MaximumUsd,int DeadlineMs);

    // A second opinion may never silently resolve to the original model.
    // Malformed optional settings leave the ordinary import route available.
    internal static Specialist? Editorial(IConfiguration config,StoryTask task,int timeoutSeconds)
    {
        var budget=EditorialBudget(config);
        if (budget<=0 || task is not (StoryTask.Prose or StoryTask.Reasoning)) return null;
        var root=config.GetSection("Numa:Ai:Adaptive");
        var settings=root.GetSection($"{task}:Specialist");
        var model=settings["Model"]?.Trim();
        var effort=settings["ReasoningEffort"]?.Trim();
        var deadline=timeoutSeconds*1000;
        if (root["TargetMs"] is {} latency)
        {
            if (!int.TryParse(latency,out int target)) return null;
            deadline=Math.Min(deadline,target);
        }
        var ceiling=Prices.For(task);
        if (model is not {Length:>0 and <=180} || !ValidModel(model) ||
            effort is not (null or "none" or "minimal" or "low" or "medium" or "high" or "xhigh") ||
            model.Equals(root["Reasoning:Fast:Model"]?.Trim(),StringComparison.OrdinalIgnoreCase) ||
            model.Equals(root["Reasoning:Deep:Model"]?.Trim(),StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(settings["ExpectedMs"],out var expected) || expected<=0 || expected>deadline ||
            !Price(root["TargetUsd"],out var limit) || limit<=0 ||
            !Price(settings["InputPerMillion"],out var input) || input>ceiling.Input ||
            !Price(settings["OutputPerMillion"],out var output) || output>ceiling.Output ||
            input+output==0) return null;
        return new(task,model,effort,new(input,output),Math.Min(limit,budget),deadline);
    }

    internal static ModelTaskSettings? AdultText(StoryTask task,ModelTaskSettings primary)
    {
        if (task is not (StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection) ||
            string.IsNullOrWhiteSpace(primary.Model) ||
            primary.AdultModel is not {Length:>0 and <=200} model ||
            model.Equals(primary.Model.Trim(),StringComparison.OrdinalIgnoreCase) ||
            !ValidModel(model) ||
            primary.AdultReasoningEffort is not (null or "none" or "minimal" or "low" or "medium" or "high" or "xhigh"))
            return null;
        return new(model,primary.AdultReasoningEffort,null);
    }

    // The operator can assign a separate model for a declined fiction request.
    // It competes for the same single retry as the availability fallback.
    internal static Alternate? ForFiction(IConfiguration config,StoryTask task,ModelTaskSettings primary,
        int inputBytes,int outputTokens,int timeoutSeconds)
    {
        if (AdultText(task,primary) is not {} selected) return null;

        var prices=Prices.For(task);
        int deadline=timeoutSeconds*1000;
        var root=config.GetSection("Numa:Ai:Adaptive");
        if(root.GetValue("Enabled",false))
        {
            deadline=Math.Min(deadline,root.GetValue("TargetMs",deadline));
            if(root.GetValue<decimal?>("TargetUsd") is {} maximum && 2*prices.Estimate(inputBytes,outputTokens)>maximum)
                return null;
        }
        // A refusal is explicit. Never cut the first generation short to force a switch.
        return deadline>0 ? new(selected,prices,deadline,deadline,0) : null;
    }

    // Both requests must fit the declared budget at their price ceilings. The
    // alternate is selected by the operator, never from a provider response.
    internal static Alternate? Fallback(IConfiguration config,StoryTask task,ModelTaskSettings primary,
        int inputBytes,int outputTokens,int timeoutSeconds)
    {
        var root=config.GetSection("Numa:Ai:Adaptive");
        if (task is not (StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection) ||
            !bool.TryParse(root["Enabled"],out var enabled) || !enabled) return null;
        var settings=root.GetSection($"{task}:Fallback");
        var model=settings["Model"]?.Trim();
        var effort=settings["ReasoningEffort"]?.Trim() ?? primary.ReasoningEffort;
        if (model is not { Length: >0 and <=180 } || model.Equals(primary.Model?.Trim(),StringComparison.OrdinalIgnoreCase) ||
            !ValidModel(model) ||
            effort is not (null or "none" or "minimal" or "low" or "medium" or "high" or "xhigh") ||
            !int.TryParse(root["TargetMs"],out var target) || target <= 0 ||
            !int.TryParse(settings["ExpectedMs"],out var expected) || expected<=0 ||
            !Price(root["TargetUsd"],out var budget) || !Price(settings["InputPerMillion"],out var input) ||
            !Price(settings["OutputPerMillion"],out var output)) return null;
        var deadline = Math.Min(target,timeoutSeconds*1000);
        var primaryMs = Math.Min(deadline/2,deadline-expected);
        if (settings["PrimaryMs"] is { } limit && !int.TryParse(limit,out primaryMs)) return null;
        var maximum=Prices.For(task);
        var prices=new Prices(input,output);
        if (primaryMs<=0 || primaryMs>deadline-expected || input>maximum.Input || output>maximum.Output ||
            maximum.Estimate(inputBytes,outputTokens)+prices.Estimate(inputBytes,outputTokens)>budget) return null;
        return new(primary with { Model=model,ReasoningEffort=effort },prices,deadline,primaryMs,expected);
    }

    internal static Route Choose(IConfiguration config,StoryTask task,ModelTaskSettings preferred,
        string inputJson,int inputBytes,int outputTokens,int timeoutSeconds)
    {
        var standard = new Route(preferred,"preferred");
        var root=config.GetSection("Numa:Ai:Adaptive");
        if (task is not (StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection) ||
            !root.GetValue("Enabled",false)) return standard;
        using var document=JsonDocument.Parse(inputJson);
        var input=document.RootElement;
        if (input.ValueKind!=JsonValueKind.Object) return standard;
        bool Supplied(string key) => input.TryGetProperty(key,out var value) && value.ValueKind!=JsonValueKind.Null;
        int Size(string key) => input.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.Array ?
            value.GetArrayLength() : 0;
        var sensitive=Supplied("candidatePassage") || Supplied("proposedReply") || Supplied("operation") ||
            Supplied("activeCommitment") || Supplied("proposed") || Supplied("context") && Supplied("choices") ||
            Size("operations")>0;
        var complex=sensitive || inputBytes>=12*1024 || Size("choices")>12 || Size("situations")>5;
        var simple=!complex && inputBytes<=4096 && outputTokens<=1200 && Size("choices")<=6;
        if (!complex && !simple) return standard;
        var route=Tier(root,task,preferred,complex ? "Deep" : "Fast",inputBytes,outputTokens,timeoutSeconds);
        return route with { CanSimplify=route.Tier=="Deep" && !sensitive };
    }

    // Both arms are pre-authorised tiers of the same task. Sensitive evidence
    // retains its Deep route even when a smaller model performs well elsewhere.
    internal static (Alternate Route, Prices Original, bool Fast)? Competitor(IConfiguration config,
        StoryTask task,Route chosen,int inputBytes,int outputTokens,int timeoutSeconds)
    {
        if (chosen.Tier!="Fast" && !chosen.CanSimplify) return null;
        var root=config.GetSection("Numa:Ai:Adaptive");
        var tier=chosen.CanSimplify ? "Fast" : "Deep";
        var current=root.GetSection($"{task}:{chosen.Tier}");
        var next=root.GetSection($"{task}:{tier}");
        if (!int.TryParse(root["TargetMs"],out var target) || target<=0 ||
            !Price(root["TargetUsd"],out var budget) || budget<=0 ||
            !Price(current["InputPerMillion"],out var input) || !Price(current["OutputPerMillion"],out var output) ||
            !Price(next["InputPerMillion"],out var nextInput) || !Price(next["OutputPerMillion"],out var nextOutput) ||
            !int.TryParse(next["ExpectedMs"],out var expected)) return null;
        var ceiling=Prices.For(task);
        var original=new Prices(Math.Min(input,ceiling.Input),Math.Min(output,ceiling.Output));
        if (nextInput>original.Input || nextOutput>original.Output || nextInput+nextOutput==0) return null;
        var option=Tier(root,task,chosen.Settings,tier,inputBytes,outputTokens,timeoutSeconds);
        if (option.Tier!=tier || !ValidModel(option.Settings.Model) ||
            option.Settings.Model.Equals(chosen.Settings.Model,StringComparison.OrdinalIgnoreCase)) return null;
        return (new(option.Settings,new(nextInput,nextOutput),Math.Min(target,timeoutSeconds*1000),0,expected),
            original,chosen.CanSimplify);
    }

    // The server selects the stage. A long passage still belongs on the extraction
    // route and a short disputed disclosure still deserves the configured review.
    internal static (Route Route, Prices Prices)? Literary(IConfiguration config, ModelTaskSettings preferred,
        bool critique, int inputBytes, int outputTokens, int timeoutSeconds)
    {
        var root = config.GetSection("Numa:Ai:Adaptive");
        if (!root.GetValue("Enabled",false) || !root.GetValue("LiteraryAnalysis",false) ||
            root.GetValue<decimal?>("TargetUsd") is not > 0) return null;
        var route = Tier(root,StoryTask.Reasoning,preferred,critique ? "Deep" : "Fast",inputBytes,outputTokens,timeoutSeconds);
        if (route.Tier == "preferred") return null;
        var rates = root.GetSection($"Reasoning:{route.Tier}");
        var prices = new Prices(rates.GetValue<decimal>("InputPerMillion"),rates.GetValue<decimal>("OutputPerMillion"));
        var normal = Prices.For(StoryTask.Reasoning);
        if (prices.Input > normal.Input || prices.Output > normal.Output) return null;
        return (route,prices);
    }

    private static Route Tier(IConfigurationSection root, StoryTask task, ModelTaskSettings preferred, string tier,
        int inputBytes,int outputTokens,int timeoutSeconds)
    {
        var standard = new Route(preferred,"preferred");
        var section=root.GetSection($"{task}:{tier}");
        if (!section.Exists()) return standard;
        var model=section["Model"]?.Trim();
        if (string.IsNullOrEmpty(model)) model=preferred.Model;
        var effort=section["ReasoningEffort"]?.Trim() ?? preferred.ReasoningEffort;
        var ceiling=Math.Min(timeoutSeconds*1000,root.GetValue("TargetMs",timeoutSeconds*1000));
        var latency=section.GetValue<int?>("ExpectedMs");
        var inputRate=section.GetValue<decimal?>("InputPerMillion");
        var outputRate=section.GetValue<decimal?>("OutputPerMillion");
        var maximum=root.GetValue<decimal?>("TargetUsd");
        if (model.Length is 0 or > 180 || model.Any(char.IsWhiteSpace) || model.Any(char.IsControl) ||
            effort is not (null or "none" or "minimal" or "low" or "medium" or "high" or "xhigh") ||
            latency<=0 || latency>ceiling || root["TargetMs"]!=null && latency==null ||
            inputRate is <0 or >100000 || outputRate is <0 or >100000 ||
            maximum!=null && (inputRate==null || outputRate==null ||
                (inputRate*(inputBytes+1024)+outputRate*outputTokens)/1000000m > maximum))
            return standard;
        return new(preferred with { Model=model,ReasoningEffort=effort },tier);
    }
}
