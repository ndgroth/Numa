import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../src/Numa.Web/wwwroot/teaser-video.js", import.meta.url), "utf8");

function player() {
    const created = [];
    const document = {
        createElement(tag) {
            assert.equal(tag, "video");
            const video = Object.assign(new EventTarget(), {
                classList: {contains() { return false; }, add() {}},
                paused: true,
                setAttribute(name, value) { this[name] = value; },
                getAttribute(name) { return this[name]; },
                removeAttribute(name) { delete this[name]; },
                play() { this.paused = false; return Promise.resolve(); },
                pause() { this.paused = true; },
                remove() { this.removed = true; },
                load() {}
            });
            created.push(video);
            return video;
        }
    };
    const controller = new AbortController();
    const Videos = runInNewContext(script + "\nTeaserVideos", {document, setTimeout, clearTimeout});
    return {videos: new Videos(controller.signal), created, controller};
}

function layer(video) {
    return {dataset: {video}, append(el) { this.clip = el; }, remove() { this.removed = true; }};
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
