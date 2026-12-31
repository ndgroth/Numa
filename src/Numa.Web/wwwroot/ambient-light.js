// Three areas of reflected light, in sRGB. Anchor them to the story clock,
// including identical stops on either side of midnight.
const rgb = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16));
const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);
const blend = (a, b, t) => a.map((c, i) => mix(c, b[i], t));
const ease = t => t * t * (3 - 2 * t);
const paper = rgb(getComputedStyle(document.documentElement).getPropertyValue("--standard-paper").trim());
const uniform = colour => [colour, colour, colour];
const day = uniform(paper);
const black = uniform([0, 0, 0]);
const stops = [
    // Minute, shadow, window light, reading area
    [0, black], [240, black],
    [360, ["#1a2835", "#4b5e70", "#2d4051"].map(rgb)],  // brushed steel at dawn
    [540, ["#ebedf0", "#fff7e8", "#fcf9f4"].map(rgb)],
    [720, day],
    // Keep noon neutral as the window light moves across the page.
    [810, ["#e8edf5", "#fffbf4", "#f8f8f9"].map(rgb)],
    [930, ["#e5e6e9", "#fff8eb", "#faf7f4"].map(rgb)],
    [1020, ["#ebe0d6", "#fff3de", "#fbf4ee"].map(rgb)],
    [1140, ["#a49e9e", "#d9b8a7", "#c4b8b2"].map(rgb)],
    [1260, ["#101e3e", "#413e5b", "#1c3057"].map(rgb)], // blue hour, lingering warmth
    [1320, ["#0a142d", "#282b49", "#132447"].map(rgb)],
    [1380, ["#030815", "#10172b", "#081125"].map(rgb)],
    [1440, black]
];

const ramp = (start, end, minute) => ease(Math.min(1, Math.max(0, (minute - start) / (end - start))));
const linear = v => v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4;
const srgb = v => v <= .0031308 ? 12.92 * v : 1.055 * v ** (1 / 2.4) - .055;
const energy = ([r, g, b]) => .2126 * r + .7152 * g + .0722 * b;
function normalise(light) {
    const power = energy(light);
    return light.map(value => value / power);
}

// Three representative wavelengths in nm. Optical depth at 550 nm and
// the horizon path cap are art-direction parameters for a generic story day.
const opticalDepth = [650, 550, 460].map(wavelength => .1 * (550 / wavelength) ** 4);
function rayleigh(areas, minute, visibility) {
    const sunrise = 360, sunset = 1140;
    const twilight = ramp(240, sunrise, minute) * (1 - ramp(sunset, 1260, minute));
    const daylightBalance = ramp(sunrise, 690, minute) * (1 - ramp(930, sunset, minute));
    const amount = visibility * twilight * (1 - daylightBalance);
    if (!amount) return areas;

    // Approximate solar elevation from narrative time. Separate the beam
    // transmitted through the air from the light scattered into the sky.
    const elevation = Math.PI * (minute - sunrise) / (sunset - sunrise);
    const airMass = 1 / Math.max(.075, Math.sin(elevation));
    const beam = opticalDepth.map(depth => Math.exp(-depth * airMass));
    const sky = normalise(beam.map(t => 1 - t));
    const sun = normalise(beam);
    const direct = ramp(sunrise, 480, minute) * (1 - ramp(sunset, 1200, minute));
    // Balance the light in linear RGB. Most of the warm beam falls on
    // the window side, with a much smaller spill across the prose.
    return areas.map((area, i) => {
        const tint = mix(sky, sun, direct * [.08, .96, .65][i]);
        const weight = amount * [.46, .52, .23][i];
        return area.map((value, j) => 255 * srgb(linear(value / 255) * (1 + weight * (tint[j] - 1))));
    });
}

function daylight(minute, visibility) {
    if (minute == null) return day;
    const index = stops.findIndex(([end]) => end > minute);
    if (index <= 0) return day;
    const [start, a] = stops[index - 1], [end, b] = stops[index];
    return rayleigh(blend(a, b, ease((minute - start) / (end - start))), minute, visibility);
}

