import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../src/Numa.Web/wwwroot/teaser-video.js", import.meta.url), "utf8");

function player({banner = false, storage = new Map(), blockAudio = false} = {}) {
    const created = [];
    const timers = new Map();
    const gestures = new Map(), frames = new Set(), attempts = [];
    const button = banner && Object.assign(new EventTarget(), {
        setAttribute(name, value) { this[name] = value; }, contains(target) { return target === this; }
    });
    const document = {
        addEventListener(name, callback, {signal}) {
            gestures.set(name, callback);
            signal.addEventListener("abort", () => gestures.delete(name));
        },
        createElement(tag) {
            assert.equal(tag, "video");
            const video = Object.assign(new EventTarget(), {
                classList: {contains() { return false; }, add() {}},
                paused: true, currentTime: 0, ended: false,
                setAttribute(name, value) { this[name] = value; },
                getAttribute(name) { return this[name]; },
                removeAttribute(name) { delete this[name]; },
                play() {
                    attempts.push({muted: this.muted, volume: this.volume});
                    if (blockAudio && !this.muted) return Promise.reject({name: "NotAllowedError"});
                    this.paused = false;
                    return Promise.resolve();
                },
                pause() { this.paused = true; },
                remove() { this.removed = true; },
                load() {}
            });
            created.push(video);
            return video;
        }
    };
    const controller = new AbortController();
    const Videos = runInNewContext(script + "\nTeaserVideos", {
        document,
        localStorage: {getItem: key => storage.get(key), setItem: (key, value) => storage.set(key, value)},
        requestAnimationFrame(callback) { frames.add(callback); return callback; },
        cancelAnimationFrame(callback) { frames.delete(callback); },
        setTimeout(callback, ms) { timers.set(callback, ms); return callback; },
        clearTimeout(callback) { timers.delete(callback); }
    });
    const tick = ms => {
        assert.deepEqual([...timers.values()], [ms]);
        const [callback] = timers.keys();
        timers.delete(callback);
        callback();
    };
    const paint = () => {
        for (const callback of [...frames]) {
            frames.delete(callback);
            callback();
        }
    };
    return {videos: new Videos(controller.signal, button), created, controller, tick, timers,
        attempts, button, gestures, paint, frames};
}

function layer(video) {
    return {dataset: {video}, append(el) { this.clip = el; }, querySelector() { return this.clip; },
        remove() { this.removed = true; }};
}

test("hold the outgoing clip through a banner replacement until playback starts", async () => {
    const first = player(), second = player();
    const outgoing = layer("old.mp4"), incoming = layer("new.mp4");
    first.videos.update(outgoing, "unused.mp4", true, false);
    const release = first.videos.retain(outgoing);
    first.controller.abort();
    assert.ok(first.created[1].removed);
    let ready = false;
    const transition = second.videos.ready(incoming).then(() => { ready = true; release(); });
    await Promise.resolve();
    assert.ok(!ready && !outgoing.clip.paused && !outgoing.removed);
    incoming.clip.dispatchEvent(new Event("playing"));
    await transition;
    assert.ok(ready && outgoing.removed && outgoing.clip.paused && !incoming.clip.paused);
    second.controller.abort();
});

test("errors and superseded selections unblock pending fades", async () => {
    const {videos, controller} = player();
    const broken = layer("broken.mp4"), skipped = layer("skipped.mp4");
    const fallback = videos.ready(broken);
    broken.clip.onerror();
    await fallback;
    assert.ok(broken.clip.removed);
    const pending = videos.ready(skipped);
    controller.abort();
    await pending;
    assert.ok(skipped.clip.removed);
});

test("preload just the next video, reuse it and release skipped clips", () => {
    const {videos, created, controller} = player();
    const photo = layer(), movie = layer("second.mp4");
    videos.update(photo, null, true, false);
    assert.equal(created.length, 0);
    videos.update(photo, "second.mp4", true, false);
    videos.update(photo, "second.mp4", true, false);
    assert.equal(created.length, 1);
    const [queued] = created;
    assert.ok(queued.paused && queued.preload === "auto" && queued.muted);
    videos.update(movie, "third.mp4", true, false);
    assert.equal(movie.clip, queued);
    assert.ok(!queued.paused && queued.playsInline && queued.loop);
    assert.equal(created.length, 2);
    videos.update(movie, null, true, false);
    assert.ok(created[1].removed && !created[1].src);
    videos.update(movie, null, false, false);
    assert.ok(queued.paused);
    controller.abort();
    assert.ok(queued.removed && !queued.src);
});

