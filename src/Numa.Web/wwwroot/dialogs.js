// Native light dismissal can run on pointerup, before a touch generates
// its click. Don't let that click hit a newly exposed link or story choice.
let touchedPopover;
document.addEventListener("touchstart", event => {
    // The transparent shield in app.css targets the body.
    touchedPopover = event.target === document.body && document.querySelector(":popover-open");
}, {capture: true, passive: true});
document.addEventListener("touchend", event => {
    const closedDialog = event.target instanceof HTMLDialogElement && !event.target.open;
    if (closedDialog || (touchedPopover && !touchedPopover.matches(":popover-open")))
        event.preventDefault();
    touchedPopover = null;
}, {capture: true, passive: false});

// Older browsers still dispatch backdrop clicks to the dialog itself.
// Check both ends of a click so a drag from the content never cancels it.
if (!("closedBy" in HTMLDialogElement.prototype)) {
    let pressed;
    function onBackdrop(event) {
        const dialog = event.target;
        if (event.button !== 0 || !dialog.matches?.('dialog[open][closedby="any"]')) return;
        const box = dialog.getBoundingClientRect();
        if (event.clientX < box.left || event.clientX >= box.right ||
            event.clientY < box.top || event.clientY >= box.bottom) return dialog;
    }
    document.addEventListener("pointerdown", event => { pressed = onBackdrop(event); }, true);
    document.addEventListener("pointercancel", () => { pressed = null; }, true);
    document.addEventListener("click", event => {
        const dialog = pressed;
        pressed = null;
        if (!dialog || dialog !== onBackdrop(event)) return;
        if (dialog.requestClose) dialog.requestClose();
        else if (dialog.dispatchEvent(new Event("cancel", { cancelable: true }))) dialog.close();
    }, true);
}
