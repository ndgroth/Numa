import { ReadingMix, maximumParts, underSpeech } from "./reading-mix.js?v=18";
import { InstrumentalScore } from "./reading-music.js?v=3";

const prefKey = "numa.reading-audio.v1";
const maximumLayers = 24;
const defaultLevels = { volume:.25, lastVolume:.25, musicLevel:.35, ambientLevel:1, effectLevel:1,
    lastAmbientLevel:1, lastEffectLevel:1 };
const tvMode = () => document.documentElement.hasAttribute("data-tv");
function planHeaders(local) {
    const headers = { "X-Numa-Sound": "1", "X-Numa-Sound-Stage": "baseline" };
    if (local) headers["X-Numa-Local"] = "1";
    if (tvMode()) headers["X-Numa-Ambience"] = "continuous";
    return headers;
}
const initialLevels = () => tvMode() ? { ...defaultLevels, volume:.65, lastVolume:.65 } : defaultLevels;
const previousLevel = { ambientLevel:"lastAmbientLevel", effectLevel:"lastEffectLevel" };
const level = (value, fallback) => Number.isFinite(value) ? Math.min(1, Math.max(0, value)) : fallback;
function preferences() {
    const initial = initialLevels();
    let value = {};
    try { value = JSON.parse(localStorage.getItem(prefKey)) || {}; } catch { /* private browser */ }
    const volume = level(value.volume, initial.volume);
    const lastVolume = level(value.lastVolume, initial.volume) || initial.volume;
    const mode = ["effects", "music", "both"].includes(value.mode) ? value.mode : "effects";
    const pref = { enabled: value.enabled !== false && (mode !== "effects" || volume > 0), volume, lastVolume,
        headphones:value.headphones === true, mode, speechPriority:value.speechPriority === true,
        musicLevel:level(value.musicLevel, initial.musicLevel) };
    for (const [channel, last] of Object.entries(previousLevel)) {
        pref[channel] = level(value[channel], initial[channel]);
        pref[last] = pref[channel] || level(value[last], initial[last]) || initial[last];
    }
    return pref;
}
function persist(value) { try { localStorage.setItem(prefKey, JSON.stringify(value)); } catch { /* private browser */ } }

// A TV WebView can require the audio context to be opened *during* the OK
// press, before the server has rendered the reading. Reserve only the clock.
// No plan, recording or narration is requested until the reader owns it.
let reserved, expiry;
function takeContext() {
    clearTimeout(expiry);
    const context = reserved;
    reserved = null;
    return context?.state === "closed" ? null : context;
}
function reserveContext(context) {
    const prior = takeContext();
    if (prior && prior !== context) prior.close().catch(() => {});
    reserved = context;
    expiry = setTimeout(discardReservation, 10000);
}
function discardReservation() { takeContext()?.close().catch(() => {}); }
function openContext() { return new (window.AudioContext ?? window.webkitAudioContext)(); }
function prepareTvSound(event) {
    if (!tvMode() || document.hidden || !event.isTrusted ||
        event.type === "keydown" && (event.repeat || !["Enter","Select"," "].includes(event.key)) ||
        !event.target.closest?.(".feature-action,.home-cover,.book-cover,.new-reading,.library-run,a[href^='/read/'],.reading-confirmation button,[data-scene-request]") ||
        document.querySelector("numa-sound") || !preferences().enabled) return;
    try {
        const context = takeContext() ?? openContext();
        reserveContext(context);
        if (context.state !== "running") context.resume().catch(() => {});
    } catch { /* The visible speaker can retry after the book opens. */ }
}
for (const type of ["keydown","pointerup","click"])
    document.addEventListener(type, prepareTvSound, true);
window.addEventListener("pagehide", discardReservation);
const gestures = ["pointerdown","pointerup","click","keydown","keyup"];
const bundledClip = /^\/sound-library\/(?:[a-z]+-\d+|generated-[\da-f]{64})\.mp3$/;
const editionClip = /^(?:chapter-[1-9]\d*-)?[a-z]+\.(?:mp3|wav)$/;
const externalClip = file => /^\/sound-library\/(?:freesound|commons|generated)-/.test(file);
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

// A performance replaces one transient as a unit. Never play a partial cast
// or let a plan fetch arbitrary URLs. The ordinary cue stays available.
function performanceParts(layer, remaining) {
    const parts = layer.performance;
    if (layer.kind !== "effect" || layer.repeat !== "once" || !Array.isArray(parts) ||
        !parts.length || parts.length > Math.min(8,remaining)) return null;
    const within = (value,min,max) => Number.isFinite(value) && value >= min && value <= max;
    const slots = new Set(), result = [];
    for (const part of parts) {
        if (!part) return null;
        const {track,atMs,file,gain,rate,pan,toPan,distance,toDistance,material} = part;
        if (!Number.isInteger(track) || !within(track,0,2) || !Number.isInteger(atMs) || !within(atMs,0,120000)) return null;
        const slot = track * 120001 + atMs;
        if (slots.has(slot) || typeof file !== "string" || !/^\/sound-library\/generated-[\da-f]{64}\.mp3$/.test(file) ||
            !within(gain,.1,1) || !within(rate,.7,1.3) || !within(pan,-.85,.85) || !within(toPan,-.85,.85) ||
            !within(distance,.3,20) || !within(toDistance,.3,20) ||
            !["stone","marble","tile","wood","carpet","neutral","concrete","gravel"].includes(material)) return null;
        slots.add(slot);
        result.push({track,atMs,file,gain,rate,pan,toPan,distance,toDistance,material});
    }
    return result.sort((a,b) => a.atMs-b.atMs);
}

