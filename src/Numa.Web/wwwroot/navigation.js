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
// Reader actions stay in the current tab. Cancel modified activation before
// Blazor dispatches a click or a native form submission can open a window.
// Studio is server-rendered. Keep working links without JavaScript and give
// the signed-in workspace the same in-place navigation as the reader.
for (const link of document.querySelectorAll(".studio > header :is(a.brand, .studio-links a)")) {
    const control = document.createElement("button");
    control.type = "button";
    control.className = link.className;
    control.dataset.route = link.href;
    if (link.ariaCurrent) control.ariaCurrent = link.ariaCurrent;
    control.append(...link.childNodes);
    control.addEventListener("click", () => location.replace(control.dataset.route));
    link.replaceWith(control);
}
const destination = "a[href], .masthead [data-route], .studio > header [data-route]";
const activation = destination + ", button, input[type=submit], input[type=image]";
function blockNewTab(event) {
    if (!event.target.closest?.(activation)) return;
    if (event.button !== 1 && !(event.button === 0 && (event.ctrlKey || event.metaKey || event.shiftKey))) return;
    event.preventDefault();
    event.stopPropagation();
}
for (const name of ["mousedown", "auxclick", "click"]) {
    document.addEventListener(name, blockNewTab, true);
}
for (const name of ["contextmenu", "dragstart"]) {
    document.addEventListener(name, event => {
        if (event.target.closest?.(destination)) event.preventDefault();
    }, true);
}

// Match ReaderNavigation for links, including generated shelf and profile links.
// Listen after the target (e.g. a map control) and before Blazor's document
// listener. Preserve downloads, artwork dialogs and external destinations.
document.body.addEventListener("click", event => {
    if (event.defaultPrevented || event.button !== 0 || event.altKey) return;
    const link = event.target.closest?.("a[href]");
    if (!link || link.matches('[download], [role="button"], [aria-haspopup="dialog"], [data-photo]')) return;
    if (link.origin !== location.origin || link.getAttribute("href") === "#") return;
    event.preventDefault();
    const fragment = link.hash && link.pathname === location.pathname && link.search === location.search;
    if (fragment || !window.Blazor?.navigateTo || link.dataset.enhanceNav === "false" ||
        link.pathname.startsWith("/account/") || link.pathname === "/profiles") {
        location.replace(link.href);
    } else {
        Blazor.navigateTo(link.href, {replaceHistoryEntry: true});
    }
});

const controls = 'a[href],button,input:not([type=hidden]),select,textarea,summary,[tabindex="0"]';
const overlay = 'dialog[open],:popover-open';
const solo = '.reading-room[data-panel="Read"]:not(.choosing-character)';
const passage = '[data-page-text]:not([hidden]),.pair-reading .pair-text';
const backKeys = new Set(["Escape", "GoBack"]);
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
    // A Blazor branch can discard an open dialog without a close event.
    if (openedLayer?.isConnected && openedLayer.matches(overlay)) return openedLayer;
    openedLayer = null;
    return document.querySelector(overlay) ?? document;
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
    if (event.key === "Escape" && active.closest("[data-local-escape]")) return false;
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
    const close = first(document,'.pair-close-panel,.return-to-story');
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
    const home = document.querySelector("[data-remote-back],.destinations [data-route]");
    if (location.pathname !== "/" && home) {
        home.click();
        return true;
    }
    return false;
}
document.addEventListener("keydown", event => {
    if (event.defaultPrevented || event.isComposing) return;
    if (event.key === "BrowserBack" || event.key === "BrowserForward" ||
        (event.altKey && (event.key === "ArrowLeft" || event.key === "ArrowRight")) ||
        (event.metaKey && (event.key === "[" || event.key === "]"))) {
        event.preventDefault();
        return;
    }
    if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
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
    const atText = current.matches("body,main,h1,[data-page-text],.pair-text") ||
        current.closest(".scene-text") && !current.matches(controls);
    if (room && scope === document && atText) {
        if (event.key === "ArrowRight" || event.key === "ArrowLeft") return;
        event.preventDefault();
        if (event.key === "ArrowDown") {
            focus(first(room, ".choice,#custom-action,.pair-actions button,.pair-tools button")
                ?? first(room, "[data-action-next],[data-page-continue],[data-next-page]"));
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
    if (room && scope === document && event.key === "ArrowDown" && current.matches("#custom-action")) {
        const next = first(room, "[data-action-next],[data-page-continue],[data-next-page]");
        if (next) return focus(next);
    }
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
    for (const {addedNodes} of records) {
        if ([...addedNodes].some(node => node.nodeType === 1 && (node.matches("[data-tv-toggle]") || node.querySelector("[data-tv-toggle]"))))
            syncTv();
    }
}).observe(document.body,{childList:true,subtree:true});
syncTv();
