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

    // Only a replacement host or rejected circuit requires a new document.
    async function watch(panel, signal) {
        let since = panel === splash ? started : Date.now(), activeInstance = instance;
        let failures = 0;
        while (!signal.aborted) {
            let status;
            try {
                const response = await fetch("/_numa/startup", {
                    cache: "no-store", signal: AbortSignal.any([signal, AbortSignal.timeout(4000)])
                });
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
            } else if (!status.ready) {
                update(panel, status.step, status.message, elapsedTime(elapsed), elapsed >= 45);
            } else if (panel === splash && status.instance === instance) {
                update(splash, 9, "Opening the reader");
                await openReader();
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
            await new Promise(resolve => setTimeout(resolve, failures ? Math.min(failures * 1000, 5000) : status.ready ? 1500 : 500));
        }
    }

    const edited = new WeakSet();
    document.addEventListener("input", event => edited.add(event.target), true);
    function hasDraft() {
        return Array.from(document.querySelectorAll("textarea, input, [contenteditable=true]"))
            .some(field => edited.has(field) && (field.value || field.textContent)?.trim());
    }

    window.numaStartup = {
        showDialog(dialog) {
            if (!dialog.open) dialog.showModal();
        },
        stage(step, message) {
            if (splash.isConnected && splash.querySelector("progress").value < step)
                update(splash, step, message);
        },
        ready() {
            if (!splash.isConnected) return;
            clearTimeout(timeout);
            clearInterval(clock);
            splash.remove();
        }
    };

    async function openReader() {
        document.dispatchEvent(new Event("numa-reader-start"));
        timeout = setTimeout(() => {
            splash.querySelector("[data-detail]").textContent = "Taking longer than expected. You can reload this page.";
            splash.querySelector("[data-reload]").hidden = false;
        }, 20000);

        try {
            if (script.dataset.starting) {
                const session = await fetch("/_numa/session", { cache: "no-store", signal: AbortSignal.timeout(15000) });
                if (!session.ok) throw new Error("Session unavailable");
                const { theme } = await session.json();
                if (theme) {
                    document.documentElement.dataset.accountTheme = theme;
                    window.numaTheme.apply(theme, false);
                }
            }

            window.numaStartup.stage(10, location.pathname.startsWith("/read/") ?
                "Restoring your reading" : /^\/(bookshelf\/?)?$/i.test(location.pathname) ?
                    "Loading your bookshelf" : "Loading your page");

            // Sound endpoints require the ready host. Audio is optional.
            void import("/sound-library/reading-sound.js?v=29").catch(console.warn);
            void import("/sound-library/read-aloud.js?v=23").catch(console.warn);
            const blazor = document.createElement("script");
            blazor.src = script.dataset.blazor;
            blazor.onerror = failed;
            document.body.append(blazor);
        } catch {
            failed();
        }

        function failed() {
            clearTimeout(timeout);
            update(splash, 9, "Unable to open the reader", "Reload this page to try again.", true);
        }
    }

    document.addEventListener("DOMContentLoaded", () => {
        if (script.dataset.starting) {
            const loading = new AbortController();
            window.addEventListener("pagehide", () => loading.abort(), { once: true });
            void watch(splash, loading.signal);
        } else {
            void openReader();
        }
    }, { once: true });

    let recovery;
    new MutationObserver(() => {
        if (reconnect.matches(".components-reconnect-show, .components-reconnect-retrying, .components-reconnect-failed, .components-reconnect-rejected")) {
            if (!recovery) {
                recovery = new AbortController();
                void watch(reconnect, recovery.signal);
            }
        } else {
            recovery?.abort();
            recovery = undefined;
        }
    }).observe(reconnect, { attributes: true, attributeFilter: ["class"] });
})();
