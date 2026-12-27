// Directional navigation is a second way to move focus. A page turn belongs
// to the pager, and an action still requires explicit activation.
const html = document.documentElement;
// The standalone profile and account forms have no Blazor circuit. Let the
// local launcher know the reader tab is still open while someone signs in.
if (["127.0.0.1","localhost","[::1]"].includes(location.hostname) &&
    document.querySelector(".startup-login,.account-page")) {
    let timer;
    const active = () => fetch("/_numa/startup", {cache:"no-store"}).catch(() => {});
    window.addEventListener("pageshow", () => {
        active();
        timer = setInterval(active, 12000);
    });
    window.addEventListener("pagehide", () => clearInterval(timer));
}
const controls = 'a[href],button,input:not([type=hidden]),select,textarea,summary,[tabindex="0"]';
const overlay = 'dialog[open],:popover-open';
const solo = '.reading-room[data-panel="Read"]:not(.choosing-character)';
const passage = '[data-page-text]:not([hidden]),.pair-reading .pair-text';
const activeSheet = '.scene-decisions[data-actions-open]';
const backKeys = new Set(["Escape", "BrowserBack", "GoBack"]);
const masthead = "[data-book-menu]";
let focusMark;
let openedLayer;

function syncTv() {
    const pressed = String(html.hasAttribute("data-tv"));
    for (const button of document.querySelectorAll("[data-tv-toggle]"))
        if (button.getAttribute("aria-pressed") !== pressed) button.setAttribute("aria-pressed", pressed);
}
function visible(node) {
    return node && !node.matches(":disabled,[hidden],[tabindex='-1']") &&
        !node.closest("[hidden],[inert]") && node.getClientRects().length &&
        getComputedStyle(node).visibility === "visible";
}
function focus(node) {
    if (!node) return;
    focusMark?.removeAttribute("data-remote-focus");
    node.focus({preventScroll:true});
    if (node.matches(controls)) {
        node.setAttribute("data-remote-focus", "");
        focusMark = node;
    }
    node.scrollIntoView({block:"nearest",inline:"nearest",behavior:"instant"});
}
function first(scope,selector=controls) {
    return Array.from(scope?.querySelectorAll(selector) ?? []).find(visible);
}
function returnToText() {
    const text = document.querySelector(passage);
    if (!text || !text.getClientRects().length) return false;
    focus(text);
    return true;
}
function itemScope() {
    // The topmost native popover or modal contains its own directional focus.
    const active = document.activeElement?.closest(overlay);
    if (active) return active;
    if (openedLayer?.matches(overlay)) return openedLayer;
    const sheet = html.hasAttribute("data-tv") ? document.querySelector(activeSheet) : null;
    return document.querySelector(overlay) ?? (sheet?.getClientRects().length ? sheet : document);
}
function move(current, key) {
    const horizontal = key === "ArrowRight" || key === "ArrowLeft";
    const sign = key === "ArrowRight" || key === "ArrowDown" ? 1 : -1;
    const scope = itemScope();
    const row = current.closest("[data-remote-row]");
    if (horizontal && row && scope.contains(row)) {
        const items = Array.from(row.querySelectorAll(controls)).filter(visible);
        focus(items[items.indexOf(current) + sign]);
        return;
    }
    const rect = current.getBoundingClientRect();
    const cx = rect.x + rect.width/2, cy = rect.y + rect.height/2;
    let best, cost = Infinity;
    const candidates = Array.from(scope.querySelectorAll(controls));
    // The narration and sound components deliberately own their shadow DOM.
    if (scope === document) {
        for (const element of document.querySelectorAll(".listening > div > *"))
            if (element.shadowRoot) candidates.push(...element.shadowRoot.querySelectorAll(controls));
    }
    for (const node of candidates) {
        if (node === current || row?.contains(node) || !visible(node) || node.matches(".skip-link")) continue;
        const to = node.getBoundingClientRect();
        const rail = node.closest("[data-remote-row]");
        if (rail && (to.right <= 0 || to.left >= innerWidth)) continue;
        const x = to.x + to.width/2 - cx, y = to.y + to.height/2 - cy;
        const distance = (horizontal ? x : y) * sign;
        if (distance < 2) continue;
        const cross = Math.abs(horizontal ? y : x);
        const overlap = horizontal ? to.bottom > rect.top && to.top < rect.bottom
            : to.right > rect.left && to.left < rect.right;
        const score = distance + cross * (overlap ? .45 : 2.4);
        if (score < cost) { cost = score; best = node; }
    }
    if (best) focus(best);
    else if (scope === document) window.scrollBy(0,sign * innerHeight * .65);
}
function closeLayer(event) {
    const native = document.querySelector(overlay);
    if (native) {
        // Leave Escape and cancellation semantics to native dialogs.
        if (event.key === "Escape") return false;
        const layer = itemScope();
        if (layer.matches(":popover-open")) layer.hidePopover();
        else if (layer.matches('dialog[open]:not([closedby="none"])')) {
            if (layer.requestClose) layer.requestClose();
            else layer.close();
        }
        return true;
    }
    const active = event.composedPath()[0];
    const expanded = active.closest("details[open]");
    if (expanded) {
        expanded.open = false;
        focus(expanded.querySelector("summary"));
        return true;
    }
    if (active.matches("input,textarea,select") || active.isContentEditable) {
        active.blur();
        return true;
    }
    const close = first(document,'[data-close-choices],.pair-close-panel,.return-to-story');
    if (close) { close.click(); return true; }
    if (document.querySelector(".reading-room.is-focused")) {
        document.querySelector("[data-toggle-focus]")?.click();
        return true;
    }
    if (active.matches(controls) && returnToText()) return true;
    const reader = document.querySelector(".reading-room,.pair-shell");
    if (reader) {
        const exit = document.querySelector("[data-screen-exit]") ?? document.querySelector(".leave-book");
        exit?.click();
        return true;
    }
    const home = document.querySelector("[data-remote-back],.destinations a");
    if (location.pathname !== "/" && home) {
        home.click();
        return true;
    }
    return false;
}
document.addEventListener("keydown", event => {
    if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey ||
        event.metaKey || event.shiftKey) return;
    const current = event.composedPath()[0];
    if (!(current instanceof HTMLElement)) return;
    // Some remotes send Backspace. Leave normal text editing to the browser.
    const tv = html.hasAttribute("data-tv");
    const editing = current.isContentEditable || current.matches("input:not([type=checkbox],[type=radio]),textarea,[role=textbox]");
    const tvBack = tv && (event.key === "Back" || !editing && (event.key === "Backspace" || event.keyCode === 8));
    if (tvBack || backKeys.has(event.key) || [10009,461].includes(event.keyCode)) {
        if (event.repeat || closeLayer(event)) event.preventDefault();
        return;
    }
    const arrow = ["ArrowUp","ArrowDown","ArrowLeft","ArrowRight"].includes(event.key);
    const ok = event.key === "Enter" || event.key === "Select";
    if (!arrow && !ok) return;
    if (ok && event.repeat) { event.preventDefault(); return; }
    // Keep the remote on the reconnect prompt. Focusing Reload never activates it.
    const retry = tv && first(document, ".splash [data-reload]:not([hidden])");
    if (retry && (current !== retry || arrow)) {
        event.preventDefault();
        focus(retry);
        return;
    }
    // Arriving on the viewpoint picker with the remote must not change seats.
    // Enter opens the native picker. Its own controls then handle the selection.
    const remoteSelect = current.matches("select[data-remote-focus]");
    if (remoteSelect && ok) {
        if (current.showPicker) {
            try { current.showPicker(); event.preventDefault(); return; } catch { /* use native keyboard behaviour */ }
        }
        current.removeAttribute("data-remote-focus");
        return;
    }
    // On a TV there is no Tab key to leave an email, password or action field.
    // Keep horizontal editing keys and multi-line movement native.
    const leaveField = tv && (event.key === "ArrowUp" || event.key === "ArrowDown") &&
        current.matches("input:is(:not([type]),[type=text],[type=search],[type=email],[type=password],[type=range])");
    if ((editing || current.matches("select")) && !remoteSelect && !leaveField &&
        !(event.key === "ArrowDown" && current.matches("input[type=search]"))) return;
    const scope = itemScope();
    const room = document.querySelector(solo + ",.pair-reading");
    const atText = current.matches("body,main,h1,[data-page-text],.pair-text,[data-show-choices]") ||
        current.closest(".scene-text") && !current.matches(controls);
    if (room && scope === document && atText && !(ok && current.matches("[data-show-choices]"))) {
        if (event.key === "ArrowRight" || event.key === "ArrowLeft") return;
        event.preventDefault();
        if (event.key === "ArrowDown") {
            const toggle = first(room,"[data-show-choices]");
            if (toggle && !room.querySelector(activeSheet)) toggle.click();
            else focus(first(room,".choice,.open-actions,.pair-actions button,.pair-tools button,[data-page-continue],[data-next-page]"));
        } else {
            const menu = first(document,masthead) ?? first(room);
            if (ok && menu?.matches(masthead)) menu.click();
            else focus(menu);
        }
        return;
    }
    if (!current.matches(controls) || current.matches("body,main,h1")) {
        event.preventDefault();
        focus(first(scope, "[data-remote-start],.account-form input:not([type=hidden])") ?? first(scope, '.pair-shell .book-actions [aria-label="Invite a friend"]')
            ?? first(scope === document ? document.querySelector("main") : scope));
        return;
    }
    if (ok) {
        if (event.key === "Select" || current.matches("input[type=checkbox],input[type=radio]")) {
            event.preventDefault();
            current.click();
        }
        return;
    }
    if (current.closest(".page-controls") && ["ArrowRight","ArrowLeft"].includes(event.key)) return;
    event.preventDefault();
    if (room && scope === document && event.key === "ArrowDown" &&
        current.closest(".book-tools,.screen-controls") && returnToText()) return;
    move(current,event.key);
});
document.addEventListener("beforetoggle", event => {
    const layer = event.target;
    if (layer.id === "book-menu")
        document.querySelector(masthead)?.setAttribute("aria-expanded",String(event.newState === "open"));
    if (event.newState === "open" && layer.matches("[popover],dialog")) openedLayer = layer;
},true);
document.addEventListener("toggle", event => {
    if (event.newState === "open" && event.target.matches(":popover-open")) {
        const layer = event.target;
        if (layer.contains(document.activeElement)) return;
        focus(first(layer, "[data-remote-start],.reader-tab.selected") ?? first(layer, "a,button:not(.tool-close),select"));
    }
},true);
document.addEventListener("click", event => {
    const page = event.target.closest("[data-action-page]")?.closest("[data-paginate]");
    if (page && first(page, "[data-next-page]")) {
        page.querySelector("[data-close-choices]")?.click();
        page.querySelector("[data-next-page]").click();
    }
    if (event.target.closest("[data-tv-toggle]")) {
        const on = html.toggleAttribute("data-tv");
        try { localStorage.setItem("numa.tv",on ? "on" : "off"); } catch { }
        syncTv();
        document.dispatchEvent(new Event("numa-reading-text-size"));
    }
    event.target.closest("#numa-account a")?.closest(":popover-open")?.hidePopover();
    if (event.target.closest(".reader-tab,[data-close-menu],#book-menu a,#book-menu [aria-haspopup=dialog],#book-menu [data-scene-request],#book-menu [popovertarget]:not(.tool-close)"))
        document.querySelector("#book-menu:popover-open")?.hidePopover();
});
document.addEventListener("change", event => {
    if (event.target.matches("#book-menu .reading-persona")) document.querySelector("#book-menu:popover-open")?.hidePopover();
});
document.addEventListener("pointerdown", () => focusMark?.removeAttribute("data-remote-focus"),true);
new MutationObserver(records => {
    for (const {target,addedNodes,attributeName} of records) {
        if (attributeName === "data-actions-open" && target.hasAttribute(attributeName)) {
            requestAnimationFrame(() => {
                if (!target.isConnected || !target.hasAttribute(attributeName) || document.querySelector(overlay) ||
                    document.activeElement?.matches("#custom-action")) return;
                focus(first(target,".choice:not([data-unread])") ?? first(target,"[data-action-page]") ??
                    first(target,"#custom-action") ?? first(target));
            });
        }
        if ([...addedNodes].some(node => node.nodeType === 1 && (node.matches("[data-tv-toggle]") || node.querySelector("[data-tv-toggle]"))))
            syncTv();
    }
}).observe(document.body,{childList:true,subtree:true,attributes:true,attributeFilter:["data-actions-open"]});
syncTv();
