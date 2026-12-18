// Each cue has its own envelope. The global limit also counts retiring tails.
export const maximumVoices = 10;
const lanes = {
    background: { limit: 2, level: [.19, .24], attack: [.85, 1.4], release: [1.15, 1.8] },
    effect: { limit: 1, level: [.32, .38], attack: [.035, .065], release: [.10, .18] }
};
function vary([lo, hi]) { return lo + (hi - lo) * Math.random(); }

// Fixed reflection times avoid pitch bends when a door opens or a listener
// crosses the threshold. Only the amount of reflected energy changes.
const reflections = [
    [.012, -.48], [.023, .34], [.049, -.29], [.084, .51]
];
const rooms = {
    open:   [4300, 0,    0,    0,    0],
    shelter:[5000, .032, .014, 0,    0],
    hall:   [4200, .046, .05,  .04,  .024],
    tile:   [6600, .074, .054, .018, 0],
    soft:   [1550, .029, .014, 0,    0],
    clinic: [5200, .051, .031, .011, 0],
    room:   [3300, .043, .027, .012, 0],
    tight:  [2400, .064, .027, .007, 0]
};

// Hold the gain through natural pauses so short exchanges and chunk boundaries
// cannot make the room swell between syllables. Keep the listener's faders intact.
export function underSpeech(param, when, active, level) {
    param.cancelScheduledValues(when);
    if (active) param.setTargetAtTime(level, when, .025);
    else param.setTargetAtTime(1, when + .23, .25);
}

// Listener-relative placement. Material presets are playback choices, not
// measurements of the story world. Leave the unannotated stereo mix intact.
const surfaces = {
    open: [3200, 0, 1], cloth: [3100, -6, .9], glass: [2200, -10, .78],
    wood: [1350, -16, .64], stone: [680, -24, .45], water: [520, -22, .58],
    shelter: [4200, -3, .88], roof: [1250, -12, .84], panel: [1900, -11, .75]
};
function move(param, value, when, duration) {
    if (duration === 0) { param.setValueAtTime(value, when); return; }
    if (param.cancelAndHoldAtTime) param.cancelAndHoldAtTime(when);
    else {
        const held = param.value;
        param.cancelScheduledValues(when);
        param.setValueAtTime(held, when);
    }
    param.linearRampToValueAtTime(value, when + duration);
}

function binaural(voice, pan, when, duration) {
    // Keep the source in the forward hemisphere. Distance and obstruction are
    // already applied upstream, so there is no second distance rolloff.
    // Keep an interpolated crossing in front of the head, even when both
    // endpoints are at full pan.
    const angle = pan * Math.PI * .42;
    move(voice.hrtf.positionX, Math.sin(angle), when, duration);
    move(voice.hrtf.positionZ, -Math.cos(angle), when, duration);
}

function output(voice, headphones, when, duration) {
    const enabled = headphones && voice.positioned;
    if (enabled && !voice.hrtf) {
        const ctx = voice.range.context;
        voice.hrtf = ctx.createPanner();
        voice.hrtf.panningModel = "HRTF";
        voice.hrtf.rolloffFactor = 0;
        voice.ears = ctx.createGain();
        voice.ears.gain.value = 0;
        voice.range.connect(voice.hrtf).connect(voice.ears).connect(voice.route);
        binaural(voice, voice.pan.pan.value, when, 0);
        if (voice.moveEnd > when) binaural(voice,voice.destination,when,voice.moveEnd-when);
    }
    move(voice.stereo.gain, enabled ? 0 : 1, when, duration);
    if (voice.ears) move(voice.ears.gain, enabled ? 1 : 0, when, duration);
}

