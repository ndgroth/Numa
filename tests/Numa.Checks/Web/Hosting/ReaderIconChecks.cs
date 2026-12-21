using System.Xml.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components;
using Numa.Web.Icons;

namespace Numa.Checks;

internal static class ReaderIconChecks
{
    internal static async Task RunAsync()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            XNamespace svg = "http://www.w3.org/2000/svg";
            foreach (var name in Enum.GetValues<ReaderIconName>())
            {
                var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(ReaderIcon.Name)] = name
                });
                var component = await renderer.RenderComponentAsync<ReaderIcon>(parameters);
                var icon = XElement.Parse(component.ToHtmlString());
                Check.That(icon.Name == svg + "svg" && (string?)icon.Attribute("aria-hidden") == "true"
                    && (string?)icon.Attribute("focusable") == "false", $"{name} renders a decorative SVG");
                Check.That(icon.Descendants(svg + "path").Any(p => !string.IsNullOrWhiteSpace((string?)p.Attribute("d"))),
                    $"{name} renders icon geometry from the embedded pack");
            }
        });
    }
}
