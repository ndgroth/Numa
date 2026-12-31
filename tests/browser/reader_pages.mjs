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
function browser(localStorage, sessionStorage = storage(), navigator = {}) {
    let root, mount, layout, revision, controls, panelChanged, now = 0;
    const timers = new Map(), calls = [];
    function element(fields = {}) {
        const attrs = new Map();
        return Object.assign(new EventTarget(), {
            dataset: {}, style: {}, isConnected: true, classList: { contains: () => false, add() {} },
            hasAttribute: name => attrs.has(name), setAttribute: (name,value) => attrs.set(name,value),
            getAttribute: name => attrs.get(name), removeAttribute: name => attrs.delete(name),
            toggleAttribute: (name,on) => on ? attrs.set(name,"") : attrs.delete(name), contains: () => false,
            closest: () => null, querySelector: () => null, querySelectorAll: () => [], append() {}, focus() {}, scrollIntoView() {},
            replaceChildren(...children) { this.height = children.reduce((n, c) => n + c.textContent.trim().split(/\s+/).length * 10, 0); },
            getBoundingClientRect() { return { top: 0, width: 400, height: this.height }; }
        }, fields);
    }
    const window = element({ localStorage, sessionStorage, scrollY: 0 });
    const mobilePosition = element();
    const room = element({dataset:{panel:"Read"},
        querySelector: key => key === "[data-mobile-position]" ? mobilePosition : null});
    const document = element({
        body: element(), documentElement: { clientHeight: 178, dataset: { motion: "instant" } },
        createElement: () => element(), querySelector: selector => selector === "[data-paginate]" ? root : null
    });
    runInNewContext(script, {
        document, window, AbortController, CustomEvent, navigator, performance:{now:()=>now},
        setTimeout(callback, delay) { timers.set(callback, now + delay); return callback; },
        clearTimeout(timer) { timers.delete(timer); },
        getComputedStyle: node => ({
            getPropertyValue: key => key === "--viewpoint-dock-height" && node.dock ? node.dock.height + "px" : "",
            lineHeight: "10px"
        }),
        requestAnimationFrame: callback => { layout = callback; }, cancelAnimationFrame() {},
        ResizeObserver: class { observe() {} disconnect() {} },
        MutationObserver: class {
            constructor(callback) { this.callback = callback; }
            observe(node) {
                if (node === document.body) mount = this.callback;
                else if (node === room) panelChanged = this.callback;
                else if (node === root) revision = this.callback;
            }
            disconnect() {}
        }
    });
    const pages = window.numaPages;
    return {
        open(turn, version, part, { words = 40, continuation = null, height = 178, actions = false, dockHeight = 0 } = {}) {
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
            const dock = dockHeight ? element({height:dockHeight}) : null;
            const grid = element({querySelector: key => key === ".viewpoint-context" ? dock : null});
            const nodes = {
                "[data-passage]": element({ parentElement: element({dock}), children: [paragraph], querySelector: () => paragraph }),
                "[data-page-text]": element({ hidden: true }), "[data-page-controls]": controls
            };
            root = element({ dataset: { pageKey: [id, version, part].join("/"), pageTurn: String(turn) },
                closest: selector => selector === ".reading-room" ? room :
                    selector === ".scene-grid" ? grid :
                    selector === "[hidden]" && ["Journal","Explore"].includes(room.dataset.panel) ? room : null,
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
        advancing(active) {
            root.toggleAttribute("data-advancing",active);
            revision();
        },
        seek(word) { assert.equal(pages.seekToWord(root, word), true); },
        sync(version) { pages.syncPlace(root.dataset.pageKey,version); },
        speech(word) { pages.rememberSpokenWord(root,word); },
        resume(word) { return pages.resumePlace(root.dataset.pageKey,word,false); },
        prepare(options, review = false) {
            pages.bindProse(root, {invokeMethodAsync(...args) { calls.push(args); return Promise.resolve(); }}, [], options, review);
        },
        tick(ms) {
            const end = now + ms;
            while (timers.size) {
                const [callback, due] = [...timers].sort((a,b) => a[1]-b[1])[0];
                if (due > end) break;
                now = due;
                timers.delete(callback);
                callback();
            }
            now = end;
        },
        panel(value) { room.dataset.panel = value; panelChanged(); },
        resize() { layout(); },
        hide() { document.hidden = true; document.dispatchEvent(new Event("visibilitychange")); },
        show() { document.hidden = false; document.dispatchEvent(new Event("visibilitychange")); },
        calls,
        get controls() { return controls; },
        get mobilePosition() { return mobilePosition.textContent; },
        key(key, repeat = false) {
            const event = Object.assign(new Event("keydown", { cancelable: true }), { key, repeat });
            document.dispatchEvent(event);
            return event.defaultPrevented;
        },
        position() { return [Number(root.dataset.soundStart), pages.seenThrough(root.dataset.pageKey)]; }
    };
}

test("position sync requires opt-in and engagement, ignores layout, resume and passive tabs", async () => {
    const tab=browser(storage());
    tab.open(1,1,0);
    tab.prepare(null);
    tab.key("ArrowRight");
    tab.tick(3000);
    const events=()=>tab.calls.filter(c=>c[0]==="ReaderEngaged");
    assert.deepEqual(events(),[]);
    tab.sync("enabled");
    tab.resize();
    assert.equal(await tab.resume(22),true);
    tab.tick(3000);
    assert.deepEqual(events(),[]);
    tab.key("ArrowRight");
    tab.tick(500);
    assert.deepEqual(events(),[["ReaderEngaged","reading/1/0","enabled",30,false]]);
    await new Promise(resolve=>setImmediate(resolve));
    tab.sync("next");
    tab.speech(32);
    tab.speech(34);
    tab.tick(1500);
    assert.deepEqual(events().at(-1),["ReaderEngaged","reading/1/0","next",34,true]);
    await new Promise(resolve=>setImmediate(resolve));
    tab.sync("third");
    tab.speech(36);
    tab.hide();
    tab.tick(1600);
    tab.show();
    tab.sync(null);
    tab.key("ArrowLeft");
    tab.tick(3000);
    assert.equal(events().length,2);
});

test("a submitted choice marks the forward control only after a wait, and blocks local paging", () => {
    const tab = browser(storage());
    tab.open(1,1,0);
    const next = tab.controls.querySelector("[data-next-page]");
    tab.advancing(true);
    tab.tick(100);
    tab.advancing(false);
    tab.tick(500);
    assert.equal(next.hasAttribute("aria-busy"),false);
    tab.advancing(true);
    tab.tick(150);
    assert.equal(next.getAttribute("aria-busy"),"true");
    assert.equal(next.hasAttribute("data-turn-pending"),true);
    tab.key("ArrowRight");
    assert.equal(tab.position()[0],0);
    tab.advancing(false);
    assert.equal(next.hasAttribute("aria-busy"),false);
    assert.equal(next.hasAttribute("data-turn-pending"),false);
    tab.key("ArrowRight");
    assert.equal(tab.position()[0],10);
    tab.seek(39);
    assert.equal(next.hidden,true);
    tab.advancing(true);
    tab.tick(150);
    assert.equal(next.hidden,false);
    assert.equal(next.getAttribute("aria-busy"),"true");
    tab.advancing(false);
    assert.equal(next.hidden,true);
    assert.equal(tab.controls.querySelector("[data-reread]").hidden,false);
});

test("a one-screen wait uses the actual continuation or temporarily reveals Next", () => {
    const tab = browser(storage());
    tab.open(1,1,0,{words:4});
    const link = tab.controls.querySelector("[data-next-page]");
    assert.equal(tab.controls.hidden,true);
    tab.advancing(true);
    tab.tick(200);
    assert.equal(tab.controls.hidden,false);
    assert.equal(link.getAttribute("aria-busy"),"true");
    tab.advancing(false);
    assert.equal(tab.controls.hidden,true);
    tab.open(2,2,0,{words:4,continuation:link});
    tab.advancing(true);
    tab.tick(200);
    assert.equal(link.hidden,false);
    assert.equal(link.hasAttribute("data-turn-pending"),true);
    assert.equal(tab.controls.querySelector("[data-next-page]").hidden,true);
    tab.advancing(false);
    assert.equal(link.hasAttribute("aria-busy"),false);
});

test("page preparation debounces flips, respects visibility windows and stops in an inactive tab", () => {
    const tab = browser(storage());
    tab.open(1,1,0);
    tab.prepare(null);
    tab.tick(1000);
    assert.equal(tab.calls.length,0);
    tab.prepare([{terms:[],window:{firstWord:1,lastWord:10}}, {terms:[],window:{firstWord:21}}]);
    tab.seek(11);
    tab.seek(22);
    tab.tick(100);
    assert.equal(tab.calls.length,0);
    tab.tick(500);
    assert.deepEqual(tab.calls,[["PrepareReadingPage","reading/1/0",20,30,2,4,5050,false]]);
    tab.hide();
    assert.deepEqual(tab.calls.at(-1),["PrepareReadingPage","reading/1/0",20,30,0,0,0,false]);
    tab.tick(150000);
    assert.equal(tab.calls.length,2);
});

test("the remaining authorized words use measured pace from a manual page advance only", () => {
    const tab = browser(storage());
    tab.open(1,1,0,{words:120,height:478});
    tab.prepare([{terms:[]}]);
    tab.tick(6000);
    assert.deepEqual(tab.calls[0].slice(2),[0,40,1,4,35650,false]);
    tab.key("ArrowRight");
    tab.tick(350);
    // 40 words in 6 s yields 400 wpm, smoothed with 200 wpm to 250.
    assert.deepEqual(tab.calls[1].slice(2),[40,80,1,4,18850,false]);
    tab.panel("Map");
    tab.tick(45000);
    tab.panel("Read");
    tab.key("ArrowRight");
    tab.tick(350);
    assert.deepEqual(tab.calls.at(-1).slice(2),[80,120,1,4,9250,false]);
    tab.open(2,2,0,{words:2000});
    tab.prepare([{terms:[]}]);
    tab.tick(350);
    assert.ok(tab.calls.at(-1)[6] <= 120000 && tab.calls.at(-1)[6] >= 119000);
});

test("Adaptive preparation shares only bounded timing and demand estimates, with visible-session stop risk", () => {
    const tab = browser(storage());
    tab.open(1,1,0,{words:120,height:478});
    tab.prepare([{terms:[],adaptive:true},{terms:[],adaptive:true}]);
    tab.tick(6000);
    tab.key("ArrowRight");
    tab.tick(350);
    const [name,,,,,,,,window] = tab.calls.at(-1);
    assert.equal(name,"PrepareReadingWindow");
    assert.equal(window.wordsPerMinute,250);
    assert.equal(window.screenMs,9600);
    assert.equal(window.pictures,0);
    assert.equal(window.audioMs,null);
    assert.equal(window.elapsedMs,350);
    assert.equal(window.stopProbability,undefined);
    for (let i=0;i<3;i++) {
        tab.tick(6200);
        tab.hide();
        tab.tick(14000);
        tab.show();
        tab.tick(350);
    }
    const resumed=tab.calls.at(-1)[8];
    assert.equal(resumed.stopProbability,1);
    assert.equal(resumed.sessionRemainingMs,6200);
    assert.ok(Object.values(resumed).every(value=>value==null || ["boolean","number"].includes(typeof value)));
    tab.panel("Map");
    tab.tick(350);
    assert.equal(tab.calls.at(-1)[8].measureDecision,false);
});

test("a visible journal or a deliberation can extend the current mask once without renewing the deadline", () => {
    const choices = [{terms:[]},{terms:[],window:{firstWord:11}},{terms:[]}];
    for (const panel of ["Journal", "Map", "Read"]) {
        const tab = browser(storage());
        tab.open(1,1,0);
        tab.prepare(choices);
        tab.tick(400);
        tab.resize();
        tab.tick(500);
        assert.equal(tab.calls.length,1);
        if (panel !== "Read") tab.panel(panel);
        tab.tick(16000);
        assert.equal(tab.calls.length,2);
        const [first,extended] = tab.calls;
        assert.equal(first[4],5);
        assert.equal(extended[4],5);
        assert.ok(extended[6] > first[6] && extended[6] <= 120000);
        tab.panel("Read");
        tab.resize();
        tab.tick(110000);
        assert.equal(tab.calls.length,3);
        assert.deepEqual(tab.calls.at(-1).slice(4),[0,0,0,false]);
        tab.resize();
        tab.tick(500);
        assert.equal(tab.calls.length,3);
    }
});

test("late page, tool and idle timers cannot prepare after selection or expose unseen options", () => {
    const tab = browser(storage());
    tab.open(1,1,0);
    tab.prepare([{terms:[]},{terms:[]}]);
    tab.advancing(true);
    tab.tick(120001);
    tab.advancing(false);
    tab.tick(1000);
    assert.equal(tab.calls.length,0);
    tab.panel("Journal");
    tab.tick(800);
    assert.equal(tab.calls.length,0);
    tab.panel("Read");
    tab.tick(500);
    assert.equal(tab.calls.length,1);
    tab.advancing(true);
    tab.tick(120001);
    assert.equal(tab.calls.length,1);
    tab.open(2,2,0);
    tab.prepare([{terms:[],window:{firstWord:11}}]);
    tab.tick(500);
    assert.equal(tab.calls.at(-1)[4],0);
    tab.bookmark(3);
    tab.tick(120001);
    assert.equal(tab.calls.length,2);
});

test("battery signals cap work, stop at low charge and cannot revive a hidden page", async () => {
    const battery = Object.assign(new EventTarget(),{charging:false,level:.6});
    const tab = browser(storage(),storage(),{getBattery:async () => battery});
    tab.open(1,1,0);
    tab.prepare([{terms:[]},{terms:[]}]);
    tab.tick(500);
    assert.equal(tab.calls.length,0);
    await new Promise(resolve => setImmediate(resolve));
    tab.tick(500);
    assert.deepEqual(tab.calls.at(-1).slice(4),[3,1,11150,true]);
    battery.level = .19;
    battery.dispatchEvent(new Event("levelchange"));
    assert.deepEqual(tab.calls.at(-1).slice(4),[0,0,0,true]);
    tab.tick(8000);
    assert.equal(tab.calls.length,2);
    battery.charging = true;
    battery.dispatchEvent(new Event("chargingchange"));
    tab.tick(500);
    assert.equal(tab.calls.at(-1)[5],4);
    tab.hide();
    battery.charging = false;
    battery.dispatchEvent(new Event("chargingchange"));
    tab.tick(200000);
    assert.equal(tab.calls.filter(c => c[5]>0).length,2);
    tab.show();
    tab.tick(500);
    assert.equal(tab.calls.at(-1)[5],0);
});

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

test("the combined portrait bar frees lines of prose and the chapter counter follows local pages", () => {
    const separate = browser(storage()), combined = browser(storage());
    const viewport = { words: 100, height: 800, actions: true };
    separate.open(1, 1, 0, viewport);
    combined.open(1, 1, 0, { ...viewport, dockHeight: 72 });
    assert.ok(combined.position()[1] > separate.position()[1]);
    assert.equal(combined.mobilePosition, "1 / 2");
    combined.key("ArrowRight");
    assert.equal(combined.mobilePosition, "2 / 2");
    assert.equal(combined.controls.querySelector("[data-page-position]").textContent, "Page 2 of 2");
    combined.key("ArrowLeft");
    assert.equal(combined.mobilePosition, "1 / 2");
    assert.deepEqual(combined.calls, []);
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
