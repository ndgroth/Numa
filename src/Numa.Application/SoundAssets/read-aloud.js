import { createSpeaker } from "./reading-voices.js?v=16";

const sourceKey = "numa.read-aloud.source";

// Only prose from a display page enters narration. Local choice prompts
// have a separate, optional queue after the last screen.
function* parts(page, narrator) {
    const count = text => (text.match(/\P{White_Space}+/gu) ?? []).length;
    for (const paragraph of page.querySelectorAll("p[data-voice]")) {
        if (paragraph.closest("[hidden]")) continue;
        const words = paragraph.textContent;
        const pronunciation = paragraph.dataset.pronunciation && JSON.parse(paragraph.dataset.pronunciation);
        const directed = voice => pronunciation ? {...voice, pronunciation} : voice;
        const end = Number(paragraph.dataset.voicedLength) || 0;
        const quote = words.slice(0, end).trim();
        const start = Number(paragraph.closest("[data-word-start]")?.dataset.wordStart);
        if (quote) {
            const name = paragraph.parentElement.querySelector(".dialogue-speaker")?.textContent;
            yield { paragraph, text: quote, voice: directed(JSON.parse(paragraph.dataset.voice)), name,
                offset:words.indexOf(quote), wordStart:start };
        }
        const prose = words.slice(end).trim();
        if (prose) yield { paragraph, text: prose, voice: directed(narrator), name: "Narrator",
            offset:words.indexOf(prose, end), wordStart:start + count(words) - count(prose) };
    }
}

// Resume inside the visible voice run, retaining the original pronunciation
// and speaker. No text from an earlier screen enters the speech request.
function* lines(page, narrator, from) {
    for (const part of parts(page, narrator)) {
        if (part.wordStart < from) {
            const words = [...part.text.matchAll(/\P{White_Space}+/gu)];
            const start = words[from - part.wordStart]?.index;
            if (start == null) continue;
            part.text = part.text.slice(start);
            part.offset += start;
            part.wordStart = from;
        }
        part.continued = !part.offset && !!part.paragraph.closest("[data-continued]");
        part.sentences = sentences(part);
        yield part;
    }
}

function sentences(line) {
    const text = line.text;
    const locale = line.voice.locale || document.documentElement.lang || "en";
    let segments;
    try { segments = new Intl.Segmenter(locale, {granularity:"sentence"}).segment(text); }
    catch { segments = [{index:0, segment:text}]; }
    const result = [];
    let word = line.wordStart;
    for (const {index, segment} of segments) {
        const start = line.offset + index;
        const end = start + segment.trimEnd().length;
        const prior = result.at(-1);
        if (prior && /\b(?:Dr|Mrs?|Ms|Prof|St)\.\s*$/iu.test(text.slice(Math.max(0,index-12),index))) prior.end = end;
        else result.push({start, end, word});
        word += (segment.match(/\P{White_Space}+/gu) ?? []).length;
    }
    return result;
}

// Read the available labels, never form values, proposed commands, outcomes,
// disabled options, or text beyond the current source intervention.
function availableChoices(root) {
    if (!root || root.hasAttribute("data-more-pages")) return [];
    const enabled = node => !node.matches(":disabled, [aria-disabled=true]") &&
        !node.closest("[hidden], [inert], [aria-hidden=true]");
    const focus = root.querySelector(".open-actions[data-listen-choices]");
    if (focus) return enabled(focus) ? JSON.parse(focus.dataset.listenChoices) : [];
    const cut = root.querySelector(".source-intervention");
    const container = cut ?? root.querySelector("#reader-choices");
    const forced = container?.querySelector(".forced-action > button[data-scene-request]");
    if (forced) return enabled(forced) ? [forced.parentElement.querySelector("p")?.textContent] : [];
    const buttons = container
        ? container.querySelectorAll("button.choice[data-scene-request], button.choice[name=action]")
        : root.querySelectorAll(":scope > form > button.choice[name=action]");
    const labels = [...buttons].filter(enabled).slice(0,4)
        .map(button => (button.querySelector("span") ?? button).textContent.trim());
    const keep = cut?.querySelector(":scope > .button");
    if (keep && enabled(keep)) labels.push(keep.textContent.trim());
    return labels;
}