function soundLayers(plan, through = Infinity) {
    // Older servers send one background and one transient effect.
    const sparse = /\/(?:birds|hoofbeats)-/.test(plan.ambient?.[0]);
    const entries = Array.isArray(plan.layers) ? plan.layers : [
        {key:"ambient", files:plan.ambient, kind:"background", repeat:sparse ? "random" : "loop", immediate:true},
        {key:"effect", files:plan.effect, kind:"effect", repeat:"once"}
    ];
    const layers = new Map();
    let remaining = maximumParts;
    for (const layer of entries.slice(0, maximumLayers)) {
        if (!layer || !Array.isArray(layer.files) || typeof layer.key !== "string" ||
            !/^[a-z0-9._:-]{1,100}$/i.test(layer.key) || layers.has(layer.key) ||
            !["effect","background"].includes(layer.kind) || !["loop","random","once"].includes(layer.repeat)) continue;
        let files = [...new Set(layer.files.slice(0, 12).filter(file => typeof file === "string" && clipPath(file)))];
        const atmosphere = layer.atmosphere === true && layer.repeat === "loop" && layer.kind === "background";
        const switches = atmosphere && Array.isArray(layer.switches) ? layer.switches.slice(0,128).filter(step =>
            Number.isInteger(step?.word) && step.word >= 0 && Array.isArray(step.files) &&
            step.files.length > 0 && step.files.length <= 2 && step.files.every(f =>
                typeof f === "string" && /^\/sound-library\/(?:atmo[a-z]+-[12]|generated-[\da-f]{64})\.mp3$/.test(f))) : [];
        while (switches.length && switches[0].word <= through) files = switches.shift().files;
        const performance = performanceParts(layer,remaining);
        if (!files.length && !performance) continue;
        const word = Number.isInteger(layer.word) && layer.word >= 0 ? layer.word : null;
        // The same background key can have distinct audible events across a
        // chapter. Remember each narrated roll separately from its ongoing bed.
        const timedBackground = word !== null && layer.kind === "background" && layer.repeat !== "loop";
        remaining -= performance?.length ?? 0;
        layers.set(layer.key, {
            key:layer.key, kind:layer.kind, repeat:layer.repeat, files, atmosphere, switches,
            performance,
            fallbackFiles:Array.isArray(layer.fallbackFiles) ? layer.fallbackFiles.slice(0,12)
                .filter(f => typeof f === "string" && bundledClip.test(f)) : [],
            occurrence:timedBackground ? layer.key + "@" + word : layer.key,
            space:layer.space, variation:variation(layer.variation),
            steady:layer.steady === true && layer.kind === "background" && layer.repeat === "loop",
            texture:layer.texture === true && layer.steady === true && layer.repeat === "loop",
            crisp:layer.crisp === true && layer.kind === "effect",
            outdoors:layer.outdoors === true,
            indoorBed:layer.indoorBed === true,
            roomProfile:typeof layer.roomProfile === "string" ? layer.roomProfile : null,
            word,
            pulses:layer.repeat === "once" && Number.isInteger(layer.pulses) && layer.pulses >= 2 && layer.pulses <= 4 ? layer.pulses : 1,
            gain:Number.isFinite(layer.gain) ? Math.min(1, Math.max(layer.kind==="background" ? .01 : .1, layer.gain)) : 1,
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
        this.cinema = this.preparing = this.hold = false;
        this.allowBackground = false;
        this.buffers = new Map();
        this.decoding = new Map();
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
        button{cursor:pointer;touch-action:manipulation;color:inherit;font:inherit}
        .speaker{display:grid;place-items:center;inline-size:44px;block-size:44px;padding:0;border-radius:50%;border:1px solid var(--sound-border,rgb(24 51 77/.28));
            background:var(--sound-button-background,rgb(255 254 250/.74));backdrop-filter:blur(8px);opacity:var(--sound-button-opacity,.76)}
        .speaker:hover,.speaker:focus-visible,.dock[data-open] .speaker{opacity:1;background:var(--sound-button-active-background,rgb(255 254 250/.94))}
        button:focus-visible,a:focus-visible,input:focus-visible{outline:2px solid var(--sound-focus,#264a70);outline-offset:3px}
        button img{width:22px;height:22px;display:block;filter:var(--sound-icon-filter,none)}
        .preparing{display:none;position:absolute;inset:-4px;border:2px solid currentColor;border-right-color:transparent;
            border-radius:50%;pointer-events:none;animation:sound-spin .9s linear infinite}
        :host([data-enriching]) .preparing{display:block}
        @keyframes sound-spin{to{transform:rotate(360deg)}}
        @media(prefers-reduced-motion:reduce){.preparing{animation:none}}
        .panel{position:absolute;bottom:100%;right:0;padding-bottom:7px;width:min(15rem,calc(100vw - 2rem))}
        :host([data-toolbar]:not([data-active=no])) { position:static; display:block; pointer-events:auto }
        :host([data-toolbar]) .speaker { width:var(--tool-width,44px); border:0; border-radius:4px;
            background:transparent; opacity:1; backdrop-filter:none }
        :host([data-toolbar]) .speaker:hover, :host([data-toolbar]) .dock[data-open] .speaker { background:var(--tint) }
        :host([data-toolbar]) .panel { top:100%; bottom:auto; padding:.35rem 0 0; z-index:12 }
        :host([data-toolbar]) .preparing { inset:2px }
        @media (max-width:760px) {
            :host([data-toolbar]) .panel { position:fixed; top:var(--audio-top,3rem); left:50%; right:auto; transform:translateX(-50%) }
        }
        [hidden]{display:none!important}
        .settings{border:1px solid var(--sound-border,#aeb8bf);border-radius:7px;background:var(--sound-surface,#fffefa);padding:.7rem;box-shadow:0 3px 12px #0002;
            max-block-size:calc(100dvh - 7rem);overflow:auto;font-variant-numeric:tabular-nums}
        label,.settings button{display:flex;justify-content:space-between;align-items:center;gap:.5rem}
        .settings button{background:transparent;padding:0 .4rem;min-height:44px;border:0;border-radius:4px}
        .settings button:hover{background:var(--tint,#18334d0c)}
        .settings [data-channel]{width:100%;text-align:left;border:1px solid var(--sound-border,#aeb8bf);margin-top:.3rem}
        .settings [data-channel][aria-pressed=true] span{font-weight:600}
        .links{display:flex;justify-content:space-between;align-items:center;flex-wrap:wrap;border-top:1px solid var(--sound-border,#aeb8bf);margin-top:.25rem;font-size:.925em}
        .links a{display:flex;align-items:center;min-height:44px}
        input{display:block;width:100%;accent-color:var(--sound-ink,#18334d);margin:.4rem 0 .6rem}
        a,.reset{color:inherit;text-underline-offset:.18em;text-decoration:underline}
        @media(forced-colors:active){button{opacity:1;background:Canvas;border:1px solid ButtonText}}
        </style><div class="dock"><button class="speaker" type="button" aria-label="Reading sounds" aria-pressed="false" aria-controls="sound-levels" aria-expanded="false" aria-keyshortcuts="ArrowUp">
        <img class="off" src="/images/controls/speaker-off.svg" alt="" width="22" height="22">
        <img class="on" src="/images/controls/speaker-on.svg" alt="" width="22" height="22" hidden>
        </button><span class="preparing" role="status" aria-label="Preparing scene sounds"></span>
        <div class="panel" id="sound-levels" hidden><div class="settings">
            <p data-resume hidden>Press OK on the speaker to start sound.</p>
            <label for="level"><span>Volume</span><strong aria-hidden="true"></strong></label>
            <input id="level" type="range" min="0" max="100" step="1">
            <button type="button" data-channel="ambientLevel" aria-describedby="ambience">Ambience<span id="ambience" aria-hidden="true"></span></button>
            <button type="button" data-channel="effectLevel" aria-describedby="effects">Action effects<span id="effects" aria-hidden="true"></span></button>
            <div class="links"><button class="reset" type="button">Reset levels</button>
                <a href="/sound-library/credits.html" target="_blank" rel="noopener">Sound credits</a></div>
        </div></div></div>`;
        this.button = shadow.querySelector(".speaker");
        this.resumeHint = shadow.querySelector("[data-resume]");
        this.slider = shadow.querySelector("input");
        const dock = shadow.querySelector(".dock");
        const panel = shadow.querySelector(".panel");
        const open = visible => {
            panel.hidden = !visible;
            dock.toggleAttribute("data-open", visible);
            this.button.setAttribute("aria-expanded", String(visible));
        };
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
        this.sliderLabel = shadow.querySelector("label span");
        this.sliderValue = shadow.querySelector("label strong");
        this.channels = shadow.querySelectorAll("[data-channel]");
        for (const button of this.channels) {
            const name = button.dataset.channel;
            button.onclick = () => this.setMixLevel(name, this.pref[name] ? 0 : this.pref[previousLevel[name]]);
        }
        shadow.querySelector(".reset").onclick = () => {
            Object.assign(this.pref, initialLevels());
            this.mix?.setVolume(this.pref.volume);
            this.mix?.setBalance(this.pref);
            this.score?.volume(this.musicLevel);
            this.saveLevels();
            void this.updateMedia();
        };
        this.syncSlider();
        this.button.onclick = () => {
            open(true);
            const mute = this.backgroundSelected;
            if (!mute && this.audioMode === "music" && !this.musicLevel)
                this.setMixLevel("musicLevel", defaultLevels.musicLevel);
            if (!mute && (this.audioMode === "effects" || this.audioMode === "both" && !this.musicLevel)) {
                if (!this.pref.volume) this.pref.volume = this.pref.lastVolume;
                if (!this.pref.ambientLevel && !this.pref.effectLevel) {
                    this.pref.ambientLevel = this.pref.lastAmbientLevel;
                    this.pref.effectLevel = this.pref.lastEffectLevel;
                    this.mix?.setBalance(this.pref);
                }
                this.mix?.setVolume(this.pref.volume);
            }
            if (this.cinema) this.cinemaMuted = mute;
            else this.pref.enabled = !mute;
            this.saveLevels();
            void this.updateMedia();
        };
        this.slider.oninput = () => {
            if (this.audioMode === "music") {
                this.setMixLevel("musicLevel", Number(this.slider.value) / 100);
                return;
            }
            this.pref.volume = Number(this.slider.value) / 100;
            if (this.pref.volume > 0) this.pref.lastVolume = this.pref.volume;
            else if (!this.cinema && this.audioMode === "effects") this.pref.enabled = false;
            persist(this.pref);
            this.syncSlider();
            this.mix?.setVolume(this.pref.volume);
            this.refresh();
        };
        this.onGesture = e => {
            if ((e.type === "keyup" || e.type === "pointerup") && !tvMode()) return;
            if (!this.hold && this.dataset.active === "yes" && (this.music || this.effectsEnabled) &&
                this.ctx?.state !== "running" && !e.composedPath().includes(this.button)) this.unlock();
        };
        this.onVisibility = () => {
            if (tvMode() && !this.hiddenTab && !this.hold && this.dataset.active === "yes" &&
                (this.music || this.effectsEnabled) && this.ctx?.state !== "running") return this.unlock();
            return this.refresh();
        };
        this.onPageHide = () => this.stop("leave");
        for (const type of gestures) document.addEventListener(type, this.onGesture, true);
        document.addEventListener("visibilitychange", this.onVisibility);
        document.addEventListener("numa-reader-page", this.onVisibility);
        window.addEventListener("pagehide", this.onPageHide);
        window.addEventListener("pageshow", this.onVisibility);
        this.render();
        this.dispatchEvent(new Event("numa-mix-changed"));
        // Browsers that grant autoplay can carry the reader preference across navigations.
        if (this.dataset.active === "yes" && (this.music || this.effectsEnabled) && !document.hidden) this.unlock();
    }
    attributeChangedCallback(name) {
        if (name === "data-enriching") {
            if (this.host && this.host !== this) this.host.toggleAttribute(name, this.hasAttribute(name));
            return;
        }
        if (this.host && this.host !== this) this.host.dataset.active = this.dataset.active;
        if (this.isConnected && this.button) queueMicrotask(this.onVisibility);
    }
    disconnectedCallback() {
        if (this.host !== this) this.host.remove();
        document.removeEventListener("pointerdown", this.closeWhenOutside);
        for (const type of gestures) document.removeEventListener(type, this.onGesture, true);
        document.removeEventListener("visibilitychange", this.onVisibility);
        document.removeEventListener("numa-reader-page", this.onVisibility);
        window.removeEventListener("pagehide", this.onPageHide);
        window.removeEventListener("pageshow", this.onVisibility);
        const tail = this.stop("leave");
        this.score?.dispose();
        const ctx = this.ctx, mix = this.mix, score = this.score;
        this.ctx = null;
        this.mix = null;
        this.score = null;
        if (ctx) {
            ctx.onstatechange = null;
            // A replacement reading may mount after the previous graph starts
            // fading. Disconnect only that graph, leaving its unlocked clock.
            const reuse = tvMode() && !document.hidden && this.audioEnabled && ctx.state === "running";
            if (reuse) reserveContext(ctx);
            setTimeout(() => {
                if (!reuse) ctx.close().catch(() => {});
                else {
                    mix?.master.disconnect();
                    score?.out.disconnect();
                }
            }, ctx.state === "running" ? 1000 * tail + 20 : 0);
        }
    }
    get playing() {
        return (this.effectsEnabled || this.music) && this.ctx?.state === "running";
    }
    // Pausing cinema suspends the audio context. The sound button still
    // chooses which channels to bring back on Resume.
    get backgroundSelected() { return this.hold ? this.effectsEnabled || this.music : this.playing; }
    get audioEnabled() { return this.cinema ? !this.cinemaMuted : this.pref.enabled; }
    get music() { return this.audioEnabled && this.audioMode !== "effects" && this.musicLevel > 0; }
    get backgroundPlayback() { return this.allowBackground; }
    set backgroundPlayback(enabled) {
        this.allowBackground = enabled === true;
        if (this.hiddenTab) this.refresh();
    }
    get hiddenTab() { return document.hidden && !this.allowBackground; }
    get effectsEnabled() {
        return this.audioEnabled && this.audioMode !== "music" && this.pref.volume > 0 &&
            (this.pref.ambientLevel > 0 || this.pref.effectLevel > 0);
    }
    get audioMode() { return this.pref?.mode ?? "effects"; }
    get musicLevel() { return this.pref.musicLevel; }
    syncSlider() {
        const music = this.audioMode === "music";
        this.sliderLabel.textContent = music ? "Music level" : this.audioMode === "both" ? "Scene volume" : "Volume";
        this.slider.value = String(Math.round((music ? this.musicLevel : this.pref.volume) * 100));
        this.sliderValue.textContent = this.slider.value + "%";
        this.slider.setAttribute("aria-valuetext", this.sliderValue.textContent);
        for (const button of this.channels) {
            button.hidden = music;
            const value = this.pref[button.dataset.channel];
            button.setAttribute("aria-pressed", String(value > 0));
            button.querySelector("span").textContent = value > 0 ? Math.round(value * 100) + "%" : "Muted";
        }
    }
    saveLevels() {
        persist(this.pref);
        this.syncSlider();
        this.dispatchEvent(new Event("numa-mix-changed"));
        if (this.hold) this.render();
    }
    setAudioMode(mode) {
        if (!["effects", "music", "both"].includes(mode)) return;
        this.pref ??= preferences();
        this.pref.mode = mode;
        this.pref.enabled = true;
        if (!this.pref.volume) this.pref.volume = this.pref.lastVolume || initialLevels().volume;
        if (this.slider) this.syncSlider();
        this.mix?.setVolume(this.pref.volume);
        this.cinemaMuted = false;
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
        this.applySpeechLevels();
        if (active && this.score) {
            this.score.activity();
            this.score.speaker(key);
        }
    }
    applySpeechLevels() {
        if (!this.score || !this.mix) return;
        const quiet = ["whisper", "hesitate", "strain", "gentle", "embarrassed", "exhausted"].includes(this.delivery);
        const factor = this.pref.speechPriority ? .45 : 1;
        const when = this.ctx.currentTime;
        this.mix.speech(this.speaking, quiet, when, factor);
        underSpeech(this.score.speechGain.gain, when, this.speaking, factor * (quiet ? .24 : .49));
    }
    setSpeechPriority(enabled) {
        this.pref.speechPriority = enabled === true;
        if (this.speaking) this.applySpeechLevels();
        persist(this.pref);
    }
    setMixLevel(name, value) {
        if (!["ambientLevel", "effectLevel", "musicLevel"].includes(name)) return;
        const wasMusic = this.music, hadEffects = this.effectsEnabled;
        this.pref[name] = level(value, this.pref[name]);
        if (name === "musicLevel") {
            this.score?.volume(this.musicLevel);
        } else {
            if (this.pref[name]) this.pref[previousLevel[name]] = this.pref[name];
            this.mix?.setBalance(this.pref);
        }
        this.saveLevels();
        if (wasMusic !== this.music || hadEffects !== this.effectsEnabled) void this.updateMedia();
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
            this.cinemaMuted = false;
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
            this.stopPerformances();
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
        const running = this.backgroundSelected;
        this.resumeHint.hidden = !tvMode() || running || this.hold || !(this.music || this.effectsEnabled);
        this.button.querySelector(".on").hidden = !running;
        this.button.querySelector(".off").hidden = running;
        this.button.setAttribute("aria-pressed", String(running));
        this.button.title = running ? "Mute background audio" : "Enable background audio";
    }
    async unlock() {
        if (!this.isConnected || this.hiddenTab) return;
        try {
            if (!this.ctx) {
                this.ctx = (tvMode() ? takeContext() : null) ?? openContext();
                this.mix = new ReadingMix(this.ctx, this.pref.volume, this.pref);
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
        this.score?.stop(reason === "scene" ? 2.2 : .12);
        this.controller?.abort();
        this.controller = null;
        this.removeAttribute("data-planning");
        this.removeAttribute("data-enriching");
        for (const layer of this.layers.values()) layer.controller.abort();
        this.layers.clear();
        return this.mix?.release(reason) ?? 0;
    }
    stopPerformances() {
        for (const [key,layer] of this.layers) {
            if (!layer.performance && !layer.movement) continue;
            layer.controller.abort();
            this.layers.delete(key);
            this.mix.release("scene",this.ctx.currentTime,key);
        }
    }
    cancelPage() {
        this.controller?.abort();
        this.stopPerformances();
        // A loop still waiting for its first buffer belongs to the skipped
        // page. Keep only the ones that can carry sound into the new mix.
        for (const [key,layer] of this.layers) {
            if (layer.repeat !== "loop" || layer.voice) continue;
            layer.controller.abort();
            this.layers.delete(key);
        }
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
            this.cancelPage();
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
                await this.reconcile(this.effectsEnabled ? this.currentLayers(this.plan) : new Map(),turnKey,this.controller.signal);
            }
            return;
        }
        // A plan request can take longer than a release envelope. Keep the
        // current background playing while the replacement loads and decodes.
        this.cancelPage();
        this.removeAttribute("data-enriching");
        this.plan = null;
        this.key = key;
        this.narratedWord = this.cinema ? this.firstWord - 1 : -1;
        const controller = new AbortController();
        const signal = controller.signal;
        this.controller = controller;
        try {
            const local = this.cinema || !this.effectsEnabled;
            const headers = planHeaders(local);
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
            try { await this.reconcile(this.effectsEnabled ? this.currentLayers(plan) : new Map(), turnKey, signal); }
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
    currentLayers(plan) {
        return soundLayers(plan,this.cinema ? this.narratedWord ?? -1 : Infinity);
    }
    async enrich(url, headers, turnKey, signal, stage) {
        this.setAttribute("data-enriching", "");
        try {
            const plan = await this.requestPlan(url, { ...headers, "X-Numa-Sound-Stage": stage }, signal, false);
            if (!plan || signal.aborted) return;
            const layers = this.currentLayers(plan);
            const previous = this.currentLayers(this.plan);
            await Promise.all([...layers.values()].filter(layer => layer.files.some(externalClip))
                .map(async layer => {
                    try {
                        layer.pending = this.load(layer, signal);
                        if (await layer.pending) return;
                    } catch { /* Keep the same cue from the local plan. */ }
                    if (previous.has(layer.key)) layers.set(layer.key, previous.get(layer.key));
                    else layers.delete(layer.key);
                }));
            if (signal.aborted) return;
            const prior = this.plan.layers ?? [];
            this.plan = { ...plan, layers: plan.layers?.filter(layer => layers.has(layer.key)).map(layer =>
                layers.get(layer.key) === previous.get(layer.key) ? prior.find(p=>p.key===layer.key) ?? layer : layer) };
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
            // Older WebViews can play the local score without preloading the
            // optional instrument bank, which requires abortable downloads.
            if (AbortSignal.any && AbortSignal.timeout) this.score.prepare();
            this.score.follow(music);
        } else this.score.stop(!this.music ? .12 : hush ? .35 : 2.2);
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
            const response = await fetch(url,{method:"POST",headers:planHeaders(true),
                credentials:"same-origin",cache:"no-store",signal});
            if (!response.ok || signal.aborted) return;
            const plan = await response.json();
            if (signal.aborted || this.ahead!==ahead) return;
            ahead.plan = plan;
            const layer = this.effectsEnabled && soundLayers(plan,this.cinema ? -1 : Infinity).values().next().value;
            if (layer && this.buffers.size<12) await this.load(layer,signal,true);
        } catch { /* Optional preparation never interrupts the reading. */ }
    }
    alreadyPlayed(layer, turnKey) {
        if (this.cinema && layer.word !== null)
            return layer.word < this.firstWord || this.performanceCues.has(layer.occurrence);
        if (this.played.has(layer.occurrence)) return true;
        try { return sessionStorage.getItem("numa.last-sound." + layer.occurrence) === turnKey; }
        catch { return false; }
    }
    cueWords() {
        return [...new Set([...this.layers.values()].flatMap(l=>[
            ...(l.waiting ? [l.word] : []), ...((l.transition ?? l).switches ?? []).map(s=>s.word)]))].sort((a,b)=>a-b);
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
        // A room change affects only its own loop. Rain, dialogue and
        // already scheduled contacts keep their positions and timers.
        for (const [key,layer] of this.layers) {
            const target = layer.transition ?? layer;
            let files;
            while (target.switches?.length && target.switches[0].word<=this.narratedWord)
                files = target.switches.shift().files;
            if (!files || files.join("|")===target.files.join("|")) continue;
            const next = {...target,files,last:null,pending:null,voice:null,transition:null,controller:new AbortController()};
            if (layer.voice) {
                void this.replaceLoop(layer,next,this.turnKey,this.controller.signal);
                continue;
            }
            layer.controller.abort();
            this.mix.release("scene",this.ctx.currentTime,key);
            this.layers.set(key,next);
            if (!next.waiting) this.schedule(next,this.turnKey,false,0);
        }
        if (this.plan && this.advanceStage(this.narratedWord)) {
            this.applyStage();
            for (const layer of this.layers.values()) {
                if (!layer.transition) this.updatePlacement(layer,this.position(layer),this.layerGain(layer));
            }
        }
        let delay = 0;
        for (const layer of this.layers.values()) {
            if (!layer.waiting || layer.word > this.narratedWord) continue;
            layer.waiting = false;
            this.schedule(layer,this.turnKey,layer.onsetTurn === this.turnKey,layer.kind === "effect" ? delay : 0);
            if (layer.kind === "effect") delay += random(.32,.68);
        }
    }
    // Keep the old loop and its playback position until the replacement can
    // actually start. A newer page can still reclaim it while the file loads.
    async replaceLoop(prior, next, turnKey, signal) {
        prior.transition?.controller.abort();
        prior.transition = next;
        const active = AbortSignal.any([signal,prior.controller.signal,next.controller.signal]);
        const deadline = AbortSignal.timeout(6000);
        const waiting = AbortSignal.any([active,deadline]);
        try {
            if (active.aborted) return;
            // The new layer owns the request. If the wait expires, its normal
            // scheduler can finish the same download after the old room fades.
            next.pending ??= this.load(next,next.controller.signal).catch(()=>null);
            const cancelled = new Promise(resolve=>waiting.addEventListener("abort",()=>resolve(null),{once:true}));
            const sound = await Promise.race([next.pending,cancelled]);
            while (sound && !waiting.aborted) {
                const delay = this.mix.admissionDelay("background",this.ctx.currentTime,next.key,Infinity);
                if (!delay && !this.hold) break;
                await waitForSlot((delay || .1)*1000+8,waiting);
            }
            if (active.aborted || this.layers.get(prior.key)!==prior) return;
            // A missing file or full mixer must not leave the old room playing
            // indefinitely. A late successful load may still fade in normally.
            const previous = sound && !deadline.aborted ? prior.voice : null;
            prior.controller.abort();
            this.layers.delete(prior.key);
            if (!previous) this.mix.release("scene",this.ctx.currentTime,prior.key);
            if (!sound && !deadline.aborted) return;
            next.space = this.position(next);
            next.effectiveGain = this.layerGain(next);
            this.layers.set(next.key,next);
            this.schedule(next,turnKey,next.onsetTurn===turnKey,0,previous,sound);
        } finally {
            if (prior.transition===next) prior.transition=null;
            if (this.layers.get(next.key)!==next) next.controller.abort();
        }
    }
    async reconcile(next, turnKey, signal) {
        if (turnKey !== this.turnKey) {
            this.played.clear();
            this.performanceCues?.clear();
            this.turnKey = turnKey;
        }
        // Keep compatible loops, timers and playback positions.
        const removed = new Set(this.layers.keys());
        for (const layer of this.layers.values()) layer.transition?.controller.abort();
        for (const [key, cue] of next) {
            cue.originalSpace = cue.space;
            cue.space = this.position(cue);
            cue.effectiveGain = this.layerGain(cue);
            const prior = this.layers.get(key);
            // A late preview must not cut off or repeat an impact already playing.
            if (prior?.repeat === "once" && prior.onsetTurn === turnKey && this.alreadyPlayed(prior,turnKey)) {
                removed.delete(key);
                next.delete(key);
                continue;
            }
            // Cancel the old random timer when another roll has its own word.
            // Let the sound already in flight decay naturally across the page turn.
            if (prior?.kind === "background" && prior.repeat !== "loop" && cue.occurrence !== key && cue.immediate &&
                (prior.occurrence !== cue.occurrence || prior.onsetTurn !== turnKey) &&
                !this.alreadyPlayed(cue,turnKey)) {
                prior.controller.abort();
                this.layers.delete(key);
                removed.delete(key);
                continue;
            }
            if (prior?.kind !== cue.kind || prior.repeat !== cue.repeat || prior.steady !== cue.steady ||
                prior.texture !== cue.texture || prior.crisp !== cue.crisp ||
                prior.pulses !== cue.pulses ||
                JSON.stringify(prior.performance) !== JSON.stringify(cue.performance) ||
                prior.waiting && prior.word !== cue.word ||
                prior.files.join("|") !== cue.files.join("|") ||
                cue.kind === "effect" && cue.immediate && prior.onsetTurn !== turnKey &&
                !this.alreadyPlayed(cue, turnKey)) continue;
            removed.delete(key);
            prior.word = cue.word;
            prior.switches = cue.switches;
            prior.occurrence = cue.occurrence;
            prior.originalSpace = cue.originalSpace;
            prior.variation = cue.variation;
            prior.indoorBed = cue.indoorBed;
            prior.outdoors = cue.outdoors;
            prior.roomProfile = cue.roomProfile;
            prior.gain = cue.gain;
            this.updatePlacement(prior,cue.space,cue.effectiveGain);
            next.delete(key);
        }
        // Match like-for-like first, then pair different places (e.g. street
        // to room). Independent replacements never delay other page cues.
        const changes = [];
        const outgoing = [...removed].map(key=>this.layers.get(key)).filter(layer=>layer.voice)
            .sort((a,b)=>b.effectiveGain-a.effectiveGain);
        for (const [key,layer] of next) {
            if (layer.kind!=="background" || layer.repeat!=="loop" || layer.texture || !layer.effectiveGain ||
                this.cinema && layer.word!==null && layer.word>this.narratedWord) continue;
            const prior = this.layers.get(key) ??
                outgoing.find(old=>!next.has(old.key) && removed.has(old.key));
            if (!prior?.voice) continue;
            removed.delete(prior.key);
            next.delete(key);
            layer.controller = new AbortController();
            if (layer.immediate && !this.alreadyPlayed(layer,turnKey)) layer.onsetTurn=turnKey;
            changes.push(this.replaceLoop(prior,layer,turnKey,signal));
        }
        for (const key of removed) {
            // A transient may have ended while the new texture was decoding.
            this.layers.get(key)?.controller.abort();
            this.layers.delete(key);
            this.mix.release("scene", this.ctx.currentTime, key);
        }
        let nextEffect = 0, lastWord = null;
        // Local and prepared cues enter the plan in separate passes. In
        // ordinary reading respect the order of the evidence on this page.
        const order = layer => layer.kind === "background" ? -1 : layer.word ?? Number.MAX_SAFE_INTEGER;
        const pending = this.cinema ? next : [...next].sort((a,b) => order(a[1])-order(b[1]));
        for (const [key, layer] of pending) {
            const onset = layer.immediate && !this.alreadyPlayed(layer,turnKey);
            if (layer.repeat === "once" && !onset) continue;
            if (onset) layer.onsetTurn = turnKey;
            layer.controller = new AbortController();
            this.layers.set(key, layer);
            if (this.cinema && layer.word !== null && layer.word > (this.narratedWord ?? -1)) {
                layer.waiting = true;
                continue;
            }
            if (!this.cinema && layer.performance && /^(?:heels|footsteps|heeltap|shuffle|stepstop)(?::|$)/.test(key)) {
                layer.movement = true;
                continue;
            }
            // Separate events a sentence apart, such as a call and its
            // voicemail alert. An explicitly layered performance owns its
            // own audio clock. Page changes cancel the remaining onsets.
            const transient = onset && layer.kind === "effect";
            if (transient && lastWord !== null) {
                const gap = layer.word === null ? 0 : layer.word - lastWord;
                nextEffect += Math.max(random(.32,.68), Math.min(7.5, gap * .18));
            }
            this.schedule(layer, turnKey, onset, transient ? nextEffect : 0);
            if (transient) lastWord = layer.word ?? 0;
        }
        if (!this.cinema) void this.playMovements(turnKey,signal);
        this.prepareEffect();
        await Promise.all(changes);
    }
    async playMovements(turnKey, signal) {
        // The current page owns the queue. Re-read it after each performance
        // so an enrichment can replace a pending cue without replaying it.
        if (this.movementQueue === signal) return;
        this.movementQueue = signal;
        try {
            while (!signal.aborted && !this.cinema && this.effectsEnabled && this.turnKey === turnKey) {
                const next = [...this.layers.values()].filter(layer=>layer.movement)
                    .sort((a,b)=>(a.word ?? Infinity)-(b.word ?? Infinity))[0];
                if (!next) return;
                if (await this.schedule(next,turnKey,true,0)) await waitForSlot(130,signal);
            }
        } finally {
            if (this.movementQueue === signal) this.movementQueue = null;
        }
    }
    async schedule(layer, turnKey, onset, delay, previous = null, ready = null) {
        const {signal} = layer.controller;
        // Intermittent cues use independent spacing. A random effect can also
        // have a single, immediate onset on the turn that introduced it.
        const interval = () => random(...(layer.variation?.gap ?? (layer.kind === "effect" ? [10, 32] : [2, 8])));
        if (layer.repeat === "random" && !onset) delay = random(1, 6);
        if (layer.texture && !onset) delay = interval();
        let pulses = layer.pulses;
        const loop = layer.repeat==="loop" && layer.kind==="background";
        try {
            while (!signal.aborted) {
                if (delay > 0) await waitForSlot(1000 * delay, signal);
                if (signal.aborted) return;
                let sound = ready ?? (layer.pending ? await layer.pending : null);
                ready = null;
                layer.pending = null;
                if (!sound && !signal.aborted) {
                    const loading = layer.movement ? AbortSignal.any([signal,AbortSignal.timeout(5000)]) : signal;
                    sound = await this.load(layer, loading).catch(()=>null);
                }
                if (signal.aborted) return;
                if (!sound) {
                    if (!previous) return;
                    delay = 8;
                    continue;
                }
                const strength = layer.variation ? Math.random() : 0;
                const [minimum, maximum] = layer.variation?.intensity ?? [1, 1];
                const [slow, fast] = layer.variation?.rate ?? [1, 1];
                const offset = layer.atmosphere && !layer.last && sound.buffer.duration>=55
                    ? sound.buffer.duration * random(.04,.55)
                    : layer.texture ? sound.buffer.duration * random(.08,.30) : 0;
                const rate = fast - strength * (fast - slow);
                const duration = sound.parts ? 0 : loop ? Infinity : (sound.buffer.duration-offset)/rate;
                const deadline = layer.movement ? performance.now()+250 : Infinity;
                while (!signal.aborted) {
                    const now = this.ctx.currentTime;
                    const wait = this.hold ? .1 : sound.parts ? 0 : this.mix.admissionDelay(layer.kind,now,layer.key,now+duration);
                    if (!wait) break;
                    if (!this.hold && performance.now()>=deadline) return;
                    await waitForSlot(wait * 1000 + 8,signal);
                }
                if (!this.playing || signal.aborted) return;
                const voice = sound.parts ? this.startPerformance(layer,sound.parts) :
                    this.mix.start(sound.buffer, layer.kind, this.ctx.currentTime,
                    externalClip(sound.file), layer.key, layer.effectiveGain,
                    layer.last && layer.space?.to ? {from:layer.space.to} : layer.space,
                    { steady:layer.steady, texture:layer.texture, crisp:layer.crisp, offset, loop, previous,
                        dedicatedLoop:sound.dedicatedLoop,
                        intensity:minimum + strength * (maximum - minimum), rate });
                if (!voice && sound.parts) {
                    // The mix may have filled while the performance decoded.
                    layer.performance = null;
                    delay = 0;
                    continue;
                }
                if (!voice) return;
                layer.last = sound.file;
                if (sound.file && layer.files.length > 1) {
                    if (this.lastFiles.size >= 24) this.lastFiles.delete(this.lastFiles.keys().next().value);
                    this.lastFiles.set(layer.files.join("|"), sound.file);
                }
                if (layer.word !== null) this.prepareEffect();
                if (onset) {
                    if (this.turnKey === turnKey) this.played.add(layer.occurrence);
                    if (this.cinema && layer.word !== null) this.performanceCues.add(layer.occurrence);
                    try { sessionStorage.setItem("numa.last-sound." + layer.occurrence, turnKey); } catch { }
                    onset = false;
                }
                if (layer.repeat === "once") {
                    if (!sound.parts && --pulses > 0) {
                        const gap = layer.variation?.gap;
                        const pause = gap && gap[0] >= 1 && gap[1] <= 2.5 ? random(...gap) : random(.14,.34);
                        delay = Math.max(.25, voice.naturalEnd - this.ctx.currentTime + pause);
                        continue;
                    }
                    // The audio clock pauses with cinema. Keep the owner alive
                    // so a scene change can cancel even the last queued step.
                    while (!signal.aborted && voice.end > this.ctx.currentTime)
                        await waitForSlot(Math.max(10,(voice.end - this.ctx.currentTime) * 1000), signal);
                    return !signal.aborted;
                }
                if (!loop) {
                    delay = Math.max(.1,voice.naturalEnd + interval() - this.ctx.currentTime);
                    continue;
                }
                previous = layer.voice = voice;
                if (layer.files.length===1 || layer.steady && !layer.texture && !layer.atmosphere) {
                    await new Promise(resolve=>signal.addEventListener("abort",resolve,{once:true}));
                    return;
                }
                delay = Math.max(.1,voice.releaseStart - this.ctx.currentTime);
                if (delay>5 && !navigator.connection?.saveData) {
                    await waitForSlot((delay-4)*1000, signal);
                    if (signal.aborted) return;
                    layer.pending = this.load(layer,signal).catch(()=>null);
                    delay = Math.max(0,voice.releaseStart - this.ctx.currentTime);
                }
            }
        } catch { /* Missing audio affects just this layer. */ }
        finally {
            if (this.layers.get(layer.key) === layer) this.layers.delete(layer.key);
        }
    }
    startPerformance(layer, parts) {
        // Anchor every track to one audio clock, independent of fetch ordering
        // and JavaScript timer throttling. Trim only a walker's own overlap.
        const origin = this.ctx.currentTime + .025;
        const schedule = parts.map((part,i) => {
            const next = parts.find((p,j) => j>i && p.track===part.track);
            const start = origin + part.atMs/1000;
            const end = Math.min(start + part.buffer.duration/part.rate, next ? origin + next.atMs/1000 : Infinity);
            return {part,start,end,key:layer.key + "/" + part.track};
        });
        if (!this.mix.canSchedule(schedule)) return null;
        let last = null;
        for (const {part,start,end,key} of schedule) {
            const voice = this.mix.start(part.buffer,"effect",start,true,key,layer.effectiveGain,layer.space,
                { crisp:true, rate:part.rate, part, owner:layer.key, until:end });
            if (!voice) {
                this.mix.release("mute",this.ctx.currentTime,layer.key);
                return null;
            }
            if (!last || voice.end > last.end) last = voice;
        }
        return last;
    }
    async loadPerformance(parts, signal) {
        const group = new AbortController();
        const pending = AbortSignal.any([signal,group.signal,AbortSignal.timeout(4000)]);
        const files = new Map();
        try {
            await Promise.all([...new Set(parts.map(p=>p.file))].map(async file => {
                const clip = await this.loadFile({files:[file]},pending,true);
                if (!clip || clip.buffer.numberOfChannels>2 || clip.buffer.duration>30.5)
                    throw new Error("Missing performance audio");
                files.set(file,clip.buffer);
            }));
            return {parts:parts.map(p=>({...p,buffer:files.get(p.file)}))};
        } catch { group.abort(); return null; }
    }
    async load(layer, signal, preparing=false) {
        if (layer.performance) {
            const performance = await this.loadPerformance(layer.performance,signal);
            if (performance || signal.aborted) return performance;
        }
        try {
            const sound = await this.loadFile(layer, signal, preparing);
            if (sound || signal.aborted || !layer.fallbackFiles?.length) return sound;
        } catch (error) {
            if (signal.aborted || !layer.fallbackFiles?.length) throw error;
        }
        return this.loadFile({...layer, files:layer.fallbackFiles, last:null},signal,preparing);
    }
    async loadFile(layer, signal, preparing) {
        if (!layer.files.length) return null;
        const last = layer.last ?? this.lastFiles.get(layer.files.join("|"));
        const choices = layer.files.length > 1 ? layer.files.filter(f => f !== last) : layer.files;
        const file = layer.steady && !layer.texture && !layer.atmosphere && layer.last ? layer.last : choices[Math.floor(Math.random() * choices.length)];
        // Share identical takes across tracks. Limit concurrent downloads and
        // PCM decodes even when the plan has many simultaneous layers.
        const decoding = this.decoding;
        // Never share an uncached loop's tail edit with a one-shot or timed
        // performance using the same recording.
        const loop = layer.kind === "background" && layer.repeat === "loop";
        const key = loop ? "loop:" + file : file;
        while (!signal.aborted) {
            const buffer = this.buffers.get(file);
            if (buffer) return {file,buffer};
            const pending = decoding.get(key);
            if (pending) {
                const sound = await pending.task;
                if (pending.signal.aborted) continue;
                return signal.aborted ? null : sound;
            }
            if (decoding.size >= 4) {
                await Promise.race([...decoding.values()].map(item => item.task));
                continue;
            }
            const task = this.decodeFile(file, signal, preparing, loop).catch(()=>null);
            decoding.set(key,{task,signal});
            try { return await task; }
            finally { decoding.delete(key); }
        }
        return null;
    }
    async decodeFile(file, signal, preparing, loop) {
        const ctx = this.ctx;
        const playback = file.startsWith("/sound-library/generated-") || file.startsWith("/readings/");
        const response = await fetch(file, playback ? { signal, headers:{"X-Numa-Sound":"1"} } : { signal });
        if (!response.ok || signal.aborted) return null;
        const bytes = Number(response.headers.get("content-length"));
        // Keep speculative effect loads small. A foreground performance stays
        // bounded even when a long background is available in the catalogue.
        if (bytes > 24*1024*1024 || (preparing && !(bytes > 0 && bytes <= 2*1024*1024))) {
            await response.body?.cancel();
            return null;
        }
        const buffer = await ctx.decodeAudioData(await response.arrayBuffer());
        if (signal.aborted || this.ctx !== ctx) return null;
        const size = b => b.length*b.numberOfChannels*4;
        const cap = 64*1024*1024;
        if (size(buffer)>cap) return {file, buffer, dedicatedLoop:loop};
        let used = size(buffer);
        for (const prior of this.buffers.values()) used += size(prior);
        while (this.buffers.size && (used>cap || this.buffers.size>=12)) {
            const oldest = this.buffers.keys().next().value;
            used -= size(this.buffers.get(oldest));
            this.buffers.delete(oldest);
        }
        this.buffers.set(file, buffer);
        return {file, buffer};
    }
}
if (!customElements.get("numa-sound")) customElements.define("numa-sound", ReadingSound);
