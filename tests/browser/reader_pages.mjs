import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../src/Numa.Web/wwwroot/reader-pages.js", import.meta.url), "utf8");
const id = "reading";
const storage = () => {
    const data = new Map();
    return { getItem: key => data.get(key) ?? null, setItem: (key, value) => data.set(key, value) };
};

// Exercise the real paginator with a ten-word viewport and a 40-word part.
// Each tab owns a session store and reload creates a new script context.
function browser(localStorage, sessionStorage = storage()) {
    let root, mount, layout, revision, controls;
    function element(fields = {}) {
        return Object.assign(new EventTarget(), {
            dataset: {}, style: {}, isConnected: true, classList: { contains: () => false, add() {} },
            hasAttribute: () => false, setAttribute() {}, toggleAttribute() {}, contains: () => false,
            closest: () => null, querySelector: () => null, querySelectorAll: () => [], append() {}, focus() {}, scrollIntoView() {},
            replaceChildren(...children) { this.height = children.reduce((n, c) => n + c.textContent.trim().split(/\s+/).length * 10, 0); },
            getBoundingClientRect() { return { top: 0, width: 400, height: this.height }; }
        }, fields);
    }
    const window = element({ localStorage, sessionStorage, scrollY: 0 });
    const document = element({
        body: element(), documentElement: { clientHeight: 178, dataset: { motion: "instant" } },
        createElement: () => element(), querySelector: selector => selector === "[data-paginate]" ? root : null
    });
    runInNewContext(script, {
        document, window, AbortController, CustomEvent,
        getComputedStyle: () => ({ getPropertyValue: () => "", lineHeight: "10px" }),
        requestAnimationFrame: callback => { layout = callback; }, cancelAnimationFrame() {},
        ResizeObserver: class { observe() {} disconnect() {} },
        MutationObserver: class {
            constructor(callback) { this.callback = callback; }
            observe(node) { if (node === document.body) mount = this.callback; else revision = this.callback; }
            disconnect() {}
        }
    });
    const pages = window.numaPages;
    return {
        open(turn, version, part, { words = 40, continuation = null, height = 178, actions = false } = {}) {
            document.documentElement.clientHeight = height;
            if (part === undefined) part = Number(pages.restore(id, turn, version));
            else pages.remember(id, turn, part);
            const text = "word ".repeat(words);
            const paragraph = element({
                textContent: text, dataset: { wordStart: part * 40 }, hasAttribute: name => name === "data-word-start",
                cloneNode: () => element({ textContent: text })
            });
            const buttons = {
                "[data-page-position]": element(), "[data-previous-page]": element(),
                "[data-next-page]": element(), "[data-reread]": element(),
                "[data-page-continue]": continuation
            };
            controls = element({ querySelector: key => buttons[key], getClientRects: () => [{}] });
            const nodes = {
                "[data-passage]": element({ parentElement: element(), children: [paragraph], querySelector: () => paragraph }),
                "[data-page-text]": element({ hidden: true }), "[data-page-controls]": controls
            };
            root = element({ dataset: { pageKey: [id, version, part].join("/"), pageTurn: String(turn) },
                querySelector: key => actions && key.includes(".scene-decisions") ? element() : nodes[key] ?? null });
            mount();
            layout();
            return part;
        },
        bookmark(version) {
            const [reading, , part] = root.dataset.pageKey.split("/");
            root.dataset.pageKey = [reading, version, part].join("/");
            revision();
        },
        seek(word) { assert.equal(pages.seekToWord(root, word), true); },
        get controls() { return controls; },
        key(key, repeat = false) {
            const event = Object.assign(new Event("keydown", { cancelable: true }), { key, repeat });
            document.dispatchEvent(event);
            return event.defaultPrevented;
        },
        position() { return [Number(root.dataset.soundStart), pages.seenThrough(root.dataset.pageKey)]; }
    };
}

test("the last page switches to the supplied continuation and a fresh right arrow follows it once", () => {
    const tab = browser(storage());
    let clicks = 0;
    const continuation = { click: () => clicks++, getAttribute: name => name === "aria-keyshortcuts" ? "ArrowRight" : null };
    tab.open(1, 1, 0, { continuation });
    const next = tab.controls.querySelector("[data-next-page]"), reread = tab.controls.querySelector("[data-reread]");
    assert.ok(!next.hidden && continuation.hidden && reread.hidden);
    assert.equal(tab.key("ArrowRight"), true);
    assert.equal(tab.position()[0], 10);
    tab.seek(39);
    assert.ok(next.hidden && !continuation.hidden && reread.hidden);
    assert.equal(tab.key("ArrowRight", true), false);
    continuation.disabled = true;
    assert.equal(tab.key("ArrowRight"), false);
    continuation.disabled = false;
    assert.equal(clicks, 0);
    assert.equal(tab.key("ArrowRight"), true);
    assert.equal(clicks, 1);
    assert.equal(tab.key("ArrowLeft"), true);
    assert.ok(!next.hidden && continuation.hidden && reread.hidden);
});