// Lock-screen controls should not disclose the title, character or passage.
function mediaControls(player) {
    const session = navigator.mediaSession;
    if (!session) return;
    const bindings = {
        play: () => player.setPaused(false),
        pause: () => player.setPaused(true),
        stop: () => player.stop(),
        previoustrack: () => player.replay(),
        seekbackward: () => player.replay()
    };
    const installed = [];
    for (const [action, handler] of Object.entries(bindings)) {
        try {
            session.setActionHandler(action, handler);
            installed.push(action);
        } catch { /* Each platform supports a subset of transport actions. */ }
    }
    try { session.metadata = new MediaMetadata({title:"Numa"}); } catch { }
    return {
        state(paused) {
            try { session.playbackState = paused ? "paused" : "playing"; } catch { }
        },
        release() {
            for (const action of installed) {
                try { session.setActionHandler(action,null); } catch { }
            }
            try { session.playbackState = "none"; session.metadata = null; } catch { }
        }
    };
}

// A sentence may span several text nodes and inline interaction buttons.
// A CSS highlight leaves the original DOM, selection and pagination intact.
function highlightSentence(paragraph, {start, end}) {
    const range = document.createRange();
    const walker = document.createTreeWalker(paragraph, NodeFilter.SHOW_TEXT);
    for (let node; (node = walker.nextNode());) {
        if (start >= 0 && start < node.length) range.setStart(node, start);
        if (end <= node.length) {
            range.setEnd(node, end);
            CSS.highlights.set("numa-sentence", new Highlight(range));
            const rect = range.getBoundingClientRect();
            if (rect.top < 60 || rect.bottom > innerHeight - 20)
                window.scrollBy(0, rect.top - Math.max(65, innerHeight * .3));
            return;
        }
        start -= node.length;
        end -= node.length;
    }
}

class ReadAloud extends HTMLElement {
    static observedAttributes = ["data-busy"];

