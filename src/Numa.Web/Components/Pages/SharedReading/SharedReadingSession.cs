using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Each visit owns its drafts and pending sends. A response from a previous
// visit must never change the reading that replaced it.
internal sealed class SharedReadingSession : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private bool closed;
    public SharedReadingSession(Guid id) => (Id, Token) = (id, lifetime.Token);
    public Guid Id { get; }
    public CancellationToken Token { get; }
    public SharedView? View { get; private set; }
    public SharedDraft Speech { get; } = new(true);
    public SharedDraft Chat { get; } = new(false);
    public bool Disconnected { get; private set; }
    public string? Error { get; set; }
    public bool Busy { get; set; }

    public bool Matches(SharedView shown) => !lifetime.IsCancellationRequested && View is { } current &&
        shown.RoomId == Id && shown.Reader == current.Reader && shown.Seat == current.Seat &&
        shown.SeatVersion == current.SeatVersion && shown.Section == current.Section &&
        shown.Me.Page == current.Me.Page && shown.Invitation == current.Invitation && shown.Waiting == current.Waiting;

    public bool Accept(SharedView next)
    {
        if (closed || Token.IsCancellationRequested || next.RoomId != Id || next.Revision < View?.Revision) return false;
        if (View is { } previous && (previous.Reader != next.Reader || previous.Seat != next.Seat))
        {
            Speech.Clear();
            Chat.Clear();
        }
        else if (View?.Section != next.Section || View.Me.Page != next.Me.Page || !next.Together || next.Ending)
            Speech.Clear();
        Speech.Reconcile(next);
        Chat.Reconcile(next);
        View = next;
        Disconnected = false;
        return true;
    }

    public void Interrupt()
    {
        if (!closed && !Token.IsCancellationRequested) Disconnected = true;
    }

    public void Close(string reason)
    {
        if (closed || Token.IsCancellationRequested) return;
        closed = true;
        View = null;
        Speech.Clear();
        Chat.Clear();
        Disconnected = false;
        Error = reason;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}

internal sealed class SharedDraft(bool speaking)
{
    private SharedCommand? pending;
    public string Text { get; private set; } = "";

    public void Edit(string text)
    {
        if (text.Trim() != Text.Trim()) pending = null;
        Text = text;
    }

    public SharedCommand Prepare(SharedView shown) => pending ??= shown.Command(SharedMove.Message) with
    {
        Text = Text.Trim(), InCharacter = speaking, MessageId = Guid.NewGuid()
    };

    public void Reconcile(SharedView current)
    {
        if (pending is not { } sent) return;
        if (current.Lines.Any(line => line.Confirms(sent, current.Reader, current.Seat)))
            Clear();
        else if (sent.Section != current.Section || sent.ExpectedSeatVersion != current.SeatVersion)
            pending = null;
    }

    public void Sent(SharedCommand command)
    {
        if (pending == command) Clear();
    }

    public void Clear()
    {
        pending = null;
        Text = "";
    }
}
