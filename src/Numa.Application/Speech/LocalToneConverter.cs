using System.Numerics;
using Microsoft.ML.OnnxRuntime;

namespace Numa.Web.Services;

// OpenVoice V2 uses 22,050 Hz mono for both reference and source recordings.
// Graph and spectrogram contract: https://huggingface.co/Miyauel/openvoice-v2-onnx
internal sealed class LocalToneConverter : IDisposable
{
    private const int MaximumSamples = 22_050 * 12;
    private const int Size = 1024;
    private const int Hop = 256;
    private const int Padding = (Size - Hop) / 2;
    private const int Bins = Size / 2 + 1;
    private const int ToneSize = 256;
    private static readonly double[] Hann = Enumerable.Range(0, Size)
        .Select(i => .5 - .5 * Math.Cos(Math.Tau * i / Size)).ToArray();
    private static readonly Complex[] Roots = Enumerable.Range(0, Size / 2)
        .Select(i => Complex.FromPolarCoordinates(1, -Math.Tau * i / Size)).ToArray();
    private static readonly int[] Reversed = BitReversedIndices();
    private readonly InferenceSession encoder;
    private readonly InferenceSession converter;

    public LocalToneConverter(string modelDirectory)
    {
        using var options = new SessionOptions
        {
            InterOpNumThreads = 1, IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount),
            EnableMemoryPattern = false
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        encoder = new InferenceSession(Path.Combine(modelDirectory, "tone_encoder.onnx"), options);
        try { converter = new InferenceSession(Path.Combine(modelDirectory, "tone_converter.onnx"), options); }
        catch
        {
            encoder.Dispose();
            throw;
        }
    }

    internal sealed record Reference(float[] Tone, double[] Bands, double Pitch);

    internal Reference Encode(float[] mono, CancellationToken token)
    {
        var spectrum=Spectrogram(mono,token);
        return new(EncodeSpectrum(spectrum,token),Energy(spectrum),MedianPitch(mono));
    }

    private static readonly int[] Centres=[125,225,370,580,870,1250,1800,2600,3800,5500,7900];

    // Breaths and laughs are poorly represented by a speech vocoder. Transfer
    // its smooth spectral envelope onto the original, retaining the transients,
    // pauses, and pitch contour of the actual nonverbal performance.
    internal string Treatment(float[] original,float[] converted,Reference target,bool lower,CancellationToken token)
    {
        var input=Energy(Spectrogram(original,token));
        var colour=Energy(Spectrogram(converted,token));
        var pitch=Math.Clamp(Math.Pow(target.Pitch/(lower ? 125 : 200),.62),.87,1.14);
        var filters=new List<string>
        {
            FormattableString.Invariant($"rubberband=pitch={pitch:F5}:formant=preserved:transients=crisp")
        };
        for (var i=0;i<Centres.Length;i++)
        {
            var change=.52*(colour[i]-input[i])+.22*(target.Bands[i]-input[i]);
            var gain=Math.Clamp(change,-5.5,5.5);
            filters.Add(FormattableString.Invariant($"equalizer=f={Centres[i]}:t=o:w=0.56:g={gain:F2}"));
        }
        return string.Join(',',filters);
    }

    private static double[] Energy(float[] spectrum)
    {
        var bands=new double[Centres.Length];
        for (int i=0;i<bands.Length;i++)
        {
            int low=(int)Math.Round(Centres[i]*.79*Size/22050);
            int high=(int)Math.Round(Centres[i]*1.26*Size/22050);
            double power=0;
            for (int start=0;start<spectrum.Length;start+=Bins)
                for (int bin=low;bin<=high;bin++) power+=spectrum[start+bin]*spectrum[start+bin];
            bands[i]=10*Math.Log10(1e-10+power/(high-low+1));
        }
        var mean=bands.Average();
        return bands.Select(x=>x-mean).ToArray();
    }

    private static double MedianPitch(float[] mono)
    {
        var pitches=new List<double>();
        for (int start=0;start+1024<mono.Length;start+=512)
        {
            var frame=mono.AsSpan(start,1024);
            double energy=0;
            foreach (var sample in frame) energy+=sample*sample;
            if (energy<.1) continue;
            double highest=.38*energy;
            var peak=0;
            for (var lag=62;lag<=284;lag++)
            {
                double correlation=0;
                for (var i=lag;i<frame.Length;i++) correlation+=frame[i]*frame[i-lag];
                if (correlation<=highest) continue;
                highest=correlation;
                peak=lag;
            }
            if (peak!=0) pitches.Add(22050d/peak);
        }
        if (pitches.Count<3) throw new InvalidDataException("Insufficient voiced reference audio.");
        pitches.Sort();
        return pitches[pitches.Count/2];
    }