    connectedCallback() {
        // The player belongs to this passage. Only its controls live in the
        // navigation bar, so a change of scene still disposes the right voice.
        const toolbar = this.dataset.toolbar && document.getElementById(this.dataset.toolbar);
        this.host = toolbar ? toolbar.appendChild(document.createElement("div")) : this;
        if (toolbar) this.host.setAttribute("data-toolbar", "");
        const shadow = this.host.shadowRoot ?? this.host.attachShadow({ mode: "open" });
        shadow.innerHTML = `<style>
            .controls { display:flex; flex-wrap:wrap; align-items:center; gap:.5rem; color:var(--navy,#18334d);
                font:600 .9rem/1.35 "Segoe UI",system-ui,sans-serif }
            .options { position:relative }
            summary { cursor:pointer; padding: .6rem .25rem; font-size:.86rem }
            .panel { position:absolute; z-index:12; left:0; width:min(270px,75vw); padding:.75rem;
                font-weight:400; background:var(--paper,#fffefa); border:1px solid var(--control-line,#aeb8bf);
                border-radius:6px; box-shadow:0 6px 22px #0002 }
            label { display:flex; align-items:center; gap:.5rem; min-height:36px }
            input[type=range] { flex:1; min-width:0 }
            .panel p { margin:.25rem 0; font-size:.82rem }
            .cinema { color:var(--red,#a71922) }
            button { display:flex; align-items:center; justify-content:center; gap:.45rem;
                min-height:44px; padding:0 .8rem; border:1px solid var(--control-line,#aeb8bf);
                border-radius:4px; background:transparent; color:inherit; font:inherit;
                white-space:nowrap; cursor:pointer; touch-action:manipulation }
            select { min-width:0; height:44px; padding:0 .4rem; border:1px solid var(--control-line,#aeb8bf);
                border-radius:4px; background:var(--paper,#fffefa); color:inherit; cursor:pointer; font:inherit }
            button:hover:not(:disabled) { background:var(--tint,#e8eef1); border-color:currentColor }
            :is(button,select):focus-visible { outline:3px solid var(--red,#a71922); outline-offset:3px }
            :disabled { opacity:.58; cursor:default }
            svg { fill:currentColor; width:1rem; height:1rem }
            .name { font-size:.86rem; font-weight:400; min-width:0; white-space:nowrap; overflow:hidden; text-overflow:ellipsis }
            small, [role=status]:not(:empty) { display:block; margin-top:.3rem; overflow-wrap:anywhere;
                color:var(--ink,#18334d); font:400 .86rem/1.35 "Segoe UI",system-ui,sans-serif }
            [hidden], .name:empty { display:none!important }
            @media (max-width:480px) { :host([data-playing]) .controls > select { display:none } }
            .tool-icon { display:none }
            :host([data-toolbar]) {
                display:flex; align-items:center; position:relative; color:var(--navy);
                font:600 .9rem/1.35 var(--sans)
            }
            :host([data-toolbar]) .controls { gap:0 }
            :host([data-toolbar]) :is(button,summary) {
                display:grid; place-items:center; width:var(--tool-width,44px); height:44px;
                padding:0; border:0; color:inherit; border-radius:4px;
                list-style:none; position:relative; box-sizing:border-box;
            }
            @media (max-width:430px) {
                :host([data-toolbar][data-playing]) :is(button,summary) {
                    width:clamp(27px, calc(16vw - 25px), 44px);
                }
            }
            summary::-webkit-details-marker { display:none }
            :host([data-toolbar]) summary:hover, :host([data-toolbar]) details[open] summary { background:var(--tint) }
            :host([data-toolbar]) summary:focus-visible { outline:3px solid var(--red); outline-offset:-3px }
            :host([data-toolbar]) .tool-icon { display:block; width:1.28rem; height:1.28rem;
                fill:none; stroke:currentColor; stroke-width:1.7; stroke-linecap:round; stroke-linejoin:round }
            :host([data-toolbar]) :is(.control-label,.name,.play-icon) { display:none }
            :host([data-toolbar][data-playing]) .play-icon { display:block }
            :host([data-toolbar][data-playing]) .narrate-icon { display:none }
            :host([data-toolbar][data-playing]) .toggle { color:var(--red-ink) }
            :host([data-toolbar][data-paid]) .toggle::after, :host([data-toolbar][data-paid]) .cinema::after {
                content:"€"; position:absolute; top:1px; right:1px; color:var(--red-ink); font-size:.75rem
            }
            :host([data-toolbar]) .panel {
                top:calc(100% + .35rem); left:auto; right:0; box-sizing:border-box;
                width:min(19rem,calc(100vw - 2rem)); max-height:calc(100dvh - var(--audio-top,3.25rem) - 1rem); overflow:auto;
                background:var(--surface); color:var(--ink); padding:1rem;
            }
            :host([data-toolbar]) .panel p { color:var(--muted); line-height:1.5 }
            :host([data-toolbar]) .panel select { width:100%; margin-bottom:.5rem }
            :host([data-toolbar]) .panel .timing { display:grid; grid-template-columns:1fr 1fr; gap:.3rem .75rem; margin-top:.65rem }
            .timing label { display:grid; gap:.3rem; min-width:0; font-size:.86rem }
            .timing select { margin:0; font-size:.95rem; min-height:40px }
            .options .panel input[type=checkbox] { accent-color:var(--navy,#18334d) }
            .mic-banner:not([hidden]) {
                display:flex; align-items:center; gap:.8rem; position:fixed; z-index:20;
                top:calc(var(--audio-top,3.65rem) + .25rem); right:1rem;
                max-width:min(28rem,calc(100vw - 2rem)); box-sizing:border-box;
                font:600 .88rem/1.35 "Segoe UI",system-ui,sans-serif;
                color:var(--ink,#18334d); background:var(--surface,#fffefa);
                border:1px solid var(--line,#aeb8bf); border-radius:8px;
                box-shadow:0 3px 15px #0002; padding:.45rem .7rem;
            }
            .mic-banner span { overflow-wrap:anywhere; max-height:22vh; overflow:auto }
            .mic-banner span::before { content:"●"; color:var(--red-ink,#af2434); margin-right:.45rem }
            .mic-banner button { flex-shrink:0; width:auto; padding:.3rem .6rem; font-size:.86rem }
            :host([data-toolbar]) .options[open] ~ .mic-banner { display:none }
            .panel strong { display:block; margin-bottom:.5rem }
            .panel hr { border:0; border-top:1px solid var(--line,#ccd5de); margin:.6rem 0 }
            :host([data-toolbar]) [role=status]:not(:empty) {
                position:absolute; top:100%; right:0; z-index:11; padding:.55rem .8rem; width:max-content;
                max-width:min(23rem,85vw); background:var(--surface); border:1px solid var(--line); border-radius:5px;
                pointer-events:none; animation:dismiss 6s forwards
            }
            @keyframes dismiss { 85% { opacity:1 } 100% { opacity:0; visibility:hidden } }
            @media (max-width:1150px) {
                :host([data-toolbar]) :is(.panel, [role=status]:not(:empty)) {
                    position:fixed; left:50%; right:auto; transform:translateX(-50%); top:var(--audio-top,3.25rem);
                }
            }
        </style>
        <div class="controls" role="group" aria-label="Read aloud">
            <button class="toggle" type="button">
                <svg class="play-icon" aria-hidden="true" viewBox="0 0 16 16"><use href="/images/controls/reader.svg#play" /></svg>
                <svg class="tool-icon narrate-icon" aria-hidden="true" viewBox="0 0 24 24"><use href="/images/controls/reader.svg#narrate" /></svg><span class="control-label"></span>
            </button>
            <button type="button" aria-label="Stop reading" hidden>
                <svg aria-hidden="true" viewBox="0 0 16 16"><use href="/images/controls/reader.svg#stop" /></svg><span class="control-label">Stop</span>
            </button>
            <button type="button" class="previous" aria-label="Previous sentence" title="Previous sentence" hidden>
                <svg class="tool-icon" aria-hidden="true" viewBox="0 0 24 24"><use href="/images/controls/reader.svg#previous-sentence" /></svg><span class="control-label">Previous sentence</span>
            </button>
            <button type="button" class="cinema" aria-label="Cinematic" title="Cinematic · narration, sounds, music and automatic page turns">
                <svg class="tool-icon" aria-hidden="true" viewBox="0 0 24 24"><use href="/images/controls/reader.svg#cinematic" /></svg><span class="control-label">Cinematic</span>
            </button>
            <select aria-label="Voice source" title="Reading with OpenRouter sends the spoken text and uses credits." hidden>
                <option value="device">Device</option>
                <option value="openRouter">OpenRouter</option>
            </select>
            <span class="name"></span>
        </div>
        <details class="options">
            <summary title="Listening options" aria-label="Listening options">
                <svg class="tool-icon" aria-hidden="true" viewBox="0 0 24 24"><use href="/images/controls/reader.svg#listening-options" /></svg><span class="control-label">Listening options</span>
            </summary>
            <div class="panel">
                <label>Background audio <select class="audio-mode"><option value="effects">Sound effects only</option><option value="music">Music only</option><option value="both">Sound effects and music</option></select></label>
                <label>Music volume <input type="range" min="0" max="100" step="1"></label>
                <label><input type="checkbox" class="headphones"> Headphone spatial audio</label>
                <label><input type="checkbox" class="choices"> Read choices aloud</label>
                <p>A device voice reads the available choices and waits for you.</p>
                <label><input type="checkbox" class="background"> Background playback</label>
                <p>Keep listening when you switch tabs or lock your screen, where supported.</p>
                <label><input type="checkbox" class="ahead"> Prepare locally</label>
                <p>Prepare one device voice clip and media for the next screen. No paid requests.</p>
                <p>Cinematic mode uses your background audio selection and turns pages up to the next decision.</p>
            </div>
        </details>
        <small hidden>OpenRouter receives the spoken text and uses credits. A declined line may use an alternate voice model at additional cost.</small>
        <div role="status"></div>`;
        [this.toggle, this.cancel] = shadow.querySelectorAll("button");
        this.previous = shadow.querySelector(".previous");
        this.previous.onclick = () => this.replay();
        this.choices = shadow.querySelector(".choices");
        this.background = shadow.querySelector(".background");
        try {
            this.choices.checked = localStorage.getItem("numa.read-aloud.choices") === "yes";
            this.background.checked = sessionStorage.getItem("numa.read-aloud.background") === "yes";
        } catch { }
        this.choices.onchange = () => {
            try { localStorage.setItem("numa.read-aloud.choices", this.choices.checked ? "yes" : "no"); } catch { }
            if (this.announcing && !this.choices.checked) this.stop();
        };
        this.background.onchange = () => {
            try { sessionStorage.setItem("numa.read-aloud.background", this.background.checked ? "yes" : "no"); } catch { }
            this.backgroundMode();
        };
        this.cinemaButton = shadow.querySelector(".cinema");
        this.audioMode = shadow.querySelector(".audio-mode");
        this.musicVolume = shadow.querySelector("input[type=range]");
        this.ahead = shadow.querySelector(".ahead");
        this.options = shadow.querySelector("details");
        this.sound = document.querySelector("numa-sound");
        this.musicVolume.value = String(Math.round((this.sound?.musicLevel ?? .35)*100));
        this.headphones = shadow.querySelector(".headphones");
        this.headphones.disabled = !this.sound;
        this.headphones.checked = !!this.sound?.headphones;
        this.headphones.onchange = () => {
            if (this.sound) this.sound.headphones = this.headphones.checked;
        };
        this.ahead.checked = !!this.sound?.preparing;
        this.label = this.toggle.querySelector("span");
        this.icon = this.toggle.querySelector(".play-icon use");
        this.source = shadow.querySelector("select");
        this.notice = shadow.querySelector("small");
        this.cancel.title = "Stop reading";
        if (toolbar) {
            const title = document.createElement("strong");
            title.textContent = "Listening options";
            shadow.querySelector(".panel").prepend(title, this.source, this.notice);
            this.notice.id = "voice-cost";
        }
        this.nameLabel = shadow.querySelector(".name");
        this.message = shadow.querySelector("[role=status]");
        this.pages = this.closest("[data-paginate]");
        if (toolbar) this.listeningOptions(shadow);
        this.listeners = new AbortController();
        const options = { signal: this.listeners.signal };
        this.source.onchange = () => {
            try { sessionStorage.setItem(sourceKey, this.source.value); } catch { }
            this.render();
        };
        this.loadOptions(options.signal);
        this.cinemaButton.onclick = () => this.read(true);
        this.audioMode.onchange = () => this.sound?.setAudioMode(this.audioMode.value);
        document.addEventListener("numa-audio-mode-changed", event => {
            this.audioMode.value = event.detail.mode;
            this.musicVolume.disabled = event.detail.mode === "effects";
        }, options);
        this.musicVolume.oninput = () => this.sound?.setMusicVolume(Number(this.musicVolume.value)/100);
        this.ahead.onchange = () => {
            if (this.speaker) this.stop();
            this.sound?.setPreparation(this.ahead.checked);
        };
        document.addEventListener("pointerdown",event=>{
            if (!event.composedPath().includes(this.host)) this.options.open=false;
        },options);
        shadow.addEventListener("focusout", event => {
            if (event.relatedTarget && !this.options.contains(event.relatedTarget)) this.options.open = false;
        }, options);
        this.toggle.onclick = () => {
            if (!this.speaker) return this.read();
            this.setPaused(!this.paused);
        };
        this.cancel.onclick = () => this.stop();
        shadow.addEventListener("keydown", event => {
            if (event.key !== "Escape") return;
            if (this.options.open) {
                this.options.open=false;
                this.options.querySelector("summary").focus();
            }
            else if (this.speaker) this.stop();
        }, options);
        this.pages?.addEventListener("numa-reader-page", event => {
            if (event.detail.reason === "speech") return;
            if (event.detail.reason === "manual") this.remember(null);
            if (this.speaker || event.detail.reason === "manual") this.stop();
            else this.render();
        }, options);
        document.addEventListener("submit", () => this.stop(), options);
        document.addEventListener("visibilitychange", () => {
            if (document.hidden) this.commands?.off();
            if (document.hidden && !this.background.checked) this.stop();
        },options);
        window.addEventListener("pagehide", () => {this.commands?.off();this.stop();}, options);
        this.render();
    }

