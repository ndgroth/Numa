(() => {
    const script = document.currentScript;
    const splash = document.getElementById("startup-splash");
    const reconnect = document.getElementById("components-reconnect-modal");
    const instance = script.dataset.instance;
    const started = Date.now();
    let timeout;
    const clock = setInterval(() => {
        const note = splash.querySelector("[data-detail]");
        const elapsed = elapsedTime();
        if (splash.querySelector("[data-reload]").hidden && note.textContent !== elapsed)
            note.textContent = elapsed;
    }, 1000);

    function elapsedTime(seconds = Math.floor((Date.now() - started) / 1000)) {
        return seconds >= 5 ? "Elapsed time · " + seconds + " s" : "";
    }

    function update(panel, step, message, detail = "", retry = false) {
        const bar = panel.querySelector("progress");
        if (step) bar.value = step;
        else bar.removeAttribute("value");
        const label = panel.querySelector("[data-message]");
        if (label.textContent !== message) label.textContent = message;
        const note = panel.querySelector("[data-detail]");
        if (!detail && panel === splash) detail = elapsedTime();
        if (note.textContent !== detail) note.textContent = detail;
        panel.querySelector("[data-reload]").hidden = !retry;
    }

    for (const button of document.querySelectorAll(".splash [data-reload]"))
        button.addEventListener("click", () => location.reload());

    function needsPairing(response, panel) {
        if (response.status !== 401) return false;
        // A revoked or expired home device cookie needs a new page, not another poll.
        // Wait for explicit confirmation in case a writing draft is still open.
        update(panel, 1, "Connect this device again", "Reload to enter a new pairing code. Unsaved text may be lost.", true);
        return true;
    }

    function pause(milliseconds, signal) {
        return new Promise(resolve => {
            if (signal.aborted) return resolve();
            const timer = setTimeout(finish, milliseconds);
            signal.addEventListener("abort", finish, { once: true });
            function finish() {
                clearTimeout(timer);
                signal.removeEventListener("abort", finish);
                resolve();
            }
        });
    }

    // Profile selection is server rendered. Do not start Blazor until the
    // authenticated document has been served and the library is ready.
    async function watch(panel, signal) {
        let since = panel === splash ? started : Date.now(), activeInstance = instance;
        let failures = 0;
        while (!signal.aborted) {
            let status;
            try {
                const response = await fetch("/_numa/startup", {
                    cache: "no-store", signal: AbortSignal.any([signal, AbortSignal.timeout(4000)])
                });
                if (signal.aborted || needsPairing(response, panel)) return;
                if (!response.ok) throw new Error("Reader unavailable");
                status = await response.json();
                failures = 0;
            } catch {
                if (signal.aborted) return;
                failures++;
            }
            if (signal.aborted) return;
            if (status && activeInstance !== status.instance) {
                activeInstance = status.instance;
                since = Date.now();
            }
            const elapsed = Math.floor((Date.now() - since) / 1000);
            if (!status) {
                update(panel, 0, "Waiting for Numa to reconnect", "Checking the server again…", true);
            } else if (status.failed) {
                update(panel, status.step, status.message + " failed",
                    "Restart the reader and reload this page.", true);
                return;
            } else if (script.dataset.starting === "profiles" && (status.accountsReady || status.ready)) {
                update(panel, 6, "Opening profiles");
                location.reload();
                return;
            } else if (!status.ready && !(status.accountsReady && status.instance !== instance)) {
                update(panel, status.step, status.message, elapsedTime(elapsed), elapsed >= 45);
            } else if (panel === splash && status.instance === instance) {
                update(splash, 9, "Opening the reader");
                // Readiness can change between the poll and the cookie request.
                // Return to the same loop so a replacement host is detected too.
                try {
                    const session = await fetch("/_numa/session", {
                        cache: "no-store", signal: AbortSignal.any([signal, AbortSignal.timeout(15000)])
                    });
                    if (signal.aborted || needsPairing(session, panel)) return;
                    if (session.status === 503) {
                        const seconds = Number(session.headers.get("Retry-After"));
                        const delay = Number.isInteger(seconds) && seconds > 0 ? Math.min(seconds, 30) : 2;
                        update(splash, 8, "Waiting for the library to reconnect", elapsedTime(elapsed), elapsed >= 45);
                        await pause(delay * 1000, signal);
                        continue;
                    }
                    if (!session.ok) throw new Error("Session unavailable");
                    openReader();
                } catch {
                    if (!signal.aborted) failed();
                }
                return;
            } else if (status.instance !== instance ||
                panel.classList.contains("components-reconnect-rejected")) {
                if (panel === reconnect && hasDraft()) {
                    update(panel, 9, "Numa has restarted", "Reload when you’re ready. Unsaved text may be lost.", true);
                    return;
                }
                update(panel, 9, "Opening the reader");
                location.reload();
                return;
            } else {
                const failed = panel.classList.contains("components-reconnect-failed");
                update(panel, 10, failed ? "The connection was interrupted" : "Restoring your session",
                    failed ? "Reload to return to your last save." : "", true);
            }
            await pause(failures ? Math.min(failures * 1000, 5000) : status.ready ? 1500 : 500, signal);
        }
    }

    const edited = new WeakSet();
    document.addEventListener("input", event => edited.add(event.target), true);
    function hasDraft() {
        return Array.from(document.querySelectorAll("textarea, input, [contenteditable=true]"))
            .some(field => edited.has(field) && (field.value || field.textContent)?.trim());
    }

    let revealing = false;
    async function reveal() {
        // Wait for the first visible frame, not for the entire carousel. A
        // missing image or an unavailable artwork endpoint must never block use.
        const backdrop = document.querySelector("numa-backdrop");
        const hero = document.querySelector(".feature-frame:not([inert]) img");
        const deadline = Date.now() + 1800;
        const waiting = () => backdrop && backdrop.querySelector(".backdrop-art")?.getClientRects().length &&
            !backdrop.readyForPage?.();
        while (!document.hidden && Date.now() < deadline && (waiting() || (hero && !hero.complete)))
            await new Promise(resolve => setTimeout(resolve, 32));

        if (!document.hidden && !window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
            splash.inert = true;
            const fade = splash.animate([{ opacity: 1 }, { opacity: 0 }],
                { duration: 750, easing: "ease-in-out", fill: "forwards" });
            await fade.finished;
        }
    }

    function finishStartup() {
        splash.remove();
        const theme = document.getElementById("reader-theme-color");
        if (theme?.dataset?.readyColor) theme.content = theme.dataset.readyColor;
    }

    window.numaStartup = {
        showDialog(dialog) {
            if (dialog.open) return;
            dialog.showModal();
            // Native modals ignore z-index. Keep the introductory film above
            // the new entry dialog, which will receive focus when it ends.
            if (dialog.matches(".reading-entry")) {
                const intro = document.querySelector("dialog.reading-intro[open]");
                if (intro) {
                    intro.close();
                    intro.showModal();
                }
            }
        },
        stage(step, message) {
            if (splash.isConnected && splash.querySelector("progress").value < step)
                update(splash, step, message);
        },
        ready() {
            if (!splash.isConnected || revealing) return;
            revealing = true;
            clearTimeout(timeout);
            clearInterval(clock);
            if (!splash.animate) { finishStartup(); return; }
            splash.querySelector("progress").value = 12;
            void reveal().then(finishStartup, finishStartup);
        }
    };

    function openReader() {
        document.dispatchEvent(new Event("numa-reader-start"));
        timeout = setTimeout(() => {
            splash.querySelector("[data-detail]").textContent = "Taking longer than expected. You can reload this page.";
            splash.querySelector("[data-reload]").hidden = false;
        }, 20000);

        try {
            window.numaStartup.stage(10, location.pathname.startsWith("/read/") ?
                "Restoring your reading" : /^\/(bookshelf\/?)?$/i.test(location.pathname) ?
                    "Loading your bookshelf" : "Loading your page");

            // Sound endpoints require the ready host. Audio is optional.
            void import("/sound-library/reading-sound.js?v=48").catch(console.warn);
            void import("/sound-library/read-aloud.js?v=27").catch(console.warn);
            const blazor = document.createElement("script");
            blazor.src = script.dataset.blazor;
            blazor.onerror = failed;
            document.body.append(blazor);
        } catch {
            failed();
        }
    }

    function failed() {
        clearTimeout(timeout);
        update(splash, 9, "Unable to open the reader", "Reload this page to try again.", true);
    }

    document.addEventListener("DOMContentLoaded", async () => {
        if (script.dataset.starting) {
            const loading = new AbortController();
            window.addEventListener("pagehide", () => {
                loading.abort();
                clearTimeout(timeout);
                clearInterval(clock);
            }, { once: true });
            // The first local poll releases database startup. Never wait for
            // a gesture, a slow decoder or a stalled media request.
            if (window.numaMusicOpening) await window.numaMusicOpening;
            void watch(splash, loading.signal);
        } else {
            openReader();
        }
    }, { once: true });

    if (!reconnect) return;
    // A fixed overlay alone sits behind native dialogs, including Settings.
    const layer = reconnect.parentElement;
    let recovery;
    new MutationObserver(() => {
        if (reconnect.matches(".components-reconnect-show, .components-reconnect-retrying, .components-reconnect-failed, .components-reconnect-rejected")) {
            if (!recovery) {
                layer.showModal();
                recovery = new AbortController();
                void watch(reconnect, recovery.signal);
            }
        } else {
            recovery?.abort();
            recovery = undefined;
            if (layer.open) layer.close();
        }
    }).observe(reconnect, { attributes: true, attributeFilter: ["class"] });
})();
