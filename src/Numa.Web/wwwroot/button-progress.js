// A submit event fires only after native validation. Keep the successful
// submitter enabled so profile and other named buttons still post their value.
const posting = new Map();
window.addEventListener("submit", event => {
    const form = event.target;
    if (event.defaultPrevented || form.method !== "post" || form.target || event.submitter?.formTarget ||
        form.matches("[data-scene-request], [data-download]")) return;
    if (posting.has(form)) {
        event.preventDefault();
        return;
    }
    const button = event.submitter ?? form.querySelector("button[type=submit]");
    if (!button || button.hasAttribute("aria-busy")) return;
    posting.set(form, button);
    button.setAttribute("aria-busy", "true");
    const status = form.querySelector("numa-reading-status[data-submit-stage]");
    if (status) status.dataset.stage = status.dataset.submitStage;
});
function clearPosting() {
    for (const [form, button] of posting) {
        button.removeAttribute("aria-busy");
        form.querySelector("numa-reading-status[data-submit-stage]")?.removeAttribute("data-stage");
    }
    posting.clear();
}
window.addEventListener("pageshow", clearPosting);
window.addEventListener("pagehide", clearPosting);
window.navigation?.addEventListener("navigateerror", clearPosting);

// Blazor disables whole groups of controls during an operation. Watch the
// activated button only. Scene requests already have a turn lifecycle.
function observeAction(button) {
    if (!button || button.disabled || button.form?.method === "post" ||
        button.closest(".free-books, [data-scene-request], [data-route], [popovertarget], [aria-busy], form[method=dialog]")) return;
    let pending = false;
    const stop = () => {
        watch.disconnect();
        clearTimeout(expiry);
        if (pending) button.removeAttribute("aria-busy");
    };
    const watch = new MutationObserver(() => {
        if (!button.disabled || !button.isConnected) return stop();
        if (pending || button.hasAttribute("aria-busy")) return stop();
        pending = true;
        clearTimeout(expiry);
        button.setAttribute("aria-busy", "true");
    });
    const expiry = setTimeout(stop, 2000);
    watch.observe(button, {attributeFilter: ["disabled"]});
}
document.addEventListener("click", event => {
    const button = event.target.closest("button");
    if (button?.type === "submit" && button.form) return;
    observeAction(button);
}, true);
document.addEventListener("submit", event => observeAction(event.submitter), true);
