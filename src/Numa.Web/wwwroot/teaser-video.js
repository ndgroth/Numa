// One instance per rotation. Keep the decoded photo behind the movie, including
// while autoplay permission is pending and during network or decoder failures.
class TeaserVideos {
    static #owner;
    static #preference = "numa.teaser.sound";
    static #mutedClips = new WeakSet();
    #next;
    #upcoming;
    #players;
    #active = new Map();
    #waiting = new Map();
    #timer;
    #rotating;
    #control;
    #playing = false;
    #muted = false;
    #blocked = null;
    #gain = 1;
    #filmLevel = 1;
    #soundtrack;
    #silentBanner;
    #fade;

    constructor(signal, control, players = null, soundtrack = [], silentBanner = false) {
        signal.addEventListener("abort", () => this.clear(), {once:true});
        this.#soundtrack = soundtrack;
        // A player without a sound control never acquires audio.
        if (!control) return;
        this.#control = control;
        this.#players = players;
        this.#silentBanner = silentBanner;
        try {
            const setting = localStorage.getItem(TeaserVideos.#preference);
            const reader = JSON.parse(localStorage.getItem("numa.reading-audio.v1") || "{}");
            if (!players || soundtrack.length) this.#muted = setting ? setting === "off" : reader.enabled === false || reader.volume === 0;
            const volume = reader.volume || reader.lastVolume;
            if (Number.isFinite(volume) && volume > 0) this.#gain = Math.min(1, volume);
        } catch { /* Storage is optional in private windows. */ }
        if (silentBanner) this.#muted = true;
        control.addEventListener("click", () => {
            this.#muted = this.#audible();
            if (this.#players && !silentBanner) {
                // Mute the current TV picture through the end of its dissolve,
                // even if the banner is replaced while it is still visible.
                for (const video of this.#active.values()) {
                    if (!video) continue;
                    if (this.#muted) TeaserVideos.#mutedClips.add(video);
                    else TeaserVideos.#mutedClips.delete(video);
                }
            } else if (!silentBanner) {
                try { localStorage.setItem(TeaserVideos.#preference, this.#muted ? "off" : "on"); } catch {}
            }
            this.#activate();
        }, {signal});
        // A TV browser can require a gesture even for silent clips. Restart
        // playback in the gesture itself, keeping the viewer's mute preference.
        const activate = event => {
            if (!this.#playing || !this.#blocked || control.contains(event.target) ||
                event.isTrusted === false || event.metaKey || event.altKey || event.ctrlKey) return;
            this.#activate();
        };
        for (const event of ["pointerup", "keydown", "click"])
            document.addEventListener(event, activate, {signal, capture:true});
    }

    #audible() {
        return this.#playing && !this.#muted && !this.#blocked && TeaserVideos.#owner === this;
    }

    #activate() {
        this.#blocked = null;
        this.#sound();
        if (!this.#playing) return;
        // Unlock every continuous track in the same gesture as the film.
        for (const audio of this.#soundtrack) this.playTrack(audio);
        // Android WebView grants playback to individual elements. Use the
        // viewer's sound-on gesture for both sides of the next dissolve.
        const enablePair = this.#players && this.#audible();
        for (const [layer, video] of this.#active)
            if (video && !video.ended && (video.paused || enablePair)) this.#play(layer, video);
        if (enablePair && this.#next) {
            // The queued clip stays silent and at its start. pause() can
            // interrupt the play promise before the first frame is decoded.
            this.#next.muted = true;
            this.#next.play().catch(() => {});
            this.#next.pause();
        }
    }

    #sound() {
        if (!this.#control) return;
        const visible = [...this.#active.values()].some(Boolean) || this.#soundtrack.some(audio => !audio.error);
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
            video.muted = !audible || TeaserVideos.#mutedClips.has(video);
        }
        for (const audio of this.#soundtrack) {
            audio.muted = !audible;
            audio.volume = this.#gain;
            if (!this.#playing) audio.pause();
        }
        this.#control.setAttribute("aria-pressed", String(audible));
        const perClip = this.#players && !this.#soundtrack.length && !this.#silentBanner;
        this.#control.title = audible ? (perClip ? "Mute this teaser" : "Mute teaser") : "Unmute teaser";
        if (this.#playing && this.#blocked && !this.#muted)
            this.#control.dataset.audioPrompt = "Select for sound";
        else delete this.#control.dataset.audioPrompt;
    }

    playTrack(audio) {
        if (!this.#playing || this.#blocked || !audio.paused || audio.ended || audio.error) return;
        audio.play().catch(error => {
            if (!this.#playing || !audio.paused || error?.name !== "NotAllowedError") return;
            this.#blocked = "sound";
            this.#sound();
        });
    }

    set filmLevel(value) {
        if (value === this.#filmLevel) return;
        this.#filmLevel = value;
        if (!this.#fade) {
            for (const video of this.#active.values()) {
                if (video) video.volume = this.#gain * value;
            }
        }
    }

    #play(layer, video) {
        video.play().catch(error => {
            if (!this.#playing || !video.paused || this.#active.get(layer) !== video || error?.name === "AbortError") return;
            if (this.#control && error?.name === "NotAllowedError") {
                // Try silent autoplay once. If that is denied too, hold the
                // photo and keep the speaker available for a direct retry.
                this.#blocked = video.muted ? "playback" : "sound";
                this.#sound();
                if (this.#blocked === "playback") this.#waiting.get(layer)?.();
                else this.#play(layer, video);
            } else video.onerror();
        });
    }

    // Both tracks run on their own video clocks. Read the actual picture
    // animation's eased progress so a delayed decoder cannot start a second mix.
    crossfade(outgoing, incoming, animation, dialogue = false) {
        if (!this.#control) return;
        this.#fade?.();
        const from = this.#active.get(outgoing), to = this.#active.get(incoming);
        if (!from && !to) return;
        this.#mix(animation, progress => {
            // A line spoken over the last frames should finish before the
            // incoming ambience swells. Keep the visual dissolve unchanged.
            const angle = (dialogue ? progress ** 18 : progress) * Math.PI / 2;
            const level = this.#gain * this.#filmLevel;
            if (from) from.volume = progress === 1 ? 0 : level * Math.cos(angle);
            if (to) to.volume = level * Math.sin(angle);
        });
    }

    // Skip can land in the middle of a dissolve. Fade both tracks from
    // their actual levels instead of bringing either back to full volume.
    fadeOut(animation) {
        const tracks = [...this.#active.values(), ...this.#soundtrack].filter(Boolean).map(media => [media, media.volume]);
        this.#fade?.();
        this.#mix(animation, progress => {
            for (const [video, level] of tracks) video.volume = level * Math.cos(progress * Math.PI / 2);
        });
    }

    #mix(animation, mix) {
        let frame;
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
        const video = this.#players?.pop() ?? document.createElement("video");
        TeaserVideos.#mutedClips.delete(video);
        video.defaultMuted = !this.#control || (!this.#players && (this.#muted || !!this.#blocked));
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
        if (this.#players && this.#players.length < 2) {
            video.classList.remove("playing");
            this.#players.push(video);
        }
    }

    #preload(wanted) {
        this.#upcoming = wanted;
        if (this.#next && this.#next.getAttribute("src") !== wanted) {
            this.#release(this.#next);
            this.#next = null;
        }
        // During the fade both TV players are on screen. Queue the following
        // source only once the outgoing player is free to take it.
        if (wanted && !this.#next && (!this.#players || this.#active.size < 2))
            this.#next = this.#prepare(wanted);
    }

    discard(layer) {
        this.#waiting.get(layer)?.();
        const video = this.#active.get(layer);
        this.#active.delete(layer);
        if (video) this.#release(video);
        if (this.#players && this.#upcoming) this.#preload(this.#upcoming);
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
        if (!video || this.#blocked === "playback" || video.classList.contains("playing")) return;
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
        this.#upcoming = null;
        this.#fade?.();
        this.cancelAdvance();
        for (const audio of this.#soundtrack) {
            audio.pause();
            audio.removeAttribute("src");
            audio.remove();
            audio.load();
        }
        this.#soundtrack = [];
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

    // Start the banner dissolve while both clips still have sound.
    // Keep the usual photo interval for stalls and short clips.
    #schedule(video, {photoMs, advance, overlapMs, minimumMs = photoMs}) {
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
                if (video.duration * 1000 >= minimumMs + overlapMs &&
                    remainingMs <= overlapMs + 150) finish();
            };
            video.onended = () => {
                if (video.duration * 1000 >= minimumMs) finish();
            };
        }
        this.#timer = setTimeout(check, video?.ended ? 0 : photoMs);
    }

    #attach(layer, video) {
        // A TV spotlight mutes a single teaser. A continuous introduction
        // has one sound setting across all its films, including on TV.
        if (this.#players && !this.#soundtrack.length && !this.#silentBanner) {
            this.#muted = TeaserVideos.#mutedClips.has(video);
            this.#blocked = null;
        }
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
            if (this.#players && this.#next && this.#next.getAttribute("src") !== url)
                this.#preload(null);
            const prepared = this.#next?.getAttribute("src") === url;
            const video = prepared ? this.#next : this.#prepare(url);
            if (prepared) this.#next = null;
            if (this.#control) video.volume = preparing ? 0 : this.#gain * this.#filmLevel;
            this.#attach(layer, video);
            layer.append(video);
        }
        this.#sound();
        for (const [owner, video] of this.#active) {
            if (!video) continue;
            if (owner === layer) {
                video.loop = rotation?.loop === true || (!rotation && !this.#control);
                if (this.#control && !preparing && !this.#fade) video.volume = this.#gain * this.#filmLevel;
            }
            if (!playing) {
                video.pause();
                this.#waiting.get(owner)?.();
            } else if (this.#blocked !== "playback" && video.paused && (!video.ended || video.loop)) this.#play(owner, video);
        }
        this.#preload(playing ? upcoming : null);
        if (playing && rotation?.advance) this.#schedule(this.#active.get(layer), rotation);
    }
}
