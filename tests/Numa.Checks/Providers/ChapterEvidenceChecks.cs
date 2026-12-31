using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ChapterEvidenceChecks
{
    private const string Compass = "The brass compass was still in its wooden case.";
    private const string Ledger = "A violet ledger lay beside the window.";
    private const string Other = "The silver button was missing from the pocket.";
    private const string Secret = "The keeper stole the silver button.";

    private static PublishedBook Edition()
    {
        var book = new BookEdition
        {
            Id = "logbook", Edition = "1.0", Title = "The long crossing", Author = "Fixture",
            FormatVersion = BookEdition.DeliberationFormat, Description = "An evening at sea.",
            Cover = "cover.png", StartScene = "west", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Past", Perspective = "Third", Tone = "Quiet" },
            Characters = [new() { Id = "pilot", Name = "Lou" }, new() { Id = "clerk", Name = "Ari" }],
            Scenes = [
                new() { Id = "west", Chapter = 1, Title = "First watch", Location = "Ship", ViewpointId = "pilot",
                    ViewpointName = "Lou", Passage = "The sun went down.",
                    Actions = [new() { Id = "seal", Label = "Secure the brass compass",
                        Passage = "Lou locked the brass compass in the safe.", To = "north" },
                        new() { Id = "skip", Label = "Leave at once", Passage = Secret, To = "north" }] },
                new() { Id = "north", Chapter = 2, Title = "Second watch", Location = "Ship", ViewpointId = "pilot",
                    ViewpointName = "Lou", Passage = "Clouds covered the stars.",
                    Actions = [new() { Id = "copy", Label = "Copy the violet ledger",
                        Passage = "Lou copied the violet ledger.", To = "south" }] },
                new() { Id = "south", Chapter = 3, Title = "Third watch", Location = "Ship", ViewpointId = "pilot",
                    ViewpointName = "Lou", Passage = "A breeze rose.",
                    Actions = [new() { Id = "walk", Label = "Walk ashore", Passage = "Lou walked ashore.", To = "east" },
                        new() { Id = "turn", Label = "Turn around", Passage = "Lou found the silver button.", To = "east" },
                        new() { Id = "switch", Label = "Follow Ari", Passage = "Ari left.", To = "office" }] },
                new() { Id = "east", Chapter = 7, Title = "The shore", Location = "Desk", ViewpointId = "pilot",
                    ViewpointName = "Lou", Passage = $"{Compass}\n\n{Ledger}\n\n{Other}\n\n“Where is the brass compass?”", Ending = true },
                new() { Id = "office", Chapter = 7, Title = "A different route", Location = "Desk", ViewpointId = "clerk",
                    ViewpointName = "Ari", Passage = Compass, Ending = true }
            ]
        };
        book.Validate();
        return new(book,new(),new string('A',64),new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        var edition = Edition();
        var book = edition.Book;
        var east = edition.Scene("east");
        Scene[] targets = [east,edition.Scene("office")];
        var engine = new ReaderTurn(() => null, (b,s,_) => Task.FromResult(MenuComposer.Local(b,s)), (_,_,_) => null);
        Task<SavedRun> Move(SavedRun from,string id) =>
            engine.AdvanceAsync(edition,from,new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        var state = edition.StartReading(null);
        var start = ReaderTurn.Open(edition,state,MenuComposer.Local(edition,state));
        var first = await Move(start,"seal");
        var initial = ChapterEvidence.Build(book,first,targets,[],default).Single();
        Check.That(initial.SceneId == east.Id && initial.Sentences is [{ Start:0, PreparedAt:1, Revisions:[1] }] &&
            ContinuityHistory.Match(edition,first,east.Passage).Count == 0,
            "An unchosen outcome, another role or an unread passage was used as confirmed evidence.");

        var second = await Move(first,"copy");
        var before = JsonSerializer.Serialize(second);
        var updated = ChapterEvidence.Build(book,second,targets,[initial],default).Single();
        var lines = updated.Sentences.OrderBy(s => s.Start).ToArray();
        Check.That(lines is [{ Revisions:[1] },{ PreparedAt:2, Revisions:[2] }] &&
            ReferenceEquals(initial.Sentences[0],lines[0]) &&
            ReferenceEquals(updated,ChapterEvidence.Build(book,second,targets,[updated],default).Single()) &&
            JsonSerializer.Serialize(second) == before,
            "A later decision replaced an unrelated anchor or advanced the reading.");
        var tail = JournalWindow.From(new(second,2,DateTimeOffset.UtcNow),1,2).Save;
        var compact = ChapterEvidence.Build(book,tail,targets,[initial],default).Single();
        Check.That(compact.Sentences.Any(s => s.Revisions.SequenceEqual([1])) &&
            compact.Sentences.Any(s => s.Revisions.SequenceEqual([2])),
            "The bounded journal tail dropped older plans or renumbered its incoming turn.");
        var raw = JsonSerializer.Serialize(updated,JsonSerializerOptions.Web);
        Check.That(!new[] { "compass","violet","button","keeper","window" }.Any(w =>
            raw.Contains(w,StringComparison.OrdinalIgnoreCase)), "A serialized sentence plan disclosed prose.");
        var saved = JsonSerializer.Deserialize<ChapterFocus>(raw,JsonSerializerOptions.Web)!;
        var job = new ReadingJob("reader",state.Id,2,edition.Digest,Guid.NewGuid());
        var plan = new ChapterPlan(ChapterPlan.Version,state.Id,edition.Digest,2,2,second.State.SceneId,[],[saved]);
        var reached = await Move(second,"walk");
        var changed = await Move(second,"turn");
        using var scope = new ReadingWork(job,plan);
        var prepared = ChapterEvidence.ForArrival(edition,reached,east);
        var evidence = ContinuityHistory.Match(edition,reached,east.Passage);
        var editable = PassageRepairs.EditableRange(edition,reached) ?? throw new InvalidOperationException("No arrival.");
        var fresh = PassageReconciliation.Focus(east,evidence,editable);
        var terms = evidence.SelectMany(e => ContinuityHistory.Words(e.Outcome).Concat(ContinuityHistory.Words(e.Chosen))
            .Concat(e.NotChosen.SelectMany(ContinuityHistory.Words))).ToHashSet(StringComparer.Ordinal);
        Check.That(ChapterEvidence.ForArrival(edition,second,east) == null &&
            prepared == saved && ChapterEvidence.Reuse(east,saved,evidence,terms) is { Length:2 } &&
            fresh.Select(l => l.Text).SequenceEqual([Compass,Ledger]) &&
            PassageReconciliation.Focus(east,evidence,editable,prepared).SequenceEqual(fresh),
            "The approved prepared lines diverged from foreground ranking.");
        var revised = ContinuityHistory.Match(edition,changed,east.Passage);
        var after = PassageReconciliation.Focus(east,revised,editable,prepared);
        Check.That(after.Any(l => l.Text == Other) && after.SequenceEqual(PassageReconciliation.Focus(east,revised,editable)) &&
            ChapterEvidence.ForArrival(edition,changed with { EditionDigest = "other" },east) == null &&
            ChapterEvidence.ForArrival(edition,changed with { State = changed.State with { Id = Guid.NewGuid() } },east) == null &&
            ChapterEvidence.Reuse(east,saved with { EvidenceHash = "mismatch" },evidence,terms) == null,
            "Stale evidence displaced an incoming decision or crossed a reading boundary.");
        Check.Throws<OperationCanceledException>(() => ChapterEvidence.Build(book,second,targets,[],new(true)),
            "Canceled work started a new sentence plan.");
    }
}
