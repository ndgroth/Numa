using System.Reflection;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ArchitectureChecks
{
    internal static void Run()
    {
        var core = typeof(StoryPackage).Assembly;
        var intelligence = typeof(Numa.Intelligence.ReadingWorkQueue).Assembly;
        var learning = typeof(Numa.Learning.PredictionTrainer).Assembly;
        var foley = typeof(SoundCatalogue).Assembly;
        var application = typeof(ReaderLibrary).Assembly;
        var database = typeof(PostgresReadingStore).Assembly;
        var provider = typeof(OpenRouterClient).Assembly;
        var processing = typeof(BookProcessingServices).Assembly;
        var manuscripts = typeof(PlaytestEdition).Assembly;
        var studio = typeof(StudioPublication).Assembly;
        var reader = typeof(ReaderSetup).Assembly;
        Assembly[] layers = [core, intelligence, learning, foley, application, database, provider, processing, manuscripts, studio, reader];
        Check.That(layers.Distinct().Count() == layers.Length, "each layer has its own assembly");
        Check.That(typeof(ManuscriptImporter).Assembly == processing && typeof(StudioWorkspace).Assembly == processing,
            "imports and workspace operations are available to both hosts through BookProcessing");
        foreach (var reference in References(core))
            Check.That(reference.StartsWith("System.", StringComparison.Ordinal) || reference == "System",
                $"the deterministic engine must remain independent of {reference}");

        CheckLayers(foley, core);
        CheckLayers(intelligence, core);
        CheckLayers(learning, intelligence);
        Check.That(!References(application).Any(n=>n is "Microsoft.ML" or "Microsoft.ML.AutoML"),
            "The live application must use the scoring contract without loading trainer code on a request.");
        Check.That(typeof(IStoryProvider).Assembly == intelligence &&
            References(intelligence).All(n=>n==core.GetName().Name || n=="System" || n.StartsWith("System.", StringComparison.Ordinal)),
            "The inference coordinator must run independently of UI, persistence and provider adapters.");
        CheckLayers(application, core, foley, intelligence);
        CheckLayers(database, application, core, foley, intelligence);
        CheckLayers(provider, application, core, intelligence);
        CheckLayers(processing, application, core, foley, database, provider, intelligence);
        CheckLayers(manuscripts, application, core, foley, database, provider, processing, intelligence);
        CheckLayers(reader, application, core, foley, database, provider, processing, manuscripts, intelligence, learning);
        CheckLayers(studio, application, core, foley, database, provider, processing, manuscripts, intelligence);
        Check.That(!References(application).Any(name => name.StartsWith("Npgsql", StringComparison.Ordinal) ||
            name.StartsWith("Stripe", StringComparison.Ordinal)), "database and checkout clients belong in adapters");
        Console.WriteLine("Passed engine, application, integration, book processing and host dependency checks.");
    }

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name!);

    private static void CheckLayers(Assembly assembly, params Assembly[] allowed)
    {
        foreach (var name in References(assembly).Where(name => name.StartsWith("Numa.", StringComparison.Ordinal)))
            Check.That(allowed.Any(target => target.GetName().Name == name),
                $"{assembly.GetName().Name} has an unexpected dependency on {name}");
    }
}
