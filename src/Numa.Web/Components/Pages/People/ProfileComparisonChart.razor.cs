using Microsoft.AspNetCore.Components;
using Numa.Core;
using Numa.Web.Services;
using System.Globalization;
using System.Text;

namespace Numa.Web.Components.Pages;

public partial class ProfileComparisonChart
{
    [Parameter, EditorRequired] public ProfileDashboard Data { get; set; } = null!;
    [Parameter] public string? Address { get; set; }
    [Parameter] public int Chapter { get; set; }
    [Parameter] public int Minute { get; set; }
    [Parameter] public int First { get; set; }
    [Parameter] public int Last { get; set; }
    [Parameter] public bool Zoomed { get; set; }
    [Parameter] public EventCallback<ProfileFocus> Selected { get; set; }
    [Parameter] public EventCallback<int> Moved { get; set; }
    [Parameter] public EventCallback ToggleZoom { get; set; }
    [Parameter] public EventCallback Reset { get; set; }

    private const int Span = ProfileTimeline.MinutesPerChapter;
    private const int EventPage = 6;
    private const string Sources = "sources", Traits = "traits", Pair = "pair";
    private static readonly (string Key, string Label, string Description)[] Metrics =
    [
        ("manuscript", "Manuscript", "Before author edits"),
        ("author", "Author baseline", "Shared scores including author edits"),
        ("reading", "This reading", "Effective scores on this path"),
        ("expressed", "Expressed", "Estimated outward behavior"),
        ("perceived", "Perceived", "How the observer interpreted it")
    ];

    private sealed record Series(string Key, string Label, string Description, string Level, string Path,
        ProfilePoint[] Dots, string? Manuscript = null, string? Author = null);
    private sealed record ChartRow(ProfileTrack Track, string Who, TraitObservation[] Cues,
        IReadOnlyDictionary<string, string> Levels);
    private sealed record Event(long Time, string Kind, string Label, string Title, string? Reason, int? Revision = null);
    private sealed record Marker(long Time, int Count, string Name, string Label);