test("reduced motion, hidden layers and playback errors retain the photo", () => {
    const {videos, created} = player();
    const movie = layer("one.mp4");
    videos.update(movie, "two.mp4", true, true);
    videos.update(movie, "two.mp4", false, false);
    assert.equal(created.length, 0);
    videos.update(movie, null, true, false);
    movie.clip.onerror();
    videos.update(movie, null, true, false);
    assert.ok(movie.clip.removed && !movie.clip.src);
    assert.equal(created.length, 1);
    videos.discard(movie);
    videos.update(movie, "two.mp4", true, false);
    videos.update(movie, null, true, true);
    assert.ok(created.every(clip => !clip.src && clip.paused));
});

test("silent rotations wait for the movie to end and hold its last frame through the fade", async () => {
    for (const photoMs of [10000, 16000, 24999]) {
        const {videos, controller, tick, timers} = player();
        const movie = layer("first.mp4"), next = layer("next.mp4");
        let moves = 0;
        videos.update(movie, next.dataset.video, true, false, {photoMs, advance: () => moves++});
        assert.ok(movie.clip.muted && movie.clip.playsInline && !movie.clip.loop);
        for (let ms = photoMs; ms < 29000; ms += photoMs) {
            movie.clip.currentTime = ms / 1000;
            tick(photoMs);
            assert.equal(moves, 0);
        }
        Object.assign(movie.clip, {currentTime: 29, ended: true, paused: true});
        movie.clip.onended();
        assert.equal(moves, 1);
        assert.equal(timers.size, 0);
        const ready = videos.ready(next);
        assert.ok(movie.clip.paused && !movie.clip.removed);
        next.clip.dispatchEvent(new Event("playing"));
        await ready;
        controller.abort();
    }
});

test("audible autoplay retries muted until a trusted gesture and never overrides explicit mute", async () => {
    const storage = new Map();
    const {videos, button, gestures, attempts, controller} = player({banner: true, storage, blockAudio: true});
    const movie = layer("audio.mp4");
    videos.update(movie, null, true, false);
    await Promise.resolve();
    assert.deepEqual(attempts.map(a => a.muted), [false, true]);
    assert.ok(!movie.clip.paused && movie.clip.muted && !movie.clip.loop && !button.hidden);
    assert.equal(button["aria-pressed"], "false");
    gestures.get("click")({isTrusted: false});
    gestures.get("pointerup")({target: button, isTrusted: true});
    assert.ok(movie.clip.muted);
    gestures.get("keydown")({isTrusted: true});
    assert.ok(!movie.clip.muted);
    assert.equal(button["aria-pressed"], "true");
    assert.equal(storage.size, 0);
    button.dispatchEvent(new Event("click"));
    gestures.get("click")({isTrusted: true});
    assert.ok(movie.clip.muted);
    controller.abort();
    assert.ok(!gestures.size && movie.clip.paused && button.hidden);
    const replacement = player({banner: true, storage});
    const next = layer("another.mp4");
    replacement.videos.update(next, null, true, false);
    assert.ok(next.clip.muted);
    replacement.button.dispatchEvent(new Event("click"));
    assert.ok(!next.clip.muted);
    replacement.controller.abort();
});

test("silent reader settings, volume and hidden or reduced-motion banners are respected", () => {
    const prefs = JSON.stringify({enabled: false, volume: 0, lastVolume: .45});
    const storage = new Map([["numa.reading-audio.v1", prefs]]);
    const {videos, button, gestures} = player({banner: true, storage});
    const movie = layer("chapter.mp4");
    videos.update(movie, null, true, false);
    gestures.get("click")({isTrusted: true});
    assert.ok(movie.clip.muted);
    button.dispatchEvent(new Event("click"));
    assert.ok(!movie.clip.muted && movie.clip.volume === .45);
    assert.equal(storage.get("numa.reading-audio.v1"), prefs);
    videos.update(movie, null, false, false);
    assert.ok(movie.clip.paused && movie.clip.muted);
    videos.update(movie, null, true, true);
    assert.ok(movie.clip.removed && button.hidden);
});

