using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Numa.BookStudio;

// Training stays in the development tool. A deployed model contains only coefficients.
internal sealed record LinearModel(int Version, string Task, float[] Weights, float Bias,
    float MinimumScore, float MinimumLead)
{
    internal static LinearModel? Load(IConfiguration config, ILogger logger, string setting, string task, int dimensions)
    {
        if (config[setting] is not { Length: >0 } path) return null;
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length is > 0 and <= 4096 &&
                JsonSerializer.Deserialize<LinearModel>(stream, JsonSerializerOptions.Web) is { } model &&
                model.IsValid(task, dimensions))
                return model;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            logger.LogWarning(ex, "Local model for {Task} could not be loaded.", task);
            return null;
        }
        logger.LogWarning("Local model for {Task} has an incompatible format.", task);
        return null;
    }

    internal bool IsValid(string task, int dimensions) =>
        Version == 1 && Task == task && Weights is not null && Weights.Length == dimensions &&
        Weights.All(float.IsFinite) && float.IsFinite(Bias) && float.IsFinite(MinimumScore) &&
        float.IsFinite(MinimumLead) && MinimumLead >= 0;

    internal float Score(ReadOnlySpan<float> features)
    {
        var score = Bias;
        for (var i = 0; i < Weights.Length; i++)
            score += Weights[i] * features[i];
        return score;
    }
}
