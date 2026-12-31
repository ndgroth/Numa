// The browsing soundtrack belongs to the window. Navigation buttons and
// teaser players may come and go without taking its audio element with them.
(() => {
    const source = document.currentScript?.dataset.src;
    const desktop = window.frameElement?.hasAttribute("data-numa-reader")
        ? window.parent.document.querySelector("audio[data-browsing-track]") : null;
    if (desktop && !source) desktop.pause();
    let player;
    if (source) {
        player = createPlayer(source);
        const opening = player.sync();
        if (opening) {
            // Let the first notes precede the splash, but never hold it for a
            // gesture or a slow decoder. The startup poll shares this deadline.
            const root = document.documentElement;
            root.setAttribute("data-music-opening", "");
            window.numaMusicOpening = Promise.race([opening, new Promise(resolve => setTimeout(resolve, 750))])
                .finally(() => root.removeAttribute("data-music-opening"));
        }
        document.addEventListener("DOMContentLoaded", () => {
            const button = document.querySelector("[data-startup-music]");
            if (button) player?.connectButton(button);
        }, {once:true});
    }

    customElements.define("numa-browsing-music", class extends HTMLElement {
        static observedAttributes = ["hidden"];

        connectedCallback() {
            const {signal} = this.events = new AbortController();
            // The component can be inserted before the rest of the layout.
            queueMicrotask(() => {
                if (signal.aborted) return;
                const button = this.querySelector("button");
                if (!this.dataset.src) {
                    // Silent design gallery example.
                    button.addEventListener("click", () => display(button, button.ariaPressed !== "true"), {signal});
                    return;
                }
                player ??= createPlayer(this.dataset.src);
                player.attach(this, signal);
                player.connectButton(button, signal);
            });
        }

        attributeChangedCallback() { player?.route(this); }

        disconnectedCallback() {
            this.events.abort();
            player?.detach(this);
        }
    });

    function display(button, on, failed = false) {
        const action = failed ? "Retry" : on ? "Mute" : "Play";
        if (button.hasAttribute("data-startup-music")) {
            button.textContent = action + " music";
            button.hidden = false;
        } else {
            button.setAttribute("aria-pressed", String(on));
            button.title = action + " browsing music";
        }
    }

    function createPlayer(url) {
        const key = "numa.browsing.music";
        const events = new AbortController();
        const {signal} = events;
        const buttons = new Set();
        const audio = desktop ?? new Audio();
        audio.loop = true;
        audio.preload = "auto";
        const continuing = audio.src === new URL(url, location.href).href && !audio.paused;
        if (!continuing) audio.volume = 0;
        // On devices that don't support changing the volume, wait for opt-in.
        let enabled = continuing || audio.volume === 0, blocked = false, failed = false;
        try {
            const preference = localStorage.getItem(key);
            if (preference) enabled = preference === "on";
        } catch {}

        let rail, main, intro, frame, target = continuing ? audio.volume : 0;
        const update = () => {
            for (const button of buttons) display(button, enabled && !blocked && !failed, failed);
        };
        const stop = () => {
            cancelAnimationFrame(frame);
            target = audio.volume = 0;
            audio.pause();
        };
        const fail = () => {
            failed = true;
            blocked = false;
            stop();
            update();
        };
        const fade = (level, duration) => {
            if (level === target) return;
            cancelAnimationFrame(frame);
            target = level;
            const from = audio.volume, start = performance.now();
            const step = now => {
                const t = Math.min(1, Math.max(0, (now - start) / duration));
                audio.volume = from + (level - from) * (.5 - .5 * Math.cos(Math.PI * t));
                if (t < 1) frame = requestAnimationFrame(step);
            };
            frame = requestAnimationFrame(step);
        };

        // Profile selection and sign-in use native form submissions. Only
        // resume the same recording in this tab, never an old installation.
        const positionKey = key + ".position";
        const load = () => {
            audio.src = url;
            try {
                const saved = JSON.parse(sessionStorage.getItem(positionKey));
                if (saved?.url === url && Number.isFinite(saved.time) && saved.time > 0)
                    audio.currentTime = saved.time;
            } catch {}
        };
        window.addEventListener("pagehide", () => {
            // In the dedicated desktop window the outer document stays alive
            // through the profile picker, native account POSTs and redirects.
            if (desktop) {
                cancelAnimationFrame(frame);
                observe.disconnect();
                events.abort();
            } else stop();
            if (!audio.src || failed) return;
            try { sessionStorage.setItem(positionKey, JSON.stringify({url, time:audio.currentTime})); } catch {}
        }, {signal});

        const preview = ".book-extras-page audio[controls], .book-extras-page video[controls]";
        function sync() {
            if (rail?.hidden || !enabled || blocked || failed || document.hidden || intro?.open)
                return stop();
            // Banners mix independently. Only a deliberately played trailer
            // or atmosphere lowers the score, without stopping its clock.
            const listening = main && [...main.querySelectorAll(preview)].some(media =>
                !media.paused && !media.ended && !media.error && !media.muted && media.volume > 0);
            const detail = main?.querySelector(".book-extras-page, .library-about[open]");
            if (!audio.src || audio.getAttribute("src") !== url) load();
            let starting;
            if (audio.paused) {
                // Start audibly so a browser that requires a gesture reports
                // the refusal immediately instead of pausing on the first fade.
                if (audio.volume === 0) audio.volume = .03;
                starting = audio.play().catch(error => {
                    if (signal.aborted || error.name === "AbortError" || !audio.paused || failed) return;
                    if (error.name !== "NotAllowedError") return fail();
                    blocked = true;
                    stop();
                    update();
                });
            }
            fade(listening ? 0 : detail ? .18 : .22, listening ? 300 : 800);
            return starting;
        }
        const observe = new MutationObserver(sync);
        function route(element) {
            if (rail !== element) return;
            observe.disconnect();
            if (!rail.hidden) {
                observe.observe(main, {childList:true, subtree:true, attributeFilter:["open"]});
                if (intro) observe.observe(intro, {attributeFilter:["open"]});
            }
            sync();
        }
        function attach(element, lifetime) {
            rail = element;
            main = document.querySelector("#main-content");
            intro = document.querySelector("dialog.reading-intro");
            for (const event of ["play", "pause", "ended", "error", "volumechange"])
                main.addEventListener(event, e => {
                    if (e.target.matches(preview)) sync();
                }, {signal:lifetime, capture:true});
            route(rail);
        }
        function detach(element) {
            if (rail !== element) return;
            observe.disconnect();
            rail = main = intro = null;
            // Blazor can move the rail in a render batch. Give its replacement
            // time to attach, then silence a page that has no browsing UI.
            requestAnimationFrame(() => { if (!rail && !signal.aborted) stop(); });
        }
        document.addEventListener("visibilitychange", sync, {signal});
        window.addEventListener("pageshow", sync, {signal});
        audio.addEventListener("error", fail, {signal});
        function connectButton(button, lifetime = signal) {
            buttons.add(button);
            lifetime.addEventListener("abort", () => buttons.delete(button), {once:true});
            button.addEventListener("click", () => {
                enabled = blocked || failed || !enabled;
                if (failed) audio.load();
                blocked = failed = false;
                try { localStorage.setItem(key, enabled ? "on" : "off"); } catch {}
                update();
                sync();
            }, {signal:lifetime});
            update();
        }
        for (const event of ["click", "keydown"])
            document.addEventListener(event, e => {
                if (!blocked || failed || !enabled || rail?.hidden || !e.isTrusted ||
                    e.target.closest?.("numa-browsing-music, [data-startup-music]") ||
                    e.altKey || e.ctrlKey || e.metaKey || e.repeat) return;
                blocked = false;
                update();
                sync();
            }, {signal, capture:true});
        return {sync, route, attach, detach, connectButton};
    }
})();
