using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Filters;
using Numa.BookStudio;

namespace Numa.Web.Services;

internal static class AuthorStudio
{
    internal static void AddAuthorStudio(this IServiceCollection services)
    {
        services.AddDistributedMemoryCache();
        services.AddSession(options =>
        {
            options.Cookie.Name = "numa.studio";
            options.Cookie.Path = "/studio";
            options.Cookie.IsEssential = true;
            options.IdleTimeout = TimeSpan.FromHours(2);
        });
        // The global development playtest and editorial references belong to the standalone tools.
        services.AddScoped(sp => new PlaytestEdition(new ConfigurationBuilder().Build(),
            sp.GetRequiredService<PostgresReadingStore>()));
        services.AddRazorPages(options =>
        {
            options.Conventions.Add(new ProjectRoutes());
            options.Conventions.ConfigureFilter(new CheckProject());
        });
    }

    internal static void UseAuthorStudio(this WebApplication app)
    {
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/studio"), branch => branch.UseSession());
        app.MapRazorPages();
        if (app.Services.GetService<LocalReaderLifetime>() is { } lifetime)
            app.MapGet("/_numa/studio-session", async (HttpContext context) =>
            {
                if (!ReadingDiagnostics.IsLocal(context) || context.Request.Headers["Sec-Fetch-Site"] != "same-origin" ||
                    !context.User.HasClaim("numa.account", "true"))
                {
                    context.Response.StatusCode = 404;
                    return;
                }
                // Razor Pages have no Blazor circuit. The browser closes this stream when the tab leaves.
                var tab = "studio-" + context.TraceIdentifier;
                lifetime.Connected(tab);
                try
                {
                    context.Response.ContentType = "text/event-stream";
                    context.Response.Headers.CacheControl = "no-store";
                    await context.Response.WriteAsync(": connected\n\n", context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                    await Task.Delay(Timeout.Infinite, context.RequestAborted);
                }
                catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
                finally { lifetime.Disconnected(tab); }
            });
    }

    // Only manuscript pages can be reached through the reader. Never expose the local machine's
    // file import, project list, sound administration or catalogue publication endpoints.
    private sealed class ProjectRoutes : IPageRouteModelConvention
    {
        public void Apply(PageRouteModel model)
        {
            if (model.ViewEnginePath is not ("/Project" or "/Review" or "/Preview" or "/Edit" or "/Source" or
                "/Conversations" or "/ManuscriptDialogue" or "/Histories" or "/Participation" or
                "/Relationships" or "/Response" or "/SpeakerAssignments" or "/Treatments"))
            {
                model.Selectors.Clear();
                return;
            }
            foreach (var selector in model.Selectors)
            {
                var route = selector.AttributeRouteModel!;
                var template = route.Template!.TrimStart('~', '/');
                if (!template.StartsWith("manuscripts/{id", StringComparison.Ordinal))
                    throw new InvalidOperationException("Studio pages must belong to a manuscript.");
                // Only these two pages support a catalogue slug as well as a draft GUID.
                route.Template = "studio/" + (model.ViewEnginePath is "/Review" or "/Preview"
                    ? template : template.Replace("{id}", "{id:guid}", StringComparison.Ordinal));
            }
        }
    }

    private sealed class CheckProject : IAsyncResourceFilter, IAsyncPageFilter
    {
        public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-cache, no-store";
            http.Response.Headers.Pragma = "no-cache";
            var token = http.RequestAborted;
            var store = http.RequestServices.GetRequiredService<PostgresReadingStore>();
            var route = context.RouteData.Values["id"]?.ToString();
            if (string.IsNullOrEmpty(route) || await ReaderSession.ActiveAccountIdAsync(http.User, store, token) is not { } owner)
            {
                context.Result = new NotFoundResult();
                return;
            }
            var local = http.RequestServices.GetService<LocalReaderLifetime>() is not null;
            if (!Guid.TryParse(route, out var id))
            {
                if (context.ActionDescriptor is not Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor
                        { ViewEnginePath: "/Review" or "/Preview" } ||
                    !await store.IsCatalogueAuthorAsync(owner, route, token) ||
                    http.RequestServices.GetRequiredService<BookCatalog>().Latest
                        .FirstOrDefault(b => b.Book.Id == route && b.UploadStatus is null) is not { } edition)
                {
                    context.Result = new NotFoundResult();
                    return;
                }
                http.RequestServices.GetRequiredService<PlaytestEdition>().SelectPublishedEdition(edition);
                http.Features.Set(new PersonalStudio(null, route, edition.Book.Edition, local));
                await next();
                return;
            }
            if (await store.AuthorBookAsync(owner, id, token) is not { } bookId)
            {
                context.Result = new NotFoundResult();
                return;
            }
            var workspace = http.RequestServices.GetRequiredService<StudioWorkspace>();
            var folder = workspace.Folder(id);
            try
            {
                bool Has(string file) => File.Exists(Path.Combine(folder, file));
                if (!Has("project.json") || !Has("source.json") || !(Has("original.pdf") || Has("original.txt")))
                    await store.RestoreUploadInputsAsync(id, folder, token);
                var project = workspace.Project(id);
                if (project.Id != id || project.BookId != bookId)
                {
                    context.Result = new NotFoundResult();
                    return;
                }
                http.Features.Set(new PersonalStudio(id, bookId, project.Edition, local));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                context.Result = new RedirectResult("/uploads?studio=unavailable");
                return;
            }
            await next();
        }

        public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

        public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
        {
            // Form fields can take precedence over route values in Razor Pages model binding.
            // Check the actual argument before any handler reads or modifies a project.
            if (context.HttpContext.Features.Get<PersonalStudio>() is not { } author ||
                !context.HandlerArguments.TryGetValue("id", out var value) ||
                (author.Id is { } projectId
                    ? !Guid.TryParse(value?.ToString(), out var id) || id != projectId
                    : value?.ToString() != author.BookId) ||
                context.ActionDescriptor.ViewEnginePath == "/Project" && HttpMethods.IsPost(context.HttpContext.Request.Method)
                && context.HandlerMethod?.Name is not ("Compile" or "Revise" or "RecordingPlan" or "SoundFiles" or "Artwork" or "AuthorPolicy"))
            {
                context.Result = new NotFoundResult();
                return;
            }
            await next();
        }
    }
}
