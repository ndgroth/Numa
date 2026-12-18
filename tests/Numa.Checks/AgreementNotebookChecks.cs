using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AgreementNotebookChecks
{
    internal static async Task RunAsync(BookCatalog catalog, PublishedBook edition, Reading current, string partner, int origin)
    {
        var store = new MemoryStore();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(http,false);
        var reader = new ReaderLibrary(catalog,store,new TestIdentity("review"),writer,menus);
        var snapshot = PreviewNavigation.Open(edition,current);
        var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(snapshot))!;
        await store.WriteAsync("review",edition,restored,null);
        var view = await reader.GetAsync(current.Id);
        var contact = view.Contacts.Single(p => p.Id == partner);
        var notes = view.Notes!.Value;
        var log = notes.Agreements.Single();
        var choices = view.Choices;
        var decision = choices.Single(a => a.ReplyAgreementOrigin == origin && a.Id.EndsWith(".decline"));
        // The restored story already has turns. Its new storage row starts
        // at revision zero, so submit the revision displayed by the reader.
        var declined = await reader.ChooseAsync(view.Id,view.Revision,decision.Id,view.SubmissionId);
        var closed = declined.Notes!.Value.Agreements.Single();
        Check.That(provider.Calls == 0 && declined.Choices.All(c => c.ReplyAgreementOrigin != origin),
            "a resolved calendar decision is no longer offered and needs no provider");
        Check.That(log.Origin == origin && log.Person == contact.Name && log.Status == "countered" &&
            log.Steps.Count == 2 && log.Steps[0].Description.Contains("minute 20") && log.Steps[1].Description.Contains("minute 30") &&
            log.Matches(" GaTe ","open") && log.Matches(contact.Name,null) && !log.Matches("lantern","") &&
            closed.Steps.Count == 3 && closed.Matches("gate","closed") && !closed.Matches("","open") &&
            !closed.Matches("","fulfilled"), "ordered, searchable, branch-specific terms and outcomes");
        var saved = JsonSerializer.Deserialize<List<ChoiceCard>>(JsonSerializer.Serialize(MenuComposer.Local(edition,current)))!;
        Check.That(saved.All(c => c.ReplyAgreementOrigin == null), "the menu cannot supply its own agreement metadata");
        Check.That(choices.Count(c => c.ReplyAgreementOrigin == origin && c.ReplyRecipientId == partner) == 2,
            "recover both decisions from eligible actions after loading the saved menu");
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Calendar(ReadingView state)
            {
                var calendar = await renderer.RenderComponentAsync<CommitmentList>(ParameterView.FromDictionary(
                    new Dictionary<string,object?> { [nameof(CommitmentList.Notes)] = notes,
                        [nameof(CommitmentList.View)] = state, [nameof(CommitmentList.Choose)] =
                            EventCallback.Factory.Create<ChoiceCard>(services, (ChoiceCard _) => { }) }));
                return calendar.ToHtmlString();
            }
            var html = await Calendar(view);
            Check.That(html.Contains("Search agreements") && html.Contains("Outcome") && html.Contains("Story minute") &&
                html.Contains("Agreement choices") && html.Contains("Accept ") && html.Contains("Decline ") &&
                !(await Calendar(view with { Ended = true })).Contains("Agreement choices") &&
                !(await Calendar(view with { Contacts = [] })).Contains("Agreement choices"),
                "calendar shows both eligible decisions and hides unavailable actions");
            var unrelated = new AgreementTimeline(origin+1,contact.Name+" Smith","fulfilled",[new(1,"Unrelated history")]);
            var person = await renderer.RenderComponentAsync<AgreementLog>(ParameterView.FromDictionary(
                new Dictionary<string,object?> { [nameof(AgreementLog.Entries)] = new[] { log, unrelated },
                    [nameof(AgreementLog.Person)] = contact.Name }));
            Check.That(person.ToHtmlString().Contains("check the gate") && !person.ToHtmlString().Contains("Unrelated history"),
                "a person's history uses the full known name");
        });
        Console.WriteLine("Passed agreement timelines, search and filters, restored calendar choices and person history.");
    }
}