test("a banner starts the next slide while the outgoing audio is still live", () => {
    const {videos, timers, controller} = player({banner: true});
    const movie = layer("one.mp4");
    let moves = 0;
    videos.update(movie, "two.mp4", true, false, {photoMs: 10000, overlapMs: 1800, advance: () => moves++});
    Object.assign(movie.clip, {duration: 29, currentTime: 26.8});
    movie.clip.ontimeupdate();
    assert.equal(moves, 0);
    movie.clip.currentTime = 27.2;
    movie.clip.ontimeupdate();
    assert.equal(moves, 1);
    assert.ok(!movie.clip.paused && !movie.clip.ended && !movie.clip.ontimeupdate && !timers.size);
    controller.abort();
});

test("the picture fade controls both soundtrack levels across a banner replacement", async () => {
    const old = player({banner: true});
    const from = layer("one.mp4"), to = layer("two.mp4");
    old.videos.update(from, null, true, false);
    old.videos.retain(from);
    old.controller.abort();
    const {videos, button, controller, paint, frames} = player({banner: true});
    videos.adopt(from);
    const ready = videos.ready(to);
    assert.equal(from.clip.volume, 1);
    assert.equal(to.clip.volume, 0);
    to.clip.dispatchEvent(new Event("playing"));
    await ready;
    const {promise, resolve} = Promise.withResolvers();
    let progress = 0;
    videos.crossfade(from, to, {effect: {getComputedTiming: () => ({progress})}, finished: promise});
    videos.update(to, null, true, false);
    progress = .5;
    paint();
    for (const clip of [from.clip, to.clip])
        assert.ok(!clip.paused && !clip.muted && Math.abs(clip.volume - Math.SQRT1_2) < .001);
    button.dispatchEvent(new Event("click"));
    assert.ok(from.clip.muted && to.clip.muted);
    button.dispatchEvent(new Event("click"));
    assert.ok(!from.clip.muted && !to.clip.muted);
    resolve();
    await promise;
    assert.ok(!frames.size && from.clip.volume === 0 && to.clip.volume === 1);
    videos.discard(from);
    controller.abort();
    assert.ok(from.clip.removed && to.clip.removed && to.clip.muted);
});

test("short films keep their caption readable and a single film loops", () => {
    const {videos, timers, tick} = player();
    const movie = layer("short.mp4");
    let moves = 0;
    videos.update(movie, null, true, false, {photoMs: 10000, advance: () => moves++});
    Object.assign(movie.clip, {duration: 2, currentTime: 2, ended: true, paused: true});
    movie.clip.onended();
    assert.equal(moves, 0);
    tick(10000);
    assert.equal(moves, 1);
    const only = layer("only.mp4");
    videos.update(only, null, true, false);
    assert.ok(only.clip.loop && !only.clip.paused && !timers.size);
});

test("photo timing survives a stalled decoder or blocked autoplay", async () => {
    const {videos, created, tick, timers} = player();
    let moves = 0;
    const rotation = {photoMs: 10000, advance: () => moves++};
    videos.update(layer(), "blocked.mp4", true, false, rotation);
    tick(10000);
    assert.equal(moves, 1);
    const blocked = layer("blocked.mp4");
    created[0].play = () => Promise.reject({name: "NotAllowedError"});
    videos.update(blocked, null, true, false, rotation);
    await Promise.resolve();
    assert.ok(blocked.clip.removed);
    tick(10000);
    assert.equal(moves, 2);
    const stalled = layer("stalled.mp4");
    videos.update(stalled, null, true, false, rotation);
    stalled.clip.currentTime = 8;
    tick(10000);
    assert.equal(moves, 2);
    tick(10000);
    assert.equal(moves, 3);
    assert.equal(timers.size, 0);
});

test("pausing, swiping, reduced motion and disconnect cancel automatic transitions", () => {
    const {videos, controller, tick, timers} = player();
    const movie = layer("clip.mp4");
    const rotation = {photoMs: 17000, advance: () => assert.fail("stale transition")};
    videos.update(movie, null, true, false, rotation);
    movie.clip.currentTime = 13;
    videos.update(movie, null, false, false, rotation);
    assert.ok(movie.clip.paused && !movie.clip.onended && !timers.size);
    videos.update(movie, null, true, false, rotation);
    movie.clip.currentTime = 30;
    tick(17000);
    videos.cancelAdvance();
    assert.ok(!movie.clip.onended && !timers.size);
    videos.update(movie, null, true, false, rotation);
    videos.update(movie, null, true, true, rotation);
    assert.ok(movie.clip.removed && !movie.clip.onended && !timers.size);
    videos.update(movie, null, true, false, rotation);
    controller.abort();
    assert.ok(movie.clip.removed && !movie.clip.onended && !timers.size);
});
