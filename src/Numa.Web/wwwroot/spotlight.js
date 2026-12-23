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
            const videos = new TeaserVideos(signal, this.querySelector(".feature-sound"));
            const automaticFade = 1800;
            const motion = matchMedia("(prefers-reduced-motion: reduce)");
            const images = frames.map(frame => frame.querySelector("img"));
            let visible = false, current = 0, requested = 0, revision = 0, fade;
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
                if (!images[current].naturalWidth) return;
                return {picture, release: videos.retain(picture)};
            };
            let loading = !!held, revealing = false;
            if (held) {
                held.picture.setAttribute("data-under", "");
                frames[0].append(held.picture);
                videos.adopt(held.picture);
                pictures[0].style.opacity = "0";
            }
            // Blazor focuses the heading on navigation. Only pause for controls
            // that would disappear when advancing to the next frame.
            const canPlay = () => !motion.matches && visible && !document.hidden &&
                !frames[current].querySelector(".feature-buttons:focus-within") &&
                ![...document.querySelectorAll("audio[controls], video[controls]")].some(v => !v.paused && !v.ended);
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
                const next = frames.length > 1 ? pictures[(current + 1) % frames.length].dataset.video : null;
                videos.update(pictures[current], next, canPlay(), motion.matches,
                    frames.length > 1 ? {photoMs: 10000, overlapMs: automaticFade, advance: () => move(1, true)} : null);
            };
            const reveal = async () => {
                const picture = pictures[0];
                try { await images[0].decode(); } catch {}
                if (signal.aborted) return;
                if (canPlay()) await videos.ready(picture);
                if (signal.aborted) return;
                loading = false;
                picture.style.opacity = "";
                if (!images[0].naturalWidth && !picture.querySelector("video.playing") && frames.length > 1)
                    return move(1);
                if (motion.matches) release();
                else {
                    fade = picture.animate([{opacity: 0}, {opacity: 1}], {duration: 1200, easing:"ease-in-out"});
                    videos.crossfade(held.picture, picture, fade);
                    fade.finished.then(release, release);
                }
                schedule();
            };
            const move = async (step, automatic = false) => {
                if (loading) return;
                videos.cancelAdvance();
                const ticket = ++revision;
                // Leave the displayed slide intact until its replacement is decoded.
                for (let tries = 0; tries < frames.length; tries++) {
                    requested = (requested + step + frames.length) % frames.length;
                    if (requested === current) return schedule();
                    const image = images[requested];
                    try { await image.decode(); } catch { /* Skip unavailable artwork. */ }
                    if (signal.aborted || ticket !== revision) return;
                    if (automatic && !canPlay()) {
                        requested = current;
                        return;
                    }
                    if (image.naturalWidth) break;
                }
                const outgoing = pictures[current], incoming = pictures[requested];
                if (canPlay()) await videos.ready(incoming);
                if (signal.aborted || ticket !== revision) {
                    if (incoming !== pictures[current] && incoming !== pictures[requested]) videos.discard(incoming);
                    return;
                }
                if (automatic && !canPlay()) {
                    videos.discard(incoming);
                    requested = current;
                    return;
                }
                const changed = images[current].src !== images[requested].src || outgoing.dataset.video !== incoming.dataset.video;
                fade?.finish();
                frames[current].inert = true;
                current = requested;
                frames[current].inert = false;
                const cleanup = () => {
                    release();
                    outgoing.removeAttribute("data-under");
                    if (outgoing !== pictures[current]) videos.discard(outgoing);
                };
                if (!motion.matches && changed && outgoing.querySelector("img").naturalWidth) {
                    outgoing.setAttribute("data-under", "");
                    fade = incoming.animate([{opacity: 0}, {opacity: 1}], {
                        duration: automatic ? automaticFade : 600, easing: "ease-in-out"
                    });
                    videos.crossfade(outgoing, incoming, fade);
                    fade.finished.then(cleanup, cleanup);
                } else cleanup();
                schedule();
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
