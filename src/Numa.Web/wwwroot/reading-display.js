// Preferences stay in this browser. Presets never enable spending or playback.
const root = document.documentElement;
const key = "numa.display.v1";
const presetKey = "numa.modes.v1";
const lightingDefaults = { lighting:"atmosphere", intensity:35, fade:"slow",
    weatherlight:true, interiorlight:true, protectcontrast:true };
const lightingHelp = {
    fixed:"Keep the standard light page at every hour.",
    time:"Follow the story from steel-blue dawn through daylight to black after midnight.",
    atmosphere:"Follow the story’s time of day, weather and indoor light."
};
const defaults = { layout:"illustrated", face:"classic", spacing:"regular", margins:"standard",
    tracking:"regular", wordgap:"regular", paragraphs:"regular", weight:"regular", alignment:"start",
    motion:"soft", hide:true, hints:false, changes:true, clock:true, duration:true, contrast:false,
    confirm:true, shortcuts:false, ...lightingDefaults };
const modes = {
    classic: { layout:"text", face:"book", clock:false, changes:false, duration:false },
    interactive: { hints:true, hide:false },
    cinematic: { layout:"cinema", changes:false, clock:false },
    immersive: { face:"book", clock:false, changes:false, duration:false, margins:"large" },
    investigation: { hints:true, hide:false, shortcuts:true },
    accessible: { face:"modern", spacing:"open", motion:"instant", contrast:true, hide:false, size:130 }
};
const help = {
    classic:"Book typography with the illustrations tucked away.",
    interactive:"Linked words are underlined and reading tools stay visible.",
    cinematic:"Larger illustrations on wide screens. Start playback when you’re ready.",
    immersive:"Wide margins and quiet reading with fewer indicators.",
    investigation:"Quick access to people, places and discoveries.",
    accessible:"Large type, extra spacing, high contrast and instant page turns.",
    custom:"Adjust any setting or save a combination for later."
};
function read(key) {
    try { return JSON.parse(localStorage.getItem(key)); } catch { return null; }
}
// Built-in modes and presets saved before lighting existed keep the reader's
// current lighting preferences. Only a preset with its own settings changes them.
function lightingPreferences(saved, fallback = lightingDefaults) {
    const level = saved?.intensity;
    const flag = name => typeof saved?.[name] === "boolean" ? saved[name] : fallback[name];
    return {
        lighting: Object.hasOwn(lightingHelp, saved?.lighting) ? saved.lighting : fallback.lighting,
        intensity: Number.isInteger(level) && level >= 0 && level <= 100 ? level : fallback.intensity,
        fade: ["instant","slow","cinematic"].includes(saved?.fade) ? saved.fade : fallback.fade,
        weatherlight: flag("weatherlight"), interiorlight: flag("interiorlight"), protectcontrast: flag("protectcontrast")
    };
}
const stored = read(key);
// Independent of presets, profiles, reading history and provider requests.
const noticeKey = "numa.content-notices.v1";
const noticeAxes = ["intensity","language","detail","violence","sexual"];
const noticeOptions = ["all","brief","hideArt","muteVoice","muteEffects"];
function noticeSettings() {
    const stored = read(noticeKey);
    const limits = Object.fromEntries(noticeOptions.map(k=>[k,stored?.[k]===true]));
    for (const axis of noticeAxes)
        limits[axis] = [1,2,3,4].includes(stored?.[axis]) ? stored[axis] : 4;
    return limits;
}
let notices = noticeSettings();
// Only explicit choices in the preferences form are saved. A one-off
// reading, story action, passage, book identifier or AI reply never is.
const treatmentKey="numa.narrative-levels.v1";
function validLevels(value) {
    if (!value || Array.isArray(value) || typeof value!=="object") return {};
    return Object.fromEntries(Object.entries(value).filter(([k,v])=>
        /^[a-z]{2,24}$/.test(k) && Number.isInteger(v) && v>=0 && v<=3).slice(0,32));
}
window.numaExperience = async mode => {
    const page=document.querySelector("[data-paginate]");
    if (!page || !["Listen","Live"].includes(mode)) return false;
    // The toolbar and its shadow controls can mount after the story page.
    // Never start playback, activate a model or submit a prompt here.
    for (let frame=0;frame<12;frame++) {
        if (!page.isConnected || document.hidden || document.querySelector("dialog[open]")) return false;
        const control = mode === "Listen"
            ? document.querySelector("#reading-playback > div")?.shadowRoot?.querySelector(".toggle") ??
                page.querySelector("numa-read-aloud")?.shadowRoot?.querySelector(".toggle")
            : document.querySelector(".prompt-toggle[popovertarget='reader-ai-options']");
        if (control && !control.disabled) {
            if (mode === "Live") {
                if (!document.getElementById("reader-ai-options")?.matches(":popover-open")) control.click();
                return true;
            }
            if (control.getClientRects().length) {
                control.focus();
                return control.matches(":focus");
            }
        }
        await new Promise(requestAnimationFrame);
    }
    return false;
};
window.numaTreatmentLevels={
    read:()=>validLevels(read(treatmentKey)),
    save:value=>localStorage.setItem(treatmentKey,JSON.stringify(validLevels(value)))
};
window.numaPauseForNotice = levels => notices.all || levels.some(row =>
    noticeAxes.some((name,i) => row[i] >= notices[name]));