    listeningOptions(shadow) {
        this.notice.insertAdjacentHTML("afterend", `
            <div class="timing">
                <label>Playback speed
                    <select class="speed">
                        <option value="0.75">0.75×</option><option value="0.8">0.8×</option><option value="0.9">0.9×</option>
                        <option value="1" selected>1×</option><option value="1.1">1.1×</option>
                        <option value="1.25">1.25×</option><option value="1.5">1.5×</option>
                    </select>
                </label>
                <label>Sleep timer
                    <select class="sleep">
                        <option value="0">Off</option><option value="5">5 min</option>
                        <option value="15">15 min</option><option value="30">30 min</option>
                        <option value="45">45 min</option><option value="60">60 min</option>
                    </select>
                </label>
            </div>
            <p class="sleep-until" hidden></p>
            <p class="speed-change" hidden>Speed changes at the next voice clip.</p>
            <label><input type="checkbox" class="highlight"> Highlight the current sentence</label>
            <label hidden><input type="checkbox" class="continue" checked> Resume at the saved sentence</label>
            <hr>`);
        this.speed = shadow.querySelector(".speed");
        this.sleep = shadow.querySelector(".sleep");
        this.until = shadow.querySelector(".sleep-until");
        this.highlight = shadow.querySelector(".highlight");
        this.continueAt = shadow.querySelector(".continue");
        this.highlight.parentElement.hidden = !CSS.highlights;
        const [reading, version, segment] = this.pages?.dataset.pageKey?.split("/") ?? [];
        const {turn, plan} = this.sound?.dataset ?? {};
        const part = segment ?? new URL(plan ?? "/", location.href).searchParams.get("part") ?? "0";
        const id = reading ?? this.sound?.dataset.reading;
        // A bookmark can update the revision while the actual turn stays the
        // same. Never store passage text, asset URLs, voices or access tokens.
        if (id && (turn || version)) {
            this.positionKey = "numa.read-aloud.position." + id;
            this.passage = (turn ?? version) + "/" + part;
            this.timerKey = "numa.read-aloud.sleep." + id;
        }
        try {
            const rate = localStorage.getItem("numa.read-aloud.speed");
            if ([...this.speed.options].some(o => o.value === rate)) this.speed.value = rate;
            this.highlight.checked = localStorage.getItem("numa.read-aloud.highlight") === "yes";
            if (this.positionKey) {
                const [key, word] = localStorage.getItem(this.positionKey)?.split("|") ?? [];
                if (key === this.passage && Number.isSafeInteger(Number(word)) && Number(word) >= 0)
                    this.anchor = Number(word);
            }
        } catch { /* Playback is independent of browser storage. */ }
        this.speed.onchange = () => {
            try { localStorage.setItem("numa.read-aloud.speed", this.speed.value); } catch { }
        };
        this.highlight.onchange = () => {
            try { localStorage.setItem("numa.read-aloud.highlight", this.highlight.checked ? "yes" : "no"); } catch { }
            this.paint();
        };
        this.continueAt.onchange = () => this.render();
        this.sleep.onchange = () => this.setTimer(Date.now() + Number(this.sleep.value) * 60000);
        try {
            const [minutes, end] = (this.timerKey && sessionStorage.getItem(this.timerKey)?.split("|")) || [];
            if (Number(end) > Date.now() && Number(end) <= Date.now() + 3600000) {
                this.sleep.value = minutes;
                this.setTimer(Number(end));
            }
        } catch { /* A timer still works within this page. */ }
    }

