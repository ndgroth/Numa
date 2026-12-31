// Start from the document head, before the splash, database polling or Blazor.
// The rail adopts this player. Only full document changes need a time handoff.
(() => {
    const source = document.currentScript?.dataset.src;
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
                player.attach(this);
                player.connectButton(button);
            });
        }

        attributeChangedCallback() { player?.route(this); }

        disconnectedCallback() {
            this.events.abort();
            if (player?.owns(this)) {
                player.dispose();
                player = null;
            }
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
        const audio = new Audio();
        audio.loop = true;
        audio.volume = 0;
        // On devices that don't support changing the volume, wait for opt-in.
        let enabled = audio.volume === 0, blocked = false, failed = false;
        try {
            const preference = localStorage.getItem(key);
            if (preference) enabled = preference === "on";
        } catch {}

        let rail, main, intro, frame, target = 0;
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
                else if (!level) stop();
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
            stop();
            if (!audio.src || failed) return;
            try { sessionStorage.setItem(positionKey, JSON.stringify({url, time:audio.currentTime})); } catch {}
        }, {signal});

        const preview = "audio[controls], video[controls]";
        function sync() {
            if (rail?.hidden || !enabled || blocked || failed || document.hidden || intro?.open ||
                main?.querySelector(".reading-confirmation[open]"))
                return stop();
            if (main && (main.querySelector('numa-spotlight .feature-sound[aria-pressed="true"]:not([hidden])') ||
                [...main.querySelectorAll(preview)].some(media => !media.paused && !media.ended && !media.error)))
                return fade(0, 250);
            const detail = main?.querySelector(".book-extras-page, .library-about[open]");
            if (!audio.src) load();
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
            fade(detail ? .09 : .22, target ? 550 : 800);
            return starting;
        }
        const observe = new MutationObserver(sync);
        function route(element) {
            if (rail !== element) return;
            observe.disconnect();
            if (!rail.hidden) {
                observe.observe(main, {childList:true, subtree:true, attributeFilter:["aria-pressed", "open"]});
                if (intro) observe.observe(intro, {attributeFilter:["open"]});
            }
            sync();
        }
        function attach(element) {
            rail = element;
            main = document.querySelector("#main-content");
            intro = document.querySelector("dialog.reading-intro");
            for (const event of ["play", "pause", "ended", "error"])
                main.addEventListener(event, e => {
                    if (e.target.matches(preview)) sync();
                }, {signal, capture:true});
            route(rail);
        }
        document.addEventListener("visibilitychange", sync, {signal});
        window.addEventListener("pageshow", sync, {signal});
        audio.addEventListener("error", fail, {signal});
        function connectButton(button) {
            buttons.add(button);
            button.addEventListener("click", () => {
                enabled = blocked || failed || !enabled;
                if (failed) audio.load();
                blocked = failed = false;
                try { localStorage.setItem(key, enabled ? "on" : "off"); } catch {}
                update();
                sync();
            }, {signal});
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
        function dispose() {
            events.abort();
            observe.disconnect();
            stop();
            audio.removeAttribute("src");
            audio.load();
        }
        return {sync, route, attach, connectButton, dispose, owns:element => rail === element};
    }
})();
