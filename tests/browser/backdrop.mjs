import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../src/Numa.Web/wwwroot/backdrop.js", import.meta.url), "utf8");
const { cameraFrames, backdropPhotos } = runInNewContext(script + "\n({cameraFrames, backdropPhotos})", {
    HTMLElement: class {}, customElements: { define() {} },
    Math: Object.assign(Object.create(Math), { random: () => 0 })
});

test("the general backdrop rotates whole books and never shuffles their scenes", () => {
    const books = Object.freeze([
        {id:"bay", photos:["a1"]},
        {id:"hill", photos:["b1","b2","b3"]},
        {id:"road", photos:Array.from({length:8}, (_,i) => "c" + (i+1))}
    ]);
    const order = previous => Array.from(backdropPhotos(books, null, previous), p => p.url);
    // This shuffle puts Hill first. Leaving Hill should move the whole book
    // to the back without exchanging its first frame for another book's first.
    assert.deepEqual(order(), [...books[1].photos, ...books[2].photos, "a1"]);
    assert.deepEqual(order("hill"), [...books[2].photos, "a1", ...books[1].photos]);
});

test("a cover, linked library entry or reselection starts the same sparse sequence", () => {
    const books = [{id:"other", photos:["a1"]},
        {id:"bay", libraryId:"shelf", photos:["b2","b7"], videos:{b7:"film7"}}];
    for (const book of ["bay", "shelf", "bay"]) {
        const photos = backdropPhotos(books, {book}, "bay");
        assert.deepEqual(Array.from(photos, p => [p.url, p.video]), [["b2", undefined], ["b7", "film7"]]);
    }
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