function place(voice, position, when, duration = 0) {
    const pan = Number.isFinite(position?.pan) ? Math.min(1, Math.max(-1, position.pan)) : 0;
    const metres = Number.isFinite(position?.metres) ? Math.max(1, Math.min(10000,position.metres)) : 1;
    const [frequency, attenuation, level] = Object.hasOwn(surfaces,position?.material)
        ? surfaces[position.material] : surfaces.open;
    // At full pan, a stereo buffer can sum both channels onto one side.
    const spread = 1 + Math.sin(Math.abs(pan) * Math.PI / 2);
    const distance = level / (spread * (1 + .085 * (metres - 1)));
    voice.moveEnd = when + duration;
    voice.destination = pan;
    move(voice.pan.pan, pan, when, duration);
    if (voice.hrtf) binaural(voice, pan, when, duration);
    move(voice.range.gain, distance, when, duration);
    move(voice.filter.frequency, frequency, when, duration);
    move(voice.filter.gain, attenuation - Math.min(12, (metres - 1) * .1), when, duration);
}

function levelAt(voice, t) {
    if (t <= voice.start || t >= voice.end) return 0;
    if (voice.interrupted && t >= voice.interrupted.time)
        return voice.interrupted.level * (voice.end - t) / (voice.end - voice.interrupted.time);
    if (t < voice.attackEnd) return voice.level * (t - voice.start) / (voice.attackEnd - voice.start);
    if (t > voice.releaseStart) return voice.level * (voice.naturalEnd - t) / (voice.naturalEnd - voice.releaseStart);
    return voice.level;
}

// A short-block, frequency-weighted energy estimate works for both short taps
// and longer beds. Exclude long silences, rumble and DC from the target level.
const measurements = new WeakMap();
export function measure(buffer) {
    if (measurements.has(buffer)) return measurements.get(buffer);
    const block = Math.round(buffer.sampleRate * .04);
    const bands = new Float32Array(Math.ceil(buffer.length / block));
    const decay = Math.exp(-2 * Math.PI * 60 / buffer.sampleRate);
    let sum = 0, peak = 0;
    for (let ch = 0; ch < buffer.numberOfChannels; ch++) {
        const samples = buffer.getChannelData(ch);
        let last = samples[0], filtered = 0;
        for (let i=0; i<samples.length; i++) {
            const sample = samples[i], delta = sample - last;
            filtered = decay * filtered + delta;
            const weight = filtered + .45 * delta;
            bands[Math.floor(i/block)] += weight * weight;
            peak = Math.max(peak, Math.abs(sample));
            sum += sample * sample;
            last = sample;
        }
    }
    const rms = Math.sqrt(sum / Math.max(1, buffer.length * buffer.numberOfChannels));
    const gate = bands.reduce((a,b)=>Math.max(a,b),0) * .01;
    let active = 0, energy = 0;
    for (let i=0; i<bands.length; i++) {
        if (bands[i] <= gate) continue;
        active += Math.min(block, buffer.length - i * block);
        energy += bands[i];
    }
    const level = Math.sqrt(energy / Math.max(1, active * buffer.numberOfChannels));
    const stats = { level, rms, peak };
    measurements.set(buffer, stats);
    return stats;
}

function calibration(buffer, kind, key, external) {
    const { level, rms, peak } = measure(buffer);
    // Keep library previews attenuation-only. Preserve the low noise floor
    // of room tone and the impact of a sharp contact without hard clipping.
    if (external) return Math.min(1, .6 / (peak || 1e-8), .075 / (rms || 1e-8));
    const target = kind === "effect" ? .072 : /^(room|ventilation)\b/.test(key) ? .012 : .043;
    const gain = level < .002 ? 1 : Math.max(.54, Math.min(1.48, target / level));
    return Math.min(gain, 1 / (peak || 1e-8));
}

// The voice player and the scene player have separate clocks, destinations
// and volume controls. Each owns a copy of the same room reflection network.
export class RoomResponse {
    constructor(context, input, destination) {
        this.ctx = context;
        this.profile = "open";
        this.damping = context.createBiquadFilter();
        this.damping.type = "lowpass";
        this.damping.frequency.value = rooms.open[0];
        input.connect(this.damping);
        this.reflections = reflections.map(([time, pan]) => {
            const delay = context.createDelay(.1);
            delay.delayTime.value = time;
            const placement = context.createStereoPanner();
            placement.pan.value = pan;
            const amount = context.createGain();
            amount.gain.value = 0;
            this.damping.connect(delay).connect(placement).connect(amount).connect(destination);
            return amount.gain;
        });
    }