    setTimer(end) {
        clearTimeout(this.sleepTimeout);
        const off = !Number(this.sleep.value);
        this.until.hidden = off;
        try {
            if (this.timerKey && off) sessionStorage.removeItem(this.timerKey);
            if (this.timerKey && !off) sessionStorage.setItem(this.timerKey, this.sleep.value + "|" + end);
        } catch { }
        if (off) return;
        this.until.textContent = "Audio stops at " + new Date(end).toLocaleTimeString([], { hour:"numeric", minute:"2-digit" }) + ".";
        this.sleepTimeout = setTimeout(() => {
            this.sleep.value = "0";
            this.setTimer();
            this.stop("Sleep timer ended.", true);
        }, Math.max(0, end - Date.now()));
    }

    remember(word) {
        if (this.anchor === word || (word != null && !Number.isSafeInteger(word))) return;
        this.anchor = word;
        if (!this.positionKey) return;
        try {
            if (word == null) localStorage.removeItem(this.positionKey);
            else if (Number.isSafeInteger(word)) localStorage.setItem(this.positionKey, this.passage + "|" + word);
        } catch { }
    }

    paint() {
        CSS.highlights?.delete("numa-sentence");
        if (this.sentence && this.highlight?.checked && CSS.highlights)
            highlightSentence(this.paragraph, this.sentence);
    }

