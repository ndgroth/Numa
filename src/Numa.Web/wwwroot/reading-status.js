// Blazor supplies the foreground task. Browser media can still be loading
// when the server has finished the turn.
class ReadingStatus extends HTMLElement {
    static observedAttributes = ["data-stage", "data-reading", "data-completed"];

    connectedCallback() {
        this.message = document.createElement("span");
        this.message.className = "reading-status-message";
        this.message.setAttribute("role", "status");
        this.message.setAttribute("aria-live", "polite");
        this.elapsed = document.createElement("span");
        this.elapsed.className = "reading-status-elapsed";
        this.elapsed.setAttribute("aria-hidden", "true");
        this.replaceChildren(this.message, this.elapsed);
        this.watchReading();
    }

    attributeChangedCallback(name, before, after) {
        if (!this.isConnected || !this.message || before === after) return;
        if (name === "data-reading") this.watchReading();
        else if (name === "data-completed") this.endTurn();
        else this.refresh();
    }

    disconnectedCallback() {
        this.stopWatching();
        this.setStage("");
    }

    stopWatching() {
        this.endTurn();
        this.changes?.disconnect();
        this.visibility?.disconnect();
        this.listeners?.abort();
        cancelAnimationFrame(this.frame);
        this.frame = undefined;
        this.pending = new Map();
        this.turns = [];
        this.goals = [];
        this.waiting = null;
        this.measurement = null;
    }

    watchReading() {
        this.stopWatching();
        this.setStage("");
        this.root = this.closest("main");
        this.listeners = new AbortController();
        const options = { capture: true, signal: this.listeners.signal };
        window.addEventListener("offline", () => this.refresh(), options);
        window.addEventListener("online", () => this.refresh(), options);
        window.addEventListener("pagehide", () => { this.measurement = null; this.endTurn(); }, options);
        if (this.root && this.dataset.reading) {
            // Start the clock locally, before a Blazor round trip. Page turns
            // that only reveal more of this passage do not send a request.
            if (this.hasAttribute("data-completed")) {
                this.root.addEventListener("click", event => {
                    const button = event.target.closest("button[data-scene-request]");
                    if (button && !button.disabled) this.beginTurn(button, event.timeStamp);
                }, options);
                this.root.addEventListener("submit", event => {
                    if (event.target.matches("form[data-scene-request]") && !event.submitter?.disabled)
                        this.beginTurn(event.submitter ?? event.target, event.timeStamp);
                }, options);
                document.addEventListener("visibilitychange", () => {
                    if (document.hidden) this.measurement = this.waiting = null;
                }, options);
                this.root.addEventListener("numa-reader-page", event => {
                    if (event.detail?.reason === "manual") this.painted("Page", event.target);
                    this.readable(event.target);
                }, options);
                document.addEventListener("click", event => {
                    const button = event.target.closest("button");
                    if (document.hidden || !button || button.disabled) return;
                    const kind = button.matches("[data-next-page],[data-previous-page]") ? "Page" :
                        button.matches('[data-observe="journal"]') ? "Journal" :
                        button.matches('[data-observe="map"]') ? "Map" :
                        button.matches("[data-ai-cancel],[data-ai-timeline-stop]") ? "Cancel" :
                        button.matches("[data-recovery]") ? "Recovery" : null;
                    this.waiting = kind ? {kind, since: performance.now(), job: button.dataset.cancelId} : null;
                }, options);
            }
            this.visibility = new IntersectionObserver((entries, observer) => {
                if (!this.isConnected || observer !== this.visibility) return;
                for (const entry of entries) {
                    if (this.pending.has(entry.target)) this.pending.set(entry.target, entry.isIntersecting);
                }
                this.refresh();
            });
            const schedule = () => {
                if (this.frame) return;
                this.frame = requestAnimationFrame(() => {
                    this.frame = undefined;
                    this.scanImages();
                });
            };
            this.root.addEventListener("load", schedule, options);
            this.root.addEventListener("error", schedule, options);
            this.changes = new MutationObserver(records => {
                if (this.waiting) {
                    const {kind, job} = this.waiting;
                    const receipt = kind === "Cancel" && this.root.querySelector("[data-acknowledged]");
                    const ready = kind === "Journal" ? this.root.querySelector(".reading-journal") :
                        kind === "Map" ? this.root.querySelector(".geography-dialog[open]") :
                        kind === "Recovery" && !this.root.querySelector("[data-recovery]") ? this.root.querySelector("[data-paginate]") :
                        receipt && job && receipt.dataset.acknowledged === job ? receipt : null;
                    if (ready) this.painted(kind, ready);
                }
                if (records.some(record => !this.contains(record.target))) schedule();
            });
            this.changes.observe(this.root, { childList: true, subtree: true, attributeFilter: ["src", "data-planning", "open", "data-acknowledged"] });
            schedule();
        }
        this.refresh();
    }

    painted(kind, element) {
        const request = this.waiting;
        if (request?.kind !== kind || request.painting) return;
        request.painting = true;
        requestAnimationFrame(() => requestAnimationFrame(() => {
            if (request !== this.waiting) return;
            this.waiting = null;
            if (!document.hidden && element.isConnected && element.getClientRects().length)
                this.recordGoal(kind, Math.round(performance.now() - request.since));
        }));
    }

