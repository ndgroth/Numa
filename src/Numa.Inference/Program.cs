namespace Numa.Inference;

internal static class InferenceProgram
{
    public static async Task<int> Main(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("""
                Numa.Inference [--check-configuration | --help]
                Serve a configured local reader model on IPv4 loopback.
                Use Numa__Ai__Inference__Port and Numa__Ai__Inference__Key.
                Set Numa__Ai__LocalModels__Enabled=true and Numa__Ai__LocalModels__Reader
                to an alias in the bundled llama.cpp router. The running model preset
                supplies capacity. Numa__Ai__Inference__Slots can further limit it.
                Configuration checks perform no inference.
                """);
            return 0;
        }
        if (args is not ([] or ["--check-configuration"]))
        {
            Console.Error.WriteLine("Run Numa.Inference --help for usage.");
            return 2;
        }
        try
        {
            // Do not accept secrets on the command line or inherit a reader
            // host's model fallback, database or external listener settings.
            var config=new ConfigurationBuilder().AddEnvironmentVariables().Build();
            await using var app=InferenceHost.Create(config);
            if (args.Length==1)
            {
                Console.WriteLine("Local reader model, loopback listener and access key configuration are valid.");
                return 0;
            }
            await using var pulse = new Numa.Supervision.WorkerPulse();
            await app.RunAsync(pulse.Token);
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Numa.Inference could not start ({ex.GetType().Name}). Check the local route, port and key.");
            return 1;
        }
    }
}
