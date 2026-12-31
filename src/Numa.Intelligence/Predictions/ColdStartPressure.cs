namespace Numa.Intelligence;

// A small empirical prior for speculative admission only. Fit a separate
// histogram for each bottleneck on synthetic demand scenarios, deriving the
// labels from the same hard device limits as normal admission. No observation
// or assessment from this simulation can enter the deployment pipeline.
internal static class ColdStartPressure
{
    private static readonly double[,] Prior = Build();

    private static double[,] Build()
    {
        const int trials = 12;
        var risks = new double[3,101];
        for (int bin = 0; bin <= 100; bin++)
        {
            for (int i = 0; i < trials; i++)
            {
                // Approximate a 0–12 percentage point CPU spike, 0–480 MB
                // working set and 0–384 MiB of extra cold-load headroom.
                double demand = (i + .5) / trials;
                var cpu = new PreparationResources(default, bin + demand * 12, null, null);
                var ram = new PreparationResources(default, null, Math.Max(0, bin * 80_000_000L -
                    (long)(demand * 480_000_000)), null);
                var vram = new PreparationResources(default, null, null, Math.Max(0,
                    (int)(bin * 81.92 - demand * 384)));
                if (cpu.Limit(false)) risks[0,bin]++;
                if (ram.Limit(false)) risks[1,bin]++;
                if (vram.Limit(false)) risks[2,bin]++;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                risks[axis,bin] /= trials;
                if (bin > 0 && (axis == 0 ? risks[axis,bin] < risks[axis,bin-1]
                        : risks[axis,bin] > risks[axis,bin-1])) return new double[3,101];
            }
        }
        // A failed prior leaves admission to the scheduler's hard guards.
        return ImprovesOnPersistence(risks) ? risks : new double[3,101];
    }

    // Independent simulated load changes must improve over assuming today's
    // constraint persists unchanged, separately for each resource. This tests
    // the scenario assumptions and does not establish real-world accuracy.
    private static bool ImprovesOnPersistence(double[,] risks)
    {
        for (int axis=0;axis<3;axis++)
        {
            double loss=0, baseline=0;
            for (int bin=0;bin<=100;bin++)
            {
                var now=axis switch
                {
                    0=>new PreparationResources(default,bin,null,null),
                    1=>new PreparationResources(default,null,bin*80_000_000L,null),
                    _=>new PreparationResources(default,null,null,(int)(bin*81.92))
                };
                for (int step=0;step<5;step++)
                {
                    var next=now with
                    {
                        CpuPercent=now.CpuPercent+1+2*step,
                        RamAvailableBytes=now.RamAvailableBytes is {} ram ? Math.Max(0,ram-70_000_000L-step*90_000_000L) : null,
                        VramFreeMiB=now.VramFreeMiB is {} vram ? Math.Max(0,vram-50-step*70) : null
                    };
                    bool label=next.Limit(false);
                    double error=risks[axis,bin]-(label ? 1 : 0);
                    loss+=error*error;
                    if (label!=now.Limit(false)) baseline++;
                }
            }
            if (loss>=baseline) return false;
        }
        return true;
    }

    internal static double Predict(float[] features)
    {
        if (!PredictionSchema.Valid(PredictionTask.ResourcePressure,features)) return 0;
        static int Bin(float value) => (int)Math.Round(value * 100);
        double risk = Math.Max(Prior[0,Bin(features[0])],Prior[1,Bin(features[1])]);
        return features[3] == 1 && features[4] == 0 ? Math.Max(risk,Prior[2,Bin(features[2])]) : risk;
    }
}
