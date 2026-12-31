using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Training;

internal static class ActionBenchmark
{
    internal static async Task RunAsync(string books, string directory, bool autoMl, bool llama)
    {
        Directory.CreateDirectory(directory);
        var examples = ActionExamples.Load(new BookCatalog(books));
        var train = Pairs(examples.Where(row => row.Split == "train"));
        var validation = examples.Where(row => row.Split == "validation").ToArray();
        var validationPairs = Pairs(validation);
        var methods = new Dictionary<string, ILocalActionInterpreter?>
        {
            ["parser"] = null,
            ["similarity"] = new ActionScoring(f => f[2], 0.62f, 0.12f)
        };
        var models = new Dictionary<string, LinearModel>
        {
            ["mlnet"] = await LinearTraining.FitAsync(ActionScoring.ModelTask, ActionScoring.Dimensions, train, validationPairs)
        };
        if (autoMl)
            models.Add("automl", await LinearTraining.FitAsync(ActionScoring.ModelTask, ActionScoring.Dimensions,
                train, validationPairs, true));

        foreach (var (name, model) in models)
        {
            var tuned = await CalibrateAsync(model, validation, validationPairs);
            LinearTraining.Write(Path.Combine(directory, name + ".candidate.json"), tuned);
            methods.Add(name, Interpreter(tuned));
        }

        using var services = llama ? LlamaServices() : null;
        if (services is not null)
            methods.Add("llama", services.GetRequiredService<ILocalActionInterpreter>());
        var modelNames = methods.Keys.ToArray();
        var results = new List<Result>();
        await EvaluateAsync(validation[0], null); // Warm framework and story resolution before timing.
        foreach (var name in modelNames)
        {
            Console.WriteLine($"Evaluating {name}.");
            foreach (var (row, index) in examples.Where(row => row.Split is not ("train" or "validation"))
                         .Select((row, i) => (row, i + 1)))
            {
                var elapsed = Stopwatch.StartNew();
                var result = await EvaluateAsync(row, methods[name]);
                results.Add(new(name, index, row.Split, row.Language, row.Expected is not null, result,
                    elapsed.Elapsed.TotalMilliseconds));
            }
        }
        var totals = results.GroupBy(r => (r.Method, r.Split, r.Language)).Select(group => new
        {
            group.Key.Method, group.Key.Split, group.Key.Language,
            Cases = group.Count(),
            Correct = group.Count(row => row.Outcome is "direct" or "suggested"),
            Wrong = group.Count(row => row.Outcome == "wrong"),
            Abstained = group.Count(row => row.Outcome == "abstained"),
            Missed = group.Count(row => row.Outcome == "missed"),
            Sequence = group.Count(row => row.Outcome == "sequence"),
            P95Milliseconds = group.Select(row => row.Milliseconds).Order().ElementAt((int)Math.Ceiling(group.Count() * 0.95) - 1)
        }).ToArray();
        var parser = results.Where(row => row.Method == "parser").ToDictionary(row => row.Case);
        var comparison = modelNames.Where(name => name != "parser").Select(name => new
        {
            Method = name,
            AdditionalSuggestions = results.Count(row => row.Method == name && row.Outcome == "suggested" &&
                parser[row.Case].Outcome == "missed"),
            AdditionalWrong = results.Count(row => row.Method == name && row.Outcome == "wrong" &&
                parser[row.Case].Outcome != "wrong")
        });
        LinearTraining.Write(Path.Combine(directory, "action-report.json"), new
        {
            Version = 1, TrainingRequests = examples.Count(row => row.Split == "train"),
            ValidationRequests = validation.Length, Totals = totals, Comparison = comparison.ToArray(), Cases = results
        });
        foreach (var group in results.GroupBy(row => row.Method))
            Console.WriteLine($"{group.Key}: {group.Count(row => row.Outcome is "direct" or "suggested")} correct, " +
                $"{group.Count(row => row.Outcome == "wrong")} wrong, across {group.Count()} held-out requests.");
    }

    private static TrainingRow[] Pairs(IEnumerable<ActionExample> examples) =>
        examples.SelectMany(row => row.Candidates.Select(action =>
            new TrainingRow(row.Expected == action.Id, ActionScoring.Features(row.Request, action.Label)))).ToArray();

    private static ActionScoring Interpreter(LinearModel model) =>
        new(features => model.Score(features), model.MinimumScore, model.MinimumLead);

    private static async Task<LinearModel> CalibrateAsync(LinearModel model, ActionExample[] validation,
        TrainingRow[] pairs)
    {
        var baseline = new List<string>();
        foreach (var row in validation) baseline.Add(await EvaluateAsync(row, null));
        var best = model with { MinimumScore = float.MaxValue };
        var gain = 0;
        var scores = pairs.Select(row => model.Score(row.Features)).Distinct().OrderDescending().ToArray();
        var stride = Math.Max(1, scores.Length / 16);
        foreach (var threshold in scores.Where((_, i) => i % stride == 0).Append(scores[^1]))
        foreach (var lead in new[] { 0.3f, 0.15f, 0.05f })
        {
            var candidate = model with { MinimumScore = threshold, MinimumLead = lead };
            var scorer = Interpreter(candidate);
            var correct = 0;
            var wrong = 0;
            for (var i = 0; i < validation.Length; i++)
            {
                var result = await EvaluateAsync(validation[i], scorer);
                if (result == "wrong" && baseline[i] != "wrong") wrong++;
                if (result == "suggested" && baseline[i] == "missed") correct++;
            }
            if (wrong == 0 && correct > gain)
            {
                best = candidate;
                gain = correct;
            }
        }
        return best;
    }

    private static async Task<string> EvaluateAsync(ActionExample row, ILocalActionInterpreter? interpreter)
    {
        try
        {
            var result = await PreviewNavigation.AdvanceAsync(row.Book, row.Start, null, row.Request, () => null,
                sourcePart: SourceReading.FinalPart(row.Book, row.Start), localInterpreter: interpreter);
            if (row.Expected is null && result.Moments[^1].Sequence?.Next is not null) return "sequence";
            return result.State.Turns[^1].ActionId == row.Expected ? "direct" : "wrong";
        }
        catch (ClarificationNeeded clarification)
        {
            if (clarification.Options.Count == 1)
                return row.Candidates.Any(a => a.Id == row.Expected && a.Label == clarification.Options[0]) ? "suggested" : "wrong";
        }
        catch (InvalidOperationException) { }
        return row.Expected is null ? "abstained" : "missed";
    }

    private static ServiceProvider LlamaServices()
    {
        var services = new ServiceCollection();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true, EnvironmentName = Environments.Development
        });
        services.AddSingleton<IHostEnvironment>(builder.Environment);
        services.AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().AddEnvironmentVariables().Build());
        services.AddLogging();
        services.AddStudioBookProcessing();
        return services.BuildServiceProvider();
    }

    private sealed record Result(string Method, int Case, string Split, string Language, bool Actionable, string Outcome, double Milliseconds);
}
