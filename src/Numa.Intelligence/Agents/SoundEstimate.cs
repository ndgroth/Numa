namespace Numa.Intelligence;

// Metadata only. Word is the absolute zero-based onset in the displayed moment.
// A null word is an entry cue or a continuing bed. Gaps are seconds.
public sealed record SoundPlacement(string Cue,string Kind,string Repeat,int? Word,int Pulses,double Gain,
    double MinRate,double MaxRate,double? MinGap,double? MaxGap,string Action,string Reason)
{
    public int Tracks { get; init; }
    public double? Pan { get; init; }
    public double? ToPan { get; init; }
    public double? Metres { get; init; }
    public double? ToMetres { get; init; }
    public bool Texture { get; init; }
}

public sealed record SoundEstimate(int Chapter,int Layers,int Loops,int Missing,int Adjustments,int Overlaps,
    bool Truncated,IReadOnlyList<SoundPlacement> Placements);
