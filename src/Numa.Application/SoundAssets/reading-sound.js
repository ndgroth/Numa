import { ReadingMix, maximumVoices, underSpeech } from "./reading-mix.js?v=9";
import { InstrumentalScore } from "./reading-music.js?v=3";

const prefKey = "numa.reading-audio.v1";
const defaults = { enabled: true, volume: 0.25, lastVolume: 0.25, headphones:false, mode:"effects" };
function preferences() {
    try {
        const value = JSON.parse(localStorage.getItem(prefKey)) || defaults;
        const volume = Number.isFinite(value.volume) ? Math.min(1, Math.max(0, value.volume)) : defaults.volume;
        const lastVolume = value.lastVolume > 0 && value.lastVolume <= 1 ? value.lastVolume : defaults.volume;
        const mode = ["effects", "music", "both"].includes(value.mode) ? value.mode : defaults.mode;
        return { enabled: value.enabled === true && volume > 0, volume, lastVolume, headphones:value.headphones === true, mode };
    } catch { return { ...defaults }; }
}
function persist(value) { try { localStorage.setItem(prefKey, JSON.stringify(value)); } catch { /* private browser */ } }
const bundledClip = /^\/sound-library\/(?:[a-z]+-\d+|generated-[\da-f]{64})\.mp3$/;
const editionClip = /^(?:chapter-[1-9]\d*-)?[a-z]+\.(?:mp3|wav)$/;
function clipPath(file) {
    if (bundledClip.test(file)) return true;
    const reader = /^\/readings\/[\da-f-]{36}\/audio\/([^/]+)$/.exec(file);
    if (reader) return editionClip.test(reader[1]);
    const preview = /^\/manuscripts\/[a-z0-9_-]+\/play\?(.+)$/i.exec(file);
    if (!preview) return false;
    const query = new URLSearchParams(preview[1]);
    return query.size === 3 && query.get("handler") === "Audio" &&
        /^(?:[\da-f]{32}|[\da-f]{64})$/i.test(query.get("build") || "") &&
        editionClip.test(query.get("name") || "");
}
const random = (low, high) => low + Math.random() * (high - low);

function variation(value) {
    if (!value) return null;
    const range = (min, max, low, high) =>
        Number.isFinite(min) && Number.isFinite(max) && min >= low && max <= high && min <= max ? [min, max] : null;
    const gap = range(value.minGap, value.maxGap, 1, 120);
    const intensity = range(value.minIntensity, value.maxIntensity, .15, 1.5);
    const rate = range(value.minRate, value.maxRate, .6, 1.4);
    return gap && intensity && rate ? { gap, intensity, rate } : null;
}

function soundLayers(plan) {
    // Older servers send one background and one transient effect.
    const sparse = /\/(?:birds|hoofbeats)-/.test(plan.ambient?.[0]);
    const entries = Array.isArray(plan.layers) ? plan.layers : [
        {key:"ambient", files:plan.ambient, kind:"background", repeat:sparse ? "random" : "loop", immediate:true},
        {key:"effect", files:plan.effect, kind:"effect", repeat:"once"}
    ];
    const layers = new Map();
    for (const layer of entries.slice(0, maximumVoices)) {
        if (!layer || !Array.isArray(layer.files) || typeof layer.key !== "string" ||
            !/^[a-z0-9._:-]{1,100}$/i.test(layer.key) || layers.has(layer.key) ||
            !["effect","background"].includes(layer.kind) || !["loop","random","once"].includes(layer.repeat)) continue;
        const files = [...new Set(layer.files.slice(0, 12).filter(file => typeof file === "string" && clipPath(file)))];
        if (!files.length) continue;
        layers.set(layer.key, {
            key:layer.key, kind:layer.kind, repeat:layer.repeat, files,
            space:layer.space, variation:variation(layer.variation),
            steady:layer.steady === true && layer.kind === "background" && layer.repeat === "loop",
            texture:layer.texture === true && layer.steady === true && layer.repeat === "loop",
            crisp:layer.crisp === true && layer.kind === "effect",
            outdoors:layer.outdoors === true,
            indoorBed:layer.indoorBed === true,
            roomProfile:typeof layer.roomProfile === "string" ? layer.roomProfile : null,
            word:Number.isInteger(layer.word) && layer.word >= 0 ? layer.word : null,
            pulses:layer.repeat === "once" && Number.isInteger(layer.pulses) && layer.pulses >= 2 && layer.pulses <= 4 ? layer.pulses : 1,
            gain:Number.isFinite(layer.gain) ? Math.min(1, Math.max(.1, layer.gain)) : 1,
            immediate:layer.immediate === true || layer.repeat === "once"
        });
    }
    return layers;
}

function waitForSlot(milliseconds, signal) {
    return new Promise(resolve => {
        const finish = () => { clearTimeout(timer); signal.removeEventListener("abort", finish); resolve(); };
        const timer = setTimeout(finish, milliseconds);
        signal.addEventListener("abort", finish, { once: true });
        if (signal.aborted) finish();
    });
}

