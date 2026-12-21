using Microsoft.Extensions.FileProviders;

namespace Numa.Web.Services;

internal static class ApplicationImages
{
    internal static void UseApplicationImages(this WebApplication app)
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            RequestPath = "/images",
            FileProvider = new EmbeddedFileProvider(typeof(SoundPlayback).Assembly, "Numa.Images")
        });

        // Older pages and cached sound controls still use the original URLs.
        app.MapGet("/numa-symbol.svg", () => Results.Redirect("/images/corporate/numa-symbol.svg"));
        app.MapGet("/brand/{file}", (string file) => file is "numa-symbol.svg" or "numa-wordmark.svg" or "decision-systems-tagline.svg"
            ? Results.Redirect("/images/corporate/" + file) : Results.NotFound());
        app.MapGet("/sound-library/speaker-on.svg", () => Results.Redirect("/images/controls/speaker-on.svg"));
        app.MapGet("/sound-library/speaker-off.svg", () => Results.Redirect("/images/controls/speaker-off.svg"));
    }
}
