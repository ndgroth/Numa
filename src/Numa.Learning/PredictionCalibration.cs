using Numa.Intelligence;

namespace Numa.Learning;

internal static class PredictionCalibration
{
    // Fit a positive-slope sigmoid on a later slice of training history.
    // Preserve the model's order and keep validation and test labels unseen.
    internal static PredictionModel? Calibrate(PredictionModel model, PredictionSample[] rows)
    {
        if (rows.Length == 0 || PredictionSchema.Continuous(model.Task)) return null;
        var points = rows.Select(row => (X: model.RawScore(row.Features), Y: row.Label)).ToArray();
        var positives = points.Count(p => p.Y == 1);
        if (positives < 2 || points.Length - positives < 2) return null;
        double mean = points.Average(p => p.X);
        double sd = Math.Sqrt(points.Average(p => (p.X - mean) * (p.X - mean)));
        if (sd < 1e-5) return null;
        double a = 0, b = Math.Log((double)positives / (points.Length - positives));
        // Damped Newton updates with an L2 penalty keep separable samples finite.
        for (int step = 0; step < 15; step++)
        {
            double da = a, db = 0, aa = 1, ab = 0, bb = 1e-6;
            foreach (var point in points)
            {
                double x = (point.X - mean) / sd, p = 1 / (1 + Math.Exp(-Math.Clamp(a * x + b, -60, 60)));
                double w = p * (1 - p);
                da += (p - point.Y) * x;
                db += p - point.Y;
                aa += w * x * x;
                ab += w * x;
                bb += w;
            }
            double det = aa * bb - ab * ab;
            if (det <= 1e-10) return null;
            double dA = (bb * da - ab * db) / det;
            double dB = (aa * db - ab * da) / det;
            a -= Math.Clamp(dA, -1, 1);
            b -= Math.Clamp(dB, -1, 1);
            if (Math.Abs(dA) + Math.Abs(dB) < 1e-6) break;
        }
        var result = model with { Scale = a / sd, Offset = b - a / sd * mean, Sigmoid = true };
        return result.PortfolioValid ? result : null;
    }

    internal static PredictionAssessment Assess(PredictionModel model, PredictionBatch[] test, double? topOne)
    {
        bool continuous = PredictionSchema.Continuous(model.Task);
        var errors = new double[test.Sum(b => b.Rows.Length)];
        var residuals = new double[10];
        int index = 0, hits = 0;
        foreach (var batch in test)
        {
            bool correct = true;
            foreach (var row in batch.Rows)
            {
                double score = model.Predict(row.Features), error = Math.Abs(row.Label - score);
                errors[index++] = error;
                correct &= PredictionModel.Accurate(model.Task,row.Label,score);
                if (!continuous)
                {
                    residuals[Math.Min((int)(score * residuals.Length), residuals.Length - 1)] += score - row.Label;
                }
            }
            if (correct) hits++;
        }
        if (topOne != null) hits = (int)Math.Round(topOne.Value * test.Length);
        Array.Sort(errors);
        return new(test.Length, hits, errors.Average(), errors[(int)Math.Ceiling(.95 * errors.Length) - 1],
            continuous ? null : residuals.Sum(v => Math.Abs(v)) / errors.Length, topOne);
    }
}