window.numaPassageSettings = levels => ({
    pause:levels.length>0 && window.numaPauseForNotice(levels),
    brief:levels.length>0 && notices.brief,
    hideArt:notices.hideArt, muteVoice:notices.muteVoice, muteEffects:notices.muteEffects
});
let presets = read(presetKey);
if (!Array.isArray(presets)) presets = [];
presets = presets.filter(p => p && typeof p.name === "string" && p.name.length <= 40 && p.settings).slice(0,20);
let settings = { ...defaults, ...stored, ...lightingPreferences(stored) };
let mode = typeof settings.mode === "string" ? settings.mode : "custom";

function notifyLighting(preview) {
    document.dispatchEvent(new CustomEvent("numa-lighting-change", { detail: { preview } }));
}
function apply(lightingOnly = false) {
    for (const name of Object.keys(lightingOnly ? lightingDefaults : defaults)) root.dataset[name] = settings[name];
    root.dataset.readingMode = mode.startsWith("saved-") ? "custom" : mode;
    notifyLighting(lightingOnly);
    if (lightingOnly) return;
    showTools();
    document.dispatchEvent(new Event("numa-reading-text-size"));
}
function showIntensity(slider) {
    const percent = slider.value + "%";
    slider.setAttribute("aria-valuetext", percent);
    const numeric = slider.closest("numa-level")?.querySelector("input[type=number]");
    if (numeric && document.activeElement !== numeric) numeric.value = slider.value;
}
function syncControls(panel) {
    if (!panel) return;
    for (const control of panel.querySelectorAll("[data-notice]")) {
        const name = control.dataset.notice;
        if (noticeOptions.includes(name)) control.checked = notices[name];
        else control.value = String(notices[name]);
    }
    const audio = panel.querySelector("[data-audio-mode]");
    if (audio) audio.value = document.querySelector("numa-sound")?.audioMode ?? read("numa.reading-audio.v1")?.mode ?? "effects";
    for (const control of panel.querySelectorAll("[data-appearance]")) {
        const name = control.dataset.appearance;
        if (control.type === "checkbox") control.checked = settings[name] === true;
        else control.value = settings[name];
    }
    const slider = panel.querySelector('[data-appearance="intensity"]');
    if (slider) {
        showIntensity(slider);
        panel.querySelector("#lighting-help").textContent = lightingHelp[settings.lighting];
    }
    const picker = panel.querySelector("#reader-mode");
    for (const option of picker.querySelectorAll("[data-saved]")) option.remove();
    presets.forEach((preset,i) => {
        const option = new Option(preset.name, "saved-" + i);
        option.dataset.saved = "";
        picker.add(option);
    });
    picker.value = mode;
    if (picker.selectedIndex < 0) picker.value = mode = "custom";
    panel.querySelector("#mode-help").textContent = help[mode] ?? "Saved on this device.";
    panel.querySelector("[data-remove-preset]").hidden = !mode.startsWith("saved-");
    const player = document.querySelector(".reading-room[data-panel=Read] numa-read-aloud");
    const play = panel.querySelector("[data-start-cinema]");
    play.hidden = settings.layout !== "cinema" || !player || !player.cinemaButton || player.cinemaButton.hidden ||
        player.cinemaButton.disabled || player.source?.value === "openRouter";
}
function persist(panel, lightingOnly = false) {
    try { localStorage.setItem(key, JSON.stringify({ ...settings, mode })); } catch {}
    apply(lightingOnly);
    syncControls(panel);
}
function profile(panel, id) {
    mode = id;
    const preset = id.startsWith("saved-") ? presets[Number(id.slice(6))]?.settings : modes[id];
    if (preset) {
        const { size, ...options } = preset;
        settings = { ...defaults, ...options, ...lightingPreferences(options, settings), confirm: settings.confirm };
        window.numaTextSize.set(size ?? 100);
    }
    panel.querySelector("#preset-status").textContent = "";
    persist(panel);
}
document.addEventListener("beforetoggle", event => {
    if (event.target.id === "reading-text-size" && event.newState === "open") syncControls(event.target);
},true);
document.addEventListener("numa-size-adjusted", () => {
    mode = "custom";
    persist(document.getElementById("reading-text-size"));
});
// Preview during a drag. Save on change without repaginating the passage.
document.addEventListener("input", event => {
    const slider = event.target;
    if (!slider.matches('#reading-lighting [data-appearance="intensity"]')) return;
    root.dataset.intensity = slider.value;
    showIntensity(slider);
    notifyLighting(true);
});
document.addEventListener("change", event => {
    const control = event.target;
    const panel = control.closest("#reading-text-size");
    if (!panel) return;
    if (control.matches("[data-notice]")) {
        const name = control.dataset.notice;
        if (noticeOptions.includes(name)) notices[name] = control.checked;
        else if (noticeAxes.includes(name)) notices[name] = Number(control.value);
        try { localStorage.setItem(noticeKey,JSON.stringify(notices)); } catch {}
        return;
    }
    if (control.matches("[data-audio-mode]")) {
        const sound = document.querySelector("numa-sound");
        if (sound?.setAudioMode) sound.setAudioMode(control.value);
        else {
            const audio = read("numa.reading-audio.v1") ?? {};
            audio.mode = control.value;
            audio.enabled = true;
            try { localStorage.setItem("numa.reading-audio.v1", JSON.stringify(audio)); } catch {}
        }
        return;
    }
    if (control.id === "reader-mode") return profile(panel, control.value);
    const name = control.dataset.appearance;
    if (!Object.hasOwn(defaults, name)) return;
    settings[name] = control.type === "checkbox" ? control.checked :
        control.type === "range" ? control.valueAsNumber : control.value;
    if (name !== "confirm") mode = "custom";
    panel.querySelector("#preset-status").textContent = "";
    persist(panel, Object.hasOwn(lightingDefaults, name));
});
document.addEventListener("numa-audio-mode-changed", event => {
    const control = document.querySelector("#reading-text-size [data-audio-mode]");
    if (control) control.value = event.detail.mode;
});
document.addEventListener("click", event => {
    // Close the account or settings layer before opening the selected reading panel.
    // Otherwise the menu stays underneath it or the modal makes the controls inert.
    const opener = event.target.closest(':is([popovertarget="reading-text-size"],[popovertarget="reader-ai-options"])[popovertargetaction="show"]');
    if (opener) {
        opener.closest(":popover-open")?.hidePopover();
        opener.closest("dialog[open]")?.close();
        return;
    }
    const panel = event.target.closest("#reading-text-size");
    if (!panel) return;
    if (event.target.closest("[data-start-cinema]")) {
        const player = document.querySelector(".reading-room[data-panel=Read] numa-read-aloud");
        if (player?.source?.value !== "openRouter" && !player?.cinemaButton?.hidden) {
            panel.hidePopover();
            player?.cinemaButton?.click();
        }
        return;
    }
    const status = panel.querySelector("#preset-status");
    if (event.target.closest("[data-reset-reading]")) {
        mode = "custom";
        settings = { ...defaults };
        window.numaTextSize.set(100);
        persist(panel);
        status.textContent = "Defaults restored.";
        return;
    }
    const remove = event.target.closest("[data-remove-preset]");
    if (!remove && !event.target.closest("[data-save-preset]")) return;
    const next = presets.slice();
    const field = panel.querySelector("#preset-name");
    const name = field.value.trim();
    if (remove) {
        if (!mode.startsWith("saved-")) return;
        next.splice(Number(mode.slice(6)),1);
    } else {
        if (!name || name.length > 40) { status.textContent = "Enter a name for this mode."; field.focus(); return; }
        if ([...panel.querySelector("#reader-mode").options].some(o => o.text.toLowerCase() === name.toLowerCase())) {
            status.textContent = "That name is taken. Choose another."; return;
        }
        if (next.length >= 20) { status.textContent = "Remove a saved mode to add another."; return; }
        next.push({ name, settings:{ ...settings, size:window.numaTextSize.get() } });
    }
    try { localStorage.setItem(presetKey, JSON.stringify(next)); }
    catch { status.textContent = "This browser could not save your settings."; return; }
    presets = next;
    mode = remove ? "custom" : "saved-" + (presets.length - 1);
    field.value = "";
    persist(panel);
    status.textContent = remove ? "Mode removed." : "Reading mode saved.";
});