function advanceRoom(stage, cue) {
    if (cue.room) stage = {room:cue.room,hush:false,urgent:stage.urgent};
    for (const prop of ["windowOpen","doorOpen","exteriorDoorOpen","hush","urgent"])
        if (typeof cue[prop]==="boolean") stage[prop] = cue[prop];
    if (cue.urgent) stage.hush = false;
    if (cue.hush) stage.urgent = false;
    return stage;
}

class ReadingSound extends HTMLElement {
    static observedAttributes = ["data-plan", "data-reading", "data-turn", "data-active", "data-enriching"];
    connectedCallback() {
        this.pref = preferences();
        this.musicLevel = .35;
        this.musicEnabled = this.audioMode !== "effects";
        this.cinema = this.preparing = this.hold = false;
        this.allowBackground = false;
        this.buffers = new Map();
        this.lastFiles = new Map();
        this.layers = new Map();
        this.played = new Set();
        const toolbar = this.dataset.toolbar && document.getElementById(this.dataset.toolbar);
        this.host = toolbar ? toolbar.appendChild(document.createElement("div")) : this;
        if (toolbar) {
            this.host.setAttribute("data-toolbar", "");
            this.host.dataset.active = this.dataset.active;
        }
        const shadow = this.host.shadowRoot || this.host.attachShadow({ mode: "open" });
        shadow.innerHTML = `<style>
        :host{position:fixed;right:max(.7rem,env(safe-area-inset-right));bottom:max(.7rem,env(safe-area-inset-bottom));z-index:9;pointer-events:none;
            color:var(--sound-ink,#18334d);font:14px/1.35 system-ui,sans-serif}
        :host([data-active=no]){display:none}
        .dock{position:relative;pointer-events:auto}
        button{display:grid;place-items:center;inline-size:44px;block-size:44px;padding:0;border-radius:50%;border:1px solid var(--sound-border,rgb(24 51 77/.28));
            background:var(--sound-button-background,rgb(255 254 250/.74));backdrop-filter:blur(8px);cursor:pointer;opacity:var(--sound-button-opacity,.76);touch-action:manipulation}
        button:hover,button:focus-visible,.dock[data-open] button{opacity:1;background:var(--sound-button-active-background,rgb(255 254 250/.94))}
        button:focus-visible,a:focus-visible,input:focus-visible{outline:2px solid var(--sound-focus,#264a70);outline-offset:3px}
        button img{width:22px;height:22px;display:block;filter:var(--sound-icon-filter,none)}
        .preparing{display:none;position:absolute;inset:-4px;border:2px solid currentColor;border-right-color:transparent;
            border-radius:50%;pointer-events:none;animation:sound-spin .9s linear infinite}
        :host([data-enriching]) .preparing{display:block}
        @keyframes sound-spin{to{transform:rotate(360deg)}}
        @media(prefers-reduced-motion:reduce){.preparing{animation:none}}
        .panel{position:absolute;bottom:100%;right:0;padding-bottom:7px;min-width:9.5rem}
        :host([data-toolbar]:not([data-active=no])) { position:static; display:block; pointer-events:auto }
        :host([data-toolbar]) button { width:var(--tool-width,44px); border:0; border-radius:4px;
            background:transparent; opacity:1; backdrop-filter:none }
        :host([data-toolbar]) button:hover, :host([data-toolbar]) .dock[data-open] button { background:var(--tint) }
        :host([data-toolbar]) .panel { top:100%; bottom:auto; padding:.35rem 0 0; z-index:12 }
        :host([data-toolbar]) .preparing { inset:2px }
        @media (max-width:760px) {
            :host([data-toolbar]) .panel { position:fixed; top:var(--audio-top,3rem); left:50%; right:auto; transform:translateX(-50%) }
        }
        [hidden]{display:none!important}
        .settings{border:1px solid var(--sound-border,#aeb8bf);border-radius:7px;background:var(--sound-surface,#fffefa);padding:.7rem;box-shadow:0 3px 12px #0002}
        label{display:block;font:inherit}input{display:block;width:100%;accent-color:var(--sound-ink,#18334d);margin:.4rem 0 .6rem}a{color:inherit;text-underline-offset:.18em}
        @media(forced-colors:active){button{opacity:1;background:Canvas;border:1px solid ButtonText}}
        </style><div class="dock"><button type="button" aria-label="Reading sounds" aria-pressed="false" aria-controls="sound-levels">
        <img class="off" src="/images/controls/speaker-off.svg" alt="" width="22" height="22">
        <img class="on" src="/images/controls/speaker-on.svg" alt="" width="22" height="22" hidden>
        </button><span class="preparing" role="status" aria-label="Preparing scene sounds"></span><div class="panel" id="sound-levels" hidden><div class="settings"><label>Volume <input type="range" min="0" max="100" step="1"></label>
        <a href="/sound-library/credits.html" target="_blank" rel="noopener">Sound credits</a></div></div></div>`;
        this.button = shadow.querySelector("button");
        this.slider = shadow.querySelector("input");
        const dock = shadow.querySelector(".dock");
        const panel = shadow.querySelector(".panel");
        const open = visible => { panel.hidden = !visible; dock.toggleAttribute("data-open", visible); };
        dock.onpointerenter = e => { if (e.pointerType === "mouse") open(true); };
        dock.onpointerleave = () => { if (!panel.contains(shadow.activeElement)) open(false); };
        dock.onfocusin = () => open(true);
        dock.onfocusout = () => queueMicrotask(() => { if (!shadow.activeElement) open(false); });
        dock.onkeydown = e => {
            if (e.key === "Escape") { this.button.focus(); open(false); }
            if (e.key === "ArrowUp" && e.target === this.button) {
                e.preventDefault(); open(true); this.slider.focus();
            }
        };
        this.closeWhenOutside = e => { if (!e.composedPath().includes(this.host)) open(false); };
        document.addEventListener("pointerdown", this.closeWhenOutside);
        this.slider.value = String(Math.round(this.pref.volume * 100));
        this.button.onclick = () => {
            open(true);
            if (this.cinema) {
                this.cinemaEffects = !this.cinemaEffects;
                if (!this.cinemaEffects) this.mix?.release("mute");
                this.updateMedia();
                return;
            }
            if (this.pref.enabled && this.ctx?.state === "running") {
                this.pref.enabled = false;
                persist(this.pref);
                this.mix?.release("mute");
                this.refresh();
            } else {
                if (!this.pref.volume) {
                    this.pref.volume = this.pref.lastVolume || defaults.volume;
                    this.slider.value = String(Math.round(this.pref.volume * 100));
                    this.mix?.setVolume(this.pref.volume);
                }
                this.pref.enabled = true;
                persist(this.pref);
                this.unlock();
            }
        };
        this.slider.oninput = () => {
            this.pref.volume = Number(this.slider.value) / 100;
            if (this.pref.volume > 0) this.pref.lastVolume = this.pref.volume;
            else this.pref.enabled = false;
            persist(this.pref);
            this.mix?.setVolume(this.pref.volume);
            this.refresh();
        };
        this.onGesture = e => {
            if (!this.hold && this.dataset.active === "yes" && this.pref.enabled &&
                this.ctx?.state !== "running" && !e.composedPath().includes(this.button)) this.unlock();
        };
        this.onVisibility = () => this.refresh();
        this.onPageHide = () => this.stop("leave");
        document.addEventListener("pointerdown", this.onGesture);
        document.addEventListener("click", this.onGesture);
        document.addEventListener("keydown", this.onGesture);
        document.addEventListener("visibilitychange", this.onVisibility);
        document.addEventListener("numa-reader-page", this.onVisibility);
        window.addEventListener("pagehide", this.onPageHide);
        window.addEventListener("pageshow", this.onVisibility);
        this.render();
        // Browsers that grant autoplay can carry the reader preference across navigations.
        if (this.dataset.active === "yes" && this.pref.enabled && !document.hidden) this.unlock();
    }
    attributeChangedCallback(name) {
        if (name === "data-enriching") {
            if (this.host && this.host !== this) this.host.toggleAttribute(name, this.hasAttribute(name));
            return;
        }
        if (this.host && this.host !== this) this.host.dataset.active = this.dataset.active;
        if (this.isConnected && this.button) queueMicrotask(() => this.refresh());
    }
    disconnectedCallback() {
        if (this.host !== this) this.host.remove();
        document.removeEventListener("pointerdown", this.closeWhenOutside);
        document.removeEventListener("pointerdown", this.onGesture);
        document.removeEventListener("click", this.onGesture);
        document.removeEventListener("keydown", this.onGesture);
        document.removeEventListener("visibilitychange", this.onVisibility);
        document.removeEventListener("numa-reader-page", this.onVisibility);
        window.removeEventListener("pagehide", this.onPageHide);
        window.removeEventListener("pageshow", this.onVisibility);
        const tail = this.stop("leave");
        this.score?.dispose();
        const ctx = this.ctx;
        this.ctx = null;
        this.mix = null;
        this.score = null;
        if (ctx) {
            ctx.onstatechange = null;
            // Let the last audible buffer complete its short release before disposing the graph.
            setTimeout(() => ctx.close().catch(() => {}), ctx.state === "running" ? 1000 * tail + 20 : 0);
        }
    }
    get playing() {
        return (this.effectsEnabled || this.music) && this.ctx?.state === "running";
    }
    get music() { return this.cinema ? this.cinemaMusic : this.musicEnabled; }
    get backgroundPlayback() { return this.allowBackground; }
    set backgroundPlayback(enabled) {
        this.allowBackground = enabled === true;
        if (this.hiddenTab) this.refresh();
    }
    get hiddenTab() { return document.hidden && !this.allowBackground; }
    get effectsEnabled() { return this.cinema ? this.cinemaEffects : this.pref.enabled && this.audioMode !== "music"; }
    get audioMode() { return this.pref?.mode ?? defaults.mode; }
    setAudioMode(mode) {
        if (!["effects", "music", "both"].includes(mode)) return;
        this.pref ??= preferences();
        this.pref.mode = mode;
        this.pref.enabled = true;
        if (!this.pref.volume) this.pref.volume = this.pref.lastVolume || defaults.volume;
        if (this.slider) this.slider.value = String(Math.round(this.pref.volume * 100));
        this.mix?.setVolume(this.pref.volume);
        this.musicEnabled = mode !== "effects";
        if (this.cinema) {
            this.cinemaMusic = mode !== "effects";
            this.cinemaEffects = mode !== "music";
        }
        persist(this.pref);
        document.dispatchEvent(new CustomEvent("numa-audio-mode-changed", {detail:{mode}}));
        void this.updateMedia();
    }
    get headphones() { return (this.pref ?? preferences()).headphones; }
    set headphones(value) {
        this.pref ??= preferences();
        this.pref.headphones = value === true;
        this.mix?.setHeadphones(this.pref.headphones);
        this.dispatchEvent(new Event("numa-acoustics"));
        persist(this.pref);
    }
    dialogueAt(word) {
        const stage = {room:this.plan?.acoustics ?? "open"};
        // Read aloud may have a sound plan without scheduled cinematic effects.
        // Use the spoken word even then, never the end of the visible screen.
        if (!this.plan || !Number.isInteger(word)) return stage;
        const through = this.cinema ? Math.max(this.narratedWord,word) : word;
        let current = stage;
        for (const change of this.plan.changes ?? []) {
            if (change.word>through) break;
            current = advanceRoom(current,change);
        }
        return current;
    }
    speech(active, delivery, key) {
        this.speaking = active;
        this.delivery = delivery;
        if (!this.score || !this.mix) return;
        const quiet = ["whisper", "hesitate", "strain", "gentle", "embarrassed", "exhausted"].includes(delivery);
        this.mix.speech(active, quiet);
        if (active) {
            this.score.activity();
            this.score.speaker(key);
        }
        underSpeech(this.score.speechGain.gain,this.ctx.currentTime,active,quiet ? .24 : .49);
    }
    setMusic(enabled) {
        if (this.cinema) this.cinemaMusic = enabled;
        else this.musicEnabled = enabled;
        this.updateMedia();
    }
    setMusicVolume(level) {
        this.musicLevel = level;
        this.score?.volume(level);
    }
    setPreparation(enabled) {
        this.preparing = enabled;
        if (!enabled) this.cancelAhead();
        else this.preparePage();
    }
    cinematic(command, firstWord = 0) {
        if (command === "sleep") {
            // End this performance without changing the saved mixer settings.
            this.cinema = this.hold = false;
            this.stop("mute");
            this.ctx?.suspend().catch(() => {});
            return;
        }
        if (command === "pause") {
            this.hold = true;
            this.cancelAhead();
            this.ctx?.suspend().catch(()=>{});
            return;
        }
        this.hold = false;
        if (command === "start") {
            this.cinema = true;
            this.cinemaMusic = this.audioMode !== "effects";
            this.cinemaEffects = this.audioMode !== "music";
            this.firstWord = firstWord;
            this.narratedWord = -1;
            // A regular reading may already have played this page's one-shots.
            // Give each explicit performance its own run of timed cues, keeping
            // unanchored room tone alive across the change of mode.
            this.performanceCues = new Set();
            this.key = "";
            this.plan = null;
            for (const [key, layer] of this.layers) {
                if (layer.word === null) continue;
                layer.controller.abort();
                this.layers.delete(key);
                this.mix.release("mute", this.ctx.currentTime, key);
            }
        }
        if (command === "end") {
            this.cinema = false;
            for (const [key, layer] of this.layers) {
                if (!layer.waiting) continue;
                layer.controller.abort();
                this.layers.delete(key);
            }
        }
        return this.updateMedia();
    }
    async updateMedia() {
        if (!this.isConnected || this.hold) return;
        if (!this.music && !this.effectsEnabled) { this.render(); this.stop("mute"); return; }
        if (!this.playing) await this.unlock();
        else await this.refresh();
    }
    async settled() {
        const until = performance.now() + 850;
        while(this.isConnected && this.cinema && performance.now()<until &&
            this.dataset.active==="yes" && (!this.plan || this.hasAttribute("data-planning") ||
                this.staging === this.plan))
            await new Promise(resolve=>setTimeout(resolve,32));
    }
    render() {
        const running = this.effectsEnabled && this.playing;
        this.button.querySelector(".on").hidden = !running || this.pref.volume === 0;
        this.button.querySelector(".off").hidden = running && this.pref.volume > 0;
        this.button.setAttribute("aria-pressed", String(running));
        this.button.title = running ? "Mute scene sounds" : "Enable scene sounds and sound selection";
    }
    async unlock() {
        if (!this.isConnected || this.hiddenTab) return;
        try {
            if (!this.ctx) {
                this.ctx = new AudioContext();
                this.mix = new ReadingMix(this.ctx, this.pref.volume);
                this.mix.setHeadphones(this.headphones);
                this.score = new InstrumentalScore(this.ctx);
                this.score.volume(this.musicLevel);
                if (this.speaking) this.speech(true,this.delivery);
                this.ctx.onstatechange = () => this.refresh();
            }
            if (this.ctx.state !== "running") await this.ctx.resume();
            await this.refresh();
        } catch { if (this.isConnected) this.render(); }
    }
    stop(reason) {
        this.key = "";
        this.plan = null;
        this.timeline = null;
        this.cancelAhead();
        this.score?.stop();
        this.controller?.abort();
        this.controller = null;
        this.removeAttribute("data-planning");
        this.removeAttribute("data-enriching");
        for (const layer of this.layers.values()) layer.controller.abort();
        this.layers.clear();
        return this.mix?.release(reason) ?? 0;
    }
    async requestPlan(url, headers, signal, foreground = true) {
        if (foreground) this.setAttribute("data-planning", "");
        try {
            const response = await fetch(url, { method: "POST", headers, signal, credentials: "same-origin", cache: "no-store" });
            if (response.ok && !signal.aborted) return await response.json();
        } finally {
            // A new page may have its own request while this one is unwinding.
            if (foreground && !signal.aborted) this.removeAttribute("data-planning");
        }
    }
    async refresh() {
        if (!this.isConnected || !this.button) return;
        if (this.hold && !this.hiddenTab && this.dataset.active === "yes") return;
        this.render();
        if (!this.playing || this.hiddenTab || this.dataset.active !== "yes") {
            this.stop(!this.music && !this.effectsEnabled ? "mute" : "leave"); return;
        }
        const page = document.querySelector("[data-paginate]");
        // A newly mounted page has no word limits until reader-pages finishes
        // measuring it. Never request the full passage during that interval.
        if (page && !page.dataset.soundEnd) {
            this.controller?.abort();
            this.removeAttribute("data-planning");
            this.removeAttribute("data-enriching");
            this.key = "";
            return;
        }
        if (!this.dataset.plan) return;
        const url = new URL(this.dataset.plan, location.origin);
        const turnKey = this.dataset.reading + "/" + this.dataset.turn;
        const part = url.searchParams.get("source") ?? url.searchParams.get("part") ?? "0";
        const key = [turnKey, part, page?.dataset.soundStart, page?.dataset.soundEnd].join("/");
        if (key === this.key) {
            if (this.plan) this.syncMusic();
            if (this.plan && this.appliedEffects !== this.effectsEnabled) {
                this.appliedEffects = this.effectsEnabled;
                await this.reconcile(this.effectsEnabled ? soundLayers(this.plan) : new Map(),turnKey,this.controller.signal);
            }
            return;
        }
        // A plan request can take longer than a release envelope. Keep the
        // current background playing while the replacement loads and decodes.
        this.controller?.abort();
        this.removeAttribute("data-enriching");
        this.plan = null;
        this.key = key;
        this.narratedWord = this.cinema ? this.firstWord - 1 : -1;
        const controller = new AbortController();
        const signal = controller.signal;
        this.controller = controller;
        try {
            const headers = { "X-Numa-Sound": "1", "X-Numa-Sound-Stage": "baseline" };
            const local = this.cinema || !this.effectsEnabled;
            if (local) headers["X-Numa-Local"] = "1";
            const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
            if (token) headers.RequestVerificationToken = token;
            if (page?.dataset.soundEnd) {
                url.searchParams.set("start", page.dataset.soundStart);
                url.searchParams.set("end", page.dataset.soundEnd);
            }
            const prepared = local && this.ahead?.url === url.href ? this.ahead.plan : null;
            this.cancelAhead();
            const plan = prepared || await this.requestPlan(url, headers, signal);
            if (signal.aborted) return;
            if (!plan) throw new Error("No sound plan");
            this.plan = plan;
            this.syncMusic();
            this.appliedEffects = this.effectsEnabled;
            this.staging = plan;
            try { await this.reconcile(this.effectsEnabled ? soundLayers(plan) : new Map(), turnKey, signal); }
            finally { if (this.staging === plan) this.staging = null; }
            if (!signal.aborted) {
                this.preparePage();
                if (!local && plan.canEnrich) void this.enrich(url, headers, turnKey, signal, "enrich");
                else if (plan.canResolveRecordings && this.effectsEnabled && !navigator.connection?.saveData)
                    void this.enrich(url, headers, turnKey, signal, "recordings");
            }
        } catch {
            if (!signal.aborted) this.stop("scene");
        }
    }
    async enrich(url, headers, turnKey, signal, stage) {
        this.setAttribute("data-enriching", "");
        try {
            const plan = await this.requestPlan(url, { ...headers, "X-Numa-Sound-Stage": stage }, signal, false);
            if (!plan || signal.aborted) return;
            const layers = soundLayers(plan);
            await Promise.all([...layers.values()].filter(layer => layer.files.some(file => file.startsWith("/sound-library/generated-")))
                .map(async layer => {
                    try {
                        layer.pending = this.load(layer, signal);
                        if (!await layer.pending) layers.delete(layer.key);
                    } catch { layers.delete(layer.key); }
                }));
            if (signal.aborted) return;
            this.plan = { ...plan, layers: plan.layers?.filter(layer => layers.has(layer.key)) };
            this.syncMusic();
            this.appliedEffects = this.effectsEnabled;
            await this.reconcile(this.effectsEnabled ? layers : new Map(), turnKey, signal);
        } catch { /* Leave the playing baseline in place. */ }
        finally { if (!signal.aborted) this.removeAttribute("data-enriching"); }
    }
    syncMusic() {
        if (this.timeline !== this.plan) {
            this.timeline = this.plan;
            this.steps = (this.plan.changes ?? []).slice(0,128);
            this.stage = {room:this.plan.acoustics, hush:false,
                urgent:this.steps.some(step=>step.urgent===true) ? false : undefined};
            this.advanceStage(this.cinema ? this.narratedWord : Infinity);
        }
        this.applyStage();
    }
    advanceStage(word) {
        if (!this.steps?.length || this.steps[0].word>word) return false;
        while (this.steps.length && this.steps[0].word<=word) {
            this.stage = advanceRoom(this.stage,this.steps.shift());
        }
        return true;
    }
    applyStage() {
        const {room,hush,urgent} = this.stage;
        this.mix.room(room);
        this.mix.hush(hush);
        this.dispatchEvent(new Event("numa-acoustics"));
        let music = this.plan?.music;
        if (music?.leadMood && urgent===false)
            music = {...music,mood:music.leadMood,tension:music.leadTension};
        if (this.music && music && !hush) {
            this.score.prepare();
            this.score.follow(music);
        } else this.score.stop(hush ? .35 : .12);
    }
    position(layer) {
        const space = layer.originalSpace;
        if (!this.stage) return space;
        const {room,windowOpen,doorOpen,exteriorDoorOpen} = this.stage;
        const transform = map => ({from:map(space?.from),to:space?.to ? map(space.to) : null});
        if (layer.roomProfile && room && layer.roomProfile!==room)
            return transform(point=>({pan:point?.pan ?? 0,metres:Math.max(point?.metres ?? 1,3),material:"wood"}));
        if (space?.doorway && doorOpen!==undefined)
            return transform(point=>({...point,material:doorOpen ? "open" : "wood"}));
        if (!layer.outdoors) return space;
        if (windowOpen===undefined && exteriorDoorOpen===undefined && (!room || room===this.plan?.acoustics) &&
            !(room==="tight" && space?.from?.material==="roof"))
            return space;
        const position = point => {
            const material = point?.material;
            if (!space?.roomBoundary && material==="roof")
                return {...point,material:room==="tight" ? "stone" : "roof"};
            if (!space?.roomBoundary && material && !["open","glass"].includes(material)) return point;
            const screen = room==="shelter" ? "shelter" : room==="open" || windowOpen || exteriorDoorOpen ? "open" :
                room==="tight" ? "stone" : exteriorDoorOpen===false ? "wood" : "glass";
            return {pan:point?.pan ?? 0,metres:point?.metres ?? (room==="open" || room==="shelter" ? 1 : 3),
                material:screen};
        };
        return transform(position);
    }
    layerGain(layer) {
        const room = this.stage?.room;
        if (layer.indoorBed && ["open","shelter"].includes(room)) return 0;
        return layer.roomProfile && room && layer.roomProfile!==room ? layer.gain * .2 : layer.gain;
    }
    updatePlacement(layer, space, gain) {
        if (layer.effectiveGain !== gain) {
            layer.effectiveGain = gain;
            this.mix.adjust(layer.key,gain);
        }
        if (JSON.stringify(layer.space) !== JSON.stringify(space)) {
            layer.space = space;
            this.mix.reposition(layer.key,space);
        }
    }
    cancelAhead() {
        this.ahead?.controller.abort();
        this.ahead = null;
    }
    async preparePage() {
        if (!this.preparing || this.hold || !this.playing || document.hidden || navigator.connection?.saveData) return;
        const page = document.querySelector("[data-paginate]");
        const range = page && window.numaPages?.upcoming(page);
        if (!range) return;
        const url = new URL(this.dataset.plan,location.origin);
        url.searchParams.set("start",range.start);
        url.searchParams.set("end",range.end);
        if (this.ahead?.url === url.href) return;
        this.cancelAhead();
        const ahead = this.ahead = {url:url.href,controller:new AbortController()};
        const signal = AbortSignal.any([ahead.controller.signal,AbortSignal.timeout(6000)]);
        try {
            // Only already-authorized in-segment art and a local cue plan.
            // Background work cannot activate model selection or sound search.
            if (range.portrait?.complete) range.portrait.decode().catch(()=>{});
            const response = await fetch(url,{method:"POST",headers:{"X-Numa-Sound":"1","X-Numa-Local":"1","X-Numa-Sound-Stage":"baseline"},
                credentials:"same-origin",cache:"no-store",signal});
            if (!response.ok || signal.aborted) return;
            const plan = await response.json();
            if (signal.aborted || this.ahead!==ahead) return;
            ahead.plan = plan;
            const layer = this.effectsEnabled && soundLayers(plan).values().next().value;
            if (layer && this.buffers.size<12) await this.load(layer,signal,true);
        } catch { /* Optional preparation never interrupts the reading. */ }
    }
    alreadyPlayed(layer, turnKey) {
        if (this.cinema && layer.word !== null)
            return layer.word < this.firstWord || this.performanceCues.has(layer.key);
        if (this.played.has(layer.key)) return true;
        try { return sessionStorage.getItem("numa.last-sound." + layer.key) === turnKey; }
        catch { return false; }
    }
    cueWords() {
        return [...new Set([...this.layers.values()].filter(l=>l.waiting).map(l=>l.word))].sort((a,b)=>a-b);
    }
    prepareEffect() {
        if (!this.cinema || navigator.connection?.saveData) return;
        // Decode one current-page effect before the matching spoken word, never
        // fetching a paid service or a recording outside the visible segment.
        const next = [...this.layers.values()].filter(l=>l.waiting)
            .sort((a,b)=>a.word-b.word)[0];
        if (next && !next.pending)
            next.pending = this.load(next,next.controller.signal,true).catch(()=>null);
    }
    narratedThrough(exclusiveEnd) {
        if (!this.cinema || !Number.isInteger(exclusiveEnd)) return;
        this.narratedWord = Math.max(this.narratedWord ?? -1, exclusiveEnd - 1);
        if (this.plan && this.advanceStage(this.narratedWord)) {
            this.applyStage();
            for (const layer of this.layers.values())
                this.updatePlacement(layer,this.position(layer),this.layerGain(layer));
        }
        let delay = 0;
        for (const layer of this.layers.values()) {
            if (!layer.waiting || layer.word > this.narratedWord) continue;
            layer.waiting = false;
            this.schedule(layer,this.turnKey,layer.onsetTurn === this.turnKey,layer.kind === "effect" ? delay : 0);
            if (layer.kind === "effect") delay += random(.32,.68);
        }
    }
    async reconcile(next, turnKey, signal) {
        if (turnKey !== this.turnKey) {
            this.played.clear();
            this.turnKey = turnKey;
        }
        // Keep compatible loops, timers and playback positions. Give the first
        // new recording a short head start, but a slow download must not hold
        // the old scene open or delay unrelated cues.
        const removed = new Set(this.layers.keys());
        for (const [key, cue] of next) {
            cue.originalSpace = cue.space;
            cue.space = this.position(cue);
            cue.effectiveGain = this.layerGain(cue);
            const prior = this.layers.get(key);
            if (prior?.kind !== cue.kind || prior.repeat !== cue.repeat || prior.steady !== cue.steady ||
                prior.texture !== cue.texture || prior.crisp !== cue.crisp ||
                prior.pulses !== cue.pulses ||
                prior.waiting && prior.word !== cue.word ||
                prior.files.join("|") !== cue.files.join("|") ||
                cue.kind === "effect" && cue.immediate && prior.onsetTurn !== turnKey &&
                !this.alreadyPlayed(cue, turnKey)) continue;
            removed.delete(key);
            prior.originalSpace = cue.originalSpace;
            prior.variation = cue.variation;
            prior.indoorBed = cue.indoorBed;
            prior.outdoors = cue.outdoors;
            prior.roomProfile = cue.roomProfile;
            prior.gain = cue.gain;
            this.updatePlacement(prior,cue.space,cue.effectiveGain);
            next.delete(key);
        }
        const leading = [...next.values()].find(c => c.repeat === "loop");
        if (leading) {
            leading.pending = this.load(leading, signal).catch(() => null);
            await Promise.race([leading.pending, waitForSlot(500, signal)]);
            if (signal.aborted) return;
        }
        for (const key of removed) {
            // A transient may have ended while the new texture was decoding.
            this.layers.get(key)?.controller.abort();
            this.layers.delete(key);
            this.mix.release("scene", this.ctx.currentTime, key);
        }
        let nextEffect = 0;
        for (const [key, layer] of next) {
            const onset = layer.immediate && !this.alreadyPlayed(layer,turnKey);
            if (layer.repeat === "once" && !onset) continue;
            if (onset) layer.onsetTurn = turnKey;
            layer.controller = new AbortController();
            this.layers.set(key, layer);
            if (this.cinema && layer.word !== null && layer.word > (this.narratedWord ?? -1)) {
                layer.waiting = true;
                continue;
            }
            // Avoid firing every transient in a paragraph at the same instant.
            const transient = onset && layer.kind === "effect";
            this.schedule(layer, turnKey, onset, transient ? nextEffect : 0);
            if (transient) nextEffect += random(.32, .82);
        }
        this.prepareEffect();
    }
    async schedule(layer, turnKey, onset, delay) {
        const {signal} = layer.controller;
        // Intermittent cues use independent spacing. A random effect can also
        // have a single, immediate onset on the turn that introduced it.
        const interval = () => random(...(layer.variation?.gap ?? (layer.kind === "effect" ? [10, 32] : [2, 8])));
        if (layer.repeat === "random" && !onset) delay = random(1, 6);
        if (layer.texture && !onset) delay = interval();
        let pulses = layer.pulses;
        try {
            while (!signal.aborted) {
                if (delay > 0) await waitForSlot(1000 * delay, signal);
                if (signal.aborted) return;
                let sound = layer.pending ? await layer.pending : null;
                layer.pending = null;
                if (!sound && !signal.aborted) sound = await this.load(layer, signal);
                if (!sound || signal.aborted) return;
                let wait;
                while ((wait = this.mix.admissionDelay(layer.kind, this.ctx.currentTime, layer.key)) > 0) {
                    await waitForSlot(wait * 1000 + 8, signal);
                    if (signal.aborted) return;
                }
                while (this.hold && !signal.aborted) await waitForSlot(100,signal);
                if (!this.playing || signal.aborted) return;
                const strength = layer.variation ? Math.random() : 0;
                const [minimum, maximum] = layer.variation?.intensity ?? [1, 1];
                const [slow, fast] = layer.variation?.rate ?? [1, 1];
                const offset = layer.texture ? sound.buffer.duration * random(.08,.30) : 0;
                const voice = this.mix.start(sound.buffer, layer.kind, this.ctx.currentTime,
                    /^\/sound-library\/(?:freesound|generated)-/.test(sound.file), layer.key, layer.effectiveGain,
                    layer.last && layer.space?.to ? {from:layer.space.to} : layer.space,
                    { steady:layer.steady, texture:layer.texture, crisp:layer.crisp, offset,
                        intensity:minimum + strength * (maximum - minimum), rate:fast - strength * (fast - slow) });
                if (!voice) return;
                layer.last = sound.file;
                if (layer.files.length > 1) {
                    if (this.lastFiles.size >= 24) this.lastFiles.delete(this.lastFiles.keys().next().value);
                    this.lastFiles.set(layer.files.join("|"), sound.file);
                }
                if (layer.word !== null) this.prepareEffect();
                if (onset) {
                    if (this.turnKey === turnKey) this.played.add(layer.key);
                    if (this.cinema && layer.word !== null) this.performanceCues.add(layer.key);
                    try { sessionStorage.setItem("numa.last-sound." + layer.key, turnKey); } catch { }
                    onset = false;
                }
                if (layer.repeat === "once") {
                    if (--pulses > 0) {
                        delay = Math.max(.25, voice.naturalEnd - this.ctx.currentTime + random(.14,.34));
                        continue;
                    }
                    await waitForSlot((voice.end - this.ctx.currentTime) * 1000, signal);
                    return;
                }
                const overlap = (layer.steady && !layer.texture ? 1 : random(.45, .80)) * (voice.naturalEnd - voice.releaseStart);
                const gap = layer.repeat === "loop" ? -overlap : interval();
                delay = Math.max(.1, voice.naturalEnd + gap - this.ctx.currentTime);
            }
        } catch { /* Missing audio affects just this layer. */ }
        finally {
            if (this.layers.get(layer.key) === layer) this.layers.delete(layer.key);
        }
    }
    async load(layer, signal, preparing=false) {
        const last = layer.last ?? this.lastFiles.get(layer.files.join("|"));
        const choices = layer.files.length > 1 ? layer.files.filter(f => f !== last) : layer.files;
        const file = layer.steady && !layer.texture && layer.last ? layer.last : choices[Math.floor(Math.random() * choices.length)];
        const ctx = this.ctx;
        let buffer = this.buffers.get(file);
        if (!buffer) {
            const response = await fetch(file, { signal });
            if (!response.ok || signal.aborted) return null;
            if (preparing && !(Number(response.headers.get("content-length")) > 0 &&
                Number(response.headers.get("content-length")) <= 2*1024*1024)) {
                await response.body?.cancel();
                return null;
            }
            buffer = await ctx.decodeAudioData(await response.arrayBuffer());
            if (signal.aborted || this.ctx !== ctx) return null;
            if (this.buffers.size >= 12) this.buffers.delete(this.buffers.keys().next().value);
            this.buffers.set(file, buffer);
        }
        return {file, buffer};
    }
}
if (!customElements.get("numa-sound")) customElements.define("numa-sound", ReadingSound);