// Cloud cover softens directional light. Transmission describes the
// remaining red, green and blue light in linear RGB, not an opaque overlay.
const cloud = { cover: .63, transmission: [.76, .81, .88] };
const partly = { cover: .3, transmission: [.9, .93, .97] };
const rain = { cover: .82, transmission: [.52, .62, .72] };
const storm = { cover: .96, transmission: [.23, .29, .41] };
const weatherLight = {
    "partly-cloudy": partly, "partly-cloudy-night": partly, cloudy: cloud, "windy-clouds": cloud,
    "mostly-cloudy": { cover: .76, transmission: [.65, .71, .8] },
    "light-rain": { cover: .68, transmission: [.7, .78, .85] },
    rain, "windy-rain": rain, sleet: rain, storm, lightning: storm, hail: storm,
    sunshowers: { cover: .42, transmission: [.96, .91, .82] },
    fog: { cover: .94, transmission: [.78, .83, .86] },
    mist: { cover: .56, transmission: [.89, .93, .94] },
    snow: { cover: .8, transmission: [.9, .97, 1.06] }
};

function skyExposure(minute, weather, shelter, strength) {
    const cover = (weather?.cover ?? 0) * shelter;
    const areas = daylight(minute, shelter * (1 - cover));
    if (!weather) return areas;
    // Diffuse sky fill replaces hard shadows. Attenuate the light that
    // reaches the room before adding any lamp or candle inside it.
    const centre = areas[2].map(value => linear(value / 255));
    const diffuse = mix(centre, uniform(energy(centre)), cover * .58);
    const weight = Math.min(1, strength * shelter);
    return areas.map((area, index) => {
        const softened = mix(area.map(value => linear(value / 255)), diffuse, cover * .8);
        // Even overcast midday has a slightly brighter side facing the sky.
        const fill = 1 + [-.07, .06, 0][index] * cover;
        const filtered = softened.map((value, i) => 255 * srgb(value * weather.transmission[i] * fill));
        return mix(area, filtered, weight);
    });
}

const casts = {
    warm: [10, -3, -20], candle: [21, -6, -30], cool: [-16, -3, 4],
    moon: [-10, 0, 18], daylight: [3, 2, -4]
};

function atmosphere(cue, options, amount) {
    const timed = options.lighting === "time";
    if (!timed && (cue.blackout || cue.light === "dark")) return blend(day, black, Math.min(1, amount / .35));
    const sky = !timed && options.weatherlight === "true" ? cue.sky : null;
    const interiors = !timed && options.interiorlight === "true";
    const sheltered = interiors && cue.indoors;
    const moon = !timed && (cue.light === "moon" || sky?.endsWith("-night"));
    const local = !timed && (interiors || cue.light === "moon" || cue.light === "daylight") && casts[cue.light];
    // At the normal 35% setting the clock has its full range. Higher
    // intensities deepen the colour separation, lower ones lift the shadows.
    const strength = Math.sqrt(amount / .35);
    const exposure = Math.min(1, strength);
    const base = skyExposure(cue.minute ?? (moon ? 1320 : null), weatherLight[sky], sheltered ? .4 : 1, strength);
    const cast = Math.min(1, Math.max(...base[2]) / 75) * strength;
    return base.map((stop, i) => stop.map((value, channel) => {
        const reflection = (value - base[2][channel]) * (strength - 1) * .55;
        const lamp = local ? local[channel] : sheltered && !cue.light ? casts.warm[channel] * .33 : 0;
        const light = value + reflection + cast * lamp * [.25, 1, .48][i];
        return paper[channel] + (Math.max(0, Math.min(255, light)) - paper[channel]) * exposure;
    }));
}

function luminance(channels) {
    return energy(channels.map(c => linear(Math.round(c) / 255)));
}

// A continuous crossfade of both text and paper would make the words
// disappear halfway through. Change ink polarity at the perceptual crossover,
// narrowing the gradient only when its two ends need opposite inks.
function expose(stops, protect) {
    const centre = stops[2];
    const reversed = luminance(centre) < .179;
    // Bound every intermediate colour, including the overlap of the two masks.
    const extreme = reversed ? Math.max : Math.min;
    const bound = areas => luminance(centre.map((_, i) => extreme(...areas.map(area => area[i]))));
    let limit = bound(stops);
    if (reversed ? limit > .182 : limit < .176) {
        let low = 0, high = 1;
        for (let n = 0; n < 8; n++) {
            const mid = (low + high) / 2;
            const candidate = bound(blend(uniform(centre), stops, mid));
            if (reversed ? candidate > .182 : candidate < .176) high = mid;
            else low = mid;
        }
        stops = blend(uniform(centre), stops, low);
        limit = bound(stops);
    }
    const strong = reversed ? limit > .125 : limit < .32;
    const boost = protect && (reversed ? limit > .075 : limit < .75);
    return { stops, reversed, emphasis: strong ? "full" : boost ? "raised" : "normal" };
}