// Only the masthead retreats on idle. Reveal it over the area its controls
// occupy so the pointer can stop short of the browser's fullscreen edge.
const reading = '.reading-room[data-panel="Read"]:not(.choosing-character), .pair-reading';
const edgeHeight = 48;
const barDelay = 3200;
let barRoom, barTimer;

function hideBar() {
    if (!barRoom?.matches(reading) || !barRoom.isConnected) return;
    // The audio menus live inside shadow roots and cannot be matched with :has().
    if (document.querySelector("#reading-playback > div")?.shadowRoot?.querySelector("details[open]") ||
        document.querySelector("#reading-sound > div")?.shadowRoot?.querySelector("[data-open]")) {
        barTimer = setTimeout(hideBar, barDelay);
        return;
    }
    root.setAttribute("data-quiet-reading", "");
}

function updateBar(event, room) {
    const entered = room !== barRoom;
    const touch = event?.type === "pointerdown" && event.pointerType === "touch";
    const atEdge = event?.pointerType && event.pointerType !== "touch" && event.clientY <= edgeHeight;
    const onBar = event?.target.closest?.(".masthead");
    if (!entered && event && !touch && !atEdge && !onBar) return;
    barRoom = room;
    clearTimeout(barTimer);
    root.removeAttribute("data-quiet-reading");
    if (room) barTimer = setTimeout(hideBar, barDelay);
}

function showTools(event) {
    if (event?.detail?.reason === "speech") return;
    const room = settings.hide ? document.querySelector(reading) : null;
    updateBar(event, room);
}
for (const name of ["pointermove", "pointerdown", "focusin", "keydown", "scroll", "numa-reader-page", "numa-shared-screen", "toggle"])
    document.addEventListener(name, showTools, {capture:true, passive:true});
// Give the reader time to move back to an icon after crossing the bar's edge.
document.addEventListener("pointerout", event => {
    const bar = event.target.closest?.(".masthead");
    if (bar && !bar.contains(event.relatedTarget) && barRoom) updateBar(event, barRoom);
}, true);
apply();
