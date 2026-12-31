import { trackEdits } from "./track-edits.js";

// Leave typed text in the form until Studio accepts this revision. Do not
// serialize unpublished manuscript fields into browser storage.
const form = document.querySelector("[data-draft-editor]");
const notice = document.getElementById("editor-error");
const state = form.querySelector("[role=status]");

const edits = trackEdits(form, () => { state.textContent = "Unsaved changes"; });
form.addEventListener("click", event => {
    if (event.target.closest("#add-participation, [data-remove]")) edits.changed();
});

form.addEventListener("submit", async event => {
    event.preventDefault();
    if (form.inert) return;
    const body = new FormData(form, event.submitter);
    notice.hidden = true;
    form.inert = true;
    form.setAttribute("aria-busy", "true");
    state.textContent = "Checking the draft…";
    let message = "Studio couldn’t confirm the save. Check the draft before trying again.";
    try {
        const response = await fetch(form.action, {
            method: "POST", body, headers: { Accept: "application/json" }
        });
        if (response.headers.get("content-type")?.includes("application/json")) {
            const result = await response.json();
            if (response.ok && result.location) {
                edits.saved();
                location.replace(result.location);
                return;
            }
            if (result.error) message = result.error;
        }
    } catch {
        // A dropped connection may have occurred after the server saved.
    }
    form.inert = false;
    form.removeAttribute("aria-busy");
    edits.changed();
    notice.textContent = message;
    notice.hidden = false;
    notice.focus();
});
window.addEventListener("pageshow", () => {
    // Restore interactivity if the browser returns from its back-forward cache.
    form.inert = false;
    form.removeAttribute("aria-busy");
    state.textContent = edits.dirty ? "Unsaved changes" : "";
});
