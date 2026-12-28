import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const startup = readFileSync(new URL("../../src/Numa.Web/wwwroot/startup.js", import.meta.url), "utf8");

const ready = { ready: true, instance: "a" };
const waiting = { ready: false, failed: false, instance: "a", step: 8, message: "Waiting for the library to reconnect" };
const ok = value => ({ ok: true, status: 200, json: async () => value });
const unavailable = seconds => ({ ok: false, status: 503, headers: new Headers({ "Retry-After": seconds }) });
const settle = () => new Promise(resolve => setImmediate(resolve));

function reader(cold, respond = path => ok(path === "/_numa/startup" ? ready : {})) {
    const events = [], timers = new Map();
    const theme = {content: "#000000", dataset: {readyColor: "#F7F9FC"}};
    const fields = { progress: { value: cold ? 1 : 9 }, "[data-message]": {}, "[data-detail]": {}, "[data-reload]": {} };
    const splash = {
        isConnected: true,
        querySelector: key => fields[key],
        remove() { this.isConnected = false; }
    };
    const document = Object.assign(new EventTarget(), {
        currentScript: { dataset: { starting: cold ? String(cold) : undefined, instance: "a", blazor: "blazor.web.js" } },
        documentElement: { dataset: {} },
        body: { append: script => events.push(script.src) },
        createElement: () => ({}),
        getElementById: id => id === "startup-splash" ? splash : id === "reader-theme-color" ? theme :
            cold === "profiles" ? null : {},
        querySelectorAll: () => []
    });
    const window = new EventTarget();
    document.addEventListener("numa-reader-start", () => events.push("start"));
    runInNewContext(startup, {
        document, window, Event, AbortController, AbortSignal,
        location: { pathname: "/bookshelf", reload: () => events.push("reload") },
        MutationObserver: class { observe() {} },
        setTimeout(callback, ms) { timers.set(callback, ms); return callback; },
        clearTimeout(callback) { timers.delete(callback); },
        setInterval() {}, clearInterval() {},
        console: { warn() {} },
        async fetch(path, options) {
            events.push(path);
            return respond(path, options);
        }
    });
    assert.deepEqual(events, []);
    document.dispatchEvent(new Event("DOMContentLoaded"));
    async function advance(ms) {
        assert.deepEqual([...timers.values()], [ms]);
        const [callback] = timers.keys();
        timers.delete(callback);
        callback();
        await settle();
    }
    return { events, fields, splash, theme, window, document, timers, advance };
}

for (const cold of [true, false]) {
    test((cold ? "cold" : "warm") + " startup boots once in the original document", async () => {
        const { events, fields, splash, theme, window } = reader(cold);
        await settle();
        assert.deepEqual(events, cold
            ? ["/_numa/startup", "/_numa/session", "start", "blazor.web.js"]
            : ["start", "blazor.web.js"]);
        assert.equal(fields.progress.value, 10);
        window.numaStartup.stage(12, "Applying your reading preferences");
        assert.equal(fields.progress.value, 12);
        assert.equal(splash.isConnected, true);
        assert.equal(theme.content, "#000000");
        window.numaStartup.ready();
        assert.equal(splash.isConnected, false);
        assert.equal(theme.content, "#F7F9FC");
    });
}

test("a profile launch shows database progress and reopens the entry URL before starting the reader", async () => {
    const database = { ...waiting, step: 3, message: "Connecting to the database", accountsReady: false };
    const responses = [ok(database), ok({ ...waiting, accountsReady: true })];
    const { events, fields, advance } = reader("profiles", () => responses.shift());
    await settle();
    assert.equal(fields.progress.value, 3);
    assert.equal(fields["[data-message]"].textContent, database.message);
    await advance(500);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/startup", "reload"]);
});

test("the signed-in splash waits for books, while a replacement host can return to sign-in", async () => {
    const accounts = { ...waiting, accountsReady: true, message: "Loading books and checking editions" };
    const responses = [ok(accounts), ok({ ...accounts, instance: "b" })];
    const { events, fields, advance } = reader(true, () => responses.shift());
    await settle();
    assert.equal(fields["[data-message]"].textContent, accounts.message);
    await advance(500);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/startup", "reload"]);
});

