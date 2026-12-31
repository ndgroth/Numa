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

// Keep keyboard travel inside the active modal, including at the first
// and last control. Native dialog dismissal still restores the opener.
document.addEventListener("keydown", event => {
    if (event.key !== "Tab" || event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey) return;
    const modal = event.target.closest("dialog:modal, [data-centered]:popover-open");
    if (!modal || modal.querySelector(":popover-open")) return;
    const controls = [...modal.querySelectorAll("a[href], button, input, select, textarea, summary, [tabindex]")]
        .filter(el => el.tabIndex >= 0 && !el.matches(":disabled") && !el.closest("[inert]") &&
            el.getClientRects().length && getComputedStyle(el).visibility === "visible");
    if (!controls.length) return;
    const [first, last] = [controls[0], controls.at(-1)];
    if (event.target === (event.shiftKey ? first : last)) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
    }
});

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


// A single range input owns the value and emits the same events for either entry method.
class NumaLevel extends HTMLElement {
    connectedCallback() {
        queueMicrotask(() => this.connectControls());
    }
    connectControls() {
        if (!this.isConnected) return;
        this.events?.abort();
        this.events = new AbortController();
        const signal = this.events.signal;
        const range = this.querySelector("input[type=range]");
        const field = this.querySelector("input[type=number]");
        let committed = range.value;
        const reflect = () => {
            field.value = range.value;
            range.setAttribute("aria-valuetext", range.value + "%");
        };
        range.addEventListener("input", reflect, { signal });
        field.addEventListener("focus", () => { committed = range.value; }, { signal });
        const restore = () => {
            if (range.value !== committed) {
                range.value = committed;
                range.dispatchEvent(new Event("input", { bubbles: true }));
            }
            reflect();
        };
        field.addEventListener("input", () => {
            if (!field.validity.valid) return;
            range.value = field.value;
            range.dispatchEvent(new Event("input", { bubbles: true }));
        }, { signal });
        field.addEventListener("change", () => {
            if (!field.validity.valid) return restore();
            committed = range.value;
            range.dispatchEvent(new Event("change", { bubbles: true }));
            reflect();
        }, { signal });
        field.addEventListener("blur", () => field.validity.valid ? reflect() : restore(), { signal });
        reflect();
    }
    disconnectedCallback() { this.events?.abort(); }
}
customElements.define("numa-level", NumaLevel);

// A menu opened from another dismissed panel stays centered when the
// original trigger is offscreen. Recompute the anchor on zoom or rotation.
const openMenus = new Map();
function placeMenu(menu, trigger) {
    menu.removeAttribute("data-anchored");
    menu.style.removeProperty("--menu-x");
    menu.style.removeProperty("--menu-y");
    if (!trigger?.getClientRects().length) return;
    const rect = trigger.getBoundingClientRect();
    const viewport = window.visualViewport;
    const height = viewport?.height ?? innerHeight;
    if (rect.bottom < 0 || rect.top > height / 3 || height - rect.bottom < 160) return;
    const left = Math.min(rect.left, document.documentElement.clientWidth - menu.offsetWidth - 16);
    menu.style.setProperty("--menu-x", Math.max(16, left) + "px");
    menu.style.setProperty("--menu-y", Math.ceil(rect.bottom + 8) + "px");
    menu.dataset.anchored = "";
}
document.addEventListener("toggle", event => {
    const menu = event.target;
    if (!menu.matches(".masthead [popover]:not([data-centered])")) return;
    if (event.newState === "open") {
        const trigger = event.source ?? document.querySelector('[popovertarget="' + CSS.escape(menu.id) + '"]');
        openMenus.set(menu, trigger);
        placeMenu(menu, trigger);
    } else {
        openMenus.delete(menu);
        placeMenu(menu, null);
    }
}, true);
function fitMenus() {
    for (const [menu, trigger] of openMenus) {
        if (menu.isConnected) placeMenu(menu, trigger);
        else openMenus.delete(menu);
    }
}
window.addEventListener("resize", fitMenus);
window.visualViewport?.addEventListener("resize", fitMenus);