    recordGoal(kind, ms) {
        if (!Number.isFinite(ms) || ms < 0 || ms > 300000) return;
        this.goals.push({kind, ms});
        if (this.goals.length > 64) this.goals.shift();
    }

    beginTurn(control, timestamp) {
        if (this.trigger || !control) return;
        const page = this.root.querySelector("[data-paginate]");
        const now = performance.now();
        this.measurement = !document.hidden && page ? {
            since: timestamp > 0 && timestamp <= now ? timestamp : now,
            request: String(Number(this.dataset.completed) + 1),
            turn: Number(page.dataset.pageTurn) + 1
        } : null;
        this.trigger = control;
        this.trigger.setAttribute("aria-busy", "true");
        this.setAttribute("data-preparing", "");
        this.refresh();
        if (this.hasAttribute("data-active")) this.trigger.setAttribute("data-turn-pending", "");
    }

    readable(page) {
        const pending = this.measurement;
        if (!pending || page.dataset.turnRequest !== pending.request ||
            Number(page.dataset.pageTurn) !== pending.turn ||
            page.dataset.pageKey?.split("/")[0] !== this.dataset.reading.replaceAll("-", "")) return;
        const kind = page.dataset.turnDelivery;
        if (!["Prepared", "Choice", "Custom", "Partial"].includes(kind)) return;
        // The pager has just laid out the visible text in an animation frame.
        // Wait for the next frame so the browser has had a chance to paint it.
        // Image, narration and journal completion do not gate reading.
        requestAnimationFrame(() => {
            if (this.measurement !== pending) return;
            this.measurement = null;
            if (!page.isConnected || document.hidden || document.querySelector("dialog[open]") ||
                !page.querySelector("[data-page-text]:not([hidden])")?.getClientRects().length) return;
            const ms = Math.round(performance.now() - pending.since);
            if (ms < 0 || ms > 2147483647) return;
            this.turns.push({ kind, ms });
            if (kind !== "Choice") this.recordGoal(kind === "Custom" && page.hasAttribute("data-long-request") ? "Long" : kind, ms);
            if (this.turns.length > 64) this.turns.shift();
        });
    }

    goalTimings() {
        return this.percentiles(this.goals, [...new Set(this.goals.map(t => t.kind))]);
    }

    turnTimings() {
        return this.percentiles(this.turns, ["All", "Prepared", "Choice", "Custom", "Partial"]);
    }

    percentiles(samples, kinds) {
        const results = [];
        for (const kind of kinds) {
            const values = samples.filter(t => kind === "All" || t.kind === kind).map(t => t.ms).sort((a,b) => a-b);
            if (values.length === 0) continue;
            const percentile = p => values[Math.ceil(values.length * p) - 1];
            results.push({ kind, count: values.length, p50: percentile(.5), p95: percentile(.95) });
        }
        return results;
    }

    endTurn() {
        if (!this.trigger) return;
        this.trigger.removeAttribute("aria-busy");
        this.trigger.removeAttribute("data-turn-pending");
        this.trigger = undefined;
        this.removeAttribute("data-preparing");
        this.refresh();
    }

    scanImages() {
        // Exclude the hidden manuscript used to measure pages. A portrait on
        // a future page or inside a closed cast list may never be requested.
        const selector = `img[src^="/readings/${CSS.escape(this.dataset.reading)}/art/"], section.reader img[src]`;
        for (const image of this.pending.keys()) {
            if (image.complete || !image.isConnected || !image.matches(selector)) {
                this.visibility.unobserve(image);
                this.pending.delete(image);
            }
        }
        for (const image of this.root.querySelectorAll(selector)) {
            if (image.complete || this.pending.has(image) || image.closest("[data-passage], .page-measure")) continue;
            this.pending.set(image, false);
            this.visibility.observe(image);
        }
        this.refresh();
    }

    refresh() {
        let stage = this.dataset.stage;
        if (this.trigger && !stage) stage = "Preparing the next passage…";
        if (!stage && this.root && this.dataset.reading) {
            if (this.root.querySelector("numa-sound[data-planning]")?.dataset.reading === this.dataset.reading)
                stage = "Choosing scene sounds…";
            for (const [image, visible] of this.pending) {
                if (!visible || image.complete) continue;
                stage = image.closest(".scene-plate, .studio-scene-art") ? "Loading illustration…" : "Loading portraits…";
                break;
            }
        }
        this.setStage(stage && !navigator.onLine ? "Waiting for a connection…" : stage || "");
    }

    setStage(stage) {
        if (stage === this.stage) return;
        this.stage = stage;
        if (!stage) {
            clearTimeout(this.delay);
            clearInterval(this.clock);
            this.delay = undefined;
            this.removeAttribute("data-active");
            this.message.textContent = "";
            this.elapsed.textContent = "";
        } else if (this.hasAttribute("data-active")) {
            this.message.textContent = stage;
        } else if (!this.delay) {
            const start = performance.now();
            this.delay = setTimeout(() => {
                this.setAttribute("data-active", "");
                this.trigger?.setAttribute("data-turn-pending", "");
                this.message.textContent = this.stage;
                this.clock = setInterval(() => {
                    const seconds = Math.floor((performance.now() - start) / 1000);
                    if (seconds >= 4) this.elapsed.textContent = seconds + "s";
                }, 1000);
            }, this.trigger ? 140 : 250);
        }
    }
}

customElements.define("numa-reading-status", ReadingStatus);
