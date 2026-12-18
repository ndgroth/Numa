namespace Numa.Web.Services;

// Meter the stored mono PCM before playback gain and expressive envelopes.
// A 10 ms variance gate ignores a DC offset. Reject isolated clicks, bridge
// single quiet frames and keep the location of the longest interior gap.
public sealed record SpeechLevels(int DurationMs, int ActiveMs, int LeadMs, int TailMs, int GapMs, int GapAtMs,
    double ActiveDb, double PeakDb, int FullScaleSamples, int LongestFlatTop)
{
    public static SpeechLevels Measure(ReadOnlySpan<short> samples)
    {
        const int frame = 240;
        if (samples.Length is 0 or > 24_000 * 60) throw new ArgumentOutOfRangeException(nameof(samples));
        var power = new double[(samples.Length + frame - 1) / frame];
        int peak = 0, clipped = 0, longest = 0, run = 0;
        for (int i = 0; i < power.Length; i++)
        {
            var window = samples.Slice(i * frame, Math.Min(frame, samples.Length - i * frame));
            long sum = 0, energy = 0;
            foreach (int value in window)
            {
                sum += value;
                energy += value * value;
                var absolute = Math.Abs(value);
                if (absolute > peak) peak = absolute;
                if (absolute >= 32767)
                {
                    clipped++;
                    longest = Math.Max(longest, ++run);
                }
                else run = 0;
            }
            double mean = (double)sum / window.Length;
            power[i] = Math.Max(0, (double)energy / window.Length - mean * mean);
        }

        // 27 dB below a typical strong frame, bounded to -65 .. -38 dBFS.
        // Partial silence and soft delivery should not set the floor too high.
        var sorted = (double[])power.Clone();
        Array.Sort(sorted);
        double threshold = Math.Clamp(sorted[(int)(.9 * sorted.Length)] * .001995, 340, 170_177);
        int start = -1, last = -1, count = 0, gap = 0, at = 0;
        double total = 0;
        for (int i = 0; i < power.Length; i++)
        {
            int votes = power[i] > threshold ? 1 : 0;
            if (i > 0 && power[i - 1] > threshold) votes++;
            if (i + 1 < power.Length && power[i + 1] > threshold) votes++;
            if (votes < 2) continue;
            if (start < 0) start = i;
            else if (i - last - 1 > gap) { gap = i - last - 1; at = last + 1; }
            last = i;
            count++;
            total += power[i];
        }
        static double Db(double power) => Math.Round(10 * Math.Log10(Math.Max(1e-12, power / (32768d * 32768))), 2);
        int duration = (samples.Length + 23) / 24;
        return new(duration, Math.Min(duration, count * 10), start < 0 ? duration : start * 10,
            last < 0 ? 0 : Math.Max(0, duration - (last + 1) * 10), gap * 10, at * 10,
            Db(total / Math.Max(1, count)), Db((double)peak * peak), clipped, longest);
    }

    public IEnumerable<string> Concerns(string delivery, bool dramaticPause = false)
    {
        bool restrained = delivery is "whisper" or "exhausted" or "gentle" or "strain" or "hesitate" or "embarrassed";
        if (LongestFlatTop >= 3 || FullScaleSamples >= 5) yield return "Probable clipping";
        else if (FullScaleSamples != 0) yield return "Full-scale peak";
        if (ActiveMs < 40) { yield return "No sustained signal"; yield break; }
        if (LeadMs > (restrained ? 900 : 600)) yield return "Long lead-in";
        if (TailMs > (restrained ? 1550 : 1100)) yield return "Long tail";
        if (GapMs > (restrained || dramaticPause ? 1500 : 900)) yield return "Long internal pause";
        if (ActiveDb < (restrained ? -43 : -36)) yield return "Very low speech level";
        if (ActiveDb > -10 && delivery != "shout") yield return "Very high speech level";
    }
}