    follow(end) {
        if (!this.currentLine) return;
        const sentence = this.currentLine.findLast(s => s.word < end) ?? this.currentLine[0];
        if (!sentence || this.sentence === sentence) return;
        this.sentence = sentence;
        this.remember(sentence.anchor ?? sentence.word);
        // A sentence can span screens. Keep the visual position on the words
        // being read here, while spoken resume retains the whole sentence.
        if (this.pages) window.numaPages?.rememberSpokenWord?.(this.pages, sentence.word);
        this.commands?.remember(sentence.anchor ?? sentence.word);
        this.previous.disabled = this.anchor == null;
        this.paint();
    }

    setPaused(paused) {
        if (!this.speaker || !!this.paused === paused) return;
        this.paused = paused;
        if (paused) this.speaker.pause();
        else this.speaker.resume();
        if (this.cinema) this.sound.cinematic(paused ? "pause" : "resume");
        this.transport?.state(paused);
        this.render();
    }

    backgroundMode() {
        const enabled = !!this.speaker && this.background.checked;
        if (this.sound) this.sound.backgroundPlayback = enabled;
        if (enabled) {
            this.transport ??= mediaControls(this);
            this.transport?.state(this.paused);
        } else {
            this.transport?.release();
            this.transport = undefined;
        }
    }

    replay() {
        if (!this.speaker || this.anchor == null || this.dataset.busy === "yes") return;
        const cinematic = this.cinema;
        const before = this.pages ? window.numaPages?.beforeForSpeech(this.pages, this.anchor) : this.parentElement;
        let word = this.anchor;
        if (before && !this.announcing) {
            const narrator = JSON.parse(this.dataset.narrator || "{}");
            for (const part of lines(before, narrator, -1)) {
                if (part.wordStart >= this.anchor) break;
                const prior = part.sentences.findLast(s => s.word < this.anchor);
                if (prior) word = prior.word;
            }
        }
        this.stop();
        this.remember(word);
        this.read(cinematic, word);
    }

