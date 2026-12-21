import { measure } from "./reading-mix.js?v=10";
import { scenePerformance, speechWindow, turnInterval } from "./reading-performance.js?v=2";
import { actorPositions, dialogueBus } from "./reading-dialogue.js?v=3";

// Bound synthesis latency and prefer natural pauses. Keep UTF-16 offsets aligned
// with the page and the server, including when a long run has no spaces.
export function* speechChunks(text) {
    const limit = 170;
    let start = 0;
    while (start < text.length) {
        let end = Math.min(start + limit, text.length);
        if (end < text.length) {
            const part = text.slice(start, end);
            const sentence = /[.?!…。！？][”’"»』」)]*(?:\s+|(?=[^\x00-\xff]))/gu;
            const phrase = /[,;:、，；]\s*/gu;
            for (const boundary of [sentence, phrase, /\s+/gu]) {
                let cut = 0;
                for (const match of part.matchAll(boundary)) cut = match.index + match[0].length;
                if (cut > limit / 4) { end = start + cut; break; }
            }
            if (/[\uDC00-\uDFFF]/.test(text[end])) end--;
        }
        const chunk = text.slice(start, end).trim();
        if (chunk && /[\p{L}\p{N}]/u.test(chunk)) yield chunk;
        start = end;
    }
}

const abort = () => new DOMException("Reading stopped.", "AbortError");
const seed = profile => parseInt(profile.key?.slice(0, 8), 16) || 0;
const rateFor = { calm: .9, measured: .89, gentle: .93, lively: 1.07, brisk: 1.1, firm: .97,
    whisper: .88, shout: 1.09, hesitate: .81, strain: .86, interrupt: 1.14, overlap: 1.08, indirect: .95,
    angry: 1.08, embarrassed: .91, exhausted: .83, authoritative: .95 };
const projection = { whisper: .46, shout: 1, hesitate: .73, strain: .72, interrupt: .96, overlap: .80, indirect: .76,
    angry: .96, embarrassed: .73, exhausted: .71, authoritative: .91 };
const inflection = { whisper: -.06, shout: .1, hesitate: .05, strain: -.08, interrupt: .05, overlap: .04,
    angry: .055, embarrassed: .045, exhausted: -.065, authoritative: -.045 };

// Apply the edition's bounded, single-word respellings only to the spoken
// copy. No lexicon, hidden names or editorial directions go to a provider.
// This generator is also the offline renderer's chunk and request contract.
export function* speechRequests({voice, text}) {
    const {pronunciation, ...profile} = voice;
    // Paired dialogue marks can produce a spurious final sibilant on short
    // English answers. Strip the outer pair on the spoken copy only, keeping
    // punctuation, inner quotes and whitespace-based word indices intact.
    if (profile.key && /^en(?:-|$)/i.test(profile.locale ?? "en") &&
        /^(?:“\S(?:.*\S)?”|"\S(?:.*\S)?")$/su.test(text)) text=text.slice(1,-1);
    const spoken = pronunciation ? text.replace(/\p{L}+/gu,
        word => Object.hasOwn(pronunciation, word) ? pronunciation[word] : word) : text;
    for (const part of speechChunks(spoken)) yield {...profile, text:part};
}

function* excerpts(lines, locate) {
    for (const line of lines) {
        const placement = locate?.(line);
        let first = true;
        let word = line.wordStart;
        for (const {text, ...profile} of speechRequests(line)) {
            const count = (text.match(/\S+/gu) ?? []).length;
            yield { text, profile, placement, dialogue:line.dialogue, line: first ? line : undefined, word, count, sentences:line.sentences };
            word += count;
            first = false;
        }
    }
}

// Some device voices only signal utterance start and end. Give them one
// sentence at a time without splitting cached or paid synthesis requests.
function* nativeParts(chunk) {
    if (!Number.isInteger(chunk.word) || !(chunk.sentences?.length > 1)) {
        yield chunk;
        return;
    }
    const words = [...chunk.text.matchAll(/\S+/gu)];
    let start = 0;
    for (const {word} of chunk.sentences) {
        const end = word - chunk.word;
        if (end <= start || end >= words.length) continue;
        yield { ...chunk, word:chunk.word + start, count:end-start,
            text:chunk.text.slice(words[start].index, words[end].index).trimEnd() };
        start = end;
    }
    yield { ...chunk, word:chunk.word + start, count:words.length-start, text:chunk.text.slice(words[start].index) };
}

// Most neural clips provide audio only. Estimate word onsets from the voiced
// part of this clip and punctuation, then snap to nearby quiet transitions.
// Use the actual audio clock, not elapsed network, pause or preload time.
export function wordOnsets(text, clip) {
    const words = text.match(/\S+/gu) ?? [];
    const weights = words.map(word => {
        const length = (word.match(/[\p{L}\p{N}]/gu) ?? []).length;
        const pause = /[.!?…]/u.test(word) ? 4 : /[,;:—]/u.test(word) ? 2 : 0;
        return 2 + Math.min(length, 16) + pause;
    });
    const total = weights.reduce((sum, weight) => sum + weight, 0);
    const seconds = clip.duration;
    const samples = clip.getChannelData?.(0);
    const energy = [];
    if (samples?.length && seconds > 0) {
        const hop = Math.max(1, Math.round(clip.sampleRate / 100));
        for (let i=0; i<samples.length; i+=hop) {
            let square = 0;
            for (let j=i; j<Math.min(i+hop,samples.length); j+=4) square += samples[j] ** 2;
            energy.push(Math.sqrt(4 * square / hop));
        }
    }
    const peak = energy.reduce((a,b) => Math.max(a,b),0);
    const first = energy.findIndex(x => x > peak * .045);
    const last = energy.findLastIndex(x => x > peak * .045);
    const from = first >= 0 ? first / 100 : 0;
    const until = last > first ? (last+1) / 100 : seconds;
    let used = 0, prior = from;
    return weights.map((weight,index) => {
        const estimated = from + (until-from) * used / total;
        used += weight;
        let best = estimated, cost = Infinity;
        if (index && peak) {
            const middle = Math.round(estimated * 100);
            for (let j=Math.max(middle-9,Math.ceil(prior*100)+3); j<=Math.min(middle+9,last); j++) {
                const value = energy[j]/peak + Math.abs(j-middle)*.018;
                if (value < cost) { cost = value; best = j / 100; }
            }
        }
        prior = Math.max(prior,best);
        return prior;
    });
}

const requestKey = ({text, profile}) => JSON.stringify([text,profile]);

function localVoices(synth, language) {
    return synth.getVoices().filter(v => v.localService &&
        v.lang.toLowerCase().split(/[-_]/)[0] === language.toLowerCase().split("-")[0]);
}

// SpeechSynthesisVoice has no standardized age, gender or style fields. Give
// explicitly labelled matches priority, with a stable register for sparse lists.
export function browserVoice(voices, profile) {
    if (!voices.length) return null;
    const narrator = !profile.key;
    const style = narrator ? "neutral" : profile.range;
    const child = !narrator && profile.age === "child";
    const rank = v => {
        const name = v.name.toLowerCase();
        const young = /\b(child|kid|junior|youth)\b/.test(name);
        const range = /\b(female|feminine)\b/.test(name) ? "feminine" :
            /\b(male|masculine)\b/.test(name) ? "masculine" :
            /\b(neutral|androgynous)\b/.test(name) ? "neutral" : null;
        return (v.lang.replaceAll("_", "-").toLowerCase() === profile.locale?.toLowerCase() ? 8 : 0)
            + (child === young ? 10 : 0) + (range === style ? 5 : range ? -2 : 0)
            + (/\b(neural|natural|premium|enhanced)\b/.test(name) ? 2 : 0);
    };
    const best = Math.max(...voices.map(rank));
    const pool = voices.filter(v => rank(v) === best)
        .sort((a,b) => (a.voiceURI || a.name).localeCompare(b.voiceURI || b.name, "en"));
    const id = seed(profile);
    const voice = pool[id % pool.length];
    const register = Number.isInteger(profile.register) ? .83 + profile.register * .0034 : child ? 1.33 : style === "masculine" ? .86 : style === "feminine" ? 1.12 : 1;
    const age = profile.age === "teen" ? .06 : profile.age === "older" ? -.06 : 0;
    return {
        voice,
        volume: narrator ? .86 : (projection[profile.delivery] ?? .86),
        pitch: narrator ? 1 : register + age + ((id >>> 8) % 17 - 8) / 100 + (inflection[profile.delivery] ?? 0),
        rate: narrator ? .9 : (rateFor[profile.delivery] ?? 1) + ((id >>> 16) % 11 - 5) / 100
    };
}

// Stretch the short decoded clip locally. Changing playbackRate instead would
// change each character's pitch. Overlap matching grains across all channels
// at the same offset, leaving the actor's pitch and delivery controls alone.
export function atSpeed(context, clip, speed) {
    if (speed === 1 || !clip.numberOfChannels || !clip.sampleRate || !Number.isFinite(speed)) return clip;
    const hop = Math.round(clip.sampleRate * .02);
    if (clip.length < 3 * hop || speed < .75 || speed > 1.5) return clip;
    const output = context.createBuffer(clip.numberOfChannels, Math.round(clip.length / speed), clip.sampleRate);
    const input = Array.from({length:clip.numberOfChannels}, (_,i) => clip.getChannelData(i));
    const result = input.map((_,i) => output.getChannelData(i));
    const radius = Math.round(clip.sampleRate * .008);
    const step = Math.max(1, Math.round(clip.sampleRate / 8000));
    for (let pos = 0; pos < output.length; pos += hop) {
        const length = Math.min(2 * hop, output.length - pos);
        const target = Math.min(Math.round(pos * speed), clip.length - length);
        let best = target;
        if (pos > 0) {
            // A short, downsampled correlation search keeps work bounded even
            // with a high sample rate. Prefer the expected position in silence.
            let score = -Infinity;
            const last = Math.min(target + radius, clip.length - length);
            for (let start = Math.max(0, target - radius); start <= last; start += step) {
                let dot = 0, power = 1e-8;
                for (let i = 0; i < Math.min(hop, length); i += step * 2) {
                    const a = result[0][pos + i], b = input[0][start + i];
                    dot += a * b;
                    power += a * a + b * b;
                }
                const match = 2 * dot / power - .03 * Math.abs(target - start) / radius;
                if (match > score) { score = match; best = start; }
            }
        }
        for (let channel = 0; channel < input.length; channel++) {
            const from = input[channel], to = result[channel];
            for (let i = 0; i < length; i++) {
                const weight = pos ? Math.min(1, i / hop) : 1;
                to[pos + i] += weight * (from[best + i] - to[pos + i]);
            }
        }
    }
    return output;
}

export function createSpeaker({openRouter = false, elevenLabs = false, onFallback, prepareAhead = false, onProgress, onSpeech, getSpeed = () => 1, getNextLine, sound} = {}) {
    const controller = new AbortController();
    const signal = controller.signal;
    let cloud = openRouter || elevenLabs, local = true, paused = false, release, utterance;
    let active, last, lastEnd = 0, lastTail = 0, preparedPage;
    const perform = scenePerformance();
    const locate = actorPositions();
    let dialogue;
    const sources = new Set();
    function setActive(profile) {
        active = profile;
        onSpeech?.(!!active && !paused, active?.delivery, active?.key);
    }
    const unavailable = new Set();
    const unmapped = new Set();
    const playback = cloud && globalThis.crypto?.randomUUID?.();
    const cloudPath = elevenLabs ? "/sound-library/elevenlabs-speech" : "/sound-library/openrouter-speech";
    const synth = globalThis.speechSynthesis;
    // Create the context synchronously during the reader's click for mobile browsers.
    let audio;
    try {
        audio = new AudioContext();
        audio.resume().catch(() => {});
    } catch { /* Native synthesis may still be available. */ }

    async function ready() {
        signal.throwIfAborted();
        if (paused) await new Promise(resolve => { release = resolve; });
        signal.throwIfAborted();
    }

    async function fetchClip(text, profile, remote) {
        const timeout = AbortSignal.timeout(remote ? 30000 : 18000);
        const response = await fetch(remote ? cloudPath : "/sound-library/read-aloud", {
            method: "POST",
            headers: { "Content-Type": "application/json", "X-Numa-Speech": "1",
                ...(remote && playback ? { "X-Numa-Playback": playback } : {}) },
            body: JSON.stringify({ ...profile, text }),
            signal: AbortSignal.any([signal, timeout]),
            cache: "no-store"
        });
        if (!response.ok) {
            if (remote && elevenLabs && response.status === 422) {
                unmapped.add(profile.key);
                return null;
            }
            if (!remote && response.status === 422) unavailable.add(profile.locale);
            if (!remote && [403, 404].includes(response.status)) local = false;
            throw new Error("Speech unavailable.");
        }
        const clip = await audio.decodeAudioData(await response.arrayBuffer());
        signal.throwIfAborted();
        return {clip, remote, adjust: remote && response.headers.get("X-Numa-Delivery") === "browser"};
    }

    async function prepare(excerpt,localOnly=false) {
        if (!audio || !excerpt || signal.aborted) return null;
        const { text, profile } = excerpt;
        // A missing cast assignment affects that role only. Never submit the
        // prose after a quotation or any advance preparation to ElevenLabs.
        if (cloud && !localOnly && (!elevenLabs || excerpt.dialogue === true && profile.key && !unmapped.has(profile.key))) {
            try {
                const take = await fetchClip(text, profile, true);
                if (take) return take;
            }
            catch {
                if (signal.aborted) return null;
                cloud = false;
                onFallback?.((elevenLabs ? "ElevenLabs" : "OpenRouter") + " unavailable. Using local voices.");
            }
        }
        const locale = profile.locale || "en";
        const language = locale.split("-")[0];
        for (const choice of new Set([locale, language])) {
            if (!local || signal.aborted) break;
            if (!unavailable.has(choice)) {
                try { return await fetchClip(text, {...profile, locale: choice}, false); }
                catch { if (!unavailable.has(choice)) break; }
            }
            // If Kokoro lacks a regional accent, prefer an exact device voice
            // before trying the neural voice for the base language.
            if (synth && localVoices(synth, language).some(v =>
                v.lang.replaceAll("_", "-").toLowerCase() === locale.toLowerCase())) break;
        }
        return null;
    }

    function play({clip, remote, adjust}, excerpt, onStart, mood, handoff) {
        const {word, count, text, profile} = excerpt;
        const listenerRate = getSpeed();
        // Direct each performance after the reusable speech cache. A directed
        // cloud take already carries its own expression.
        const expressive = !!profile.key && (!remote || adjust);
        const speed = listenerRate * (expressive ? mood.pace : 1);
        clip = atSpeed(audio,clip,Math.max(.75, Math.min(1.5,speed)));
        const bounds = speechWindow(clip);
        return new Promise((resolve, reject) => {
            const source = audio.createBufferSource();
            source.buffer = clip;
            if (profile.key) {
                const age = remote && !adjust ? 1 : ({child: 1.15, teen: 1.05, older: .96}[profile.age] ?? 1);
                const pace = adjust ? 1 + ((rateFor[profile.delivery] ?? 1) - 1) / 2 : 1;
                source.playbackRate.value = age * pace + ((seed(profile) >>> 8) % 7 - 3) / 100 +
                    (expressive ? mood.pitch : 0);
            } else if (adjust) source.playbackRate.value = .94;
            const rate = source.playbackRate.value || 1;
            const level = audio.createGain();
            const delivery = profile.key ? profile.delivery : undefined;
            let amplitude = (projection[delivery] ?? .86) * (expressive ? mood.projection : 1);
            if (clip.numberOfChannels && clip.sampleRate && clip.getChannelData) {
                const stats = measure(clip);
                if (stats.level > .001)
                    amplitude *= Math.min(.86 / Math.max(stats.peak,.01),
                        Math.max(.45, Math.min(1.65, .098 / stats.level)));
            }
            level.gain.value = amplitude;
            const interval = turnInterval(last, excerpt) / listenerRate;
            // Silence left on the previous clip and time spent waiting for
            // the next response both count towards the dramatic pause.
            const wait = interval - lastTail - bounds.lead/rate - (performance.now()-lastEnd)/1000;
            const when = audio.currentTime + Math.max(0,wait);
            const end = when + bounds.duration/rate;
            const concurrent = sources.size > 0;
            // Separate speech contexts can arrive with different mastering.
            // Leave room for the incoming voice when two syllables coincide.
            if (concurrent) level.gain.value = amplitude *= .82;
            if (bounds.duration > .2 && level.gain.setValueCurveAtTime && expressive) {
                // A gentle decline softens the end of a tired phrase. A firm
                // line stays projected. Keep a clean transient when cutting in.
                const finish = .97 + mood.confidence*.05 - mood.fatigue*.18;
                const shape = delivery === "strain" ? [.9,1,.86,.7,.89,.84,.74] :
                    [concurrent ? .74 : .96, 1, .99, (1+finish)*.5, finish];
                level.gain.setValueCurveAtTime(Float32Array.from(shape, f=>f*amplitude),
                    when, bounds.duration/rate*.96);
            }
            source.connect(level);
            if (profile.key) dialogue ??= dialogueBus(audio,sound);
            const detach = dialogue?.connect(level,excerpt);
            if (!detach) level.connect(audio.destination);
            const timed = onProgress && Number.isInteger(word);
            const times = timed ? wordOnsets(text,clip) : [];
            let index = 0, timer, done = false, started = false;
            const begin = () => {
                if (started || signal.aborted) return;
                started = true;
                setActive(profile);
                onStart?.();
            };
            const finish = early => {
                if (done) return;
                done = true;
                clearTimeout(timer);
                if (!paused && !signal.aborted) {
                    begin();
                    if (timed && index < count) onProgress(word+count);
                }
                // During a handoff, this clip is still playing. Represent its
                // remaining audible tail as a negative pause for the next turn.
                lastTail = bounds.tail/rate - (early ? Math.max(0,end-audio.currentTime) : 0);
                if (signal.aborted) reject(abort());
                else resolve();
            };
            function advance() {
                if (done || signal.aborted) return;
                const now = audio.currentTime;
                if (paused) { timer = setTimeout(advance,50); return; }
                if (now < when) {
                    timer = setTimeout(advance,Math.max(6,(when-now)*1000));
                    return;
                }
                begin();
                const played = (now-when)*rate + bounds.offset;
                const previous = index;
                while (index < times.length && times[index] <= played) index++;
                if (index > previous) onProgress(word + index);
                let delay = index < times.length ? (times[index]-played)/rate : Infinity;
                if (handoff && !concurrent && Number.isFinite(end)) {
                    const remaining = end-now;
                    const window = Math.min(.28, bounds.duration/rate*.34, handoff.seconds + bounds.tail/rate + .052);
                    if (remaining <= window && handoff.ready) {
                        // Only the final fraction of the outgoing line may
                        // overlap. Each actor keeps their own gain envelope.
                        finish(true);
                        return;
                    }
                    if (remaining > .015) delay = Math.min(delay, Math.max(.012,remaining-window));
                }
                if (Number.isFinite(delay)) timer = setTimeout(advance,Math.max(8,delay*1000));
            }
            source.onended = () => {
                source.onended = null;
                sources.delete(source);
                source.disconnect();
                level.disconnect();
                if (detach) detach();
                finish(false);
            };
            if (Number.isFinite(bounds.duration)) source.start(when,bounds.offset,bounds.duration);
            else source.start(when);
            sources.add(source);
            if (!Number.isFinite(end)) begin();
            else advance();
        });
    }

    async function native({text, profile, word, count}, onStart, mood) {
        const language = profile.locale || "en";
        if (synth && !synth.getVoices().length) {
            await new Promise(resolve => {
                const finish = () => {
                    clearTimeout(timer);
                    synth.removeEventListener("voiceschanged", finish);
                    signal.removeEventListener("abort", finish);
                    resolve();
                };
                const timer = setTimeout(finish, 1000);
                synth.addEventListener("voiceschanged", finish);
                signal.addEventListener("abort", finish, { once: true });
            });
        }
        await ready();
        const match = synth && browserVoice(localVoices(synth, language), profile);
        if (!match) throw new Error("No local voice for this language. Install a voice or choose another voice source.");
        return new Promise((resolve, reject) => {
            const speech = utterance = new SpeechSynthesisUtterance(text);
            Object.assign(speech, match, {lang:match.voice.lang, rate:match.rate * getSpeed() * mood.pace,
                volume:Math.min(1,match.volume * mood.projection), pitch:match.pitch + mood.pitch});
            const cancel = () => finish(abort());
            function finish(error) {
                signal.removeEventListener("abort", cancel);
                speech.onend = speech.onstart = speech.onerror = speech.onboundary = null;
                utterance = undefined;
                if (error) reject(error); else resolve();
            }
            signal.addEventListener("abort", cancel, {once:true});
            // Native voices that lack boundaries fall back to the end of
            // this short excerpt. Never release future words at line start.
            const timed = onProgress && Number.isInteger(word);
            speech.onstart = () => {
                if (signal.aborted) return;
                onStart?.();
                if (timed && !paused) onProgress(word+1);
            };
            speech.onboundary = event => {
                if (!timed || paused || signal.aborted) return;
                const before = text.slice(0, event.charIndex);
                onProgress(word + Math.min(count, (before.match(/\S+\s+/gu) ?? []).length + 1));
            };
            speech.onend = () => {
                if (timed && !paused && !signal.aborted) onProgress(word+count);
                finish();
            };
            speech.onerror = () => finish(new Error("This device could not read the passage aloud."));
            setActive(profile);
            synth.speak(speech);
        });
    }

    function stop() {
        if (signal.aborted) return;
        const speaking = Boolean(utterance);
        controller.abort();
        preparedPage = undefined;
        setActive(null);
        release?.();
        if (speaking) { synth.cancel(); if (paused) synth.resume(); }
        for (const node of sources) {
            node.stop();
            // A suspended context need not dispatch ended until it resumes.
            node.onended?.();
        }
    }

    return {
        async read(lines, onStart, {localOnly = false} = {}) {
            await ready();
            const chunks = excerpts(lines,localOnly ? undefined : locate);
            let current = chunks.next();
            if (current.done) return;
            // Compare the entire request again after the page changes. Layout
            // may have reflowed or the next segment may now be different.
            let pending = !localOnly && preparedPage?.key === requestKey(current.value)
                ? preparedPage.promise : prepare(current.value,localOnly);
            preparedPage = undefined;
            while (!current.done) {
                const prepared = await pending;
                await ready();
                const {line} = current.value;
                const start = line ? () => onStart?.(line) : undefined;
                const next = chunks.next();
                const mood = perform(current.value);
                let handoff;
                pending = null;
                if (prepareAhead && !cloud && !paused && !localOnly) {
                    if (next.done) {
                        const first = getNextLine?.();
                        const nextPage = first && excerpts([first]).next().value;
                        if (nextPage) preparedPage = {
                            key:requestKey(nextPage), promise:prepare(nextPage,true)
                        };
                    } else {
                        const interval = turnInterval(current.value, next.value);
                        if (interval < 0) handoff = {seconds:-interval/getSpeed(), ready:false};
                        pending = prepare(next.value,true).then(value => {
                            if (handoff) handoff.ready = !!value;
                            return value;
                        });
                    }
                }
                try {
                    if (prepared) await play(prepared, current.value, start, mood, handoff);
                    else {
                        const gap = turnInterval(last,current.value)/getSpeed() - lastTail - (performance.now()-lastEnd)/1000;
                        if (gap > 0) await new Promise(resolve => setTimeout(resolve, gap*1000));
                        await ready();
                        let begin = start;
                        for (const part of nativeParts(current.value)) {
                            await native(part, begin, mood);
                            begin = undefined;
                        }
                        lastTail = 0;
                    }
                } finally {
                    setActive(null);
                }
                last = current.value;
                lastEnd = performance.now();
                await ready();
                if (!next.done && !pending) pending = prepare(next.value,localOnly);
                current = next;
            }
        },

        pause() {
            paused = true;
            if (active) onSpeech?.(false, active.delivery, active.key);
            if (utterance) synth.pause();
            audio?.suspend().catch(() => {});
        },
        resume() {
            paused = false;
            if (active) onSpeech?.(true, active.delivery, active.key);
            if (utterance) synth.resume();
            audio?.resume().catch(() => {});
            release?.();
            release = undefined;
        },
        stop,
        dispose() {
            stop();
            dialogue?.dispose();
            audio?.close().catch(() => {});
        }
    };
}