    room(profile, seconds = .55) {
        profile = Object.hasOwn(rooms,profile) ? profile : "open";
        if (profile === this.profile) return;
        this.profile = profile;
        const [cutoff, ...amounts] = rooms[profile], now = this.ctx.currentTime;
        move(this.damping.frequency, cutoff, now, seconds);
        this.reflections.forEach((tap,i) => move(tap, amounts[i], now, seconds));
    }
}

export class ReadingMix {
    constructor(context, volume) {
        this.ctx = context;
        this.voices = new Set();
        this.master = context.createGain();
        this.master.gain.value = Math.max(0, Math.min(1, volume));
        this.master.connect(context.destination);
        this.headroom = context.createGain();
        this.headroom.connect(this.master);
        this.roomTone = context.createGain();
        this.roomTone.connect(this.headroom);
        this.background = context.createGain();
        this.background.connect(this.roomTone);
        this.effects = context.createGain();
        this.effects.connect(this.headroom);
        this.bed = context.createGain();
        this.bed.connect(this.background);
        this.response = new RoomResponse(context,this.headroom,this.master);
    }

    get profile() { return this.response.profile; }
    room(profile,seconds) { this.response.room(profile,seconds); }

    setVolume(value) {
        this.master.gain.setTargetAtTime(Math.max(0, Math.min(1, value)), this.ctx.currentTime, .02);
    }

    hush(quiet) {
        if (this.quiet === quiet) return;
        this.quiet = quiet;
        move(this.roomTone.gain,quiet ? 0 : 1,this.ctx.currentTime,quiet ? .27 : .65);
    }

    setHeadphones(enabled) {
        this.headphones = enabled;
        for (const voice of this.voices)
            output(voice, enabled, this.ctx.currentTime, .08);
    }

    speech(active, quiet, when = this.ctx.currentTime) {
        underSpeech(this.background.gain, when, active, quiet ? .29 : .58);
        underSpeech(this.effects.gain, when, active, quiet ? .46 : .80);
    }

    // Wait for a retiring voice instead of cutting it mid-sample to make space.
    admissionDelay(kind, when = this.ctx.currentTime, key = kind) {
        const playing = [...this.voices].filter(v => v.start <= when && v.end > when);
        const wait = (voices, limit) => voices.length >= limit ? Math.min(...voices.map(v => v.end)) - when : 0;
        return Math.max(wait(playing, maximumVoices), wait(playing.filter(v => v.key === key), lanes[kind].limit));
    }

    balance(when) {
        // Even a full-scale peak on every source leaves 14% headroom. New
        // voices start at zero, so the mix can ease down during their attack.
        let total = 0, lastEffect = when;
        for (const voice of this.voices) {
            if (voice.start > when || voice.end <= when) continue;
            total += voice.level;
            if (voice.kind === "effect") lastEffect = Math.max(lastEffect, voice.end);
        }
        const scale = total > .86 ? .86 / total : 1;
        this.headroom.gain.cancelScheduledValues(when);
        this.headroom.gain.setTargetAtTime(scale, when, scale < this.headroom.gain.value ? .004 : .14);
        this.bed.gain.cancelScheduledValues(when);
        if (lastEffect > when) this.bed.gain.setTargetAtTime(.68, when, .035);
        this.bed.gain.setTargetAtTime(1, lastEffect, .18);
    }

    adjust(key, gain) {
        for (const voice of this.voices)
            if (voice.key === key && !voice.interrupted)
                voice.trim.gain.setTargetAtTime(gain, this.ctx.currentTime, .35);
    }

    reposition(key, space) {
        for (const voice of this.voices) {
            if (voice.key !== key || voice.interrupted) continue;
            voice.positioned = !!space?.from;
            output(voice, this.headphones, this.ctx.currentTime, .15);
            place(voice, space?.to ?? space?.from, this.ctx.currentTime, .85);
        }
    }