test("a single page can offer an explicit action, and a passage with no link cannot advance", () => {
    const tab = browser(storage());
    const explicit = { click: () => assert.fail("an explicit action needs a click"), getAttribute: () => null };
    tab.open(1, 1, 0, { words: 4, continuation: explicit });
    assert.ok(!tab.controls.hidden && !explicit.hidden);
    assert.equal(tab.key("ArrowRight"), false);
    tab.open(2, 2, 0);
    tab.seek(39);
    assert.equal(tab.controls.querySelector("[data-reread]").hidden, false);
    assert.equal(tab.key("ArrowRight"), false);
});

test("inline actions reserve reading space only on taller screens", () => {
    function firstPage(height, actions) {
        const tab = browser(storage());
        tab.open(1, 1, 0, { words: 100, height, actions });
        return tab.position()[1];
    }
    assert.equal(firstPage(178, true), firstPage(178, false));
    assert.ok(firstPage(800, true) < firstPage(800, false));
});

test("earlier passages retain independent anchors and seen limits over reload and bookmark", () => {
    const local = storage(), session = storage();
    const tab = browser(local, session);
    assert.equal(tab.open(7, 10), 0);
    tab.seek(33);
    tab.seek(12);
    tab.open(7, 10, 1);
    tab.seek(64);
    tab.open(7, 10, 0);
    assert.deepEqual(tab.position(), [10, 40]);
    tab.bookmark(11);
    const reloaded = browser(local, session);
    assert.equal(reloaded.open(7, 11), 0);
    assert.deepEqual(reloaded.position(), [10, 40]);
    reloaded.open(7, 11, 1);
    assert.deepEqual(reloaded.position(), [60, 70]);
    assert.equal(reloaded.open(8, 12), 0);
    assert.deepEqual(reloaded.position(), [0, 10]);
    reloaded.open(8, 12, 1);
    assert.deepEqual(reloaded.position(), [40, 50]);
});

test("two tabs retain their own part, a new tab uses local storage and an old turn cannot replace it", () => {
    const local = storage(), session = storage();
    const earlier = browser(local, session);
    earlier.open(7, 10);
    earlier.seek(12);
    const later = browser(local);
    later.open(7, 10);
    later.seek(35);
    later.open(7, 10, 1);
    later.seek(54);
    const reload = browser(local, session);
    assert.equal(reload.open(7, 10), 0);
    assert.deepEqual(reload.position(), [10, 20]);
    const fresh = browser(local);
    assert.equal(fresh.open(7, 10), 1);
    assert.deepEqual(fresh.position(), [50, 60]);
    later.open(8, 11);
    later.seek(22);
    earlier.seek(33);
    const next = browser(local);
    assert.equal(next.open(8, 11), 0);
    assert.deepEqual(next.position(), [20, 30]);
});

test("legacy offsets require the original revision and bad storage does not prevent paging", () => {
    const local = storage(), session = storage();
    local.setItem("numa.source.reading", "11/1");
    local.setItem("numa.page.reading", "reading/11/1|12");
    session.setItem("numa.seen.reading", "reading/11/1|80");
    const migrated = browser(local, session);
    assert.equal(migrated.open(7, 11), 1);
    assert.deepEqual(migrated.position(), [50, 80]);
    assert.equal(browser(local).open(7, 12), 1);
    assert.equal(browser(local).open(8, 12), 0);
    const blocked = { getItem() { throw Error(); }, setItem() { throw Error(); } };
    const tab = browser(blocked, blocked);
    assert.equal(tab.open(3, 5), 0);
    tab.seek(32);
    assert.deepEqual(tab.position(), [30, 40]);
});

test("the final legal part survives and invalid ranges cannot reveal extra words", () => {
    const local = storage();
    local.setItem("numa.page.reading", JSON.stringify({ turn: 8, active: 0, parts: [{ word: 900, seen: 999 }] }));
    const tab = browser(local);
    tab.open(8, 12);
    assert.deepEqual(tab.position(), [0, 10]);
    tab.open(8, 12, 64);
    tab.seek(64 * 40 + 28);
    const reload = browser(local);
    assert.equal(reload.open(8, 12), 64);
    assert.deepEqual(reload.position(), [2580, 2590]);
    local.setItem("numa.page.reading", JSON.stringify({ turn: 8, active: 65, parts: Array(66).fill(null) }));
    assert.equal(browser(local).open(8, 12), 0);
});
