// The edition supplies one continuous mix and WebVTT timeline for the whole
// opening. Keep this independent of the two decoders used for each dissolve.
class IntroTimeline {
    tracks = [];
    #voice;
    #captions;
    #cues = [];
    #cursor = 0;
    #video;
    #offset = 0;
    #stillStart;
    #hiddenAt;
    #frame;
    #lastTime = 0;
    #level = 1;

    constructor(dialog, intro, signal) {
        this.#captions = dialog.querySelector(".intro-subtitles");
        for (const [name, url] of [["voiceover", intro.voiceoverUrl], ["score", intro.scoreUrl]]) {
            if (!url) continue;
            const audio = new Audio();
            audio.className = "intro-" + name;
            audio.muted = true;
            audio.preload = "auto";
            audio.src = url;
            dialog.append(audio);
            this.tracks.push(audio);
            if (name === "voiceover") this.#voice = audio;
        }
        if (intro.subtitlesUrl) {
            // Let the browser parse WebVTT. A separate carrier also lets
            // silent editions and muted viewers follow the same captions.
            const carrier = document.createElement("audio");
            const track = document.createElement("track");
            track.kind = "subtitles";
            track.src = intro.subtitlesUrl;
            track.addEventListener("load", () => {
                this.#cues = Array.from(track.track.cues, cue => ({
                    start: cue.startTime, end: cue.endTime, text: cue.text,
                    dialogue: cue.id.startsWith("dialogue-")
                }));
            }, {signal});
            carrier.append(track);
            track.track.mode = "hidden";
            signal.addEventListener("abort", () => track.remove(), {once:true});
        }
        document.addEventListener("visibilitychange", () => {
            if (document.hidden) this.#hiddenAt = performance.now();
            else if (this.#hiddenAt != null && this.#stillStart != null) {
                this.#stillStart += performance.now() - this.#hiddenAt;
                this.#hiddenAt = null;
            }
        }, {signal});
        signal.addEventListener("abort", () => {
            cancelAnimationFrame(this.#frame);
            this.#captions.textContent = "";
        }, {once:true});
    }

    follow(videos, layer, overlap) {
        cancelAnimationFrame(this.#frame);
        const previous = this.#video;
        if (previous)
            this.#offset += Number.isFinite(previous.duration)
                ? Math.max(0, previous.duration - overlap * previous.playbackRate / 1000)
                : previous.currentTime;
        else if (this.#stillStart != null) this.#offset += (performance.now() - this.#stillStart) / 1000;
        this.#video = layer.querySelector("video");
        this.#stillStart = this.#video ? null : performance.now();
        let last = -Infinity;
        const update = now => {
            this.#frame = requestAnimationFrame(update);
            if (document.hidden || now - last < 40) return;
            last = now;
            const time = this.#offset + (this.#video?.currentTime ?? (now - this.#stillStart) / 1000);
            this.#syncTracks(videos, time);
            videos.filmLevel = this.#showCue(time);
            this.#lastTime = time;
        };
        update(performance.now());
        return previous && this.#cues.some(cue => cue.dialogue && cue.end > this.#offset &&
            cue.start < this.#offset + overlap * previous.playbackRate / 1000);
    }

    #syncTracks(videos, time) {
        const video = this.#video;
        const running = !video || (!video.paused && !video.ended && !video.seeking && video.readyState >= 3);
        const rate = video?.playbackRate ?? 1;
        for (const track of this.tracks) {
            if (track.error) continue;
            if (!running || time >= track.duration) {
                if (!track.paused) track.pause();
                continue;
            }
            if (track.playbackRate !== rate) track.playbackRate = rate;
            if (!track.seeking && Math.abs(track.currentTime - time) > .25) {
                // A non-range MP3 can report [0, 0]. Seeking outside it
                // would restart a healthy continuous track on every frame.
                const ranges = track.seekable;
                if (ranges.length && time <= ranges.end(ranges.length - 1)) track.currentTime = time;
            }
            videos.playTrack(track);
        }
    }

    #showCue(time) {
        if (time < this.#lastTime) this.#cursor = 0;
        while (this.#cues[this.#cursor]?.end <= time) this.#cursor++;
        const cue = this.#cues[this.#cursor];
        const text = time >= cue?.start ? cue.text : "";
        if (this.#captions.textContent !== text) this.#captions.textContent = text;

        // Bring the original film up just ahead of a character's line.
        const dialogue = cue?.dialogue && cue.start <= time + .35;
        const speaking = this.#voice?.readyState >= 2 && !this.#voice.paused;
        const level = speaking && !dialogue ? .32 : 1;
        const step = Math.abs(time - this.#lastTime) * 3;
        this.#level += Math.max(-step, Math.min(step, level - this.#level));
        return this.#level;
    }
}

// Only a successful Start reading calls this. Keep the player outside the
// routed page so the real reader can render underneath the running films.
window.numaIntro = slides => {
    const dialog = document.querySelector("dialog.reading-intro");
    const motion = matchMedia("(prefers-reduced-motion: reduce)");
    if (!slides.length || !dialog || dialog.open || motion.matches || document.hidden) return;

    const pictures = dialog.querySelector(".intro-pictures");
    const skip = dialog.querySelector(".intro-skip");
    const events = new AbortController();
    const {signal} = events;
    const players = document.documentElement.hasAttribute("data-tv") ? [] : null;
    const timeline = slides[0].intro ? new IntroTimeline(dialog, slides[0].intro, signal) : null;
    const videos = new TeaserVideos(signal, dialog.querySelector(".feature-sound"), players, timeline?.tracks);
    let index = 0, current, firstFade, scheduledOverlap = 0, changing = false, exiting = false;
    let enter;
    const covered = new Promise(resolve => { enter = resolve; });
    // A series of bad sources must not hold up the server navigation.
    const deadline = setTimeout(close, 12000);
    const overlap = layer => {
        const video = layer.querySelector("video");
        return video?.duration ? Math.min(1600, video.duration * 1000 / 3) / video.playbackRate : 1600;
    };
    const remaining = layer => {
        const video = layer.querySelector("video.playing");
        if (!video || video.ended || !Number.isFinite(video.duration)) return Infinity;
        return Math.max(0, video.duration - video.currentTime) * 1000 / video.playbackRate;
    };

    function close() {
        if (signal.aborted) return;
        clearTimeout(deadline);
        events.abort();
        dialog.close();
        pictures.replaceChildren();
        enter();
        document.querySelector("numa-sound")?.updateMedia?.();
        // Native focus restoration can target a button from the old page.
        // Leave focus alone if the picker or the original opener received it.
        if (dialog.contains(document.activeElement) || document.activeElement === document.body) {
            const target = document.querySelector("main .reading-room h1, main .pair-text") ?? document.querySelector("main");
            target?.focus({preventScroll:true});
        }
    }

    async function reveal(skipped) {
        if (exiting || signal.aborted) return;
        exiting = true;
        videos.cancelAdvance();
        if (!current || motion.matches) return close();
        // A very early Skip may be the first chance to load the destination.
        // Keep playing until it can actually be seen through the film.
        if (firstFade?.playState === "running") {
            firstFade.updatePlaybackRate(3);
            await firstFade.finished;
        }
        clearTimeout(deadline);
        enter();
        const until = performance.now() + 2000;
        const ready = "main .viewpoint-entry[open], main .reading-room:not(.choosing-character), " +
            "main .notice-page[aria-live] h1, main .pair-reading, .design-lab";
        while (!signal.aborted && performance.now() < until && !document.querySelector(ready))
            await new Promise(requestAnimationFrame);
        if (signal.aborted) return;

        // Fade the entire live stack, including both moving films if Skip was
        // pressed during a dissolve. Don't pause or detach either decoder yet.
        const exit = dialog.animate([{opacity:1}, {opacity:0}], {
            duration: Math.min(skipped ? 750 : overlap(current), remaining(current)), easing:"ease-in-out"
        });
        videos.fadeOut(exit);
        exit.finished.then(close, close);
    }

    function schedule() {
        if (signal.aborted || (exiting && !document.hidden)) return;
        const active = !document.hidden;
        if (!current && active) return;
        const next = changing ? null : slides[index]?.videoUrl;
        if (active && !changing) scheduledOverlap = overlap(current);
        videos.update(current, next, active, false, active && !changing ? {
            photoMs: 4500, minimumMs: 0, overlapMs: scheduledOverlap, advance
        } : null);
    }

    async function nextPicture() {
        while (!exiting && !signal.aborted && index < slides.length) {
            const slide = slides[index++];
            const layer = document.createElement("div");
            const image = new Image();
            image.alt = slide.text;
            image.src = slide.imageUrl;
            layer.append(image);
            pictures.append(layer);
            if (slide.videoUrl) {
                layer.dataset.video = slide.videoUrl;
                await videos.ready(layer);
                if (layer.querySelector("video.playing")) return layer;
            }
            // Stills are authored slides or a fallback for an unplayable
            // movie. A working movie never waits for or fades via its poster.
            if (!image.complete) await Promise.race([
                image.decode().catch(() => {}), new Promise(resolve => setTimeout(resolve, 3000))
            ]);
            if (image.naturalWidth) return layer;
            videos.discard(layer);
            layer.remove();
        }
    }

    async function advance() {
        if (changing || exiting || signal.aborted) return;
        changing = true;
        try {
            const incoming = await nextPicture();
            if (exiting || signal.aborted) return;
            if (!incoming) return reveal(false);
            const outgoing = current;
            current = incoming;
            incoming.style.opacity = "1";
            const fade = incoming.animate([{opacity:0}, {opacity:1}], {
                duration: Math.min(outgoing ? remaining(outgoing) : 1200, overlap(incoming)),
                easing:"ease-in-out"
            });
            if (!outgoing) firstFade = fade;
            if (!incoming.dataset.video) videos.update(incoming, null, !document.hidden);
            const dialogue = timeline?.follow(videos, incoming, scheduledOverlap);
            videos.crossfade(outgoing, incoming, fade, dialogue);
            await fade.finished;
            if (exiting || signal.aborted) return;
            if (outgoing) {
                videos.discard(outgoing);
                outgoing.remove();
            } else {
                firstFade = null;
                clearTimeout(deadline);
                enter();
            }
            changing = false;
            schedule();
        } catch { close(); }
    }

    skip.addEventListener("click", () => reveal(true), {signal});
    dialog.addEventListener("cancel", event => {
        event.preventDefault();
        reveal(true);
    }, {signal});
    dialog.addEventListener("close", () => { if (!dialog.open) close(); }, {signal});
    motion.addEventListener("change", close, {signal});
    window.addEventListener("pagehide", close, {signal});
    document.addEventListener("visibilitychange", schedule, {signal});
    dialog.showModal();
    for (const media of document.querySelectorAll("video[controls], audio[controls]")) media.pause();
    advance();
    return covered;
};
