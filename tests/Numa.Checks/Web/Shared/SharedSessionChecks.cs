using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedSessionChecks
{
    internal static void Run()
    {
        var view = SharedHistoryChecks.Harbour() with
        {
            RoomId = Guid.NewGuid(), Reader = 1, SeatVersion = 2, Together = true
        };
        Recovery(view);
        DraftScope(view);
        SendRetries(view);
        Reconciliation(view);
        Console.WriteLine("Passed shared session recovery, stale input, draft scope, retries and message reconciliation.");
    }

    private static void Recovery(SharedView view)
    {
        using var session = new SharedReadingSession(view.RoomId);
        session.Interrupt();
        Check.That(session.Disconnected && !session.Matches(view) && session.Accept(view) && !session.Disconnected,
            "The first successful read recovers an interrupted room load.");
        var newer = view with { Revision = view.Revision + 1 };
        session.Interrupt();
        Check.That(!session.Accept(newer with { RoomId = Guid.NewGuid() }) &&
            !session.Accept(view with { Revision = view.Revision - 1 }) && session.Disconnected && session.View == view,
            "A different room and an out-of-order response cannot restore the connection.");
        Check.That(session.Accept(view) && !session.Disconnected && session.Accept(newer) && session.Matches(view),
            "An unchanged room can reconnect, and another reader’s action leaves local input valid.");
        foreach (var stale in new[]
        {
            view with { RoomId = Guid.NewGuid() }, view with { Reader = 0 }, view with { Seat = 1 },
            view with { SeatVersion = 1 }, view with { Section = view.Section - 1 }, view with { Me = new(1) },
            view with { Invitation = true }, view with { Waiting = true }
        })
            Check.That(!session.Matches(stale), "Only input from the current room, reader, role, page and phase is accepted.");

        var prior = new SharedReadingSession(view.RoomId);
        prior.Accept(view);
        prior.Dispose();
        prior.Interrupt();
        prior.Close("Late failure");
        Check.That(prior.Token.IsCancellationRequested && !prior.Accept(newer) && !prior.Matches(view) &&
            !prior.Disconnected && prior.Error is null && session.Matches(newer),
            "Disposing a visit cancels its requests and ignores late responses even after revisiting the same room.");
    }

    private static void DraftScope(SharedView view)
    {
        foreach (var next in new[]
        {
            view with { Me = new(1) }, view with { Section = view.Section + 1 },
            view with { Together = false }, view with { Ending = true },
            view with { Seat = 1 }, view with { Reader = 0 }
        })
        {
            using var session = new SharedReadingSession(view.RoomId);
            session.Accept(view);
            session.Speech.Edit("Hold the boat.");
            session.Chat.Edit("One minute.");
            session.Accept(next with { Revision = view.Revision + 1 });
            bool sameSender = next.Seat == view.Seat && next.Reader == view.Reader;
            Check.That(session.Speech.Text == "" && session.Chat.Text == (sameSender ? "One minute." : ""),
                "Speech stays on its page within earshot. Chat stays with the same reader and role.");
        }
    }

    private static void SendRetries(SharedView view)
    {
        using var session = new SharedReadingSession(view.RoomId);
        session.Accept(view);
        session.Chat.Edit("  Wait.  ");
        var first = session.Chat.Prepare(view);
        session.Interrupt();
        session.Chat.Edit("Wait.");
        var refreshed = view with { Revision = view.Revision + 1 };
        Check.That(first is { Move: SharedMove.Message, InCharacter: false, Text: "Wait.", ExpectedSeat: 0, ExpectedSeatVersion: 2 } &&
            first.MessageId != Guid.Empty && session.Accept(refreshed) && session.Chat.Prepare(refreshed) == first,
            "A failed send with no receipt keeps the same command and message ID across a refresh and whitespace edits.");
        session.Chat.Edit("Leave now.");
        var replacement = session.Chat.Prepare(refreshed);
        session.Chat.Sent(first);
        Check.That(replacement.MessageId != first.MessageId && session.Chat.Text == "Leave now.",
            "An earlier confirmation cannot discard a replacement message.");
        var changed = refreshed with { Revision = refreshed.Revision + 1, SeatVersion = refreshed.SeatVersion + 1 };
        session.Accept(changed);
        var retry = session.Chat.Prepare(changed);
        Check.That(retry.Text == replacement.Text && retry.ExpectedSeatVersion == changed.SeatVersion &&
            retry.MessageId != replacement.MessageId, "A new seat version keeps the draft but retires the stale command.");
        session.Chat.Sent(retry);
        Check.That(session.Chat.Text == "", "Confirmation clears the matching draft.");
    }

    private static void Reconciliation(SharedView view)
    {
        using var session = new SharedReadingSession(view.RoomId);
        session.Accept(view);
        session.Speech.Edit("Ready.");
        session.Chat.Edit("Ready.");
        var speech = session.Speech.Prepare(view);
        var chat = session.Chat.Prepare(view);
        var receipt = new SharedLine(speech.MessageId, view.Section, view.Seat, true, "Ready.") { Readers = [1, 0] };
        var refreshed = view with
        {
            Revision = view.Revision + 1,
            Lines = [receipt with { Readers = null }, receipt with { Section = view.Section - 1 },
                receipt with { Seat = 1, Readers = null }, receipt with { Text = "Wait." },
                receipt with { InCharacter = false }, receipt with { Id = Guid.NewGuid() }]
        };
        session.Interrupt();
        session.Accept(refreshed);
        Check.That(speech.InCharacter && speech.MessageId != chat.MessageId && session.Speech.Prepare(refreshed) == speech &&
            session.Speech.Text == "Ready.", "Unrelated or conflicting lines cannot acknowledge a failed speech request.");
        session.Accept(refreshed with { Revision = refreshed.Revision + 1, Lines = [receipt] });
        Check.That(session.Speech.Text == "" && session.Chat.Text == "Ready.",
            "A matching receipt after a lost response clears only the delivered channel.");
        var next = view with { Revision = view.Revision + 3, Section = view.Section + 1,
            Lines = [receipt with { Id = chat.MessageId, InCharacter = false }] };
        session.Accept(next);
        Check.That(session.Chat.Text == "", "A chat receipt on the previous section still confirms delivery.");
        session.Chat.Edit("Is everyone here?");
        session.Speech.Edit("Wait.");
        session.Close("Invitation closed");
        session.Interrupt();
        session.Close("Late error");
        Check.That(!session.Accept(next) && !session.Matches(next) &&
            session is { View: null, Error: "Invitation closed", Disconnected: false } &&
            session.Chat.Text == "" && session.Speech.Text == "",
            "Closing the room clears both drafts. A delayed read or failure cannot reopen or change it.");
    }
}
