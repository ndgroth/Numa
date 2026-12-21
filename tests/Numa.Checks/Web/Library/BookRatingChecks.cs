using System.Xml.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components;

namespace Numa.Checks;

internal static class BookRatingChecks
{
    internal static async Task RunAsync()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            foreach (var (average, expected) in new[]
            {
                (3.2, new[] { "100%", "100%", "100%", "20%", "0%" }),
                (4.7, new[] { "100%", "100%", "100%", "100%", "70%" })
            })
            {
                var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(BookRating.Title)] = "Test book",
                    [nameof(BookRating.Average)] = average,
                    [nameof(BookRating.Count)] = 5L,
                    [nameof(BookRating.MyRating)] = 4
                });
                var component = await renderer.RenderComponentAsync<BookRating>(parameters);
                var markup = component.ToHtmlString().Replace(" aria-pressed>", " aria-pressed=\"true\">");
                var html = XElement.Parse(markup);
                var buttons = html.Descendants("button").ToArray();
                var fills = html.Descendants("span")
                    .Where(e => (string?)e.Attribute("class") == "rating-star-fill")
                    .Select(e => ((string?)e.Attribute("style"))?.Replace("width:", "")).ToArray();
                Check.That(buttons.Length == 5 && fills.SequenceEqual(expected),
                    $"average {average} renders five fractionally filled stars");
                Check.That(html.Descendants("span").Any(e => (string?)e.Attribute("class") == "rating-values" && e.Value == $"{average:0.0}/4 (5)"),
                    "average, personal rating and rating count appear in the requested format");
            }
            var empty = await renderer.RenderComponentAsync<BookRating>(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(BookRating.Title)] = "Unrated book" }));
            var emptyHtml = XElement.Parse(empty.ToHtmlString());
            Check.That(emptyHtml.Descendants("span").Any(e => (string?)e.Attribute("class") == "rating-values" && e.Value == "—/— (0)"),
                "unrated books show placeholders and zero ratings");
        });
    }
}
