using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ContactBrowserChecks
{
    internal static async Task RunAsync()
    {
        var book = CommunicationChecks.Book();
        var initial = StoryEngine.Start(book);
        var contacts = DialoguePartner.For(book.Scenes.Single(s => s.Id == initial.SceneId));
        var browser = new ContactBrowser(contacts);
        Check.That(browser.Languages.SequenceEqual(["Lume", "Tun"]) && browser.HasSignalOnly &&
            browser.Matches.SequenceEqual(contacts), "show only named languages usable by this viewpoint in scene order");
        browser.Via = ContactBrowser.Method.Speech;
        browser.Filter();
        Check.That(browser.Matches.Any(p => p.Name == "Spark") && !browser.Matches.Any(p => p.Name == "Rei"),
            "a contact can understand speech without being able to speak in reply");
        browser.Language = "lume";
        browser.Filter();
        Check.That(browser.Matches.Any(p => p.Name == "Echo") && !browser.Matches.Any(p => p.Name == "Kit"),
            "narrow the list by the language the listener understands");
        browser.Response = ContactBrowser.Reply.WithoutSpeech;
        browser.Filter();
        Check.That(browser.CompareReplies && browser.Matches.Any(p => p.Name == "Spark") &&
            browser.Matches.All(p => p.CanSpeak && !p.CanReplyAloud),
            "filter people who understand the selected language without offering a spoken reply");
        browser.Response = ContactBrowser.Reply.Any;
        browser.Language = "Vey";
        browser.Filter();
        Check.That(browser.Matches.Count == 0, "a language spoken only by someone else is unavailable to this viewpoint");
        browser.Via = ContactBrowser.Method.SignalOnly;
        browser.Filter();
        Check.That(browser.Language.Length == 0 && browser.Matches.Any(p => p.Name == "Rei") &&
            browser.Matches.All(p => !p.CanSpeak), "signal-only contacts do not require a shared language");
        browser.Clear();
        Check.That(!browser.Filtered && browser.Matches.SequenceEqual(contacts) && initial.Turns.Count == 0,
            "restore scene order without recording a turn");

        var masked = new DialoguePartner("alias:guest", "L’hôtesse", [new("signal", "Gesture or signal", true)]);
        var multilingual = new DialoguePartner("guide", "André", [
            new("speech:High", "High", false) { SpokenReply = true }, new("speech:Low", "Low", false),
            new("signal", "Gesture or signal", true)]);
        var plain = new DialoguePartner("dock", "Lee", [new("speech", "Speech", false)]);
        var picker = new ContactBrowser([masked, multilingual, plain]) { Via = ContactBrowser.Method.Signal };
        picker.Filter();
        Check.That(picker.Matches.SequenceEqual([masked, multilingual]) && picker.Languages.SequenceEqual(["High", "Low"]),
            "gesture search includes mixed-mode contacts and omits spoken-only contacts");
        picker.Query = " L'hotesse ";
        picker.Filter();
        Check.That(picker.Matches.Single() == masked, "find the visible name despite accents and punctuation");
        picker.Query = "guest";
        picker.Filter();
        Check.That(picker.Matches.Count == 0, "a hidden contact identifier cannot satisfy a name search");
        picker.Query = "andre";
        picker.Language = "Low";
        picker.Filter();
        Check.That(picker.Matches.Single() == multilingual, "combine a name with gestures and a shared spoken language");

        var view = new ReadingView(Guid.NewGuid(), 0, "dock", "Dock", "The pier", "Quay", 1, 0,
            null, false, [], [], [], [], [], [])
        {
            Contacts = [masked, multilingual, plain], CanChangeEnvironment = true,
            Portraits = [new(masked.Name, "hidden.png"), new(multilingual.Name, "guide.png")]
        };
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(ReadingView model, bool active = false)
            {
                var args = new Dictionary<string, object?>
                {
                    [nameof(ReaderContacts.View)] = model,
                    [nameof(ReaderContacts.Conversing)] = active,
                    [nameof(ReaderContacts.Target)] = active ? multilingual.Id : "",
                    [nameof(ReaderContacts.Mode)] = active ? "signal" : null
                };
                return WebUtility.HtmlDecode((await renderer.RenderComponentAsync<ReaderContacts>(
                    ParameterView.FromDictionary(args))).ToHtmlString());
            }
            var choices = await Render(view);
            Check.That(choices.Contains("Find someone") && choices.Contains("Contact name") &&
                choices.Contains("Understands") && choices.Contains("Reply to speech") &&
                choices.Contains("High · Low · Gesture or signal · Spoken reply possible") &&
                choices.Contains("Gestures and signals only") && choices.Contains("Signal to L’hôtesse") &&
                choices.Contains("guide.png") && !choices.Contains("hidden.png") && !choices.Contains("Change environment"),
                "describe contact options before choosing and preserve masked portraits");
            var compact = await Render(view with { Contacts = [masked] });
            Check.That(!compact.Contains("Find someone") && compact.Contains("Gestures and signals only"),
                "a single contact needs no filters");
            var generic = await Render(view with { Contacts = [plain, masked] });
            Check.That(!generic.Contains("Understands"), "unnamed speech does not invent a language");
            var conversation = await Render(view, true);
            Check.That(!conversation.Contains("Find someone") && conversation.Contains("Signal to André") &&
                conversation.Contains("id=\"dialogue-mode\"") && conversation.Contains("Speak to Lee"),
                "preserve communication controls and recipient switching during a conversation");
        });
        Console.WriteLine("Passed contact names, speech, signals, listener languages, method previews and masked portraits.");
    }
}