// Pace follows the words before this screen. New evidence from the story
// takes effect on the screen where it becomes visible, even on a reread.
function screenCue(cues, start, end) {
    return cues?.findLast(cue => cue.end <= (cue.paced ? start : end));
}

// New calendar and recap panels can open between page events. They should
// immediately pick up the same time as the heading, even with fixed lighting.
class StoryTime extends HTMLElement {
    static observedAttributes = ["data-fallback"];
    connectedCallback() { this.refresh(); }
    attributeChangedCallback() {
        if (this.isConnected) this.refresh();
    }
    refresh() {
        queueMicrotask(() => this.showTime(this.closest("numa-shared-moment")?.cue ??
            this.closest(".reading-room")?.querySelector("numa-lighting")?.cue));
    }
    showTime(cue) {
        const phase = cue?.phaseLabel;
        if (phase) this.dataset.phase = phase;
        else delete this.dataset.phase;
        const time = this.dataset.fallback;
        const elapsed = this.hasAttribute("data-elapsed");
        const label = cue?.clockLabel ?? (!phase ? time : elapsed ? phase + " · " + time : phase);
        if (this.firstChild && this.firstChild.data !== label) this.firstChild.data = label;
        const button = this.closest("button");
        if (button) button.setAttribute("aria-label", phase || elapsed || cue?.clockLabel ? button.title + ", " + label : button.title);
    }
}
customElements.define("numa-story-time", StoryTime);

// Keep the server-rendered forecast as the fallback. The visible page
// can replace today's condition or withdraw it without rewriting a save.
class PageWeather extends HTMLElement {
    static observedAttributes = ["data-tomorrow", "data-tomorrow-name"];
    connectedCallback() { this.refresh(); }
    attributeChangedCallback() {
        if (this.isConnected) this.refresh();
    }
    refresh() {
        queueMicrotask(() => this.showWeather(this.closest("numa-shared-moment")?.cue ??
            this.closest(".reading-room")?.querySelector("numa-lighting")?.cue));
    }
    showWeather(cue) {
        const {tomorrow, tomorrowName} = this.dataset;
        const key = cue?.weatherChanged ? [cue.sky, tomorrow, tomorrowName].join("/") : "";
        if (key === this.last) return;
        this.last = key;
        this.toggleAttribute("data-active", !!key);
        this.replaceChildren();
        if (!key || !cue.sky && !tomorrow) return;
        const weather = document.createElement("span");
        weather.className = "story-weather";
        weather.setAttribute("role", "img");
        weather.setAttribute("aria-label", "Now · " + (cue.skyLabel || "Unknown") +
            ". Tomorrow · " + (tomorrowName || "Unknown") + ".");
        weather.title = weather.getAttribute("aria-label");
        const icon = code => {
            const image = document.createElement("img");
            image.setAttribute("src", "images/weather/" + code + ".svg");
            image.alt = "";
            image.width = image.height = 24;
            weather.append(image);
        };
        if (cue.sky) icon(cue.sky);
        else weather.append("–");
        if (tomorrow) {
            weather.append("/");
            icon(tomorrow);
        }
        this.append(weather);
    }
}
customElements.define("numa-page-weather", PageWeather);

class SharedMoment extends HTMLElement {
    connectedCallback() {
        this.room = this.closest(".pair-reading");
        if (!this.dataset.plan) return;
        this.cues = JSON.parse(this.dataset.plan);
        const room = this.room;
        this.events = new AbortController();
        room.addEventListener("numa-shared-screen", e => this.update(e.detail), {signal:this.events.signal});
        queueMicrotask(() => this.update(room.querySelector("numa-shared-page")?.screen));
    }
    disconnectedCallback() {
        this.events?.abort();
        // A keyed replacement can arrive in the same render. Wait for its
        // visible screen before deciding whether there is still a clock.
        queueMicrotask(() => this.room?.querySelector("numa-lighting")?.update());
    }
    update({start = 0, end = 0} = {}) {
        if (!this.isConnected) return;
        this.cue = screenCue(this.cues, start, end);
        this.querySelector("numa-story-time")?.showTime(this.cue);
        this.querySelector("numa-page-weather")?.showWeather(this.cue);
        this.room.querySelector("numa-lighting")?.update();
    }
}
customElements.define("numa-shared-moment", SharedMoment);

