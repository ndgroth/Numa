// A theme keeps its contour across locations. The mode colours its intervals
// and the result of a choice changes the accompaniment and response.
const modes = {
    still:   [0,2, 4,7, 9,12,14],
    warm:    [0,4, 7,9,11,12,16],
    wistful: [0,3, 5,7,10,12,15],
    uneasy:  [0,2, 3,7, 8,12,14],
    urgent:  [0,3, 5,6, 7,12,15]
};
const themes = [
    [0,2,1,3,2,0], [1,3,2,0,1,2], [3,0,2,1,4,3], [2,0,3,4,1,0],
    [0,4,3,2,1,3], [0,1,3,2,3,0], [2,1,4,3,0,1], [1,2,0,1,3,2]
];
const rhythms = [
    [0,1.5,2,4,5,6.5], [0,1,2.5,4,5.5,7], [0,2,3,4.5,6,6.5]
];
const parts = {
    felt:   [0,1,.36,.18,.09,.062,.032,.016,.009],
    hammer: [0,0,.1,.4,.25,.16,.11,.08,.05,.04,.018],
    bow:    [0,1,.42,.25,.19,.085,.064,.05,.025,.018,.009,.006],
    glass:  [0,1,0,.15,0,.029]
};
const clamp = (n, high) => Number.isFinite(n) ? Math.min(high,Math.max(0,n)) : 0;

// Offset, duration, root notes. One local MP3 keeps startup and memory
// bounded across instruments. Section lengths match chamber-samples.py.
const bank = {
    felt: [0,4,[52,57,62,67,72]],
    bow: [20,7.25,[35,41,47,53,59]],
    glass: [56.25,8.75,[66,72]],
    drum: [73.75,1,[38]]
};

export class InstrumentalScore {
    constructor(context) {
        this.ctx = context;
        this.out = context.createGain();
        this.out.gain.value = .35;
        this.speechGain = context.createGain();
        this.speechGain.connect(this.out).connect(context.destination);
        this.notes = new Set();
        this.buses = new Set();
        this.beat = 0;
        this.waves = {};
        for (const [instrument, strengths] of Object.entries(parts))
            this.waves[instrument] = context.createPeriodicWave(new Float32Array(strengths.length),Float32Array.from(strengths));
    }

    volume(value) { this.out.gain.setTargetAtTime(clamp(value,1),this.ctx.currentTime,.08); }

    prepare() {
        if (globalThis.navigator?.connection?.saveData) return;
        if (this.loading) return this.loading;
        this.controller = new AbortController();
        const signal = AbortSignal.any([this.controller.signal,AbortSignal.timeout(8000)]);
        this.loading = (async () => {
            try {
                const response = await fetch("/sound-library/numa-chamber-v1.mp3", {signal});
                if (!response.ok || Number(response.headers.get("content-length")) > 1024*1024) return;
                const bytes = await response.arrayBuffer();
                if (signal.aborted || bytes.byteLength > 1024*1024) return;
                const clips = await this.ctx.decodeAudioData(bytes);
                if (!signal.aborted && Math.abs(clips.duration-74.75)<.05) this.samples = clips;
            } catch { /* Continue with local synthesis. */ }
        })();
        return this.loading;
    }

    dispose() {
        this.controller?.abort();
        this.samples = undefined;
        this.stop();
    }

    // Only the active, disclosed dialogue voice can introduce a countertheme.
    // No cast IDs, names or cues for a future speaker are supplied.
    speaker(key) {
        if (!this.cue || !/^[0-9a-f]{24}$/i.test(key ?? "")) return;
        const id = parseInt(key.slice(0,8),16);
        const t = this.ctx.currentTime;
        if (t < (this.responseUntil ?? 0) + (id===this.lastSpeaker ? 18 : 0)) return;
        const step = this.beat % 32;
        if (step>=20 || step>=8 && step<12) return;
        this.lastSpeaker = id;
        this.responseUntil = t + 9;
        const scale = modes[this.cue.mood];
        const root = 54 + this.cue.motif%8;
        const shape = themes[id % themes.length];
        const voice = id%3===0 ? "glass" : "felt";
        const beat = 60/(52+44*this.cue.tension);
        const start = Math.max(this.next,t+.04);
        this.note(voice,root+scale[shape[0]],start,beat*1.6,.026,.046,.26);
        this.note("felt",root+scale[shape[1]],start+beat*(id%2 ? .5 : 1),beat*1.5,.018,.02,.22);
    }

