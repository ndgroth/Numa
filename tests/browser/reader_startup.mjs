import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const startup = readFileSync(new URL("../../src/Numa.Web/wwwroot/startup.js", import.meta.url), "utf8");

for (const cold of [true, false]) {
    test((cold ? "cold" : "warm") + " startup boots once in the original document", async () => {
        const events = [];
        const fields = { progress: { value: cold ? 1 : 9 }, "[data-message]": {}, "[data-detail]": {}, "[data-reload]": {} };
        const splash = {
            isConnected: true,
            querySelector: key => fields[key],
            remove() { this.isConnected = false; }
        };
        const document = Object.assign(new EventTarget(), {
            currentScript: { dataset: { starting: cold ? "true" : undefined, instance: "a", blazor: "blazor.web.js" } },
            documentElement: { dataset: {} },
            body: { append: script => events.push(script.src) },
            createElement: () => ({}),
            getElementById: id => id === "startup-splash" ? splash : {},
            querySelectorAll: () => []
        });
        const window = Object.assign(new EventTarget(), {
            numaTheme: { apply: theme => events.push(theme) }
        });
        runInNewContext(startup, {
            document, window, Event, AbortController, AbortSignal,
            location: { pathname: "/bookshelf", reload: () => events.push("reload") },
            MutationObserver: class { observe() {} },
            setTimeout() {}, clearTimeout() {}, setInterval() {}, clearInterval() {},
            console: { warn() {} },
            async fetch(path) {
                events.push(path);
                return { ok: true, json: async () => path === "/_numa/startup"
                    ? { ready: true, instance: "a" } : { theme: "night" } };
            }
        });
        assert.deepEqual(events, []);
        document.dispatchEvent(new Event("DOMContentLoaded"));
        await new Promise(resolve => setImmediate(resolve));
        assert.deepEqual(events, cold
            ? ["/_numa/startup", "/_numa/session", "night", "blazor.web.js"]
            : ["blazor.web.js"]);
        assert.equal(fields.progress.value, 10);
        window.numaStartup.stage(12, "Applying your reading preferences");
        assert.equal(fields.progress.value, 12);
        assert.equal(splash.isConnected, true);
        window.numaStartup.ready();
        assert.equal(splash.isConnected, false);
    });
}
