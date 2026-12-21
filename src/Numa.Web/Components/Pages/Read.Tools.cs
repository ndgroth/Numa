using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    private static string PromptLimit => (AiCreditAccess.PromptLimitCents / 100m).ToString("0.00");
    private sealed record DecisionReview(string? Page, string Label, bool Paid, string? Warning, string? ChapterJump,
        Func<ReaderLibrary, ReadingView, Task<ReadingView>> Execute);
    private DecisionReview? review;
    private ElementReference reviewDialog;
    private bool checkingReview, showReview;

    private async Task Decide(string label, bool paid, DecisionHint? hint,
        Func<ReaderLibrary, ReadingView, Task<ReadingView>> execute)
    {
        if (view is null || busy || checkingReview || review is not null) return;
        var key = PageKey;
        bool confirm = paid;
        if (!paid && (hint?.Warning is not null || hint?.ChapterJump is not null))
        {
            var visit = recovery;
            checkingReview = true;
            try { confirm = await JS.InvokeAsync<bool>("numaReaderTools.confirmBranches"); }
            catch (JSException) { confirm = true; }
            finally { if (visit == recovery) checkingReview = false; }
            if (visit != recovery || key != PageKey || busy) return;
        }
        if (!confirm)
        {
            await Update(execute, advance: true, request: label);
            return;
        }
        completedRequests++;
        review = new(key, label, paid, hint?.Warning, hint?.ChapterJump, execute);
        showReview = true;
    }

    private DecisionHint? MatchingDecision(string input)
    {
        if (view is not { } reading) return null;
        var choices = CurrentSegment is { AfterParagraph: not null } marker ? marker.Choices :
            actionBrowser?.Choices ?? reading.Choices;
        foreach (var choice in choices)
        {
            var hint = actionBrowser?.Hint(choice) ?? reading.DecisionHints.GetValueOrDefault(choice.Id);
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
    }

    private Task ConfirmDecision()
    {
        var pending = review;
        CancelReview();
        return pending is not null && pending.Page == PageKey
            ? Update(pending.Execute, advance: true, request: pending.Label) : Task.CompletedTask;
    }

    private async ValueTask<ChoicePage?> ChoicePageAsync(string? key)
    {
        try { return await JS.InvokeAsync<ChoicePage?>("numaPages.choicePage", key); }
        catch (JSException) { return null; }
    }

    private async Task SubmitCustom()
    {
        var input = CurrentInput.Trim();
        if (input.Length == 0 || view is null || busy || checkingReview || review is not null) return;
        if (!paidAi && dialogueTarget.Length == 0 &&
            Library.ReviewMenuRequest(view, input, sourceSegment, actionBrowser, alternatives?.Labels) is { } option)
        {
            // The form starts the progress indicator before the server sees
            // the request. This local review never enters Update.
            completedRequests++;
            errorAtChoices = true;
            creditError = false;
            clarification = [];
            if (option.Choice is { } selected && view.ChoiceWindows?.GetValueOrDefault(selected.Id) is { } span)
            {
                var key = PageKey;
                var page = await ChoicePageAsync(key);
                if (key != PageKey || busy) return;
                if (page == null || !span.Overlaps(page.Start, page.End))
                {
                    error = "That choice is unavailable on this page.";
                    return;
                }
            }
            error = option.Label == null ? option.Message : null;
            if (option.Label != null)
            {
                alternatives = new(option.Message, [option.Label], input, option.Choice ?? alternatives?.Prepared);
                // Preserve browser filters, order and warnings for cancel or confirmation.
                if (!actionsOpen) ShowActions();
            }
            return;
        }
        alternatives = null;
        // Freeze both the prompt and its destination before showing the amount.
        var (paid, target, mode, part) = (paidAi, dialogueTarget, dialogueMode, InputPart);
        var label = CurrentContact is { } contact ? $"{contact.Name} · {PromptLabel} — {input}" :
            ChangingEnvironment ? $"{PromptLabel} — {input}" : input;
        await Decide(label, paid, target.Length == 0 ? MatchingDecision(input) : null,
            (reader, v) => target == EnvironmentPrompt.Target ? reader.ChangeEnvironmentAsync(v.Id, v.Revision, input, v.SubmissionId, paid, part)
            : target.Length == 0 ? reader.CustomAsync(v.Id, v.Revision, input, v.SubmissionId, paid, part)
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
        customText = environmentText = "";
        conversationDrafts.Clear();
        restoredDraft = focusInput = actionsOpen = focusToggle = false;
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
                if (draft.Target == EnvironmentPrompt.Target ? !active.CanChangeEnvironment :
                    draft.Target.Length > 0 && !active.Contacts.Any(p => p.Id == draft.Target && p.Modes.Any(m => m.Id == draft.Mode)))
                    continue;
                SelectTarget(draft.Target);
                if (CurrentContact is not null) SelectMode(draft.Mode);
                CurrentInput = draft.Text;
                restoredDraft = true;
            }
        }
        catch (JSException) { }
    }
}