    async loadOptions(signal) {
        try {
            const response = await fetch("/sound-library/speech-options", { signal, cache: "no-store" });
            if (!response.ok || signal.aborted) return;
            const features = await response.json();
            if (features.recognition === true && !signal.aborted && window.isSecureContext &&
                navigator.mediaDevices?.getUserMedia && window.AudioWorkletNode) {
                void import("./reading-commands.js?v=2").then(({attachCommands})=>{
                    if (!signal.aborted && this.isConnected)
                        this.commands = attachCommands(this,availableChoices,createSpeaker);
                }).catch(()=>{ /* The microphone is optional. */ });
            }
            if (features.openRouter !== true || signal.aborted) return;
            this.source.hidden = false;
            if (!this.speaker && sessionStorage.getItem(sourceKey) === "openRouter") this.source.value = "openRouter";
            this.render();
        } catch { /* Device speech works offline and without session storage. */ }
    }

    disconnectedCallback() {
        this.commands?.disconnect();
        this.commands = undefined;
        clearTimeout(this.sleepTimeout);
        this.listeners.abort();
        this.stop();
        if (this.host !== this) this.host.remove();
    }

    attributeChangedCallback() {
        if (this.dataset.busy === "yes") this.commands?.busy();
        if (this.isConnected && this.toggle) this.stop();
    }

    render() {
        const playing = Boolean(this.speaker);
        this.toggleAttribute("data-playing", playing);
        this.host.toggleAttribute("data-playing", playing);
        this.label.textContent = !playing ? "Read aloud" : this.paused ? "Resume" : "Pause";
        this.toggle.setAttribute("aria-label", this.label.textContent);
        this.toggle.title = this.label.textContent + (playing && this.nameLabel.textContent ? " · " + this.nameLabel.textContent : "");
        this.icon.setAttribute("href", "/images/controls/reader.svg#" + (playing && !this.paused ? "pause" : "play"));
        this.toggle.disabled = this.dataset.busy === "yes" ||
            (this.pages && !this.pages.querySelector("[data-page-text]:not([hidden])"));
        this.cancel.hidden = !playing;
        this.previous.hidden = !playing;
        this.previous.disabled = this.anchor == null;
        this.cinemaButton.hidden = playing || !this.sound;
        this.cinemaButton.disabled = this.toggle.disabled;
        this.audioMode.value = this.sound?.audioMode ?? "effects";
        this.audioMode.disabled = !this.sound;
        this.musicVolume.disabled = !this.sound || this.audioMode.value === "effects";
        this.source.disabled = playing || this.toggle.disabled;
        this.notice.hidden = this.source.value !== "openRouter";
        this.host.toggleAttribute("data-paid", !this.notice.hidden);
        const cost = this.notice.hidden ? "" : " · OpenRouter uses credits";
        this.toggle.title += cost;
        this.previous.title = "Previous sentence" + cost;
        this.cinemaButton.title = "Cinematic · narration, sounds, music and automatic page turns" + cost;
        if (this.host !== this) {
            this.continueAt.parentElement.hidden = playing || this.anchor == null;
            this.host.shadowRoot.querySelector(".speed-change").hidden = !playing;
            if (!playing && this.continueAt.checked && this.anchor != null) {
                this.toggle.title += " · Resume at the saved sentence";
                this.cinemaButton.title += " · Resume at the saved sentence";
            }
            for (const control of [this.toggle, this.cinemaButton, this.previous]) {
                if (this.notice.hidden) control.removeAttribute("aria-describedby");
                else control.setAttribute("aria-describedby", this.notice.id);
            }
        }
    }

    stop(message = "", sleep = false) {
        if (sleep) this.commands?.off();
        const speaker = this.speaker;
        this.speaker = undefined;
        this.announcing = false;
        this.backgroundMode();
        if (speaker) this.sound?.speech?.(false);
        if (this.cinema) {
            this.cinema = false;
            this.stage?.removeAttribute("data-cinematic");
            if (!sleep) this.sound.cinematic("end");
        }
        if (sleep) this.sound?.cinematic("sleep");
        speaker?.stop();
        speaker?.dispose();
        this.paused = false;
        this.paragraph?.removeAttribute("data-speaking");
        this.paragraph = undefined;
        this.currentLine = this.sentence = this.carry = undefined;
        this.paint();
        this.nameLabel.textContent = "";
        this.message.textContent = message;
        const restoreFocus = this.host.shadowRoot.activeElement === this.cancel;
        this.render();
        if (restoreFocus && this.isConnected) this.toggle.focus({ preventScroll: true });
    }

