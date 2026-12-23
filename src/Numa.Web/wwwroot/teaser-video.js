// One instance per rotation. Keep the decoded photo behind the movie, including
// while autoplay permission is pending and during network or decoder failures.
class TeaserVideos {
    static #owner;
    static #preference = "numa.teaser.sound";
    #next;
    #active = new Map();
    #waiting = new Map();
    #timer;
    #rotating;
    #control;
    #playing = false;
    #muted = false;
    #blocked = false;
    #gain = 1;
    #fade;

    constructor(signal, control) {
        signal.addEventListener("abort", () => this.clear(), {once:true});
        // Backdrops have no sound control and never acquire audio.
        if (!control) return;
        this.#control = control;
        try {
            const setting = localStorage.getItem(TeaserVideos.#preference);
            const reader = JSON.parse(localStorage.getItem("numa.reading-audio.v1") || "{}");
            this.#muted = setting ? setting === "off" : reader.enabled === false || reader.volume === 0;
            const volume = reader.volume || reader.lastVolume;
            if (Number.isFinite(volume) && volume > 0) this.#gain = Math.min(1, volume);
        } catch { /* Storage is optional in private windows. */ }
        control.addEventListener("click", () => {
            this.#muted = this.#audible();
            this.#blocked = false;
            try { localStorage.setItem(TeaserVideos.#preference, this.#muted ? "off" : "on"); } catch {}
            this.#activate();
        }, {signal});
        // Unblock only a browser-imposed mute. An explicit mute always wins.
        const activate = event => {
            if (!this.#playing || !this.#blocked || this.#muted || control.contains(event.target) ||
                event.isTrusted === false || event.metaKey || event.altKey || event.ctrlKey) return;
            this.#blocked = false;
            this.#activate();
        };
        for (const event of ["pointerup", "keydown", "click"])
            document.addEventListener(event, activate, {signal, capture:true});
    }

    #audible() {
        return this.#playing && !this.#muted && !this.#blocked && TeaserVideos.#owner === this;
    }

    #activate() {
        this.#sound();
        if (this.#audible())
            for (const video of this.#active.values())
                if (video?.paused && !video.ended) this.#play(video);
    }

    #sound() {
        if (!this.#control) return;
        const visible = [...this.#active.values()].some(Boolean);
        this.#control.hidden = !visible;
        if (visible && this.#playing && !this.#muted && !this.#blocked) {
            const previous = TeaserVideos.#owner;
            TeaserVideos.#owner = this;
            if (previous && previous !== this) previous.#sync();
        } else if (TeaserVideos.#owner === this) TeaserVideos.#owner = null;
        this.#sync();
    }

    #sync() {
        const audible = this.#audible();
        for (const video of this.#active.values()) {
            if (!video) continue;
            video.muted = !audible;
        }
        this.#control.setAttribute("aria-pressed", String(audible));
        this.#control.title = audible ? "Mute teaser" : "Unmute teaser";
    }

    #play(video) {
        video.play().catch(error => {
            if (!this.#playing || !video.paused || !video.onerror || error?.name === "AbortError") return;
            if (this.#control && !video.muted && error?.name === "NotAllowedError") {
                this.#blocked = true;
                this.#sound();
                this.#play(video);
            } else video.onerror();
        });
    }

    // Both tracks run on their own video clocks. Read the actual picture
    // animation's eased progress so a delayed decoder cannot start a second mix.
    crossfade(outgoing, incoming, animation) {
        if (!this.#control) return;
        this.#fade?.();
        const from = this.#active.get(outgoing), to = this.#active.get(incoming);
        if (!from && !to) return;
        let frame;
        const mix = progress => {
            const angle = progress * Math.PI / 2;
            if (from) from.volume = progress === 1 ? 0 : this.#gain * Math.cos(angle);
            if (to) to.volume = this.#gain * Math.sin(angle);
        };
        const draw = () => {
            mix(animation.effect.getComputedTiming().progress ?? 0);
            frame = requestAnimationFrame(draw);
        };
        const finish = () => {
            if (this.#fade !== finish) return;
            cancelAnimationFrame(frame);
            this.#fade = null;
            mix(1);
        };
        this.#fade = finish;
        draw();
        animation.finished.then(finish, finish);
    }

    #prepare(url) {
        const video = document.createElement("video");
        video.defaultMuted = !this.#control || this.#muted || this.#blocked;
        video.muted = true;
        video.loop = true;
        video.playsInline = true;
        video.preload = "auto";
        video.disablePictureInPicture = true;
        video.setAttribute("aria-hidden", "true");
        video.src = url;
        return video;
    }

    #release(video) {
        video.onplaying = video.onended = video.ontimeupdate = video.onerror = null;
        video.muted = true;
        video.pause();
        video.remove();
        video.removeAttribute("src");
        video.load();
    }

    discard(layer) {
        this.#waiting.get(layer)?.();
        const video = this.#active.get(layer);
        this.#active.delete(layer);
        if (video) this.#release(video);
        this.#sound();
    }

    // Transfer the visible picture across a keyed banner replacement.
    retain(layer) {
        this.#fade?.();
        this.cancelAdvance();
        const video = this.#active.get(layer);
        this.#active.delete(layer);
        if (video) video.onerror = () => this.#release(video);
        return () => {
            if (video) this.#release(video);
            layer.remove();
        };
    }

    adopt(layer) {
        const video = layer.querySelector("video");
        if (video) this.#attach(layer, video);
    }

    // Let the outgoing scene keep playing until the incoming decoder starts.
    // A blocked or stalled clip falls back to the already decoded photograph.
    async ready(layer) {
        if (!layer.dataset.video) return;
        this.update(layer, null, true, false, null, true);
        const video = this.#active.get(layer);
        if (!video || video.classList.contains("playing")) return;
        await new Promise(resolve => {
            const finish = () => {
                clearTimeout(timer);
                this.#waiting.delete(layer);
                video.removeEventListener("playing", finish);
                resolve();
            };
            const timer = setTimeout(() => video.onerror?.(), 8000);
            this.#waiting.set(layer, finish);
            video.addEventListener("playing", finish);
            if (video.error) video.onerror();
        });
    }

    clear() {
        this.#playing = false;
        this.#fade?.();
        this.cancelAdvance();
        for (const layer of this.#active.keys()) this.discard(layer);
        this.#sound();
        if (this.#next) this.#release(this.#next);
        this.#next = null;
    }

    cancelAdvance() {
        clearTimeout(this.#timer);
        if (this.#rotating) this.#rotating.onended = this.#rotating.ontimeupdate = null;
        this.#rotating = null;
    }

    // Start the banner dissolve while both clips still have sound. Backdrops
    // wait for the end. Keep the usual photo interval for stalls and short clips.
    #schedule(video, {photoMs, advance, overlapMs}) {
        let position = video?.currentTime;
        const finish = () => {
            this.cancelAdvance();
            advance();
        };
        const check = () => {
            if (!video || video.ended || video.currentTime <= position) return finish();
            position = video.currentTime;
            video.onended = finish;
            this.#timer = setTimeout(check, photoMs);
        };
        if (video) {
            this.#rotating = video;
            if (overlapMs) video.ontimeupdate = () => {
                const remainingMs = (video.duration - video.currentTime) * 1000 / (video.playbackRate || 1);
                if (video.duration * 1000 >= photoMs + overlapMs &&
                    remainingMs <= overlapMs + 150) finish();
            };
            video.onended = () => {
                if (video.duration * 1000 >= photoMs) finish();
            };
        }
        this.#timer = setTimeout(check, video?.ended ? 0 : photoMs);
    }

    #attach(layer, video) {
        this.#active.set(layer, video);
        video.onplaying = () => video.classList.add("playing");
        video.onerror = () => {
            if (this.#active.get(layer) !== video) return;
            this.discard(layer);
            // Don't retry a broken clip on every focus or visibility event.
            this.#active.set(layer, null);
        };
    }

    update(layer, upcoming, playing, reduced, rotation, preparing = false) {
        if (reduced) return this.clear();
        this.#playing = playing;
        this.cancelAdvance();
        const url = layer?.dataset.video;
        if (playing && url && !this.#active.has(layer)) {
            const prepared = this.#next?.getAttribute("src") === url;
            const video = prepared ? this.#next : this.#prepare(url);
            if (prepared) this.#next = null;
            if (this.#control) video.volume = preparing ? 0 : this.#gain;
            this.#attach(layer, video);
            layer.append(video);
        }
        this.#sound();
        for (const [owner, video] of this.#active) {
            if (!video) continue;
            if (owner === layer) {
                video.loop = !rotation && !this.#control;
                if (this.#control && !preparing && !this.#fade) video.volume = this.#gain;
            }
            if (!playing) {
                video.pause();
                this.#waiting.get(owner)?.();
            } else if (video.paused && (!video.ended || video.loop)) this.#play(video);
        }
        const wanted = playing ? upcoming : null;
        if (this.#next && this.#next.getAttribute("src") !== wanted) {
            this.#release(this.#next);
            this.#next = null;
        }
        if (wanted && !this.#next) this.#next = this.#prepare(wanted);
        if (playing && rotation) this.#schedule(this.#active.get(layer), rotation);
    }
}
