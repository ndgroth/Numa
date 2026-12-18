const status = document.querySelector("numa-reading-status");
let controller;
let timer;

function stop() {
    clearTimeout(timer);
    controller?.abort();
    controller = undefined;
    status.dataset.stage = "";
    status.endTurn?.();
}

async function poll(url, signal) {
    try {
        const response = await fetch(url, { signal, cache: "no-store" });
        const label = response.ok ? await response.text() : "";
        if (signal.aborted) return;
        if (!label) return;
        status.dataset.stage = label;
        timer = setTimeout(() => poll(url, signal), 700);
    } catch { /* The submission can still complete when polling fails. */ }
}

// An ordinary document navigation destroys the audio graph. When listening,
// retain just the live player and use the server's own next preview, including
// the fresh build, revision, choices and antiforgery fields in its forms.
function listening(url) {
    const sound = document.querySelector("section.reader > numa-sound");
    const destination = new URL(url, location.href);
    return destination.origin === location.origin && destination.pathname === location.pathname &&
        sound?.playing ? sound : null;
}

async function updatePreview(sound, url, init) {
    const signal = controller.signal;
    try {
        const response = await fetch(url, { ...init, signal, mode: "same-origin", cache: "no-store" });
        const html = await response.text();
        if (signal.aborted) return;
        const next = new DOMParser().parseFromString(html, "text/html");
        const player = next.querySelector("section.reader > numa-sound");
        const heading = next.querySelector("main > .intro");
        const reset = next.querySelector("main > .reset");
        if (!response.ok || new URL(response.url).pathname !== location.pathname || !heading || !reset ||
            !player || player.dataset.reading !== sound.dataset.reading) {
            location.replace(response.url);
            return;
        }
        next.querySelectorAll("script").forEach(script => script.remove());
        const section = sound.parentElement;
        const incoming = player.parentElement;
        player.remove();
        for (const child of [...section.childNodes]) if (child !== sound) child.remove();
        section.append(...incoming.childNodes);
        document.querySelector("main > .intro").replaceWith(heading);
        document.querySelector("main > .reset").replaceWith(reset);
        history.replaceState(null, "", response.url);
        for (const key of ["plan", "turn", "active"]) sound.dataset[key] = player.dataset[key];
        document.dispatchEvent(new Event("numa-preview-updated"));
        const focus = section.querySelector(".error") ?? heading.querySelector("h1");
        focus.tabIndex = -1;
        focus.focus({ preventScroll: true });
        window.scrollTo(0, 0);
    } catch {
        // A post might already have committed. Recover by GET, never by
        // submitting an action a second time.
        if (!signal.aborted) location.replace(location.href);
    } finally {
        if (!signal.aborted) stop();
    }
}

document.addEventListener("submit", event => {
    const form = event.target;
    if (form.method !== "post" || event.defaultPrevented) return;
    if (controller) {
        event.preventDefault();
        return;
    }
    const operation = crypto.randomUUID();
    form.addEventListener("formdata", e => e.formData.set("operation", operation), { once: true });
    const url = new URL(status.dataset.progress, document.baseURI);
    url.searchParams.set("operation", operation);
    controller = new AbortController();
    status.beginTurn?.(event.submitter ?? form);
    status.dataset.stage = status.dataset.loading;
    timer = setTimeout(() => poll(url, controller.signal), 300);
    // Buttons posted under name="action" shadow HTMLFormElement.action.
    const destination = form.getAttribute("action") || location.href;
    const sound = listening(destination);
    if (sound && form.closest("section.reader")) {
        event.preventDefault();
        updatePreview(sound, destination, { method: "POST", body: new FormData(form, event.submitter) });
    }
});

document.addEventListener("click", event => {
    if (event.defaultPrevented || event.button || event.ctrlKey || event.shiftKey || event.altKey || event.metaKey) return;
    const link = event.target.closest("section.reader a[href]");
    if (!link || link.target || !new URL(link.href).searchParams.has("part")) return;
    if (controller) {
        event.preventDefault();
        return;
    }
    status.beginTurn?.(link);
    const sound = listening(link.href);
    if (!sound) return;
    event.preventDefault();
    controller = new AbortController();
    status.dataset.stage = status.dataset.loading;
    updatePreview(sound, link.href, {});
});

window.addEventListener("pagehide", stop);
