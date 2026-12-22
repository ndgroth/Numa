// One instance per rotation. Keep the decoded photo behind the movie, including
// while autoplay permission is pending and during network or decoder failures.
class TeaserVideos {
    #next;
    #active = new Map();
    #waiting = new Map();

    constructor(signal) {
        signal.addEventListener("abort", () => this.clear(), {once:true});
    }

    #prepare(url) {
        const video = document.createElement("video");
        video.defaultMuted = true;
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
        video.onplaying = video.onwaiting = video.onerror = null;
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
    }

    // Transfer the visible picture across a keyed banner replacement.
    retain(layer) {
        const video = this.#active.get(layer);
        this.#active.delete(layer);
        if (video) video.onerror = () => this.#release(video);
        return () => {
            if (video) this.#release(video);
            layer.remove();
        };
    }

    // Let the outgoing scene keep playing until the incoming decoder starts.
    // A blocked or stalled clip falls back to the already decoded photograph.
    async ready(layer) {
        if (!layer.dataset.video) return;
        this.update(layer, null, true, false);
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
        for (const layer of this.#active.keys()) this.discard(layer);
        if (this.#next) this.#release(this.#next);
        this.#next = null;
    }

    update(layer, upcoming, playing, reduced) {
        if (reduced) return this.clear();
        const url = layer?.dataset.video;
        if (playing && url && !this.#active.has(layer)) {
            const prepared = this.#next?.getAttribute("src") === url;
            const video = prepared ? this.#next : this.#prepare(url);
            if (prepared) this.#next = null;
            this.#active.set(layer, video);
            const fail = () => {
                if (this.#active.get(layer) !== video) return;
                this.discard(layer);
                // Don't retry a broken clip on every focus or visibility event.
                this.#active.set(layer, null);
            };
            video.onplaying = () => video.classList.add("playing");
            // Hold the last video frame during buffering.
            video.onerror = fail;
            layer.append(video);
        }
        for (const [owner, video] of this.#active) {
            if (!video) continue;
            if (!playing) video.pause();
            else if (video.paused) video.play().catch(error => {
                if (video.paused && (video.error || error?.name !== "AbortError" && this.#waiting.has(owner)))
                    video.onerror?.();
            });
        }
        const wanted = playing ? upcoming : null;
        if (this.#next && this.#next.getAttribute("src") !== wanted) {
            this.#release(this.#next);
            this.#next = null;
        }
        if (wanted && !this.#next) this.#next = this.#prepare(wanted);
    }
}
