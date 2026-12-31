using Numa.Web.Services;

// Match the existing Numa.Web command switches. Without a mode the
// deterministic worker is the default and cannot perform inference.
if (args is ["--help"])
{
    Console.WriteLine("Numa.Worker [--chapter-worker | --review-worker] [--check-configuration | --help]");
    Console.WriteLine("The chapter worker runs by default. Local reviews require an explicit mode and model.");
    Console.WriteLine("Configuration checks do not contact PostgreSQL or a model. Ctrl+C stops the worker.");
    return 0;
}
await using var pulse = new Numa.Supervision.WorkerPulse();
if (args is ["--review-worker", .. var reviews])
    return await ChapterWorkerHost.RunAsync(reviews,reviews:true,token:pulse.Token);
if (args is ["--chapter-worker", .. var chapters])
    return await ChapterWorkerHost.RunAsync(chapters,token:pulse.Token);
return await ChapterWorkerHost.RunAsync(args,token:pulse.Token);
