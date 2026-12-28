// The local reader exposes these triggers only to a developer. Browsers
// can reserve either chord, so the profile is also in the book menu.
document.addEventListener("keydown", event => {
    const key = event.key.toLowerCase();
    if (!event.ctrlKey || event.altKey || !event.shiftKey || event.metaKey ||
        (key !== "j" && key !== "p") || event.defaultPrevented || event.isComposing || event.repeat ||
        event.composedPath().some(node => node.isContentEditable || node.matches?.("input, textarea, select, [role=textbox]")) ||
        document.querySelector("dialog[open], :popover-open, .navigation-toggle[aria-expanded=true], numa-reading-status[data-preparing]")) return;
    const trigger = document.querySelector(key === "j" ? "[data-chapter-jump-trigger]" : "[data-character-timeline-trigger]:enabled");
    if (!trigger) return;
    event.preventDefault();
    trigger.click();
});