    async read(cinematic=false, replayWord) {
        let speaker;
        try {
            this.message.textContent = "";
            this.options.open = false;
            let from = replayWord ?? (this.continueAt?.checked ? this.anchor : null);
            if (from != null && this.pages && !window.numaPages?.seekForSpeech?.(this.pages, from)) from = null;
            if (this.continueAt) this.continueAt.checked = true;
            const narrator = JSON.parse(this.dataset.narrator || "{}");
            speaker = this.speaker = createSpeaker({
                sound: this.sound,
                getSpeed: () => Number(this.speed?.value) || 1,
                openRouter: !this.source.hidden && this.source.value === "openRouter",
                prepareAhead: this.ahead.checked && !navigator.connection?.saveData,
                getNextLine: () => {
                    if (this.speaker !== speaker || !this.pages || this.paused || this.announcing ||
                        !this.ahead.checked || navigator.connection?.saveData) return;
                    const preview = window.numaPages?.upcomingForSpeech?.(this.pages);
                    if (preview) return lines(preview, narrator, -1).next().value;
                },
                onSpeech: (active, delivery, key) => {
                    if (this.speaker === speaker) this.sound?.speech?.(active, delivery, key);
                },
                onProgress: end => {
                    if (this.speaker !== speaker || this.paused || this.announcing) return;
                    if (cinematic) this.sound.narratedThrough(end);
                    this.follow(end);
                },
                onFallback: message => {
                    if (this.speaker === speaker) this.message.textContent = message;
                }
            });
            this.backgroundMode();
            this.cinema = cinematic;
            if (cinematic) {
                this.stage = this.pages?.closest(".scene-grid") ?? this.pages ?? this.parentElement;
                this.stage.setAttribute("data-cinematic","");
                this.sound.cinematic("start", from ?? 0);
            }
            this.nameLabel.textContent = "Preparing voice…";
            this.render();
            let first = true;
            do {
                const page = this.pages ? this.pages.querySelector("[data-page-text]") : this.parentElement;
                if (cinematic && first) {
                    // Bound the wait for this page's art and sound. A broken
                    // asset must never strand a reader before their next choice.
                    const image = !this.pages?.hasAttribute("data-before-arrival") &&
                        this.stage.querySelector(".scene-plate img,.studio-scene-art");
                    await Promise.race([
                        Promise.all([image && image.decode().catch(()=>{}),this.sound.settled()]),
                        new Promise(resolve=>setTimeout(resolve,900))
                    ]);
                    if (this.speaker !== speaker) return;
                }
                first = false;
                await speaker.read(lines(page, narrator, from ?? -1), line => {
                    if (this.speaker !== speaker) return;
                    const {paragraph, name} = line;
                    this.nameLabel.textContent = name;
                    this.render();
                    this.paragraph?.removeAttribute("data-speaking");
                    this.paragraph = paragraph;
                    paragraph.setAttribute("data-speaking", "");
                    paragraph.scrollIntoView({ block: "nearest" });
                    this.currentLine = line.sentences;
                    // Across automatic page turns the first visible words can
                    // continue the same sentence. Resume from its actual start.
                    if (this.currentLine.length && this.carry && line.continued)
                        this.currentLine[0].anchor = this.anchor;
                    this.carry = !/[.?!…。！？][”’"»』」)]*$/u.test(line.text);
                    this.follow(line.wordStart + 1);
                });
                if (this.speaker !== speaker) return;
                from = null;
                // This advances a screen of text only. Never invoke a story
                // action or follow a "Keep reading" link past an intervention.
            } while (this.pages && window.numaPages.nextForSpeech(this.pages));
            const labels = (this.choices.checked || this.commands?.active) && this.dataset.busy !== "yes"
                ? availableChoices(this.parentElement).filter(Boolean) : [];
            if (labels.length) {
                this.announcing = true;
                this.paragraph?.removeAttribute("data-speaking");
                this.currentLine = this.sentence = undefined;
                this.paint();
                this.nameLabel.textContent = "Choices";
                this.render();
                await speaker.read(labels.map((label, index) => ({
                    text: labels.length === 1 ? label : `${index+1}. ${label}`, voice:narrator
                })), () => {}, { localOnly:true });
                if (this.speaker !== speaker) return;
            }
            this.remember(null);
            const decision = this.parentElement.querySelector(".source-intervention");
            this.stop(decision ? "Choose an action or keep reading." : labels.length ? "Choose an action." : "End of passage.");
        } catch (error) {
            if (this.speaker === speaker) this.stop(error.message || "Unable to read aloud. Please try again.");
        }
    }
}

if (!customElements.get("numa-read-aloud")) customElements.define("numa-read-aloud", ReadAloud);