    // At a long decision the last chord dies naturally. Turning the page or
    // carrying on speaking cues the next phrase without looping over the wait.
    activity() {
        this.until = this.ctx.currentTime + 48;
        if (!this.cue || this.timer !== undefined) return;
        this.next = this.ctx.currentTime + .025;
        this.schedule();
        this.timer = setInterval(()=>this.schedule(),180);
    }

    follow(cue) {
        if (!cue || !Object.hasOwn(modes,cue.mood)) return this.stop(1.4);
        const key = [cue.motif,cue.colour,cue.mood,cue.tension].join("/");
        const variation = Math.trunc(clamp(cue.variation,16));
        const movement = Math.trunc(clamp(cue.movement,255));
        if (key === this.key) {
            if (variation) this.cue.variation = variation;
            this.cue.movement = movement;
            this.activity();
            return;
        }
        const same = this.cue?.motif === cue.motif;
        const urgentEntry = cue.mood==="urgent" && this.cue?.mood!=="urgent";
        const beat = same && !urgentEntry ? this.beat : 0;
        const response = variation || (same ? this.cue.variation : 0);
        const now = this.ctx.currentTime;
        this.stop(2.2);
        this.key = key;
        this.cue = { motif:Math.trunc(clamp(cue.motif,255)), colour:Math.trunc(clamp(cue.colour,255)),
            mood:cue.mood, tension:clamp(cue.tension,1), variation:response, movement };
        if (!same) this.lastSpeaker = undefined;
        this.beat = beat;
        this.entrance = true;
        this.bus = this.ctx.createGain();
        this.bus.gain.setValueAtTime(0,now);
        this.bus.gain.linearRampToValueAtTime(1,now+1.4);
        this.bus.connect(this.speechGain);
        this.buses.add(this.bus);
        this.activity();
    }

    schedule() {
        if (!this.cue) return;
        const {motif,colour,mood,tension,variation,movement} = this.cue;
        const pulse = 60/(52+44*tension);
        const root = 42 + (motif % 8);
        const scale = modes[mood], theme = themes[motif % themes.length];
        const now = this.ctx.currentTime;
        if (this.next<now) this.next = now + .02;
        while(this.next < now+.46) {
            const step = this.beat % 32, cycle = Math.floor(this.beat / 32);
            const answer = step >= 12;
            const phrase = step - (answer ? 12 : 0);
            const inversion = (cycle + variation + movement) % 4;
            if (this.next > this.until && step % 4 === 0) {
                clearInterval(this.timer);
                this.timer = undefined;
                this.beat = (cycle+1)*32;
                return;
            }
            // Two phrases with a breath between them. The final eight beats
            // and occasional entire answers are rests, even under narration.
            if (phrase < 8 && !(answer && tension < .5 && inversion === 2)) {
                const at = this.next;
                const third = ["warm","still"].includes(mood) ? 4 : 3;
                // A resolved turn can voice the tonic over its fifth, third
                // or relative bass, keeping the melody recognizable.
                const basses = [0,-5,third-12,third-7];
                const bass = root + (answer ? basses[(inversion+1)%4] :
                    variation ? basses[Math.floor((variation-1)/4)] : 0);
                if (phrase % 4 === 0 || this.entrance) {
                    const base = phrase < 4 ? bass : root - 5;
                    const chord = phrase < 4 ? 7 : third+5;
                    const length = Math.min(4.85, 8.6 - phrase)*pulse;
                    this.note("bow",base,at,length,.047,.57,-.25,-3);
                    this.note("bow",base+chord,at+.049,length*.94,.032,.69,.32,4);
                    if (phrase===0 && (answer || ((movement+colour) % 2===1)))
                        this.note("glass",root+24,at+.1,length*1.25,.012,1.1,.42,3);
                }
                const rhythm = rhythms[(motif + (answer ? inversion+1 : 0)) % rhythms.length];
                const index = rhythm.indexOf(phrase);
                if (index >= 0 && !(answer && index === 1 && tension < .6)) {
                    const degree = answer && index >= 3 ? [3,2,inversion % 2][index-3] : theme[index];
                    const pitch = root + 12 + scale[degree];
                    const accent = index === 0 || index === 3 ? 1 : .73;
                    const pedal = (index===5 ? 2.7 : 2.15)*pulse;
                    this.note("felt",pitch,at,pedal,.067*accent,.013,-.09);
                    if (!this.samples)
                        this.note("hammer",pitch,at,.21,(.008+(colour%6)*.0015)*accent,.006,-.08,6);
                    if (answer && index===2 && movement%3===1)
                        this.note("bow",root+scale[degree],at+.06,pedal*1.35,.028,.48,.21,2);
                }
                if (tension > .55 && (phrase===0 || phrase===3.5 || tension>.82 && phrase===6)) {
                    this.note("drum",root-6,at,.47,.057*tension,.012,.08);
                }
            }
            this.entrance = false;
            this.next += pulse/2;
            this.beat += .5;
        }
    }

