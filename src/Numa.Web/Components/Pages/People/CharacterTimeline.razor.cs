using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class CharacterTimeline
{
    [Parameter, EditorRequired] public ReadingView View { get; set; } = null!;
    [Parameter] public bool Busy { get; set; }
    [Parameter, EditorRequired] public EventCallback Saved { get; set; }

    private const int PageSize = 8;
    private enum Section { Personal, Relationships, Emotions, Perceptions, Motivations, History, Reasoning, Comparison, Graph, Knowledge, Causes, Simulation, Review }
    private static readonly Section[] Sections = Enum.GetValues<Section>().Where(s => s != Section.Review).ToArray();
    private Section section;
    private static bool Overview(Section value) =>
        value is Section.Perceptions or Section.Motivations or Section.History or Section.Comparison or Section.Graph or Section.Causes or Section.Knowledge;
    private string? lastPartner, comparisonKey, graphKey;
    private ElementReference dialog, actorField;
    private CancellationTokenSource? session, analysis;
    private ProfileSnapshot? snapshot, pending;
    private ProfileInspection? inspection;
    private ProfileTrack? track;
    private ProfilePoint[] points = [];
    private string? error, message, analysisNote;
    private string custom = "";
    private int chapter, minute, page;
    private int? value;
    private ProfileDuration duration;
    private bool present, focusActor, loading, saving, zoom, step, picked, author;
    private (int? Value, bool Step, ProfileDuration Duration) original;
    private bool Modified => track != null && original != (value, step, duration);
    private bool Working => Busy || loading || saving;
    private bool Zoomed => zoom || snapshot?.Chapters.Count == 1;
    private IReadOnlyList<ProfilePoint> Curve(ProfileTrack item) => author ? item.Baseline : item.Reading;
    private IReadOnlyList<ProfilePoint> Edits(ProfileTrack item) => author ? item.AuthorPoints : item.Edits;
    private ProfilePoint? EditedPoint => track == null ? null :
        Edits(track).FirstOrDefault(p => p.Chapter == chapter && p.Minute == minute);

    private Task Open()
    {
        if (Working || session != null) return Task.CompletedTask;
        session = new();
        present = true;
        return Load(null, null);
    }

    private Task Show(Section next)
    {
        if (section == next || Working || snapshot is not { } data || !CanLeave()) return Task.CompletedTask;
        if (next == Section.Reasoning) return Inspect();
        if (next is Section.Simulation or Section.Review)
        {
            CancelAnalysis();
            inspection = null;
            section = next;
            error = null;
            return Task.CompletedTask;
        }
        bool pair = next is Section.Relationships or Section.Perceptions ||
            Overview(next) && data.People.Count > 1;
        var target = pair ? data.TargetId ?? lastPartner : null;
        if (next == Section.Comparison && track != null && !Overview(section))
            comparisonKey = track.Address;
        if (next == Section.Graph)
            graphKey = section == Section.Comparison && comparisonKey?.StartsWith("directed:", StringComparison.Ordinal) == true
                ? comparisonKey["directed:".Length..] : section == Section.Relationships ? track?.Key : null;
        if (section == Section.Review || pair != (data.TargetId != null) || Overview(next) && data.Dashboard == null)
            return Load(data.ActorId, target, suggestTarget: pair, next: next);
        CancelAnalysis();
        inspection = null;
        author = false;
        section = next;
        Select(Preferred(data));
        return Task.CompletedTask;
    }

    private async Task Inspect()
    {
        if (Working || session == null || snapshot == null || inspection != null || !CanLeave()) return;
        var token = session.Token;
        CancelAnalysis();
        loading = true;
        error = null;
        try
        {
            var report = await Profiles.InspectAsync(View.Id, snapshot.Revision, token);
            if (!token.IsCancellationRequested)
            {
                inspection = report;
                section = Section.Reasoning;
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                error = ex is InvalidOperationException ? ex.Message : "Couldn’t load the decisions for this reading.";
        }
        finally
        {
            if (!token.IsCancellationRequested) loading = false;
        }
    }

    private Task ActorChanged(string? actor) => Load(actor, null, suggestTarget: snapshot?.TargetId != null);
    private Task TargetChanged(string? target) => Load(snapshot?.ActorId, target);
    private Task ReverseRelationship() => snapshot is { TargetId: { } other } data
        ? Load(other, data.ActorId) : Task.CompletedTask;

    private Task Explore(string key)
    {
        if (Working || !CanLeave()) return Task.CompletedTask;
        TraitChanged(key);
        return Show(Section.Graph);
    }

    private Task CompareEdge((string Actor, string Target, string Trait) edge)
    {
        if (Working || snapshot == null || section != Section.Graph || !CanLeave()) return Task.CompletedTask;
        comparisonKey = "directed:" + edge.Trait;
        return edge.Actor == snapshot.ActorId && edge.Target == snapshot.TargetId
            ? Show(Section.Comparison) : Load(edge.Actor, edge.Target, next: Section.Comparison);
    }

    private Task Load(string? actor, string? target, bool suggestTarget = false, Section? next = null) =>
        CanLeave() ? Run(token => Profiles.LoadAsync(View.Id, actor, target, token, suggestTarget,
            dashboard: Overview(next ?? section)), next: next) : Task.CompletedTask;

    private async Task Follow(ProfileFocus point)
    {
        if (Working || snapshot == null || !CanLeave()) return;
        if (point.TargetId != null && point.TargetId != snapshot.TargetId)
        {
            await Load(snapshot.ActorId, point.TargetId, next: Section.Comparison);
            if (snapshot?.TargetId != point.TargetId || error != null) return;
        }
        section = Section.Comparison;
        comparisonKey = point.Address;
        GoTo(point.Chapter, point.Minute);
    }

    private Task SetInfluence(bool enabled) => snapshot is { } data && CanLeave() ?
        Run(token => Profiles.SetInfluenceAsync(View.Id, data.Revision, data.ActorId, data.TargetId, enabled, token),
            "Profile settings saved.") : Task.CompletedTask;

    private Task ReviewSimulation(SimulationDraft draft) => StageDraft(draft, Section.Simulation);
    private Task ReviewPoint(SimulationDraft draft) => StageDraft(draft, Section.Review);

    private async Task StageDraft(SimulationDraft draft, Section source)
    {
        if (Working || section != source || snapshot?.Revision != draft.Revision ||
            draft.AuthorRevision < 0 || !CanLeave()) return;
        var proposed = draft.Point;
        var destination = proposed.TargetId == null ? Section.Personal : Section.Relationships;
        await Run(async token =>
        {
            var fresh = await Profiles.LoadAsync(View.Id, proposed.ActorId, proposed.TargetId, token);
            if (fresh.AuthorRevision != draft.AuthorRevision || fresh.Revision != draft.Revision ||
                fresh.ActorId != proposed.ActorId || fresh.TargetId != proposed.TargetId ||
                !fresh.Chapters.Contains(proposed.Chapter) || proposed.Minute is < 0 or >= ProfileTimeline.MinutesPerChapter ||
                proposed.Value is < 0 or > 100 ||
                source == Section.Simulation && (fresh.Chapter != proposed.Chapter || fresh.Minute != proposed.Minute) ||
                fresh.Tracks.All(t => t.Key != proposed.Trait))
                throw new InvalidOperationException("The profile changed. Reopen the tool before reviewing this point.");
            return fresh;
        }, next: destination, estimate: false);
        if (session == null || section != destination || snapshot == null || error != null) return;

        // Stage just the value explicitly entered for this trial. Neither a
        // private reading score nor a predicted response can become an edit.
        chapter = proposed.Chapter;
        minute = proposed.Minute;
        author = picked = true;
        Select(snapshot.Tracks.First(t => t.Key == proposed.Trait));
        value = proposed.Value;
        step = proposed.Step;
        duration = proposed.Duration;
        message = source == Section.Simulation ? "Simulation draft. Review this point, then save to share it with all readings." :
            "Review draft. Check the chapter, timing and value before saving a shared author point.";
    }

    private void DestinationChanged(string? destination)
    {
        if (track == null || !CanLeave()) return;
        author = destination == "author" && snapshot?.AuthorRevision >= 0;
        picked = true;
        Select(track);
    }

    private bool CanLeave()
    {
        if (!Modified) return true;
        error = "Save the point or discard your changes before leaving this selection.";
        return false;
    }

    private Task Save(bool remove, bool destination)
    {
        // A click sent before the destination selector finished updating
        // must never turn a private edit into a change for the edition.
        if (destination != author || snapshot is not { } data || author && data.AuthorRevision < 0 || track == null ||
            !remove && value is not (>= 0 and <= 100))
            return Task.CompletedTask;
        var edit = remove ? EditedPoint : new ProfilePoint(data.ActorId, data.TargetId, track.Key,
            chapter, minute, value!.Value, step, Duration: duration);
        if (edit == null || remove && !CanLeave()) return Task.CompletedTask;
        if (author)
            return Run(token => Profiles.SaveAuthorAsync(View.Id, data.AuthorRevision, edit, remove, token),
                remove ? "Author point removed." : "Author point saved.", refreshReader: false);
        return Run(token => Profiles.SaveAsync(View.Id, data.Revision, edit, remove, token),
            remove ? "Edit removed." : "Point saved.");
    }

    private async Task Run(Func<CancellationToken, Task<ProfileSnapshot>> operation, string? confirmation = null,
        bool refreshReader = true, Section? next = null, bool estimate = true)
    {
        if (Working || session == null || session.IsCancellationRequested) return;
        var token = session.Token;
        CancelAnalysis();
        loading = confirmation == null;
        saving = !loading;
        error = message = null;
        try
        {
            var data = await operation(token);
            token.ThrowIfCancellationRequested();
            if (data.Chapters.Count == 0 || data.People.Count == 0 || data.Tracks.Count == 0)
                throw new InvalidOperationException("This edition has no character profile to display.");

            var first = snapshot == null;
            if (snapshot?.ActorId != data.ActorId) lastPartner = null;
            if (data.TargetId != null) lastPartner = data.TargetId;
            if (next != null) section = next.Value;
            inspection = null;
            if (loading || data.AuthorRevision < 0) author = false;
            snapshot = data;
            pending = null;
            analysisNote = data.AnalysisNote;
            if (first || !data.Chapters.Contains(chapter))
            {
                chapter = data.Chapters.Contains(data.Chapter) ? data.Chapter : data.Chapters[0];
                minute = data.Minute;
            }
            focusActor = first;
            picked = saving;
            Select(Preferred(data));
            if (saving)
            {
                if (refreshReader) await Saved.InvokeAsync();
                if (!token.IsCancellationRequested) message = confirmation;
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                error = ex is InvalidOperationException ? ex.Message : saving
                    ? "Couldn’t confirm the edit. Reopen this profile to check the saved value."
                    : "Couldn’t load the character profile. Close the window and try again.";
        }
        finally
        {
            if (!token.IsCancellationRequested) loading = saving = false;
        }
        if (estimate && !token.IsCancellationRequested && error == null && confirmation == null &&
            !Overview(section) && snapshot?.CanEstimate == true)
            await Estimate();
    }

    private IReadOnlyList<ProfileTrack> VisibleTracks(ProfileSnapshot data) =>
        section == Section.Emotions ? data.Tracks.Where(t => t.Layer == ProfileLayer.Emotion).ToArray() : data.Tracks;

    private ProfileTrack Preferred(ProfileSnapshot data)
    {
        var tracks = VisibleTracks(data);
        var previous = tracks.FirstOrDefault(t => t.Key == track?.Key);
        if (picked && previous != null) return previous;
        return MostInformative(tracks, chapter, minute, author) ?? previous ?? tracks.FirstOrDefault() ?? data.Tracks[0];
    }

    internal static ProfileTrack? MostInformative(IReadOnlyList<ProfileTrack> tracks, int chapter, int minute, bool author)
    {
        // Prefer a changing history to the first trait in catalogue order.
        // Count distinct chapters, so repeated observations within one scene
        // and duplicate baseline/reading values don't dominate the selection.
        ProfileTrack? best = null;
        (bool ChangingLine, bool Line, bool Current, bool Changes, int Chapters) rank = default;
        foreach (var item in tracks)
        {
            var curve = author ? item.Baseline : item.Reading;
            if (curve.Count == 0 && item.Baseline.Count == 0) continue;
            var chapters = item.Baseline.Concat(curve).Select(p => p.Chapter).Distinct().Count();
            bool changes = Varies(item.Baseline) || Varies(curve);
            bool line = chapters > 1 && (Sustained(item.Baseline) || Sustained(curve) ||
                CharacteristicCurve.TrendIntervals(item.Baseline).Any());
            var candidate = (line && changes, line, ProfileTimeline.Evaluate(curve, chapter, minute) != null,
                changes, chapters);
            if (best != null && candidate.CompareTo(rank) <= 0) continue;
            rank = candidate;
            best = item;
        }
        return best;

        static bool Sustained(IReadOnlyList<ProfilePoint> series) =>
            series.Any(p => p.Duration != ProfileDuration.ChapterOnly && !p.SceneOnly &&
                (p.ThroughChapter == null || p.ThroughChapter > p.Chapter));

        static bool Varies(IReadOnlyList<ProfilePoint> series) =>
            series.Count > 1 && series.Any(p => p.Value != series[0].Value);
    }

    private async Task Estimate()
    {
        if (Working || session == null || analysis != null || snapshot is not { CanEstimate: true } data) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        analysis = request;
        // The automatic path is the second await of a load. Render the
        // chapter controls before waiting for a model response.
        await InvokeAsync(StateHasChanged);
        try
        {
            var estimated = await Profiles.EstimateAsync(View.Id, data.ActorId, data.TargetId, chapter, request.Token);
            if (request.IsCancellationRequested || !ReferenceEquals(snapshot, data)) return;
            if (estimated.Revision != data.Revision || estimated.AuthorRevision != data.AuthorRevision ||
                estimated.ActorId != data.ActorId || estimated.TargetId != data.TargetId)
            {
                analysisNote = "The reading changed. Reopen this profile to refresh its values.";
                return;
            }
            if (Modified)
            {
                // Keep both the draft and the surrounding controls stable while editing.
                pending = estimated;
                analysisNote = "Analysis complete. Save or discard your edit to refresh the estimates.";
            }
            else ApplyAnalysis(estimated);
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                analysisNote = "Analysis was unavailable. Existing estimates and edits are still shown.";
        }
        finally
        {
            if (ReferenceEquals(analysis, request)) analysis = null;
        }
    }

    private void ApplyAnalysis(ProfileSnapshot data)
    {
        snapshot = data;
        analysisNote = data.AnalysisNote;
        // A newly selected custom trait won't be present until the first point is saved.
        if (picked && track != null && data.Tracks.All(t => t.Key != track.Key)) return;
        Select(Preferred(data));
    }

    private void CancelAnalysis()
    {
        analysis?.Cancel();
        analysis = null;
    }

    private enum Availability { Current, Elsewhere, Other, Unrated }
    private bool HasPoints(ProfileTrack item) => Curve(item).Count > 0 || item.Baseline.Count > 0;
    private Availability GroupOf(ProfileTrack item) =>
        item.Group == "Other" && HasPoints(item) ? Availability.Other :
        ProfileTimeline.Evaluate(Curve(item), chapter, minute) != null ? Availability.Current :
        HasPoints(item) ? Availability.Elsewhere : Availability.Unrated;
    private static string GroupTitle(Availability group) => group switch
    {
        Availability.Current => "At this moment",
        Availability.Elsewhere => "Other evidence",
        Availability.Other => "Other",
        _ => "Unrated"
    };

    private (int? Score, ProfilePoint? Source) Displayed(ProfileTrack item)
    {
        var curve = Curve(item);
        if (ProfileTimeline.Evaluate(curve, chapter, minute) is int v)
            return (v, CharacteristicCurve.Source(curve, chapter, minute));
        var source = item.Baseline.Count > 0 ? item.Baseline : curve;
        return (null, source.FirstOrDefault(p => p.Chapter >= chapter) ?? source.LastOrDefault());
    }

    private string Rating(ProfileTrack item)
    {
        var (score, point) = Displayed(item);
        if (score.HasValue) return CharacteristicCurve.Percent(score.Value, point);
        return point == null ? "" : $"Ch. {point.Chapter} · {CharacteristicCurve.Percent(point.Value, point)}";
    }

    private void Select(ProfileTrack item)
    {
        track = item;
        // A temporary edit has derived boundaries in the resolved curve.
        // List the user's original point once and omit out-of-book boundaries.
        var edits = Edits(item).Concat(item.AuthorPoints).Select(p => (p.Chapter, p.Minute)).ToHashSet();
        var chapters = snapshot!.Chapters.ToHashSet();
        var authored = item.AuthorPoints.Select(p => (p.Chapter, p.Minute)).ToHashSet();
        var baseline = item.Baseline.Where(p => !authored.Contains((p.Chapter, p.Minute))).Concat(item.AuthorPoints);
        var actual = Curve(item).Where(p => !edits.Contains((p.Chapter, p.Minute)));
        points = baseline.Concat(actual).Concat(Edits(item)).Where(p => chapters.Contains(p.Chapter))
            .DistinctBy(p => p with { SceneId = null })
            .OrderBy(p => p.Chapter).ThenBy(p => p.Minute).ToArray();
        page = 0;
        ResetEdit();
    }

    private void TraitChanged(string? key)
    {
        if (CanLeave() && snapshot?.Tracks.FirstOrDefault(t => t.Key == key) is { } item)
        {
            picked = true;
            Select(item);
        }
    }

    private void ChapterChanged(int number) => GoTo(number, 0);
    private void MinuteChanged(int offset) => GoTo(chapter, offset);

    private void ClearMessage()
    {
        message = error = null;
        if (!Modified && pending != null) ResetEdit();
    }

    private void Slide(int newValue)
    {
        value = newValue;
        ClearMessage();
    }

    private void BackToReading()
    {
        if (snapshot is { } data) GoTo(data.Chapter, data.Minute);
    }

    private ProfilePoint? NearbyPoint() => points.FirstOrDefault(p =>
        p.Chapter > chapter || p.Chapter == chapter && p.Minute > minute)
        ?? points.LastOrDefault(p => p.Chapter < chapter || p.Chapter == chapter && p.Minute < minute);

    private void Move(int position)
    {
        if (Zoomed) GoTo(chapter, position);
        else if (snapshot is { } data) GoTo(data.Chapters.MinBy(c => Math.Abs(c - position)), 0);
    }

    private void GoTo(int number, int offset)
    {
        if (snapshot == null || track == null || !CanLeave()) return;
        if (!snapshot.Chapters.Contains(number) || offset is < 0 or >= ProfileTimeline.MinutesPerChapter)
        {
            error = $"Choose a chapter in this edition and a minute from 0 to {ProfileTimeline.MinutesPerChapter - 1}.";
            return;
        }
        if (chapter != number)
        {
            CancelAnalysis();
            analysisNote = null;
        }
        chapter = number;
        minute = offset;
        ResetEdit();
    }

    private void ResetEdit()
    {
        if (pending is { } result)
        {
            pending = null;
            ApplyAnalysis(result);
        }
        if (track == null) return;
        var edit = EditedPoint;
        value = edit?.Value ?? ProfileTimeline.Evaluate(Curve(track), chapter, minute);
        duration = edit?.Duration ?? ProfileDuration.UntilNextPoint;
        step = edit?.Step ?? Curve(track).Any(p => p.Chapter == chapter && p.Minute == minute && p.Step && !p.IsObservation);
        original = (value, step, duration);
        message = error = null;
    }

    private void AddTrait()
    {
        if (snapshot == null || !CanLeave()) return;
        var words = custom.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = string.Join(' ', words);
        var existing = ProfileCharacteristic.Find(name);
        var key = existing?.Key ?? (words.Length == 0 ? "" : char.ToLowerInvariant(words[0][0]) + words[0][1..]
            + string.Concat(words.Skip(1).Select(w => char.ToUpperInvariant(w[0]) + w[1..])));
        if (!ProfileCharacteristic.ValidKey(key))
        {
            error = "Begin with a letter. Use English letters, spaces and numbers.";
            return;
        }
        bool Matches(string id, string label) => id.Equals(key, StringComparison.OrdinalIgnoreCase)
            || label.Equals(name, StringComparison.OrdinalIgnoreCase);
        var known = snapshot.Tracks.FirstOrDefault(t => Matches(t.Key, t.Label));
        if (known == null && existing != null)
        {
            error = $"Choose {existing.Label} under {(existing.Directed ? "Relationships" : "Personal")}.";
            return;
        }
        picked = true;
        Select(known ?? new ProfileTrack(key, name, "Custom", [], [], [], []));
        custom = "";
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            if (present)
            {
                present = false;
                await JS.InvokeVoidAsync("numaPages.dialog", dialog, true);
            }
            if (focusActor)
            {
                focusActor = false;
                await actorField.FocusAsync();
            }
        }
        catch (JSDisconnectedException) { }
    }

    private async Task Close()
    {
        if (saving || !CanLeave()) return;
        session?.Cancel();
        try { await JS.InvokeVoidAsync("numaPages.dialog", dialog, false); }
        catch (JSDisconnectedException) { }
    }

    private void Closed()
    {
        if (saving || !CanLeave()) present = true;
        else Clear();
    }

    private void Clear()
    {
        CancelAnalysis();
        session?.Cancel();
        session?.Dispose();
        session = null;
        snapshot = pending = null;
        section = Section.Personal;
        graphKey = comparisonKey = lastPartner = null;
        inspection = null;
        track = null;
        points = [];
        error = message = analysisNote = null;
        custom = "";
        loading = saving = present = focusActor = zoom = picked = author = false;
    }

    public void Dispose() => Clear();
}
