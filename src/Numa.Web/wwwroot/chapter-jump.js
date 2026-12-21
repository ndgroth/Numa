// Chromium can reserve Ctrl+Shift+J for its developer console.
document.addEventListener("keydown", event => {
    if (!event.ctrlKey || event.altKey || !event.shiftKey || event.metaKey ||
        event.key.toLowerCase() !== "j" || event.defaultPrevented || event.isComposing || event.repeat ||
        event.composedPath().some(node => node.isContentEditable || node.matches?.("input, textarea, select, [role=textbox]")) ||
        document.querySelector("dialog[open], :popover-open, .navigation-toggle[aria-expanded=true], numa-reading-status[data-preparing]")) return;
    const trigger = document.querySelector("[data-chapter-jump-trigger]");
    if (!trigger) return;
    event.preventDefault();
    trigger.click();
});