class AmbientLight extends HTMLElement {
    static observedAttributes = ["data-plan"];
    connectedCallback() {
        this.room = this.closest(".reading-room, .pair-reading");
        this.shared = this.room.classList.contains("pair-reading");
        this.events = new AbortController();
        const {signal} = this.events;
        this.room.addEventListener("numa-reader-page", () => this.update(), {signal});
        document.addEventListener("numa-lighting-change", e => this.update(e.detail?.preview), {signal});
        document.addEventListener("numa-reading-text-size", () => this.update(), {signal});
        matchMedia("(prefers-reduced-motion: reduce)").addEventListener("change", () => this.update(true), {signal});
        this.update(true);
    }
    disconnectedCallback() {
        this.events?.abort();
        cancelAnimationFrame(this.frame);
    }
    attributeChangedCallback() {
        this.cues = JSON.parse(this.dataset.plan ?? "[]");
        // A new turn replaces the passage within this same render batch.
        if (this.room) queueMicrotask(() => this.update());
    }
    update(preview = false) {
        if (!this.isConnected || !this.room) return;
        const options = document.documentElement.dataset;
        // Never anticipate the next spread. Shared screens use character
        // offsets, so reuse the exact cue selected by their own clock.
        const passage = this.room.querySelector("[data-paginate]");
        // A replaced column has no bounds until the pager finishes measuring
        // it. Hold the previous exposure instead of flashing white in between.
        if (passage && !passage.hasAttribute("data-sound-end") && this.cues?.length && !preview) return;
        this.cue = this.shared ? this.room.querySelector("numa-shared-moment")?.cue
            : screenCue(this.cues, Number(passage?.dataset.soundStart), Number(passage?.dataset.soundEnd));
        if (!this.shared) {
            this.room.querySelectorAll("numa-story-time").forEach(clock => clock.showTime(this.cue));
            this.room.querySelectorAll("numa-page-weather").forEach(weather => weather.showWeather(this.cue));
        }
        const amount = Number(options.intensity) / 100;
        this.hidden = !this.cue || options.lighting === "fixed" || !amount || options.contrast === "true";
        if (this.hidden) {
            cancelAnimationFrame(this.frame);
            this.current = this.target = null;
            return;
        }
        const next = atmosphere(this.cue, options, amount);
        const protect = options.protectcontrast !== "false";
        // Keep a fade in progress across repagination, audio ticks and
        // repeated cues. A reversal starts at the last displayed frame.
        const duration = preview || !this.current ? 0 :
            parseFloat(getComputedStyle(this).getPropertyValue("--ambient-fade")) * 1000;
        if (duration && this.target?.every((area, i) => area.every((c, j) => c === next[i][j]))) return;
        cancelAnimationFrame(this.frame);
        this.target = next;
        if (!duration) return this.paint(next, protect);
        const from = this.current;
        const start = performance.now();
        const step = now => {
            const t = Math.max(0, Math.min(1, (now - start) / duration));
            this.paint(blend(from, next, ease(t)), protect);
            if (t < 1) this.frame = requestAnimationFrame(step);
        };
        this.frame = requestAnimationFrame(step);
    }
    paint(frame, protect) {
        this.current = frame;
        const { stops, reversed, emphasis } = expose(frame, protect);
        this.toggleAttribute("data-reversed", reversed);
        if (this.dataset.emphasis !== emphasis) this.dataset.emphasis = emphasis;
        for (const [i, name] of ["wall", "window", "page"].entries()) {
            this.style.setProperty("--ambient-" + name, "rgb(" + stops[i].map(Math.round).join(" ") + ")");
        }
        if (!this.shared) this.room.style.setProperty("--footer-light", this.style.getPropertyValue("--ambient-page"));
    }
}
customElements.define("numa-lighting", AmbientLight);
