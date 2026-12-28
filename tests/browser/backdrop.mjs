import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../src/Numa.Web/wwwroot/backdrop.js", import.meta.url), "utf8");
const { cameraFrames, shuffledCovers } = runInNewContext(script + "\n({cameraFrames, shuffledCovers})", {
    HTMLElement: class {}, customElements: { define() {} },
    Math: Object.assign(Object.create(Math), { random: () => 0 })
});

test("each shuffled pass uses every cover once without repeating at the seam", () => {
    const books = Object.freeze(["bay", "hill", "road"].map(coverUrl => ({coverUrl})));
    const order = previous => Array.from(shuffledCovers(books, previous), b => b.coverUrl);
    assert.deepEqual(order(), ["hill", "road", "bay"]);
    assert.deepEqual(order("hill"), ["road", "bay", "hill"]);
    assert.equal(shuffledCovers([books[0]], "bay")[0], books[0]);
    assert.equal(shuffledCovers([]).length, 0);
});

test("only decoded covers rotate, holding the previous layer through the entire dissolve", async () => {
    const books = ["bay", "hill"].map(id => ({id, title: id, coverUrl: id + ".jpg", videos: {still: "film.mp4"}}));
    const layers = new Set(), fade = Promise.withResolvers(), decode = Promise.withResolvers();
    const title = Object.assign(new EventTarget(), {matches: () => false});
    const motion = Object.assign(new EventTarget(), {matches: false});
    const document = Object.assign(new EventTarget(), {body: {classList: {add() {}, toggle() {}, remove() {}}}});
    let Backdrop, tick;
    runInNewContext(script, {
        document, AbortController, matchMedia: () => motion,
        customElements: { define(name, component) { if (name === "numa-backdrop") Backdrop = component; } },
        HTMLElement: class {
            querySelector(name) {
                return name === ".backdrop-art" ? {append: img => layers.add(img)} : {querySelector: () => title};
            }
        },
        IntersectionObserver: class {
            constructor(callback) { this.observe = () => callback([{isIntersecting: true}]); }
            disconnect() {}
        },
        fetch: async () => ({ok: true, json: async () => books}),
        setTimeout(fn) { tick = fn; }, clearTimeout() { tick = null; },
        Image: class {
            style = {setProperty() {}};
            classList = {add() {}, replace() {}};
            getAttribute(name) { return this[name]; }
            decode() { return layers.size ? decode.promise : Promise.resolve(); }
            getBoundingClientRect() {}
            animate() { return {cancel() {}, pause() {}, play() {}}; }
            getAnimations() { return [{transitionProperty: "opacity", finished: fade.promise}]; }
            remove() { layers.delete(this); }
        }
    });
    const backdrop = new Backdrop();
    backdrop.connectedCallback();
    await new Promise(setImmediate);
    const [first] = layers;
    assert.ok(backdrop.readyForPage());
    assert.equal(first.src, title.textContent + ".jpg");
    document.hidden = true;
    document.dispatchEvent(new Event("visibilitychange"));
    assert.equal(tick, null);
    document.hidden = false;
    document.dispatchEvent(new Event("visibilitychange"));
    const next = tick();
    assert.deepEqual([...layers], [first]);
    decode.resolve();
    await next;
    assert.deepEqual([...layers].map(img => img.src).sort(), ["bay.jpg", "hill.jpg"]);
    fade.resolve();
    await new Promise(setImmediate);
    assert.equal(layers.size, 1);
    assert.ok(!layers.has(first));
    motion.matches = true;
    motion.dispatchEvent(new Event("change"));
    assert.equal(tick, null);
    backdrop.disconnectedCallback();
});

test("random camera splines join smoothly and keep all four edges covered", () => {
    let seed = 41;
    const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const starts = new Set();
    for (let path = 0; path < 50; path++) {
        const camera = cameraFrames(random);
        const first = camera.next().value;
        const second = camera.next().value;
        starts.add(first[0].transform);
        assert.equal(first.at(-1).transform, second[0].transform);
        assert.notEqual(first[0].transform, second[0].transform);
        const points = [...first, ...second.slice(1)].map(({transform}) =>
            transform.match(/-?\d+\.\d+/g).map(Number));
        const scales = points.slice(0, 1 + 16 * (first.length - 1) / 60).map(p => p[2]);
        assert.ok(Math.max(...scales) - Math.min(...scales) > .01, "zoom changes during a normal photo interval");
        const speeds = [];
        const seconds = 60 / (first.length - 1);
        for (const [i, [x, y, zoom]] of points.entries()) {
            assert.ok(zoom >= 1.16 && zoom <= 1.22);
            assert.ok(Math.max(Math.abs(x), Math.abs(y)) < (zoom - 1) * 50);
            if (!i || !points[i + 1]) continue;
            const prev = points[i - 1], next = points[i + 1];
            speeds.push(Math.hypot(next[0] - x, next[1] - y) / seconds);
            assert.ok(Math.hypot(next[0] - 2*x + prev[0], next[1] - 2*y + prev[1]) < .04);
            assert.ok(Math.abs(next[2] - zoom) < .003);
            assert.ok(Math.abs(next[2] - 2*zoom + prev[2]) < .00035);
        }
        const average = speeds.reduce((sum, speed) => sum + speed, 0) / speeds.length;
        assert.ok(average > .45 && average < .9, "sustained drift in frame percent per second");
        assert.ok(Math.max(...speeds) < 1.65, "pan stays bounded at peak speed");
        assert.ok(Math.min(...speeds) < .6 * Math.max(...speeds), "camera slows and accelerates");
    }
    assert.equal(starts.size, 50);
});
