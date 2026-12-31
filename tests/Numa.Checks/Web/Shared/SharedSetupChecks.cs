using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedSetupChecks
{
    internal static Task RunAsync()
    {
        var captain = new PersonaCard("a", "Zoë", ["Zed"], null, 2) { Introduction = new("Captain", "Long biography") };
        var pilot = new PersonaCard("b", "Erin", [], null, 2);
        var mate = new PersonaCard("c", "Kit", [], null, 2);
        var pair = new SharedBook("port", "At sea", "1.0", "Pier", ["Zoë", "Erin"], "", "pair", ["a", "b"], 1);
        var group = pair with
        {
            Roles = ["Kit", "Erin", "Zoë"], RoleIds = ["c", "b", "a"], Route = "Storm",
            Fingerprint = "group", JointDecisions = 4
        };
        var picker = new SharedRoutePicker(new([pair, group], [captain, pilot, mate]));
        var first = picker.Review;
        Check.That(first is { Seat: 0, Role: "Zoë", InSync: false, Story.Fingerprint: "pair" } &&
            picker.Sizes is [2, 3], "keep the default invitation and supported group sizes");
        foreach (var query in new[] { "zoe", "zed", "captain" })
        {
            picker.Query = query;
            picker.Filter();
            Check.That(picker.Hosts.SequenceEqual([captain]) && picker.Review == first,
                "match the public role, alias and accent-free name without changing the invitation");
        }
        picker.MostDecisions = true;
        picker.InSync = true;
        picker.Filter();
        Check.That(picker.Review is { Seat: 2, Story.JointDecisions: 4, InSync: true } &&
            picker.OtherRoles(group) == "Kit, Erin", "recompute the reviewed seat, other players and pace per story");
        picker.Partner = 0;
        picker.Filter();
        Check.That(picker.Hosts.Length == 0 && picker.Review == null && picker.Stories.Length == 0,
            "exclude the preferred partner and remove the previous invitation");
        picker.Query = "";
        picker.GroupSize = 2;
        picker.Filter();
        Check.That(picker.Hosts.SequenceEqual([pilot]) && picker.Review == null,
            "match the exact interactive cast before comparing joint decisions and wait for an explicit new host");
        picker.ChooseHost(pilot);
        picker.ChooseHost(captain);
        picker.ChooseStory(group);
        Check.That(picker.Review is { Seat: 1, Role: "Erin", Story.Fingerprint: "pair" },
            "ignore stale clicks for a filtered role or route");
        picker.Reset();
        Check.That(!picker.Filtered && picker.Review is { Role: "Erin", InSync: true },
            "reset filters while preserving a compatible selection and pace");
        var chapters = new SharedRoutePicker(new([group with { IsChapterReading = true, JointDecisions = 0 }],
            [captain, pilot, mate]));
        chapters.GroupSize = 2;
        chapters.Filter();
        Check.That(chapters.Sizes is [2, 3] && chapters.Review?.Story.Roles.Length == 3,
            "smaller reading groups keep the full chapter cast");
        chapters.GroupSize = 4;
        chapters.Filter();
        Check.That(chapters.Review == null && chapters.Hosts.Length == 0, "reject oversized groups");
        Console.WriteLine("Passed shared setup search, compatible partners, group size, decision preference and invitation review.");
        return Task.CompletedTask;
    }

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://localhost/", "https://localhost/together/start/gold-rush");
    }

    private sealed class InvitationComponents : IComponentActivator
    {
        internal ReadingConfirmation? Prompt { get; private set; }
        public IComponent CreateInstance(Type type) => type == typeof(ReadingConfirmation)
            ? Prompt = new ReadingConfirmation() : (IComponent)Activator.CreateInstance(type)!;
    }

    internal static async Task GoldRushAsync(BookCatalog catalog)
    {
        CheckLongChapters();
        const string owner = "shared-setup";
        var id = Program.NikaId;
        var store = new MemoryStore();
        await store.GrantBookAsync(owner, id, default);
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var library = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);
        await using var unopened = new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app");
        var shared = new SharedLibrary(library, catalog, unopened, new EphemeralDataProtectionProvider());
        var picker = new SharedRoutePicker(await shared.SetupAsync(id));
        var invitation = picker.Review!;
        var components=new InvitationComponents();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(shared)
            .AddSingleton<Microsoft.JSInterop.IJSRuntime>(new StaticRenderJs())
            .AddSingleton<IComponentActivator>(components)
            .AddSingleton<NavigationManager>(new TestNavigation()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<StartTogether>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(StartTogether.BookId)] = id }));
            var before=WebUtility.HtmlDecode(result.ToHtmlString());
            Check.That(invitation.Story.AudienceAge is >=18 && components.Prompt is { GroupDisplay:false } &&
                before.Contains("Before you read") && before.Contains($"I’m {invitation.Story.AudienceAge} or older") &&
                before.Contains("Return to bookshelf") && !before.Contains("Find your character") &&
                !before.Contains("shared-roles") && !before.Contains("Review invitation") &&
                !before.Contains("Create invitation") && !before.Contains("<img") && provider.Calls==0,
                "mature shared setup shows only the individual age confirmation before disclosing the cast or invitation");
            await components.Prompt!.Confirm.InvokeAsync();
            return WebUtility.HtmlDecode(result.ToHtmlString());
        });
        Check.That(invitation.Story.IsChapterReading && html.Contains("Find your character") &&
            html.Contains("Preferred partner character") && html.Contains("Room for") &&
            html.Contains("<details class=\"shared-advanced\">") && html.Contains("class=\"shared-roles\"") &&
            html.Contains("Review invitation") && html.Contains($"<dd>{invitation.Role}</dd>") &&
            html.Contains($"Open seats ({invitation.Story.Roles.Length - 1})") && html.Contains(picker.OtherRoles(invitation.Story)) &&
            html.Contains("Create invitation") && !html.Contains("Before you read") &&
            !html.Contains("Most joint decisions") && provider.Calls == 0,
            "render the actual chapter invitation with its reviewed role and unclaimed seats, without provider calls");
        Console.WriteLine("Passed Nika shared setup and invitation rendering.");
    }

    private static void CheckLongChapters()
    {
        static PairedStory? Share(string text)
        {
            var book = StudioPickerChecks.Edition();
            const string narrator = "source-narrator";
            book.Characters.Add(new() { Id = narrator, Name = "Narrator" });
            book.Scenarios.Add(new() { Id = "as-" + narrator, Scene = "platform" });
            book.Scenes[0].Actions.Add(new() { Id = "follow-" + narrator, To = "platform" });
            book.Scenes.AddRange([
                new() { Id = "platform", Title = "Station", Chapter = 1, ViewpointId = narrator,
                    Passage = "Ada called. Ben answered. The train whistles.",
                    Speech = [new(0, 3, "ada"), new(12, 3, "ben")],
                    Actions = [new() { Id = "enter-ada", To = "ada" }, new() { Id = "enter-ben", To = "ben" },
                        new() { Id = "depart", To = "ride" }] },
                new() { Id = "ride", Title = "The journey", Chapter = 2, ViewpointId = narrator, Passage = text,
                    Speech = [new(text.Length - 3, 3, "ben")], Actions = [new() { Id = "arrive", To = "home" }] },
                new() { Id = "home", Title = "Home", Chapter = 2, ViewpointId = narrator, Passage = "Home.", Ending = true }
            ]);
            return PairedStory.FromChapters(book, "train");
        }

        static string Journey(int count) => string.Join("\n\n", Enumerable.Range(1, count)
            .Select(i => $"Station {i}".PadRight(1850, '.') + "Ben"));
        var previous = Share(Journey(32))!;
        Check.That(previous.Sections[1].Views.All(v => v.Pages.Length == 32 && v.Pages[0].Length == 1853),
            "existing shared readings retain their page boundaries");
        var longChapter = Journey(45);
        var story = Share(longChapter)!;
        var views = story.Sections[1].Views;
        var ben = views[Array.IndexOf(story.Roles, "ben")];
        var cue = ben.PageSpeech![^1].Single();
        Check.That(views.All(v => v.Pages.Length <= 32 && v.Pages.All(p => p.Length <= 8000) &&
                string.Join("\n\n", v.Pages) == longChapter) && ben.Pages[^1].Substring(cue.Start, cue.Length) == "Ben" &&
            Share(new string('x', 8001)) == null, "long chapters preserve paragraphs and speech within the shared page limits");
    }
}