    private readonly HashSet<string> hidden = [];
    private readonly List<string> extra = [];
    private readonly Dictionary<(bool Reverse, string Address), ProfileBreakdown?> breakdowns = [];
    private HashSet<string> observed = [];
    private ProfileDashboard? previous;
    private ProfileTrack trait = null!;
    private string mode = Sources, metric = "reading", filter = "all";
    private bool overlay, hour;
    private int eventOffset;
    private ChartRow[] rows = [];
    private Series[] lines = [];
    private Event[] allEvents = [], events = [];
    private long start, end, selected;
    private int Capacity => mode == Pair ? 2 : 4;
    private bool Overlay => mode != Sources && metric == "reading" && overlay;
    private bool FocusHour => Zoomed && hour;
    private long? Previous => events.LastOrDefault(e => e.Time < selected)?.Time;
    private long? Next => events.FirstOrDefault(e => e.Time > selected)?.Time;
    private static long At(int chapter, int minute) => (long)chapter * Span + minute;
    private static long Time(ProfilePoint point) => At(point.Chapter, point.Minute);
    private string X(long time) => (100d * (time - start) / (end - start)).ToString("0.###", CultureInfo.InvariantCulture);
    private static string Signed(int value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
    private static string Percent(int? value) => value == null ? "Unknown" : $"{value}%";
    private bool HasEvidence(ProfileTrack item) => item.Reading.Count != 0 || item.Baseline.Count != 0 || observed.Contains(item.Key);
    private IEnumerable<ProfileTrack> Options => Data.Tracks.Where(t => t != trait && !extra.Contains(t.Address))
        .OrderByDescending(HasEvidence).ThenBy(t => t.Directed != trait.Directed).ThenBy(t => t.Label);
    private void Toggle(string key)
    {
        if (!hidden.Add(key)) hidden.Remove(key);
    }
    private Task Choose(string? address) => address == null ? Task.CompletedTask :
        Selected.InvokeAsync(new(address, Chapter, Minute));
    private Task Move(ChangeEventArgs args) => int.TryParse(args.Value?.ToString(), out var position)
        ? Moved.InvokeAsync(position) : Task.CompletedTask;
    private Task Jump(long? time) => time is long at
        ? Selected.InvokeAsync(new(trait.Address, (int)(at / Span), (int)(at % Span))) : Task.CompletedTask;
    private void View(string next)
    {
        if (next == mode) return;
        mode = next;
        extra.Clear();
        hidden.Clear();
        filter = "all";
        if (mode == Traits && Options.FirstOrDefault(HasEvidence) is { } another)
            extra.Add(another.Address);
        Refresh();
    }

    private void Add(ChangeEventArgs args)
    {
        if (extra.Count + 1 >= Capacity || args.Value is not string address ||
            !Options.Any(t => t.Address == address)) return;
        extra.Add(address);
        hidden.Clear();
        Refresh();
    }

    private void Remove(string address)
    {
        extra.Remove(address);
        hidden.Clear();
        Refresh();
    }

    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(Data, previous))
        {
            previous = Data;
            observed = Data.Observations.Select(o => o.Trait).ToHashSet(StringComparer.Ordinal);
            breakdowns.Clear();
            hidden.Clear();
            extra.Clear();
            if (mode == Pair && Data.Counterpart == null) mode = Sources;
        }
        var chosen = Data.Tracks.FirstOrDefault(t => t.Address == Address) ??
            Data.Tracks.FirstOrDefault(t => observed.Contains(t.Key)) ?? Data.Tracks.FirstOrDefault(HasEvidence) ?? Data.Tracks.First();
        if (trait != chosen)
        {
            hidden.Clear();
            extra.Remove(chosen.Address);
            filter = "all";
        }
        trait = chosen;
        if (!Zoomed) hour = false;
        Refresh();
    }

    private void Refresh()
    {
        selected = At(Chapter, Minute);
        var primary = new ProfileChartSubject(Data.Actor, Data.Target, Data.TargetId, Data.Tracks,
            Data.Events, Data.Observations, Data.Breakdown);
        var result = new List<ChartRow>();
        var incidents = new List<Event>();
        void Include(ProfileChartSubject person, ProfileTrack item, bool reverse)
        {
            // A custom trait or installation measure may exist on just one side.
            // In that case the missing side has no values of its own.
            var track = person.Tracks.FirstOrDefault(t => t.Address == item.Address) ??
                new ProfileTrack(item.Key, item.Label, item.Group, [], [], [], []) { Directed = item.Directed };
            string who = person.Actor + (track.Directed ? $" → {person.Target}" : "");
            string label = $"{who} · {track.Label}";
            var observedCues = ProfileCharacteristic.Find(track.Key)?.Directed == track.Directed
                ? person.Observations.Where(o => o.Trait == track.Key).ToArray() : [];
            if (!breakdowns.TryGetValue((reverse, track.Address), out var analysis))
                breakdowns[(reverse, track.Address)] = analysis = person.Breakdown(track.Key, track.Directed);
            incidents.AddRange(Events(person, track, label, observedCues, analysis));
            // Observations are newest first. Show the last reading per minute
            // on the graph while retaining each receipt in the event list.
            var chronological = observedCues.DistinctBy(o => (o.Chapter, o.Minute))
                .OrderBy(o => At(o.Chapter, o.Minute)).ToArray();
            result.Add(new(track, who, chronological, Levels(track, chronological)));
        }

        foreach (var item in extra.Take(mode == Sources ? 0 : Capacity - 1)
            .Select(address => Data.Tracks.First(t => t.Address == address)).Prepend(trait))
        {
            Include(primary, item, false);
            if (mode == Pair && Data.Counterpart != null) Include(Data.Counterpart.Value, item, true);
        }
        rows = result.ToArray();
        allEvents = incidents.Where(e => e.Time >= At(First, 0) && e.Time < At(Last + 1, 0))
            .OrderBy(e => e.Time).ThenBy(e => e.Revision).ToArray();
        FilterEvents();
        start = At(Zoomed ? Chapter : First, FocusHour ? Minute / 60 * 60 : 0);
        int lastChapter = Zoomed ? Chapter : Last;
        var latest = rows.SelectMany(r => r.Track.Reading.Concat(r.Track.Baseline).Concat(r.Track.Manuscript))
            .Where(p => p.Chapter == lastChapter).Select(Time)
            .Concat(allEvents.Select(e => e.Time).Where(t => t / Span == lastChapter))
            .Append(At(lastChapter, Chapter == lastChapter ? Minute : 0)).Max();
        end = Zoomed ? Math.Min(At(Chapter, Span - 1), FocusHour ? start + 59 :
            start + ((latest - start) / 60 + 1) * 60) : latest;
        lines = mode == Sources
            ? Metrics.Select(m => Plot(rows[0], m.Key, m.Key, m.Label, m.Description)).ToArray()
            : rows.Select((r, i) => Plot(r, metric, $"series-{i}",
                mode == Pair ? $"{r.Who} · {r.Track.Label}" : r.Track.Label +
                    (r.Track.Directed ? $" → {Data.Target}" : ""),
                $"{r.Who} · {Metrics.First(m => m.Key == metric).Label}")).ToArray();
    }

    private Series Plot(ChartRow row, string source, string key, string label, string description)
    {
        var track = row.Track;
        var points = source switch
        {
            "manuscript" => track.Manuscript,
            "author" => track.Baseline,
            "reading" => track.Reading,
            _ => row.Cues.Select(o => new ProfilePoint("", null, o.Trait, o.Chapter, o.Minute,
                source == "expressed" ? o.Expressed : o.Perceived)).ToArray()
        };
        var path = new StringBuilder();
        if (source is "expressed" or "perceived")
        {
            // Stop at a missing chapter. Fleeting reactions are discrete
            // observations, so a curve between them would imply persistence.
            if (track.Layer != ProfileLayer.Emotion)
            {
                int first = 0;
                for (int i = 1; i <= points.Count; i++)
                {
                    if (i < points.Count && points[i].Chapter <= points[i-1].Chapter + 1) continue;
                    if (i - first > 1 && Time(points[first]) <= end && Time(points[i-1]) >= start)
                        path.Append(CharacteristicCurve.Plot(points.Skip(first).Take(i - first).ToArray(),
                            start, end, betweenSamples: true));
                    first = i;
                }
            }
        }
        else path.Append(CharacteristicCurve.Plot(points, start, end));
        var dots = points.Where(p => Time(p) >= start && Time(p) <= end).ToArray();
        if (dots.Length > 96)
        {
            // Keep both ends and the selected point when reducing marker density.
            var all = dots;
            dots = Enumerable.Range(0, 96).Select(i => all[(int)((long)i * (all.Length - 1) / 95)])
                .Concat(all.Where(p => Time(p) == selected)).Distinct().ToArray();
        }
        return new(key, label, description, row.Levels[source], path.ToString(), dots,
            Overlay ? CharacteristicCurve.Plot(track.Manuscript, start, end) : null,
            Overlay ? CharacteristicCurve.Plot(track.Baseline, start, end) : null);
    }

    private Dictionary<string, string> Levels(ProfileTrack track, TraitObservation[] cues)
    {
        string Score(IReadOnlyList<ProfilePoint> points) =>
            ProfileTimeline.Evaluate(points, Chapter, Minute) is int value ?
                CharacteristicCurve.Percent(value, ProfileTimeline.SourcePoint(points, Chapter, Minute)) : "Unknown";
        var cue = cues.FirstOrDefault(o => o.Chapter == Chapter && o.Minute == Minute);
        return new()
        {
            ["manuscript"] = Score(track.Manuscript),
            ["author"] = Score(track.Baseline),
            ["reading"] = Score(track.Reading),
            ["expressed"] = cue == null ? "Unknown" : $"≈{cue.Expressed}%",
            ["perceived"] = cue == null ? "Unknown" : $"≈{cue.Perceived}%"
        };
    }

    private IEnumerable<Event> Events(ProfileChartSubject person, ProfileTrack item, string label,
        TraitObservation[] cues, ProfileBreakdown? analysis)
    {
        var causes = analysis?.Causes ?? [];
        foreach (var cause in causes)
        {
            string change = $"{Percent(cause.Before)} → {Percent(cause.After)}";
            string type = cause.Easing ? "Relief" : cause.Lasting ? "Lasting change" : "Response";
            yield return new(At(cause.Chapter, cause.Minute), "story", label, $"{type} · {change}",
                cause.Reason, cause.Revision);
        }
        foreach (var point in person.Events.Where(e => e.Trait == item.Key && e.TargetId == (item.Directed ? person.TargetId : null)))
        {
            if (causes.Any(c => c.Revision == point.Revision && c.Reason == point.Reason)) continue;
            yield return new(At(point.Chapter, point.Minute), "story", label,
                $"Turning point · {Signed(point.Change)} points", point.Reason, point.Revision);
        }
        foreach (var cue in cues)
            yield return new(At(cue.Chapter, cue.Minute), "observation", label,
                $"{ProfileInspection.EvidenceKind(cue.Source)} · Expressed ≈{cue.Expressed}% · Perceived ≈{cue.Perceived}%",
                cue.Evidence, cue.Revision);
        foreach (var point in item.Edits)
            yield return new(Time(point), "edit", label, $"Private edit · {point.Value}%", null);
        foreach (var point in item.AuthorPoints)
            yield return new(Time(point), "edit", label, $"Author edit · {point.Value}%", null);
        foreach (var point in item.Manuscript)
            yield return new(Time(point), "baseline", label,
                $"Manuscript{(point.Step ? " step" : "")} · {CharacteristicCurve.Percent(point.Value, point)}", point.Evidence);
    }

    private void FilterEvents()
    {
        eventOffset = 0;
        events = filter == "all" ? allEvents : allEvents.Where(e => e.Kind == filter).ToArray();
    }

    private IEnumerable<long> Ticks()
    {
        int parts = Zoomed ? 4 : Math.Min(4, Last - First);
        for (int i = 0; i <= parts; i++)
            yield return Zoomed ? start + i * (end - start) / parts : At(First + i * (Last - First) / parts, 0);
    }

    private IEnumerable<Marker> Markers()
    {
        // Keep neighboring buttons separate even on a narrow phone. Previous
        // and next event still visit every exact time in a cluster.
        var visible = events.Where(e => e.Time >= start && e.Time <= end).ToArray();
        for (int i = 0; i < visible.Length;)
        {
            int j = i + 1;
            while (j < visible.Length && (visible[j].Time - visible[i].Time) * 6 < end - start) j++;
            var entry = visible[i];
            for (int k = i + 1; k < j; k++)
                if (visible[k].Time == selected) { entry = visible[k]; break; }
            string detail = (j == i + 1 ? "" : $"{j - i} events including ") + $"{entry.Label} · {entry.Title}";
            string tag = entry.Kind switch { "story" => "Event", "edit" => "Edit", "observation" => "Cue", _ => "Base" };
            yield return new(entry.Time, j - i, $"Chapter {entry.Time / Span}, +{entry.Time % Span} min · {detail}", tag);
            i = j;
        }
    }
}
