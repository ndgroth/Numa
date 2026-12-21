namespace Numa.Foley;

// Numa counts attempted ElevenLabs effects in a UTC calendar month. The
// provider's billing cycle and other applications' usage are independent.
public sealed record SoundBudget(int? Limit, int Spent)
{
    public static int Estimate(int seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        // https://elevenlabs.io/docs/overview/capabilities/sound-effects
        return checked(seconds * 40);
    }
}

public interface ISoundBudget
{
    Task<SoundBudget> GetBudgetAsync(CancellationToken token);
    Task SetBudgetAsync(int? limit, CancellationToken token);
    Task<bool> TrySpendAsync(int credits, CancellationToken token);
}
