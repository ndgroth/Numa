using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Transforms.TimeSeries;
using Numa.Intelligence;

namespace Numa.Learning;

// One-step duration forecasts are fitted on the background training loop.
// The input contains only recent time intervals in chronological order.
public static class ReadingSeries
{
    private sealed class Point
    {
        public float Duration { get; set; }
    }

    private sealed class Next
    {
        public float[] Forecast { get; set; }=[];
    }

    public static SeriesEstimate Forecast(float[] milliseconds)
    {
        if (milliseconds.Length is <24 or >64 || milliseconds.Any(t=>t is <0 or >180000 || !float.IsFinite(t)))
            return default;
        var ml=new MLContext(seed:843);
        var samples=ml.Data.LoadFromEnumerable(milliseconds.Select(t=>new Point{Duration=t}));
        var spikes=ml.Transforms.DetectIidSpike("Spike",nameof(Point.Duration),97d,16)
            .Fit(samples).Transform(samples);
        bool anomaly=spikes.GetColumn<double[]>("Spike").Last()[0]>0;
        // An exceptional final interval should reduce speculative work, not
        // inflate the next forecast. Constant sequences need no decomposition.
        if (anomaly || milliseconds.Max()-milliseconds.Min()<1) return new(null,anomaly);
        try
        {
            var fit=ml.Forecasting.ForecastBySsa(nameof(Next.Forecast),nameof(Point.Duration),
                windowSize:6,seriesLength:16,trainSize:milliseconds.Length,horizon:1,rank:2).Fit(samples);
            using var engine=fit.CreateTimeSeriesEngine<Point,Next>(ml);
            var next=engine.Predict().Forecast;
            return next is [>0 and <=180000] ? new((int)Math.Ceiling(next[0]),false) : default;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
            BadImageFormatException or TypeInitializationException or PlatformNotSupportedException or
            InvalidOperationException or ArgumentException or ArithmeticException)
        {
            // Deployments without native MKL still support the spike detector
            // and the scheduler's measured moving average.
            return default;
        }
    }
}
