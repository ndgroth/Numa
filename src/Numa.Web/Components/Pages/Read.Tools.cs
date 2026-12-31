using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    private static string PromptLimit => (AiCreditAccess.PromptLimitCents / 100m).ToString("0.00");
    private sealed record DecisionReview(string? Page, string Label, bool Paid, string? Warning, string? ChapterJump,
        Func<ReaderLibrary, ReadingView, Task<ReadingView>> Execute,bool MenuChoice);
    private DecisionReview? review;
    private ElementReference reviewDialog;
    private bool checkingReview, showReview;

    private async Task Decide(string label, bool paid, DecisionHint? hint,
        Func<ReaderLibrary, ReadingView, Task<ReadingView>> execute, string? actionId = null)
    {
        if (view is null || busy || checkingReview || review is not null) return;
        // Stop speculative work as soon as the choice is known, including
        // time spent reviewing a warning. A confirmation still gates the turn.
        if (actionId != null) Library.SelectPreparedChoice(view,actionId);
        else Library.CancelPreparation(view);
        pageStop?.Cancel();
        bool confirm = paid;
        if (paid || hint?.Warning is not null || hint?.ChapterJump is not null)
        {
            var visit = recovery;
            var origin = (view.SubmissionId, sourceSegment);
            checkingReview = true;
            try
            {
                // A just-saved annotation can change the storage revision. Settle
                // it before binding a confirmation to this particular page.
                arrivalStop?.Cancel();
                await arrivalWork;
                if (!paid) confirm = await JS.InvokeAsync<bool>("numaReaderTools.confirmBranches");
            }
            catch (JSException) { confirm = true; }
            finally { if (visit == recovery) checkingReview = false; }
            if (visit != recovery || view == null || origin != (view.SubmissionId, sourceSegment) || busy)
            {
                completedRequests++;
                return;
            }
        }
        if (!confirm)
        {
            await Update(execute, advance: true, request: label,menuChoice:actionId!=null);
            return;
        }
        completedRequests++;
        review = new(PageKey, label, paid, hint?.Warning, hint?.ChapterJump, execute,actionId!=null);
        showReview = true;
    }

    private DecisionHint? MatchingDecision(string input)
    {
        if (view is not { } reading) return null;
        var choices = CurrentSegment is { AfterParagraph: not null } marker ? marker.Choices :
            reading.ActionChoices();
        foreach (var choice in choices)
        {
            var hint = reading.HintFor(choice);
            if (hint is { Warning: not null } or { ChapterJump: not null } &&
                (string.Equals(input, choice.Label, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(input, hint.Label, StringComparison.OrdinalIgnoreCase))) return hint;
        }
        return null;
    }

    private void CancelReview()
    {
        showReview = paidAi = false;
        review = null;
        boundPage = null;
    }

    private Task ConfirmDecision()
    {
        var pending = review;
        showReview = paidAi = false;
        review = null;
        if (pending is not null && pending.Page == PageKey)
            return Update(pending.Execute, advance: true, request: pending.Label,menuChoice:pending.MenuChoice);
        completedRequests++;
        return Task.CompletedTask;
    }

    private async ValueTask<ChoicePage?> ChoicePageAsync(string? key)
    {
        try { return await JS.InvokeAsync<ChoicePage?>("numaPages.choicePage", key); }
        catch (JSException) { return null; }
    }

    // A selection belongs to this passage only. Clicking a row a second time
    // returns Next to ordinary pagination without discarding a draft.
    private sealed record Decision(ChoiceCard? Choice = null, string? Response = null, string? Step = null);
    private static readonly Decision CustomAction = new();
    private Decision? selection;
    private bool ActionReady => selection != null && (selection != CustomAction || !string.IsNullOrWhiteSpace(CurrentInput));

    [JSInvokable]
    public Task ClearSelection(string key)
    {
        if (key != PageKey || busy || checkingReview || review is not null) return Task.CompletedTask;
        selection = null;
        return InvokeAsync(StateHasChanged);
    }

    private void ToggleSelection(Decision decision) => selection = selection == decision ? null : decision;
    private void SelectChoice(ChoiceCard choice) => ToggleSelection(new(Choice: choice));
    private void SelectResponse(string response) => ToggleSelection(new(Response: response));
    private void SelectStep(string step) => ToggleSelection(new(Step: step));

    private void SelectCustom() => selection = CustomAction;

    private void LeaveCustom()
    {
        if (selection == CustomAction && string.IsNullOrWhiteSpace(CurrentInput)) selection = null;
    }

    private Task SubmitSelection()
    {
        if (busy || !ActionReady || checkingReview || review is not null) return Task.CompletedTask;
        return selection switch
        {
            { Choice: { } choice } => UseChoice(choice),
            { Response: { } response } => RunResponse(response),
            { Step: { } step } => ContinueSequence(step),
            _ => SubmitCustom()
        };
    }

    private async Task SubmitCustom()
    {
        var input = CurrentInput.Trim();
        if (input.Length == 0 || view is null || busy || checkingReview || review is not null) return;
        if (!paidAi && dialogueTarget.Length == 0 &&
            Library.ReviewMenuRequest(view, input, sourceSegment, answers: alternatives?.Labels) is { } option)
        {
            // Next starts the progress indicator before the server sees
            // the request. This local review never enters Update.
            completedRequests++;
            errorAtChoices = true;
            creditError = false;
            clarification = [];
            if (alternatives == null && CurrentSegment?.AfterParagraph == null)
            {
                var key = PageKey;
                ChoicePage? page;
                checkingReview = true;
                try { page = await ChoicePageAsync(key); }
                finally { checkingReview = false; }
                if (key != PageKey || busy || input != CurrentInput.Trim()) return;
                if (page == null || Library.ReviewMenuRequest(view, input, sourceSegment, page: page) is not { } visible)
                {
                    error = "That choice is unavailable on this page.";
                    return;
                }
                option = visible;
            }
            error = option.Label == null ? option.Message : null;
            if (option.Label != null)
            {
                alternatives = new(option.Message, [option.Label], input, option.Choice ?? alternatives?.Prepared);
                selection = null;
            }
            return;
        }
        alternatives = null;
        // Freeze both the prompt and its destination before showing the amount.
        var (paid, target, mode, part) = (paidAi, dialogueTarget, dialogueMode, InputPart);
        var label = CurrentContact is { } contact ? $"{contact.Name} · {PromptLabel} — {input}" : input;
        await Decide(label, paid, target.Length == 0 ? MatchingDecision(input) : null,
            (reader, v) => target.Length == 0 ? reader.CustomAsync(v.Id, v.Revision, input, v.SubmissionId, paid, part)
            : reader.SpeakAsync(v.Id, v.Revision, target, input, v.SubmissionId, mode, paid, part));
    }

    // A bookmark changes the storage revision but not the actor or the passage.
    private sealed record Draft(string Target, string? Mode, string Text);
    internal static string DraftScope(ReadingView reading, int segment) =>
        $"{reading.Id:N}/{reading.History.Count}/{segment}/{reading.ViewpointId}";
    private string? DraftKey => view is null ? null : DraftScope(view, sourceSegment);
    private bool restoredDraft;

    private void ClearPendingInput()
    {
        customText = "";
        selection = null;
        conversationDrafts.Clear();
        restoredDraft = focusInput = focusActions = false;
        alternatives = null;
        clarification = [];
        CancelReview();
    }

    private async Task RestoreDrafts()
    {
        if (view is not { Ended: false, Personas.Count: 0 } active) return;
        var key = DraftKey;
        try
        {
            var drafts = await JS.InvokeAsync<Draft[]>("numaReaderTools.restore", key);
            if (active != view || key != DraftKey || busy || CurrentInput.Length != 0) return;
            foreach (var draft in drafts)
            {
                if (draft.Text is not { Length: > 0 and <= 600 } || draft.Target is null) continue;
                if (CurrentSegment?.AfterParagraph is not null && draft.Target.Length > 0) continue;
                if (draft.Target.Length > 0 && !active.Contacts.Any(p => p.Id == draft.Target && p.Modes.Any(m => m.Id == draft.Mode)))
                    continue;
                SelectTarget(draft.Target);
                if (CurrentContact is not null) SelectMode(draft.Mode);
                CurrentInput = draft.Text;
                // Reload must not turn a forgotten draft into a pending Next.
                selection = null;
                restoredDraft = true;
            }
        }
        catch (JSException) { }
    }
}
