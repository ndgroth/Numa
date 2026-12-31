// Each cue has its own envelope. The global limit also counts retiring tails.
export const maximumVoices = 20;
export const maximumParts = 32;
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
// The recording supplies the main floor colour. A light high shelf sits
// alongside the existing screen (wall, glass, door) and room response.
const floorShelf = {stone:.6, marble:1.2, tile:1, wood:-1.5, carpet:-4, neutral:0, concrete:-.5, gravel:.35};

function trackSpace(space, part) {
    if (!part) return space;
    return {
        from:{...space?.from,pan:part.pan,metres:part.distance},
        to:{...(space?.to ?? space?.from),pan:part.toPan,metres:part.toDistance}
    };
}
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
    const near = voice.part ? .3 : 1;
    const metres = Number.isFinite(position?.metres) ? Math.max(near, Math.min(10000,position.metres)) : 1;
    const [frequency, attenuation, level] = Object.hasOwn(surfaces,position?.material)
        ? surfaces[position.material] : surfaces.open;
    // At full pan, a stereo buffer can sum both channels onto one side.
    const spread = 1 + Math.sin(Math.abs(pan) * Math.PI / 2);
    const distance = level / (spread * (1 + .085 * (metres - near)));
    voice.moveEnd = when + duration;
    voice.destination = pan;
    move(voice.pan.pan, pan, when, duration);
    if (voice.hrtf) binaural(voice, pan, when, duration);
    move(voice.range.gain, distance, when, duration);
    move(voice.filter.frequency, frequency, when, duration);
    const floor = voice.part ? floorShelf[voice.part.material] ?? 0 : 0;
    move(voice.filter.gain, attenuation + floor + voice.tone - Math.min(12, (metres - near) * .1), when, duration);
}

function levelAt(voice, t) {
    if (t <= voice.start || t >= voice.end) return 0;
    if (voice.interrupted && t >= voice.interrupted.time) {
        const {time,level,crossfade} = voice.interrupted;
        const elapsed = (t-time)/(voice.end-time);
        return level * (crossfade ? Math.cos(Math.PI*.5*elapsed) : 1-elapsed);
    }
    if (t < voice.attackEnd) {
        const x = (t-voice.start)/(voice.attackEnd-voice.start);
        return voice.level * (voice.loop ? Math.sin(Math.PI*.5*x) : x);
    }
    if (!voice.loop && t > voice.releaseStart) return voice.level * (voice.naturalEnd - t) / (voice.naturalEnd - voice.releaseStart);
    return voice.level;
}

// Keep a gapless native loop running on the audio thread even if a tab is
// throttled, the next MP3 stalls, or the next voice cannot yet be admitted.
// The last sample blends into head[n-1], then the loop resumes at head[n].
const loopBuffers = new WeakMap();
function joinedBuffer(ctx, original, dedicatedLoop) {
    if (loopBuffers.has(original)) return loopBuffers.get(original);
    const n = Math.min(Math.floor(original.length*.2), Math.round(original.sampleRate*2.8));
    // A long stereo bed can occupy hundreds of MiB. If it was decoded only
    // for looping and bypassed the clip cache, blend its tail in place.
    const buffer = dedicatedLoop ? original : ctx.createBuffer(original.numberOfChannels,original.length,original.sampleRate);
    const start = original.length-n;
    let peak = measure(original).peak;
    for (let ch=0; ch<original.numberOfChannels; ch++) {
        const data = buffer.getChannelData(ch);
        if (buffer !== original) data.set(original.getChannelData(ch));
        // Account for correlated components such as a persistent motor hum.
        let dot=0, head=0, tail=0;
        for (let i=0; i<n; i++) {
            dot += data[i]*data[start+i];
            head += data[i]**2;
            tail += data[start+i]**2;
        }
        const correlation = Math.max(-.5, Math.min(1,dot / Math.sqrt(head*tail || 1)));
        for (let i=0; i<n; i++) {
            const phase = Math.PI*.5*i/Math.max(1,n-1);
            const a = Math.cos(phase), b = Math.sin(phase);
            data[start+i] = (a*data[start+i]+b*data[i]) / Math.sqrt(1+2*correlation*a*b);
            peak = Math.max(peak,Math.abs(data[start+i]));
        }
    }
    const joined = {buffer,peak,loopStart:n/original.sampleRate};
    loopBuffers.set(original,joined);
    return joined;
}