    private float[] EncodeSpectrum(float[] spectrum, CancellationToken token)
    {
        using var input = OrtValue.CreateTensorValueFromMemory<float>(spectrum, [1, spectrum.Length / Bins, Bins]);
        var tone = Run(encoder, new() { ["spec_t"] = input }, "tone", ToneSize, token);
        if (tone.Length != ToneSize) throw new InvalidDataException("Invalid reference tone dimensions.");
        return tone;
    }

    public float[] Convert(float[] mono, float[] target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (target.Length != ToneSize) throw new InvalidDataException("Expected a 256-value reference tone.");
        RequireFinite(target);
        var spectrum = Spectrogram(mono, token);
        var source = EncodeSpectrum(spectrum, token);
        // The encoder reads frames first. The converter reads frequencies first.
        var frames = spectrum.Length / Bins;
        var transposed = new float[spectrum.Length];
        for (var frame = 0; frame < frames; frame++)
        {
            token.ThrowIfCancellationRequested();
            for (var bin = 0; bin < Bins; bin++)
                transposed[bin * frames + frame] = spectrum[frame * Bins + bin];
        }
        using var input = OrtValue.CreateTensorValueFromMemory<float>(transposed, [1, Bins, frames]);
        using var lengths = OrtValue.CreateTensorValueFromMemory<long>([frames], [1]);
        using var from = OrtValue.CreateTensorValueFromMemory<float>(source, [1, ToneSize, 1]);
        using var to = OrtValue.CreateTensorValueFromMemory<float>(target, [1, ToneSize, 1]);
        using var tau = OrtValue.CreateTensorValueFromMemory<float>([0f], [1]);
        return Run(converter, new()
        {
            ["spec"] = input, ["lengths"] = lengths, ["source"] = from, ["target"] = to, ["tau"] = tau
        }, "audio", MaximumSamples, token);
    }

    private static float[] Run(InferenceSession session, Dictionary<string, OrtValue> inputs, string output,
        int maximum, CancellationToken token)
    {
        using var options = new RunOptions();
        options.AddRunConfigEntry("memory.enable_memory_arena_shrinkage", "cpu:0");
        using var registration = token.Register(() => options.Terminate = true);
        token.ThrowIfCancellationRequested();
        try
        {
            using var result = session.Run(options, inputs, [output]);
            token.ThrowIfCancellationRequested();
            var data = result[0].GetTensorDataAsSpan<float>();
            if (data.IsEmpty || data.Length > maximum) throw new InvalidDataException("Invalid tone model output size.");
            RequireFinite(data);
            return data.ToArray();
        }
        catch (OnnxRuntimeException) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
    }

    private static void RequireFinite(ReadOnlySpan<float> values)
    {
        foreach (var value in values)
            if (!float.IsFinite(value)) throw new InvalidDataException("Non-finite audio or tone value.");
    }

    private static float[] Spectrogram(float[] mono, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (mono.Length is <= Padding or > MaximumSamples)
            throw new InvalidDataException("Use 385 samples to 12 seconds of 22,050 Hz mono audio.");
        RequireFinite(mono);
        // Two reflected margins add Size - Hop samples. With no further
        // centering, the last partial hop is intentionally omitted.
        var frames = mono.Length / Hop;
        var spectrum = new float[frames * Bins];
        var work = new Complex[Size];
        for (var frame = 0; frame < frames; frame++)
        {
            token.ThrowIfCancellationRequested();
            var start = frame * Hop - Padding;
            for (var i = 0; i < Size; i++)
            {
                var index = start + i;
                if (index < 0) index = -index;
                else if (index >= mono.Length) index = 2 * (mono.Length - 1) - index;
                work[Reversed[i]] = new Complex(mono[index] * Hann[i], 0);
            }
            ForwardFft(work);
            for (var bin = 0; bin < Bins; bin++)
            {
                var value = work[bin];
                var magnitude = Math.Sqrt(value.Real * value.Real + value.Imaginary * value.Imaginary + 1e-6);
                if (magnitude > float.MaxValue) throw new InvalidDataException("Audio spectrum exceeds model range.");
                spectrum[frame * Bins + bin] = (float)magnitude;
            }
        }
        return spectrum;
    }

    private static int[] BitReversedIndices()
    {
        var indices = new int[Size];
        for (var i = 1; i < Size; i++)
            indices[i] = (indices[i >> 1] >> 1) | ((i & 1) * (Size / 2));
        return indices;
    }

    // Unnormalized radix-2 transform. Input was reordered while windowing.
    private static void ForwardFft(Complex[] data)
    {
        for (var width = 2; width <= Size; width *= 2)
        {
            var half = width / 2;
            var stride = Size / width;
            for (var start = 0; start < Size; start += width)
                for (var j = 0; j < half; j++)
                {
                    var even = data[start + j];
                    var odd = data[start + j + half] * Roots[j * stride];
                    data[start + j] = even + odd;
                    data[start + j + half] = even - odd;
                }
        }
    }

    public void Dispose()
    {
        converter.Dispose();
        encoder.Dispose();
    }
}
