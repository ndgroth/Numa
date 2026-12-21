using Numa.Core;

namespace Numa.BookStudio;

// A language learned or lost later in a paragraph cannot alter an earlier exchange.
// Read each new observation as a change to the fields the source actually specifies.
internal sealed class CommunicationTimeline
{
    private readonly Dictionary<string,(int Order, string Text)> paragraphs;
    private readonly Dictionary<string, List<((int Paragraph, int Offset) At, CommunicationProfile Profile)>> history = [];
    private readonly Dictionary<(string Id, int Paragraph), List<(int Offset, string Signal)>> responses = [];

    internal CommunicationTimeline(ImportedBook source, IEnumerable<CastProfile> cast)
    {
        paragraphs = source.Chapters.SelectMany(c => c.Paragraphs)
            .Select((p,i) => (p.Id, Order:i, p.Text)).ToDictionary(p => p.Id, p => (p.Order, p.Text));
        foreach (var actor in cast.Where(p => p.Communication.Count > 0))
        {
            var profile = new CommunicationProfile();
            var events = actor.Communication.Select(c => (At: Position(c.Evidence, last:true), c.Profile, c.EncounterOnly))
                .Where(e => e.At.HasValue).OrderBy(e => e.At);
            foreach (var (position, change, single) in events)
            {
                var at = position!.Value;
                if (single)
                {
                    var key = (actor.Id, at.Paragraph);
                    if (!responses.TryGetValue(key, out var replies)) responses[key] = replies = [];
                    replies.Add((at.Offset, change.Signal!));
                    continue;
                }
                profile = Update(profile, change);
                if (!history.TryGetValue(actor.Id, out var changes)) history[actor.Id] = changes = [];
                changes.Add((at, profile));
            }
        }
    }

    private static CommunicationProfile Update(CommunicationProfile prior, CommunicationProfile change)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var understood = change.Understands ?? prior.Understands;
        if (understood is { Count: > 0 } && change.DoesNotUnderstand is { } lost)
        {
            var retained = understood.Except(lost, comparer).ToArray();
            // Losing the last known language does not prove that none remain.
            understood = retained.Length == 0 ? null : retained;
        }
        var excluded = (change.DoesNotUnderstand ?? []).Concat(prior.DoesNotUnderstand ?? [])
            .Except(change.Understands ?? [], comparer).Take(12).ToArray();
        return new()
        {
            Speaks = change.Speaks ?? prior.Speaks,
            Understands = understood,
            DoesNotUnderstand = excluded.Length == 0 ? null : excluded,
            Signal = change.Signal ?? prior.Signal
        };
    }

    private (int Paragraph, int Offset)? Position(StudioEvidence source, bool last)
    {
        if (!paragraphs.TryGetValue(source.ParagraphId, out var paragraph)) return null;
        var index = last ? paragraph.Text.LastIndexOf(source.Quote, StringComparison.Ordinal)
                         : paragraph.Text.IndexOf(source.Quote, StringComparison.Ordinal);
        return index < 0 ? null : (paragraph.Order, index + source.Quote.Length);
    }

    internal Dictionary<string,CommunicationProfile>? At(AdaptedScene scene)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId || scene.Evidence.FirstOrDefault() is not { } focus ||
            Position(focus, last:false) is not { } end) return null;
        return At(scene.Present.Append(scene.Viewpoint), end);
    }

    internal Dictionary<string,CommunicationProfile>? AtExchange(DialoguePair pair)
    {
        var (index, text) = paragraphs[pair.Opening.Evidence.ParagraphId];
        var offset = text.Length - text.TrimStart().Length + pair.Opening.Start;
        return At([pair.Opening.Actor!, pair.Reply.Actor!], (index, offset));
    }

    private Dictionary<string,CommunicationProfile>? At(IEnumerable<string> participants, (int Paragraph, int Offset) end)
    {
        Dictionary<string,CommunicationProfile>? current = null;
        foreach (var id in participants)
        {
            var profile = history.GetValueOrDefault(id)?.LastOrDefault(c => c.At.CompareTo(end) <= 0).Profile;
            if (responses.GetValueOrDefault((id, end.Paragraph))?.LastOrDefault(c => c.Offset <= end.Offset).Signal is { } signal)
                profile = (profile ?? new CommunicationProfile()) with { Signal = signal };
            if (profile is not null) (current ??= [])[id] = profile;
        }
        return current;
    }
}
