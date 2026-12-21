using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Work only with the ways this viewpoint can address each person here.
// A listener may understand a language without being able to reply in it.
internal sealed class ContactBrowser(IReadOnlyList<DialoguePartner> contacts)
{
    internal enum Method { Any, Speech, Signal, SignalOnly }
    internal enum Reply { Any, Spoken, WithoutSpeech }

    public string Query { get; set; } = "";
    public Method Via { get; set; }
    public Reply Response { get; set; }
    public string Language { get; set; } = "";
    public bool Filtered => Query.Length > 0 || Via != Method.Any || Language.Length > 0 || Response != Reply.Any;
    public bool CompareReplies { get; } = contacts.Any(p => p.CanReplyAloud) && contacts.Any(p => p.CanSpeak && !p.CanReplyAloud);
    public bool HasSpeech { get; } = contacts.Any(p => p.CanSpeak);
    public bool HasSignals { get; } = contacts.Any(CanSignal);
    public bool HasSignalOnly { get; } = contacts.Any(p => !p.CanSpeak && CanSignal(p));
    public string[] Languages { get; } = contacts.SelectMany(p => p.Modes).Where(NamedLanguage)
        .Select(m => m.Label).Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
    private IReadOnlyList<DialoguePartner>? matches;
    public IReadOnlyList<DialoguePartner> Matches => matches ?? contacts;

    private static bool CanSignal(DialoguePartner person) => person.Modes.Any(m => m.Signal);
    private static bool NamedLanguage(DialogueOption mode) =>
        !mode.Signal && mode.Id != "speech" && !string.IsNullOrWhiteSpace(mode.Label);

    public void Filter()
    {
        if (Via == Method.SignalOnly)
        {
            Language = "";
            Response = Reply.Any;
        }
        matches = Filtered ? contacts.Where(MatchesContact).ToArray() : null;
    }

    private bool MatchesContact(DialoguePartner person)
    {
        if (!ReaderDiscovery.Contains(person.Name, Query)) return false;
        if (Language.Length > 0 && !person.Modes.Any(m =>
            NamedLanguage(m) && string.Equals(m.Label, Language, StringComparison.OrdinalIgnoreCase))) return false;
        if (Response != Reply.Any && (!person.CanSpeak || person.CanReplyAloud != (Response == Reply.Spoken))) return false;
        return Via switch
        {
            Method.Speech => person.CanSpeak,
            Method.Signal => CanSignal(person),
            Method.SignalOnly => !person.CanSpeak && CanSignal(person),
            _ => true
        };
    }

    public void Clear()
    {
        Query = Language = "";
        Via = Method.Any;
        Response = Reply.Any;
        Filter();
    }
}
