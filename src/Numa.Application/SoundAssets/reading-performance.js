// Silence analysis is playback-only. Keep the original performance intact
// for editorial review, variable speed, rereads and different neighbours.
const limits = (value, min, max) => Math.min(max, Math.max(min, value));
const frames = new WeakMap();

export function speechWindow(clip) {
    if (frames.has(clip)) return frames.get(clip);
    const raw = {offset:0, duration:clip.duration, lead:0, tail:0};
    if (!clip.sampleRate || !clip.numberOfChannels || !clip.length || !clip.getChannelData ||
        !Number.isFinite(clip.duration) || clip.duration < .14) return raw;
    const hop = Math.max(1, Math.round(clip.sampleRate * .005));
    const energy = new Float32Array(Math.ceil(clip.length / hop));
    let peak = 0;
    for (let channel = 0; channel < clip.numberOfChannels; channel++) {
        const samples = clip.getChannelData(channel);
        for (let i=0, block=0; i<samples.length; i+=hop,block++) {
            const end = Math.min(samples.length, i+hop);
            let sum = 0;
            for (let j=i; j<end; j++) sum += samples[j] ** 2;
            energy[block] = Math.max(energy[block], Math.sqrt(sum/(end-i)));
            peak = Math.max(peak,energy[block]);
        }
    }
    // A conservative threshold plus guards on both sides preserves quiet
    // consonants, breath and the decay of the last syllable. No internal cuts.
    const gate = Math.min(.0022, peak * .015);
    const first = energy.findIndex(x=>x>gate), last = energy.findLastIndex(x=>x>gate);
    if (peak < .0005 || first < 0 || last-first < 4) return raw;
    const start = first * hop / clip.sampleRate;
    const stop = Math.min(clip.duration, (last+1)*hop/clip.sampleRate);
    // Keep an audible intake or release even if quieter than the main
    // syllables. Require several consecutive frames to ignore single clicks.
    const breath = gate * .24;
    let before = first, after = last;
    for (let i=first-1; i>=Math.max(3,first-36); i--)
        if (energy[i]>breath && energy[i-1]>breath && energy[i-2]>breath) before=i-2;
    for (let i=last+1; i<=Math.min(energy.length-3,last+38); i++)
        if (energy[i]>breath && energy[i+1]>breath && energy[i+2]>breath) after=i+2;
    const offset = Math.max(0, before * hop / clip.sampleRate - .052);
    const end = Math.min(clip.duration, (after+1) * hop / clip.sampleRate + .068);
    const result = {offset, duration:end-offset, lead:start-offset, tail:end-stop};
    frames.set(clip,result);
    return result;
}

const cadence = /[.…?!。？！][”’"»』」)]*$/u;
const cutOff = /[—–-][”’"»』」)]*$/u;
const actorBeat = key => key ? ((parseInt(key.slice(-4),16) || 0) % 81 - 40) / 1000 : 0;

// Target silence between spoken sounds, including the safety margins retained
// by speechWindow. Negative values are allowed only between distinct actors.
export function turnInterval(last, next) {
    if (!last) return 0;
    const differentActors = last.profile.key && next.profile.key && last.profile.key !== next.profile.key;
    if (differentActors && next.line) {
        if (next.profile.delivery === "overlap") return -.125;
        if (next.profile.delivery === "interrupt" || cutOff.test(last.text)) return -.072;
    }
    // Let an emotional line settle before narration resumes. A continuation
    // or an attribution such as “she said” still belongs to the same breath.
    if (last.profile.key && !next.profile.key && cadence.test(last.text) && /^\p{Lu}/u.test(next.text) &&
        ["hesitate","exhausted","strain","indirect","embarrassed","measured"].includes(last.profile.delivery))
        return .39+actorBeat(last.profile.key);
    if (!next.line || next.line.continued) {
        if (cadence.test(last.text)) return .235;
        if (/[,;:、，；]$/u.test(last.text)) return .123;
        return .055;
    }
    if (last.profile.key && !next.profile.key && /^[a-z]/u.test(next.text)) return .13;
    // Give each actor a stable response rhythm across saves and chapters.
    const beat = actorBeat(next.profile.key);
    if (next.profile.delivery === "hesitate") return .46+beat;
    if (next.profile.delivery === "embarrassed") return .38+beat;
    if (next.profile.delivery === "exhausted") return .47+beat;
    if (/[.…]{2,}|…/u.test(last.text.slice(-5))) return .52;
    if (next.profile.delivery === "indirect") return .41+beat;
    if (next.profile.delivery === "measured") return .38+beat;
    if (differentActors) {
        if (["angry","authoritative","brisk"].includes(next.profile.delivery)) return .165+beat;
        return (/[?？][”’"»』」)]*$/u.test(last.text) ? .33 : .265)+beat;
    }
    if (cadence.test(last.text)) return last.profile.key === next.profile.key ? .35 : .29;
    return .14;
}

// Performance is inferred only from already delivered lines and the current
// words. Suspense in an unpublished choice or a later page has no effect.
// The axes represent activation, effort and confidence on independent scales.
const directions = {
    gentle:[-.22,0,.03], calm:[-.16,0,.18], measured:[-.12,0,.32], brisk:[.3,0,.27],
    firm:[.13,0,.6], authoritative:[.14,0,.92], lively:[.46,0,.28],
    embarrassed:[.22,.19,-.84], hesitate:[.08,.24,-.78], strain:[.26,.78,-.22],
    exhausted:[-.36,.94,-.35], angry:[.86,.13,.42], whisper:[-.37,.15,-.15],
    shout:[1,.18,.46], interrupt:[.62,0,.66], overlap:[.41,.06,.12], indirect:[-.19,.06,-.13]
};
const neutral = {energy:0, fatigue:0, confidence:0, pace:1, projection:1, pitch:0};
const takes = [[0,0,0],[-.26,.04,-.23],[.35,.02,.17],[.12,.1,-.44],[-.08,0,.43]];

export function scenePerformance() {
    const actors = new Map();
    let turn = 0;
    return ({profile, line, text}) => {
        if (!profile.key) return neutral;
        const prior = actors.get(profile.key);
        if (!line && prior) return prior;
        const [energy, fatigue, confidence] = directions[profile.delivery] ?? [0,0,0];
        const carry = prior ? .48 * Math.exp(-.32*(turn-prior.turn)) : 0;
        const blend = (name, value) => limits(value + (prior?.[name] ?? 0)*carry*(1-Math.abs(value)), -1, 1);
        const [attack, effort, resolve] = takes[profile.take] ?? takes[0];
        const intensity = blend("energy", energy + attack + (/[!！]/u.test(text) ? .12 : 0));
        const tired = blend("fatigue", fatigue + effort);
        const certainty = blend("confidence", confidence + resolve - (/…|\.\.\./u.test(text) ? .11 : 0));
        const state = {
            energy:intensity, fatigue:tired, confidence:certainty, turn:++turn,
            pace:limits(1 + .044*intensity - .046*tired + .018*certainty, .92, 1.07),
            projection:limits(1 + .052*intensity - .065*tired + .047*certainty, .85, 1.08),
            pitch:limits(.024*intensity - .023*tired - .022*certainty, -.048,.048)
        };
        actors.delete(profile.key);
        if (actors.size >= 24) actors.delete(actors.keys().next().value);
        actors.set(profile.key,state);
        return state;
    };
}