// Slow, independent changes in level keep the bed stable while nearer
// textures come forward and recede. The source, room and listener trims use
// separate nodes, so neither repositioning nor a slider resets these ramps.
function atmosphereMotion(ctx, role, floor, when, duration) {
    if (!role || !(floor < 1)) return null;
    const motion = ctx.createGain();
    const low = Math.max(role === "bed" ? .82 : .4, floor);
    const span = role === "bed" ? [11,23] : [4,13];
    let up = Math.random() < .5;
    motion.gain.setValueAtTime(vary([low,1]),when);
    for (let t = 0; t < Math.min(320,duration); t += vary(span)) {
        const mid = (low+1)/2;
        motion.gain.setTargetAtTime(vary(up ? [mid,1] : [low,mid]),when+t,vary(span)/3);
        up = !up;
    }
    return motion;
}

// Matched sine/cosine ramps maintain power across independent recordings.
// Small linear segments remain cancellable on mute or a narrated scene cut.
function loopRamp(param, start, duration, level, incoming) {
    for (let i=0;i<=48;i++) {
        const angle = Math.PI*.5*i/48;
        const value = level * (incoming ? Math.sin(angle) : Math.cos(angle));
        if (i===0) param.setValueAtTime(value,start);
        else param.linearRampToValueAtTime(value,start+duration*i/48);
    }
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
    // The continuous TV bed uses only bundled air or its approved recording.
    // Match quiet takes before the edition trim, speaker level and dialogue ducking.
    if (kind === "background" && key === "room:continuous" && rms >= .001)
        return Math.min(12, .5 / peak, .075 / Math.max(level, rms));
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
    constructor(context, volume, {ambientLevel = 1, effectLevel = 1} = {}) {
        this.ctx = context;
        this.voices = new Set();
        this.master = context.createGain();
        this.master.gain.value = Math.max(0, Math.min(1, volume));
        this.master.connect(context.destination);
        this.headroom = context.createGain();
        this.headroom.connect(this.master);
        this.roomTone = context.createGain();
        this.roomTone.connect(this.headroom);
        // Keep the listener's trims separate from the automatic gain envelopes.
        // The end of a line or an authored silence must never reset a slider.
        this.ambientLevel = ambientLevel;
        this.effectLevel = effectLevel;
        this.ambientTrim = context.createGain();
        this.ambientTrim.gain.value = ambientLevel;
        this.ambientTrim.connect(this.roomTone);
        this.effectTrim = context.createGain();
        this.effectTrim.gain.value = effectLevel;
        this.effectTrim.connect(this.headroom);
        this.background = context.createGain();
        this.background.connect(this.ambientTrim);
        this.effects = context.createGain();
        this.effects.connect(this.effectTrim);
        this.bed = context.createGain();
        this.bed.connect(this.background);
        this.response = new RoomResponse(context,this.headroom,this.master);
    }

    get profile() { return this.response.profile; }
    room(profile,seconds) { this.response.room(profile,seconds); }

    setVolume(value) {
        this.master.gain.setTargetAtTime(Math.max(0, Math.min(1, value)), this.ctx.currentTime, .02);
    }

    setBalance({ambientLevel, effectLevel}) {
        this.ambientLevel = ambientLevel;
        this.effectLevel = effectLevel;
        this.ambientTrim.gain.setTargetAtTime(ambientLevel, this.ctx.currentTime, .02);
        this.effectTrim.gain.setTargetAtTime(effectLevel, this.ctx.currentTime, .02);
        this.balance(this.ctx.currentTime);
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

    speech(active, quiet, when = this.ctx.currentTime, factor = 1) {
        underSpeech(this.background.gain, when, active, factor * (quiet ? .29 : .58));
        underSpeech(this.effects.gain, when, active, factor * (quiet ? .46 : .80));
    }

    // Wait for a retiring voice instead of cutting it mid-sample to make space.
    admissionDelay(kind, when = this.ctx.currentTime, key = kind, until = when, proposed = []) {
        // Only a start can increase simultaneous playback. Inspect the active
        // set then each start inside [when,until), including scheduled steps.
        const overlap = [...this.voices,...proposed].filter(v => v.start < v.end &&
            v.end > when && (v.start <= when || v.start < until));
        const wait = (voices, limit) => {
            if (voices.length < limit) return 0;
            const starts = new Set([when]);
            for (const v of voices) if (v.start > when) starts.add(v.start);
            for (const at of starts) {
                const active = voices.filter(v => v.start <= at && v.end > at);
                if (active.length >= limit) return Math.min(.25, Math.min(...active.map(v => v.end)) - when);
            }
            return 0;
        };
        return Math.max(wait(overlap, maximumVoices), wait(overlap.filter(v => v.key === key), lanes[kind].limit));
    }

    canSchedule(parts) {
        // Reserve the entire performance before starting even one walker.
        let count = parts.length;
        for (const voice of this.voices)
            if (voice.part && voice.start < voice.end && voice.end > this.ctx.currentTime) count++;
        if (count > maximumParts) return false;
        return parts.every((p,i) => !this.admissionDelay("effect",p.start,p.key,p.end,parts.slice(0,i)));
    }

    balance(when) {
        this.balanceAt(when);
        // Reinstall any scheduled headroom changes cancelled by this update.
        const queued = new Set();
        for (const voice of this.voices)
            if (voice.part && voice.start > when && voice.start < voice.end) queued.add(voice.start);
        for (const start of [...queued].sort((a,b)=>a-b)) this.balanceAt(start);
    }

    balanceAt(when) {
        // Even a full-scale peak on every source leaves 14% headroom. New
        // voices start at zero, so the mix can ease down during their attack.
        let total = 0, lastEffect = when;
        for (const voice of this.voices) {
            if (voice.start > when || voice.end <= when) continue;
            // Muted effects keep their timing but cannot lower an audible bed.
            if (voice.kind === "effect") {
                total += voice.level * this.effectLevel;
                if (this.effectLevel > 0) lastEffect = Math.max(lastEffect, voice.end);
            } else total += voice.level * (voice.peak ?? 1) * this.ambientLevel;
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
            if (voice.owner === key && !voice.interrupted)
                voice.trim.gain.setTargetAtTime(gain * (voice.part?.gain ?? 1), this.ctx.currentTime, .35);
    }

    reposition(key, space) {
        for (const voice of this.voices) {
            if (voice.owner !== key || voice.interrupted) continue;
            const route = trackSpace(space,voice.part);
            voice.positioned = !!route?.from;
            output(voice, this.headphones, this.ctx.currentTime, .15);
            if (voice.part) {
                const now = this.ctx.currentTime;
                if (now < voice.start) place(voice,route.from,voice.start);
                const at = Math.max(now,voice.start);
                place(voice,route.to,at,Math.max(0,voice.end-at));
            } else place(voice, route?.to ?? route?.from, this.ctx.currentTime, .85);
        }
    }

    start(buffer, kind, when = this.ctx.currentTime, external = false, key = kind, gain = 1, space,
        { steady = false, texture = false, crisp = false, offset = 0, intensity = 1, rate = 1,
          loop = false, dedicatedLoop = false, previous = null, part = null, owner = key, until = Infinity,
          soundscape = null, tone = 0, floor = 1 } = {}) {
        if (loop && this.admissionDelay(kind,when,key,Infinity)>0) return null;
        // Preparing a long recording can take many audio frames. Read the
        // clock afterwards so both envelopes start on the same live sample.
        const joined = loop ? joinedBuffer(this.ctx,buffer,dedicatedLoop) : null;
        if (loop) when = Math.max(when,this.ctx.currentTime);
        const end = Math.min(until,when + (buffer.duration - offset) / rate);
        if (!loop && this.admissionDelay(kind,when,key,end)>0) return null;
        const lane = lanes[kind];
        const level = (steady || loop ? (lane.level[0] + lane.level[1]) / 2 : vary(lane.level)) *
            intensity * calibration(buffer,kind,key,external);
        const duration = end - when;
        const crossfade = loop ? Math.min(duration*.24, duration>=22 ? 3.2 : 1.6) :
            texture ? Math.min(duration * .35, 3.4) : Math.min(duration * .25, 1.2);
        const handoff = loop && previous?.loop && previous.end === Infinity;
        // A page can change both the key and recording. Native loops can wrap
        // during the transition, even when the new sample is very short.
        const detail = soundscape === "detail";
        const attack = handoff ? Math.max(1.6,Math.min(crossfade,previous.fade)) :
            loop ? Math.min(1.35,crossfade) : steady ? crossfade :
                Math.min(duration * .27, crisp ? .003 : detail ? vary([.025,.12]) : vary(lane.attack));
        const release = loop || steady ? crossfade :
            Math.min(duration * .37, crisp ? .012 : detail ? vary([.16,.35]) : vary(lane.release));
        const source = this.ctx.createBufferSource();
        source.playbackRate.value = rate;
        const envelope = this.ctx.createGain();
        const trim = this.ctx.createGain();
        trim.gain.value = gain * (part?.gain ?? 1);
        const motion = loop ? atmosphereMotion(this.ctx,soundscape,floor,when,duration) : null;
        const pan = this.ctx.createStereoPanner();
        const stereo = this.ctx.createGain();
        const route = steady ? this.background : kind === "background" ? this.bed : this.effects;
        const range = this.ctx.createGain();
        const filter = this.ctx.createBiquadFilter();
        filter.type = "highshelf";
        space = trackSpace(space,part);
        const voice = { source, envelope, trim, pan, stereo, range, route, owner, part, positioned:!!space?.from,
            filter, kind, level, key, steady, crisp, tone, motion, start: when, attackEnd: when + attack,
            releaseStart: end - release, end:loop ? Infinity : end, naturalEnd: end, loop, fade:crossfade };
        output(voice, this.headphones, when, 0);
        place(voice, space?.from, when);
        if (space?.to) place(voice, space.to, when + attack * .65, part ? duration - attack * .65 : Math.min(4, duration * .58));
        if (loop) {
            source.buffer = joined.buffer;
            voice.peak = joined.peak;
            source.loop = true;
            source.loopStart = joined.loopStart;
            source.loopEnd = buffer.duration;
            loopRamp(envelope.gain,when,attack,level,true);
            if (handoff) {
                // A second turn may arrive during the attack. Cancel the rest
                // of that ramp and fade from its current level, never full gain.
                const held = levelAt(previous,when);
                previous.envelope.gain.cancelScheduledValues(when);
                previous.envelope.gain.linearRampToValueAtTime(held,when);
                previous.interrupted = {time:when,level:held,crossfade:true};
                previous.end = when+attack;
                loopRamp(previous.envelope.gain,when,attack,held,false);
                previous.source.stop(previous.end);
            }
        } else {
            source.buffer = buffer;
            envelope.gain.setValueAtTime(0, when);
            envelope.gain.linearRampToValueAtTime(level, voice.attackEnd);
            envelope.gain.setValueAtTime(level, voice.releaseStart);
            envelope.gain.linearRampToValueAtTime(0, end);
        }
        source.connect(envelope).connect(trim);
        if (motion) trim.connect(motion).connect(filter);
        else trim.connect(filter);
        filter.connect(range).connect(pan).connect(stereo).connect(route);
        this.voices.add(voice);
        this.balance(when);
        source.onended = () => {
            this.voices.delete(voice);
            this.balance(this.ctx.currentTime);
            source.disconnect();
            envelope.disconnect();
            trim.disconnect();
            motion?.disconnect();
            pan.disconnect();
            range.disconnect();
            filter.disconnect();
            stereo.disconnect();
            voice.hrtf?.disconnect();
            voice.ears?.disconnect();
        };
        source.start(when,offset);
        if (end === until) source.stop(end);
        return voice;
    }

    release(reason, when = this.ctx.currentTime, key) {
        if (!key && (reason === "mute" || reason === "leave")) this.room("open",.025);
        let longest = 0;
        for (const voice of this.voices) {
            if (voice.end <= when || key && voice.owner !== key) continue;
            const duration = reason === "mute" ? .035 : reason === "leave" ? .075 : reason === "cut" ? .24 :
                voice.kind === "background" ? vary([2.2, 3.2]) : voice.crisp ? .22 : vary([.35, .6]);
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