test("startup dissolves once over prepared artwork before removing the splash", async () => {
    const { document, window, splash, theme, advance } = reader(false);
    let loaded = false, finish;
    const backdrop = { querySelector: () => ({ getClientRects: () => [1] }), readyForPage: () => loaded };
    document.querySelector = selector => selector === "numa-backdrop" ? backdrop : null;
    window.matchMedia = () => ({ matches: false });
    let count = 0;
    splash.animate = frames => {
        count++;
        assert.equal(frames[0].opacity, 1);
        assert.equal(frames[1].opacity, 0);
        return {finished: new Promise(resolve => { finish = resolve; })};
    };
    window.numaStartup.ready();
    window.numaStartup.ready();
    assert.equal(count, 0);
    loaded = true;
    await advance(32);
    assert.equal(count, 1);
    assert.equal(splash.isConnected, true);
    assert.equal(theme.content, "#000000");
    finish();
    await settle();
    assert.equal(splash.isConnected, false);
    assert.equal(theme.content, "#F7F9FC");
});

test("the library can recover without a new document", async () => {
    const responses = [ok(waiting), ok(ready), ok({})];
    const { events, fields, advance } = reader(true, () => responses.shift());
    await settle();
    assert.deepEqual(events, ["/_numa/startup"]);
    assert.equal(fields["[data-message]"].textContent, waiting.message);
    await advance(500);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/startup", "/_numa/session", "start", "blazor.web.js"]);
});

test("expired TV pairing stops retrying and offers an explicit reload", async () => {
    for (const endpoint of ["/_numa/startup", "/_numa/session"]) {
        const { events, fields, timers } = reader(true, path => path === endpoint ? { ok: false, status: 401 } : ok(ready));
        await settle();
        assert.equal(events.at(-1), endpoint);
        assert.equal(fields["[data-reload]"].hidden, false);
        assert.match(fields["[data-detail]"].textContent, /pairing code/);
        assert.equal(timers.size, 0);
    }
});

test("a session race waits for Retry-After and polls again before starting once", async () => {
    const responses = [ok(ready), unavailable("2"), ok(waiting), ok(ready), unavailable("3"), ok(ready), ok({})];
    const { events, fields, advance } = reader(true, () => responses.shift());
    await settle();
    assert.deepEqual(events, ["/_numa/startup", "/_numa/session"]);
    assert.equal(fields["[data-message]"].textContent, waiting.message);
    await advance(2000);
    await advance(500);
    await advance(3000);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/session", "/_numa/startup", "/_numa/startup",
        "/_numa/session", "/_numa/startup", "/_numa/session", "start", "blazor.web.js"]);
});

test("a replacement host during the session retry requires a fresh document", async () => {
    const responses = [ok(ready), unavailable("0"), ok({ ready: true, instance: "b" })];
    const { events, advance } = reader(true, () => responses.shift());
    await settle();
    await advance(2000);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/session", "/_numa/startup", "reload"]);
});

test("pagehide cancels a bounded retry delay", async () => {
    const responses = [ok(ready), unavailable("9999999")];
    const { events, timers, window } = reader(true, () => responses.shift());
    await settle();
    assert.deepEqual([...timers.values()], [30000]);
    window.dispatchEvent(new Event("pagehide"));
    await settle();
    assert.equal(timers.size, 0);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/session"]);
});

test("pagehide aborts a pending session and ignores a late reply", async () => {
    let finish, signal;
    const { events, timers, window } = reader(true, (path, options) => {
        if (path === "/_numa/startup") return ok(ready);
        signal = options.signal;
        return new Promise(resolve => { finish = resolve; });
    });
    await settle();
    window.dispatchEvent(new Event("pagehide"));
    assert.equal(signal.aborted, true);
    finish(ok({}));
    await settle();
    assert.equal(timers.size, 0);
    assert.deepEqual(events, ["/_numa/startup", "/_numa/session"]);
});
