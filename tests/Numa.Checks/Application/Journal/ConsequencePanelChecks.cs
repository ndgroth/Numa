using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConsequencePanelChecks
{
    internal static async Task RunAsync()
    {
        var panel = new ConsequencePanel();
        await using var services = new ServiceCollection().AddLogging()
            .AddSingleton<IComponentActivator>(new PanelActivator(panel)).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var entry = new PastDecision(16, "Ask about the bell", 3, "Sol", 5,
                ["Leave the quay", "Wait for the ferry"], [new(76, "The boat returned"), new(80, "Open the gate")])
                { EarlierChoice = new(1, "Ring the bell") };
            var trace = new DecisionTrace(16, [
                new(1, 1, "Ring the bell", "Your earlier decision", null),
                new(16, 3, entry.Title, "The ferryman replied.", 1),
                new(76, 11, "The boat returned", "You saw the lantern.", 16)
            ], true);
            var calls = new List<(int Turn, int Alternative)>();
            var waiting = new TaskCompletionSource<DecisionReplay>();
            CancellationToken lastToken = default;
            Task<DecisionReplay> Compare(int turn, int index, CancellationToken token)
            {
                calls.Add((turn, index));
                lastToken = token;
                return index == 0 ? waiting.Task.WaitAsync(token) : Task.FromResult(
                    new DecisionReplay(75, 38, "The paths separate at the quay.", ["Turn 38 · The passage changes"], false));
            }

            static void NoFork(int _) => throw new InvalidOperationException("Preview started a real path.");
            var result = await renderer.RenderComponentAsync<ConsequencePanel>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(panel.Entry)] = entry, [nameof(panel.Trace)] = trace,
                    [nameof(panel.ChapterLabel)] = (int number) => $"Part {number}",
                    [nameof(panel.Compare)] = (Func<int, int, CancellationToken, Task<DecisionReplay>>)Compare,
                    [nameof(panel.Fork)] = EventCallback.Factory.Create<int>(new object(), NoFork),
                    [nameof(panel.Busy)] = true
                }));
            var html = result.ToHtmlString();
            Check.That(calls.Count == 0 && html.Contains("Chapter Part 11") && html.Contains("aria-current=\"step\"") &&
                html.Contains("From turn 1") && html.Contains("From turn 16") && html.Contains("You saw the lantern.") &&
                html.Split("Ring the bell").Length == 2 && html.Split("The boat returned").Length == 2 &&
                html.Contains("Only part") && html.Contains("Open the gate") && html.Contains("Leave the quay") &&
                html.Contains("Wait for the ferry") && html.Contains("Start a separate path just before turn 16"),
                "linked turns, selected decision, remaining direct links and saved alternatives appear once before replay");

            var preview = EventCallback.Factory.Create<int>(panel, panel.Preview);
            await preview.InvokeAsync(1);
            Check.That(calls.Count == 0 && html.Contains("disabled"), "a busy reading cannot start another comparison");
            await panel.SetParametersAsync(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(panel.Busy)] = false }));
            await preview.InvokeAsync(2);
            await preview.InvokeAsync(1);
            html = result.ToHtmlString();
            Check.That(calls is [(16, 1)] && html.Contains("Partial preview through turn 75") &&
                html.Contains("Reread turn 38") && html.Contains("The passage changes") &&
                html.Contains("The paths separate at the quay.") && html.Contains("aria-pressed=\"true\""),
                "only a saved alternative runs and its partial comparison links back to a real turn");
            var pending = preview.InvokeAsync(0);
            await preview.InvokeAsync(1);
            html = result.ToHtmlString();
            Check.That(calls is [(16, 1), (16, 0)] && html.Contains("Cancel preview") &&
                !html.Contains("The passage changes"), "a new selection clears old results and blocks overlapping work");
            panel.Dispose();
            await pending;
            Check.That(lastToken.IsCancellationRequested && !result.ToHtmlString().Contains("Cancel preview"),
                "leaving the selected decision cancels its preview");
        });
        Console.WriteLine("Passed journal links, alternative previews and cancellation.");
    }

    private sealed class PanelActivator(ConsequencePanel panel) : IComponentActivator
    {
        public IComponent CreateInstance(Type type) => type == typeof(ConsequencePanel) ? panel :
            (IComponent)Activator.CreateInstance(type)!;
    }
}