    start(buffer, kind, when = this.ctx.currentTime, external = false, key = kind, gain = 1, space,
        { steady = false, texture = false, crisp = false, offset = 0, intensity = 1, rate = 1 } = {}) {
        if (this.admissionDelay(kind, when, key) > 0) return null;
        const lane = lanes[kind];
        const level = (steady ? (lane.level[0] + lane.level[1]) / 2 : vary(lane.level)) *
            intensity * calibration(buffer,kind,key,external);
        const duration = (buffer.duration - offset) / rate;
        const crossfade = texture ? Math.min(duration * .35, 3.4) : Math.min(duration * .25, 1.2);
        const attack = steady ? crossfade : Math.min(duration * .27, crisp ? .003 : vary(lane.attack));
        const release = steady ? crossfade : Math.min(duration * .37, crisp ? .012 : vary(lane.release));
        const end = when + duration;
        const source = this.ctx.createBufferSource();
        source.playbackRate.value = rate;
        const envelope = this.ctx.createGain();
        const trim = this.ctx.createGain();
        trim.gain.value = gain;
        const pan = this.ctx.createStereoPanner();
        const stereo = this.ctx.createGain();
        const route = steady ? this.background : kind === "background" ? this.bed : this.effects;
        const range = this.ctx.createGain();
        const filter = this.ctx.createBiquadFilter();
        filter.type = "highshelf";
        const voice = { source, envelope, trim, pan, stereo, range, route, positioned:!!space?.from,
            filter, kind, level, key, steady, crisp, start: when, attackEnd: when + attack,
            releaseStart: end - release, end, naturalEnd: end };
        output(voice, this.headphones, when, 0);
        place(voice, space?.from, when);
        if (space?.to) place(voice, space.to, when + attack * .65, Math.min(4, duration * .58));
        source.buffer = buffer;
        envelope.gain.setValueAtTime(0, when);
        envelope.gain.linearRampToValueAtTime(level, voice.attackEnd);
        envelope.gain.setValueAtTime(level, voice.releaseStart);
        envelope.gain.linearRampToValueAtTime(0, end);
        source.connect(envelope).connect(trim).connect(filter).connect(range).connect(pan).connect(stereo).connect(route);
        this.voices.add(voice);
        this.balance(when);
        source.onended = () => {
            this.voices.delete(voice);
            this.balance(this.ctx.currentTime);
            source.disconnect();
            envelope.disconnect();
            trim.disconnect();
            pan.disconnect();
            range.disconnect();
            filter.disconnect();
            stereo.disconnect();
            voice.hrtf?.disconnect();
            voice.ears?.disconnect();
        };
        source.start(when,offset);
        return voice;
    }

    release(reason, when = this.ctx.currentTime, key) {
        if (!key && (reason === "mute" || reason === "leave")) this.room("open",.025);
        let longest = 0;
        for (const voice of this.voices) {
            if (voice.end <= when || key && voice.key !== key) continue;
            const duration = reason === "mute" || voice.crisp ? .035 : reason === "leave" ? .075 :
                voice.kind === "background" ? vary([2.2, 3.2]) : vary([.35, .6]);
            const end = Math.min(when + duration, voice.end);
            longest = Math.max(longest, end - when);
            if (end === voice.end && (voice.interrupted || when >= voice.releaseStart)) continue;
            // cancelScheduledValues alone can reset an in-progress linear ramp. Explicitly
            // hold its instantaneous amplitude before starting a new release, also in Firefox.
            const level = levelAt(voice, when);
            voice.envelope.gain.cancelScheduledValues(when);
            voice.envelope.gain.linearRampToValueAtTime(level, when);
            voice.envelope.gain.linearRampToValueAtTime(0, end);
            voice.interrupted = { time: when, level };
            voice.end = end;
            voice.source.stop(end);
        }
        this.balance(when);
        return longest;
    }
}