    note(instrument,midi,at,length,level,attack,pan,detune=0) {
        if (this.notes.size >= 32) return;
        const sample = this.samples && bank[instrument];
        const voice = sample ? this.ctx.createBufferSource() : this.ctx.createOscillator();
        const gain = this.ctx.createGain(), place = this.ctx.createStereoPanner();
        const hz = 440*Math.pow(2,(midi-69)/12);
        let offset;
        if (sample) {
            const [begin,duration,notes] = sample;
            const root = notes.reduce((a,b)=>Math.abs(a-midi) <= Math.abs(b-midi) ? a : b);
            offset = begin + notes.indexOf(root)*duration;
            voice.buffer = this.samples;
            voice.playbackRate.value = 2**((midi-root+detune/100)/12);
            length = Math.min(length, (duration-.08)/voice.playbackRate.value);
            if (instrument==="felt" || instrument==="drum") attack=.004;
            else level *= 1.24;
        } else if (instrument === "drum") {
            voice.frequency.setValueAtTime(hz*2.7,at);
            voice.frequency.exponentialRampToValueAtTime(hz,at+.095);
        } else {
            voice.setPeriodicWave(this.waves[instrument]);
            voice.frequency.value = hz;
            voice.detune.setValueAtTime(detune, at);
            if (instrument === "bow") {
                voice.detune.linearRampToValueAtTime(-detune,at+length*.59);
                voice.detune.linearRampToValueAtTime(detune,at+length);
            }
        }
        attack = Math.min(attack,length*.36);
        gain.gain.setValueAtTime(0,at);
        gain.gain.linearRampToValueAtTime(level,at+attack);
        const sustained = instrument === "bow" || instrument === "glass";
        const middle = at + length * (sustained ? .73 : .45);
        gain.gain.exponentialRampToValueAtTime(level*(sustained ? .73 : .25),middle);
        gain.gain.exponentialRampToValueAtTime(.00001,at+length);
        const bus = this.bus;
        place.pan.value = pan;
        voice.connect(gain).connect(place).connect(bus);
        const entry = {voice,bus,instrument,end:at+length+.02};
        this.notes.add(entry);
        voice.onended = () => {
            voice.disconnect();
            gain.disconnect();
            place.disconnect();
            this.notes.delete(entry);
            if (bus!==this.bus) this.prune(bus);
        };
        if (sample) voice.start(at,offset);
        else voice.start(at);
        voice.stop(entry.end);
    }

    prune(bus) {
        if (![...this.notes].some(n=>n.bus===bus)) {
            bus.disconnect();
            this.buses.delete(bus);
        }
    }

    stop(seconds=.12) {
        clearInterval(this.timer);
        this.timer = undefined;
        const now = this.ctx.currentTime;
        // A stop or mute applies to every retiring tail, including a phrase
        // that was already fading from a previous page.
        for (const bus of this.buses) {
            if (bus.retiringAt <= now+seconds) continue;
            bus.retiringAt = now+seconds;
            if (bus.gain.cancelAndHoldAtTime) bus.gain.cancelAndHoldAtTime(now);
            else {
                const held = bus.gain.value;
                bus.gain.cancelScheduledValues(now);
                bus.gain.setValueAtTime(held,now);
            }
            bus.gain.linearRampToValueAtTime(0,now+seconds);
            for (const n of this.notes) if (n.bus === bus && n.end > now+seconds+.02)
                n.voice.stop(now+seconds+.02);
            this.prune(bus);
        }
        this.bus = this.cue = this.key = undefined;
    }
}
