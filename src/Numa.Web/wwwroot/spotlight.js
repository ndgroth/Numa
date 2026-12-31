// Keep timed transitions local. No circuit callbacks or changes to a saved reading.
customElements.define("numa-spotlight", class extends HTMLElement {
    connectedCallback() {
        this.events = new AbortController();
        const { signal } = this.events;
        const slot = this.parentElement;
        this.slotElement = slot;
        requestAnimationFrame(() => {
            if (signal.aborted) return;
            if (this.hasAttribute("data-focus")) {
                this.focus({preventScroll:true});
                window.scrollTo({top:0, behavior:matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth"});
            }
            const frames = [...this.querySelectorAll("[data-frame]")];
            const pictures = frames.map(frame => frame.querySelector(".feature-picture"));
            if (!frames.length) return;
            // Keep the TV playback elements when the selected book replaces
            // this banner. Released players have no source or media handlers.
            const players = document.documentElement?.hasAttribute("data-tv") ? (slot.teaserPlayers ??= []) : null;
            // A browsing score owns the background. The reader can still opt
            // into this banner's sound without changing book intro preferences.
            const silentBanner = document.querySelectorAll("numa-browsing-music[data-src]:not([hidden])").length > 0;
            const videos = new TeaserVideos(signal, this.querySelector(".feature-sound"), players, [], silentBanner);
            const automaticFade = 1800;
            const motion = matchMedia("(prefers-reduced-motion: reduce)");
            const images = frames.map(frame => frame.querySelector("img"));
            const available = index => images[index].naturalWidth || pictures[index].querySelector("video.playing");
            let visible = false, current = 0, moving = false, fade;
            let loopCurrent = frames.length === 1;
            let held = slot.held;
            slot.held = null;
            const release = () => {
                if (!held) return;
                videos.discard(held.picture);
                held.picture.remove();
                held = null;
            };
            this.retain = () => {
                if (loading && held) {
                    const picture = held.picture;
                    held = null;
                    return {picture, release: videos.retain(picture)};
                }
                fade?.finish();
                release();
                const picture = pictures[current];
                if (!available(current)) return;
                return {picture, release: videos.retain(picture)};
            };
            let loading = !!held, revealing = false;
            if (held) {
                held.picture.setAttribute("data-under", "");
                frames[0].append(held.picture);
                videos.adopt(held.picture);
                pictures[0].style.opacity = "0";
            }
            // Hold a focused action in place, but keep the current movie audible
            // when the same remote key both moves focus and permits playback.
            const canPlay = () => !motion.matches && visible && !document.hidden &&
                ![...document.querySelectorAll("audio[controls], video[controls]")].some(v => !v.paused && !v.ended);
            const holdFrame = () => !!frames[current].querySelector(".feature-buttons:focus-within");
            const schedule = () => {
                if (signal.aborted) return;
                if (loading) {
                    videos.update(held.picture, null, canPlay(), motion.matches);
                    if (!revealing && (canPlay() || motion.matches)) {
                        revealing = true;
                        reveal();
                    }
                    return;
                }
                if (loopCurrent) {
                    videos.update(pictures[current], null, canPlay(), motion.matches, {loop: true});
                    return;
                }
                // A still between two teasers shouldn't consume the second
                // player's activation. Keep just the next film ready for it.
                let next;
                for (let i = 1; i < pictures.length; i++) {
                    next = pictures[(current + i) % pictures.length].dataset.video;
                    if (next || !players) break;
                }
                const rotation = moving || holdFrame() ? null :
                    {photoMs: 10000, overlapMs: automaticFade, advance: () => move(1, true)};
                videos.update(pictures[current], next, canPlay(), motion.matches, rotation);
            };
            const reveal = async () => {
                const picture = pictures[0];
                try { await images[0].decode(); } catch {}
                if (signal.aborted) return;
                if (canPlay()) await videos.ready(picture);
                if (signal.aborted) return;
                loading = false;
                picture.style.opacity = "";
                if (!available(0) && frames.length > 1)
                    return move(1);
                if (motion.matches) release();
                else {
                    fade = picture.animate([{opacity: 0}, {opacity: 1}], {duration: 1200, easing:"ease-in-out"});
                    videos.crossfade(held.picture, picture, fade);
                    fade.finished.then(release, release);
                }
                schedule();
            };
            const show = (requested, automatic) => {
                const outgoing = pictures[current], incoming = pictures[requested];
                const changed = images[current].src !== images[requested].src || outgoing.dataset.video !== incoming.dataset.video;
                const dissolve = !motion.matches && changed && available(current);
                fade?.finish();
                frames[current].inert = true;
                current = requested;
                loopCurrent = false;
                frames[current].inert = false;
                const cleanup = () => {
                    release();
                    outgoing.removeAttribute("data-under");
                    if (outgoing !== pictures[current]) videos.discard(outgoing);
                };
                if (dissolve) {
                    outgoing.setAttribute("data-under", "");
                    fade = incoming.animate([{opacity: 0}, {opacity: 1}], {
                        duration: automatic ? automaticFade : 600, easing: "ease-in-out"
                    });
                    videos.crossfade(outgoing, incoming, fade);
                    fade.finished.then(cleanup, cleanup);
                } else cleanup();
            };
            const move = async (step, automatic = false) => {
                // Focus and visibility events can reschedule the outgoing film while
                // decoding. Only advance from the last frame the reader actually saw.
                if (loading || moving || signal.aborted) return;
                moving = true;
                videos.cancelAdvance();
                const paused = () => automatic && (!canPlay() || holdFrame());
                try {
                    for (let offset = 1; offset < frames.length; offset++) {
                        const index = (current + step * offset + frames.length) % frames.length;
                        const image = images[index], picture = pictures[index];
                        if (image.dataset.src && !image.hasAttribute("src")) image.src = image.dataset.src;
                        try { await image.decode(); } catch { /* The film can still play. */ }
                        if (signal.aborted || paused()) return;
                        if (canPlay()) await videos.ready(picture);
                        if (signal.aborted) return;
                        if (!paused() && available(index)) return show(index, automatic);
                        videos.discard(picture);
                        if (paused()) return;
                    }
                    // Re-arming an ended clip with no usable neighbours would
                    // retry the same failures immediately. A swipe can retry.
                    if (automatic) loopCurrent = true;
                    release();
                } finally {
                    moving = false;
                    schedule();
                }
            };
            motion.addEventListener("change", () => {
                if (motion.matches) fade?.finish();
                schedule();
            }, {signal});
            document.addEventListener("visibilitychange", schedule, {signal});
            for (const event of ["play", "pause", "ended"])
                document.addEventListener(event, e => {
                    if (e.target.matches("audio[controls], video[controls]")) schedule();
                }, {signal, capture:true});
            this.addEventListener("focusin", schedule, {signal});
            this.addEventListener("focusout", () => queueMicrotask(() => { if (!signal.aborted) schedule(); }), {signal});
            let start;
            this.addEventListener("touchstart", e => {
                start = e.touches.length === 1 ? e.touches[0] : null;
            }, {signal, passive:true});
            this.addEventListener("touchend", e => {
                if (!start) return;
                const end = e.changedTouches[0];
                const dx = end.clientX - start.clientX;
                if (Math.abs(dx) > 55 && Math.abs(dx) > 2 * Math.abs(end.clientY - start.clientY)) {
                    move(dx < 0 ? 1 : -1);
                }
                start = null;
            }, {signal, passive:true});
            this.observer = new IntersectionObserver(([entry]) => { visible = entry.isIntersecting; schedule(); });
            this.observer.observe(this);
            schedule();
        });
    }
    disconnectedCallback() {
        const slot = this.slotElement;
        if (slot.isConnected) {
            slot.held = this.retain?.() ?? slot.held;
            requestAnimationFrame(() => {
                if (!slot.querySelector("numa-spotlight")) {
                    slot.held?.release();
                    slot.held = null;
                }
            });
        } else this.retain?.()?.release();
        this.events.abort();
        this.observer?.disconnect();
    }
});
