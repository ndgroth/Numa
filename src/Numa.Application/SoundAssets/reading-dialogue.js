import { RoomResponse } from "./reading-mix.js?v=10";

// Only the narration already read in this performance and the active
// display label can establish a position. Never attach these facts to TTS.
const uncertain = /\b(?:if|might|would|could have|wish(?:ed)?|not|never|remember\w*|imagined|recalled|supposed|dream\w*|used to|thought of|didn['’]t)\b/i;
const ended = /\b(?:hung up|ended the call|call ended|line went dead|put (?:the )?phone down|rang off)\b/i;
const broadcast = /^(?:house|house system|the house system|announcement|intercom|loudspeaker|public address system)$/i;
const speakerVoice = /\b(?:over|through|from) (?:the |a )?(?:intercom|speaker grille|loudspeaker|ceiling speaker|wall speaker)\b/i;
const phoneVoice = /\b(?:(?:over|through|from) (?:the |a )?(?:telephone|phone|receiver|speakerphone|handset)|at the other end of the line|on speakerphone)\b/i;
const move = /\b(?:entered|went into|walked into|stepped into|returned to|came into|went outside|came downstairs)\b/i;
const wall = /\b(?:behind|through|on the other side of) (?:the |a )?(?:(?:closed|wooden|locked) )?(door|window|glass|partition|wall)\b/i;
const side = /\b(?:from|to|on|at) (?:the |her |his |my |their |your |our )(left|right)\b(?![- ](?:hand|arm|foot|leg|eye|shoe|sleeve|wrist|ankle|page)\b)/i;
const nearby = /\b(?:in (?:his|her|my|their) ear|beside (?:him|her|me|them)|close beside|at (?:his|her|my) shoulder)\b/i;
const across = /\b(?:across the room|from the stairs|(?:at|from) the far (?:end|side)|(?:from|in) the distance)\b/i;

function aliases(name) {
    const words = (name ?? "").toLowerCase().match(/[\p{L}’'-]+/gu) ?? [];
    return words.filter(w=>w.length>1 && !/^(?:the|dr|mr|mrs|ms|miss|sir|madam|voice|speaker|woman|man)$/i.test(w));
}

function heardFrom(label, prose) {
    const names = aliases(label);
    for (const phrase of prose.split(/[.!?;\n]/).reverse()) {
        if (!phrase.trim() || phrase.length>260 || uncertain.test(phrase)) continue;
        const tokens = phrase.toLowerCase().match(/[\p{L}’'-]+/gu) ?? [];
        const named = tokens.some(w=>names.includes(w.replace(/['’]s$/u,"")));
        const tagged = /\b(?:a|the) (?:quiet |small |familiar |low )?(?:voice|caller|reply|answer)\b/i.test(phrase);
        if (!named && !tagged) continue;
        // A person who is looking at a phone or holding the receiver is
        // locally present. Only a specified transmission colours their voice.
        const heard = /\b(?:heard|voice|said|spoke|whispered|asked|answered|told|reply|came|called|talking|speaking|shouted)\b/i.test(phrase);
        const channel = heard && speakerVoice.test(phrase) ? "speaker" : heard && phoneVoice.test(phrase) ? "phone" : null;
        if (channel) return {channel};
        if (!/\b(?:said|stood|sat|waited|called|spoke|whispered|answered|voice|replied|asked|came|sounded|shouted|was|speaker)\b/i.test(phrase)) continue;
        const obstacle = wall.exec(phrase)?.[1]?.toLowerCase();
        const lateral = /\bleft\b/i.test(phrase) && /\bright\b/i.test(phrase) ? null : side.exec(phrase)?.[1]?.toLowerCase();
        const near = nearby.test(phrase), far = across.test(phrase);
        if (obstacle || lateral || near || far) return {
            obstacle, pan:lateral==="left" ? -.38 : lateral==="right" ? .38 : 0,
            distance:far ? "far" : near ? "close" : undefined
        };
    }
}

export function actorPositions() {
    // At most the preceding narrator clauses and a few recent dialogue turns
    // survive page turns. A new performance gets a fresh listener.
    const speakers = new Map();
    let prose = "", turn = 0;
    return line => {
        if (!line.voice?.key) {
            const literal = line.text.replace(/[“"«][^”"»\n]*(?:[”"»]|$)/gu," ");
            if (move.test(literal) || ended.test(literal)) {
                speakers.clear();
                prose = "";
            }
            prose = (prose+"\n"+literal).slice(-440);
            return;
        }
        const key = line.voice.key;
        const old = speakers.get(key);
        const position = broadcast.test((line.name ?? "").trim()) ? {channel:"speaker"} :
            heardFrom(line.name,prose) ?? (old && turn-old.turn<5 ? old.position : undefined);
        prose = "";
        if (position) {
            if (speakers.size>=8) speakers.delete(speakers.keys().next().value);
            speakers.set(key,{position,turn});
        }
        turn++;
        return position;
    };
}

// Keep the speech destination independent of muted or suspended scene sounds.
// Each simultaneous actor owns a direct path and sends only a small fraction
// of their signal to the shared early reflections. Narration bypasses both.
export function dialogueBus(context, sound) {
    if (!context?.createDelay || !context.createStereoPanner || !context.createBiquadFilter) return;
    const wet = context.createGain();
    const room = new RoomResponse(context,wet,context.destination);
    const actors = new Set();
    function refresh() { for (const update of actors) update(false); }
    sound?.addEventListener?.("numa-acoustics",refresh);
    return {
        connect(level,excerpt) {
            const {placement={},word,profile} = excerpt;
            if (!profile.key) return;
            const telephone = placement.channel==="phone", publicAddress = placement.channel==="speaker";
            const whisper = profile.delivery==="whisper";
            const high = context.createBiquadFilter(), low = context.createBiquadFilter();
            high.type = "highpass";
            high.frequency.value = telephone ? 290 : publicAddress ? 155 : 48;
            high.Q.value = .66;
            low.type = "lowpass";
            low.frequency.value = telephone ? 3560 : publicAddress ? 5500 : Math.min(17500,context.sampleRate*.48);
            low.Q.value = .72;
            const screen = context.createBiquadFilter();
            screen.type = "highshelf";
            const gain = context.createGain(), send = context.createGain();
            const pan = placement.pan ?? 0;
            let position;
            if (pan && sound?.headphones && context.createPanner) {
                position = context.createPanner();
                position.panningModel = "HRTF";
                position.rolloffFactor = 0;
                position.positionX.value = Math.sin(pan);
                position.positionZ.value = -Math.cos(pan);
            } else {
                position = context.createStereoPanner();
                position.pan.value = pan;
            }
            function update(initial) {
                const state = sound?.dialogueAt?.(word) ?? {};
                room.room(state.room,initial && !actors.size ? 0 : .38);
                const door = placement.obstacle==="door" && !state.doorOpen;
                const glass = ["glass","window","partition"].includes(placement.obstacle) && !state.windowOpen;
                const solid = placement.obstacle==="wall";
                const far = placement.distance==="far", close = placement.distance==="close";
                const set = (param,value) => {
                    if (initial) param.value = value;
                    else param.setTargetAtTime(value,context.currentTime,.065);
                };
                set(screen.frequency,door || solid ? 1450 : 2700);
                set(screen.gain,(door ? -10 : solid ? -13 : glass ? -6 : far ? -3 : 0) + (whisper ? 1.6 : 0));
                set(gain.gain,(door || solid ? .78 : glass ? .87 : far ? .8 : .97) * (whisper ? 1.08 : 1));
                set(send.gain,telephone ? .08 : close || whisper ? .32 : publicAddress || far ? 1.35 : .82);
            }
            update(true);
            actors.add(update);
            level.connect(high).connect(low).connect(screen).connect(gain).connect(position);
            position.connect(context.destination);
            position.connect(send).connect(wet);
            return () => {
                actors.delete(update);
                for (const node of [high,low,screen,gain,position,send]) node.disconnect();
            };
        },
        dispose() {
            sound?.removeEventListener?.("numa-acoustics",refresh);
            actors.clear();
            wet.disconnect();
        }
    };
}
