(() => {
    const endpoint = "/_local/reading-diagnostics";
    const visitKey = "numa-diagnostics-visit";
    const documentId = crypto.randomUUID();
    let visit = documentId;
    try {
        visit = sessionStorage.getItem(visitKey) || documentId;
        sessionStorage.setItem(visitKey, visit);
    } catch { /* The document still has an identifier when storage is disabled. */ }

    const routes = new Set(["catalogue", "settings", "credits", "uploads", "administration", "account", "together"]);
    function route(path) {
        const head = path.split("/")[1];
        if (!head || head === "bookshelf") return "shelf";
        if (head === "read") return "read";
        return routes.has(head) ? head : "other";
    }
    const readingId = path => path.match(/^\/(?:read|together)\/([a-f0-9-]{36})\/?$/i)?.[1];

    const overlays = new Map([
        ["#book-menu", "menu"],
        ["#reading-text-size", "appearance"], ["#numa-account", "account-menu"], ["#reader-ai-options", "live-ai"],
        [".personal-notes", "notes"], [".notebook", "notebook"],
        [".reader-gallery", "gallery"], ["#reading-recap", "recap"], ["#viewpoint-profile", "viewpoint"],
        [".decision-review", "review"], [".book-share", "sharing"]
    ]);
    function overlay(element) {
        for (const [selector, name] of overlays)
            if (element.matches(selector)) return name;
        return "dialog";
    }

    const controls = new Map([
        ["[data-next-page]", "next-page"], ["[data-previous-page]", "previous-page"], ["[data-reread]", "reread"],
        [".opening-path[data-scene-request], .coverage-choose[data-scene-request]", "viewpoint-choice"],
        [".bookmark-button", "bookmark"], [".draft-link", "resume-draft"],
        [".book-cover", "book-cover"], [".library-heart", "favorite"], [".scenario-link", "alternate-start"],
        [".library-about > summary", "book-details"], [".scenarios > summary", "alternate-starts"],
        [".library-run, .book-actions a[href^='/read/']", "resume-reading"],
        [".recap-toggle", "recap"], [".gallery-button", "gallery"], ["[data-personal-open='Search']", "note-search"],
        ["[data-personal-open], [data-personal-trigger], [data-personal-selection]", "notes"],
        [".journal-summary", "journal-entry"], ["a[download]", "export"], ["[data-toggle-focus]", "focus"],
        [".gallery-close, .profile-dismiss, .notebook-close, .journal-close", "close"],
        ["[data-fullscreen-toggle]", "fullscreen"], [".navigation-toggle", "menu"], ["#reader-mode", "mode"],
        ["[data-appearance='layout']", "layout"], ["[data-appearance], [data-text-size-step]", "appearance-setting"],
        ["[data-audio-mode], #reading-sound button", "sound"], ["#reading-playback button", "audio"],
        ["[data-listen-choices]", "listen"], ["[data-inset-word], [data-character-profile]", "passage-reference"],
        ["[data-scene-request]", "story-request"], ["summary", "expand"]
    ]);
    function control(element) {
        if (element.dataset.observe) return element.dataset.observe;
        const choice = element.dataset.choiceKey;
        if (/^[1-4]$/.test(choice)) return "choice-" + choice;
        const popover = document.getElementById(element.getAttribute("popovertarget") || "");
        if (popover) return element.getAttribute("popovertargetaction") === "hide" ? "close" : overlay(popover);
        for (const [selector, name] of controls)
            if (element.matches(selector)) return name;
        if (element instanceof HTMLAnchorElement) {
            const target = new URL(element.href, location.href);
            return target.origin === location.origin && target.pathname !== location.pathname &&
                route(target.pathname) !== "other" ? route(target.pathname) : "link";
        }
        return element.matches("select, input") ? "setting" : "button";
    }

    const pending = [];
    let seq = 0, sending = false, sendTimer, lastRoute, lastPath, lastView, lastSurfaces = new Set();
    let ready = false, busy, completed, visibleFault, scanQueued = false, routeStarted = 0, navigationClick;
    const faultTimes = new Map();
    function record(kind, target, { ms, line, column, surface } = {}) {
        const room = document.querySelector(".reading-room[data-revision]");
        const reading = readingId(location.pathname);
        const panel = room?.dataset.panel.toLowerCase();
        pending.push({
            visit, document: documentId, seq: ++seq, at: Date.now(), kind, target, route: route(location.pathname),
            reading, revision: room ? Number(room.dataset.revision) : undefined, surface: surface || panel,
            ms: Number.isFinite(ms) ? Math.min(3600000, Math.max(0, Math.round(ms))) : undefined, line, column
        });
        if (pending.length > 256) pending.shift();
        if (!sendTimer) sendTimer = setTimeout(flush, 1500);
    }

    async function flush(leaving = false) {
        clearTimeout(sendTimer);
        sendTimer = undefined;
        if ((!leaving && sending) || pending.length === 0 || !navigator.onLine) return;
        const batch = pending.slice(0, 32);
        if (!leaving) sending = true;
        try {
            const response = await fetch(endpoint, {
                method: "POST", cache: "no-store", keepalive: leaving,
                headers: { "Content-Type": "application/json", "X-Numa-Diagnostics": "1" },
                body: JSON.stringify(batch)
            });
            if (response.ok || response.status === 400)
                while (pending.length && pending[0].seq <= batch.at(-1).seq) pending.shift();
        } catch { /* Keep the bounded queue for the next attempt. */ }
        finally {
            if (!leaving) {
                sending = false;
                if (pending.length && !sendTimer) sendTimer = setTimeout(flush, 3000);
            }
        }
    }

    function fault(target, extra) {
        const now = performance.now();
        if (now - (faultTimes.get(target) ?? -Infinity) < 1000) return;
        faultTimes.set(target, now);
        record("fault", target, extra);
    }

    function closeWait(target) {
        if (busy === undefined) return;
        record("wait", target, { ms: performance.now() - busy });
        busy = undefined;
    }

    function scan() {
        const room = document.querySelector(".reading-room");
        const path = location.pathname;
        const page = route(path);
        const connected = document.querySelector("#main-content, main");
        const startup = document.getElementById("startup-splash");
        const status = document.querySelector("numa-reading-status");
        if (lastPath !== path) {
            if (lastPath !== undefined) {
                closeWait("turn-interrupted");
                routeStarted = navigationClick?.route === page &&
                    performance.now() - navigationClick.at < 30000 ? navigationClick.at : undefined;
                navigationClick = undefined;
                record("navigation", "interactive");
            }
            lastPath = path;
            lastView = undefined;
        }
        const readReady = page !== "read" || status && status.dataset.reading?.toLowerCase() === readingId(path)?.toLowerCase() &&
            (room || !status.dataset.stage);
        if (lastRoute !== path && connected && readReady) {
            lastRoute = path;
            record("route", page, { ms: performance.now() - routeStarted });
        }
        if (!ready && connected && !startup) {
            ready = true;
            record("wait", "ready", { ms: performance.now() });
        }
        const view = room?.querySelector(".reader-opening") ? "opening" : room?.dataset.panel?.toLowerCase();
        if (view && view !== lastView) record("view", view, { surface: view });
        lastView = view;

        const current = new Set([...document.querySelectorAll("dialog[open], [popover]:popover-open")].map(overlay));
        if (document.querySelector(".navigation-toggle[aria-expanded='true']")) current.add("menu");
        for (const name of current)
            if (!lastSurfaces.has(name)) record("open", name, { surface: name });
        for (const name of lastSurfaces)
            if (!current.has(name)) record("close", name, { surface: name });
        lastSurfaces = current;

        if (status?.hasAttribute("data-preparing")) busy ??= performance.now();
        if (completed !== undefined && status?.dataset.completed !== completed)
            closeWait(status ? "turn-complete" : "turn-interrupted");
        completed = status?.dataset.completed;

        const error = document.getElementById("blazor-error-ui");
        const reconnect = document.getElementById("components-reconnect-modal");
        const connection = error?.getClientRects().length ? "circuit" :
            reconnect?.matches(".components-reconnect-failed, .components-reconnect-rejected") ? "disconnected" :
                reconnect?.matches(".components-reconnect-show") ? "reconnect" : undefined;
        if (connection !== visibleFault) {
            if (connection) fault(connection);
            else if (visibleFault) record("lifecycle", "recovered");
            visibleFault = connection;
        }
    }

    function scheduleScan() {
        if (scanQueued) return;
        scanQueued = true;
        requestAnimationFrame(() => { scanQueued = false; scan(); });
    }

    const navigation = performance.getEntriesByType("navigation")[0]?.type;
    record("navigation", navigation === "reload" ? "reload" : navigation === "back_forward" ? "back-forward" : "initial");
    const observer = new MutationObserver(records => {
        // A lighting fade only changes the paint behind the reading. Avoid
        // scanning the whole document for dialogs on each animation frame.
        if (records.every(record => record.attributeName === "style" && record.target.localName === "numa-lighting")) return;
        // Catch actions that start and finish within the same render frame.
        if (busy === undefined && records.some(record =>
            record.attributeName === "data-preparing" && record.target.hasAttribute("data-preparing"))) busy = performance.now();
        scheduleScan();
    });
    observer.observe(document.documentElement, {
        subtree: true, childList: true, attributes: true,
        attributeFilter: ["data-panel", "open", "aria-expanded", "data-preparing", "data-completed", "data-stage", "class", "style"]
    });
    scheduleScan();
    document.addEventListener("toggle", scheduleScan, true);
    document.addEventListener("click", event => {
        const element = event.target instanceof Element && event.target.closest("button, a[href], summary, [role='button']");
        if (!element || element.disabled || (element.type === "submit" && element.form)) return;
        const top = element.closest("dialog, [popover]");
        const target = control(element);
        if (element instanceof HTMLAnchorElement && element.origin === location.origin && element.pathname !== location.pathname)
            navigationClick = { route: route(element.pathname), at: performance.now() };
        else if (["start-reading", "book-cover", "alternate-start", "reconsider"].includes(target))
            navigationClick = { route: "read", at: performance.now() };
        record("click", target, { surface: top && overlay(top) });
    }, true);
    document.addEventListener("submit", event => {
        const top = event.target.closest("dialog, [popover]");
        record("click", event.submitter?.dataset.observe || "submit", { surface: top && overlay(top) });
    }, true);
    document.addEventListener("change", event => {
        if (!event.target.matches("select, input[type='checkbox'], input[type='radio']")) return;
        const top = event.target.closest("dialog, [popover]");
        record("change", control(event.target), { surface: top && overlay(top) });
    }, true);
    document.addEventListener("numa-reader-page", event => {
        if (event.detail.reason !== "layout") record("page", event.detail.reason === "speech" ? "auto" : "manual");
    });
    window.addEventListener("error", event => {
        if (event instanceof ErrorEvent) fault("script", { line: event.lineno, column: event.colno });
        else {
            const kind = { IMG: "image", AUDIO: "media", VIDEO: "media", LINK: "stylesheet", SCRIPT: "script-load" }[event.target.tagName];
            if (kind) fault(kind);
        }
    }, true);
    window.addEventListener("unhandledrejection", () => fault("promise"));
    window.addEventListener("offline", () => fault("offline"));
    window.addEventListener("online", () => { record("lifecycle", "online"); void flush(); });
    window.addEventListener("pagehide", () => {
        closeWait("turn-interrupted");
        record("lifecycle", "pagehide");
        void flush(true);
    });
    document.addEventListener("visibilitychange", () => {
        record("lifecycle", document.hidden ? "hidden" : "visible");
        if (document.hidden) void flush(true);
    });
    // Database preparation has its own progress and failure reporting.
    document.addEventListener("numa-reader-start", () => {
        setTimeout(() => { if (!ready && document.getElementById("startup-splash")) fault("startup-timeout"); }, 15000);
    }, { once: true });
    if (window.PerformanceObserver?.supportedEntryTypes.includes("longtask")) {
        new PerformanceObserver(list => {
            for (const entry of list.getEntries())
                if (entry.duration >= 100) record("wait", "long-task", { ms: entry.duration });
        }).observe({ type: "longtask", buffered: true });
    }
})();
