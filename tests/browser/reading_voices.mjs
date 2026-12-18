// Run with node --test tests/browser/reading_voices.mjs
import test from "node:test";
import assert from "node:assert/strict";
import {atSpeed, createSpeaker, speechChunks, browserVoice, speechRequests, wordOnsets} from "../../src/Numa.Application/SoundAssets/reading-voices.js";

const narrator = {locale:"en"};
const child = {locale:"en-GB", key:"b27bf3de", age:"child", range:"feminine", delivery:"lively"};
const lines = [
    {text:"The signal changed.",voice:narrator},
    {text:"“All clear!”",voice:child},
    {text:"she said.",voice:narrator}
];

test("chunking bounds long text, keeps ordinary words intact and preserves surrogate pairs", () => {
    const words = "A quick walk in the woods. ".repeat(120).trim();
    const parts = [...speechChunks(words)];
    assert.equal(parts.join(" "), words);
    assert.ok(parts.every(p => p.length <= 170 && p.endsWith(".")));
    const continuous = "海" + "𠮷".repeat(220);
    const chunks = [...speechChunks(continuous)];
    assert.equal(chunks.join(""), continuous);
    assert.ok(chunks.every(p => p.length <= 170 && p.isWellFormed()));
});

test("native selection respects age, region, inventory order and sparse lists", () => {
    const voices = ["Neutral Neural", "Child", "Female", "Male"].map(name => ({name, lang:"en-GB"}));
    assert.equal(browserVoice(voices, child).voice.name, "Child");
    assert.equal(browserVoice(voices, narrator).voice.name, "Neutral Neural");
    const adult = {...child, age:"adult", range:"masculine"};
    assert.equal(browserVoice(voices, adult).voice.name, "Male");
    const limited = ["One","Two","Three"].map(name => ({name, lang:"en"}));
    assert.deepEqual(browserVoice(limited, adult), browserVoice(limited.reverse(), adult));
    assert.ok(browserVoice(limited.slice(0,1), adult).pitch < browserVoice(limited.slice(0,1), child).pitch);
    assert.equal(browserVoice([], narrator), null);
});

function environment(t, respond) {
    const calls = [], audio = [];
    const assign = (name, value) => {
        const previous = globalThis[name];
        globalThis[name] = value;
        t.after(() => globalThis[name] = previous);
    };
    assign("fetch", async (url, options) => {
        assert.equal(options.headers["X-Numa-Speech"], "1");
        calls.push({url, ...JSON.parse(options.body), signal:options.signal, playback:options.headers["X-Numa-Playback"]});
        return new Response(new Uint8Array(4), {status:respond?.(url) ?? 200});
    });
    assign("AudioContext", class {
        currentTime = 0;
        createGain() { return { gain:{}, connect() {}, disconnect() {} }; }
        async resume() {}
        async suspend() {}
        async close() {}
        async decodeAudioData(data) { return data; }
        createBufferSource() {
            return {
                start(when) { this.when = when; audio.push(this); },
                playbackRate:{},
                stop() { this.stopped = true; },
                connect(output) { this.output = output; }, disconnect() {}
            };
        }
    });
    return {calls, audio, assign};
}
const tick = () => new Promise(resolve => setImmediate(resolve));

test("actor takes omit outer speech marks without dropping punctuation or changing displayed words", () => {
    const line={voice:{...child, take:3},text:'“No, Doctor.”'};
    const [request]=speechRequests(line);
    assert.equal(request.text,"No, Doctor.");
    assert.equal(request.take,3);
    assert.equal(line.text,'“No, Doctor.”');
    assert.equal([...speechRequests({voice:narrator,text:line.text})][0].text,line.text);
    assert.equal([...speechRequests({voice:child,text:'“He said ‘yes’.”'})][0].text,'He said ‘yes’.');
});

test("speed changes duration while preserving pitch, channel alignment and original samples", () => {
    const context = {
        createBuffer(numberOfChannels, length, sampleRate) {
            const data = Array.from({length:numberOfChannels}, () => new Float32Array(length));
            return {numberOfChannels, length, sampleRate, getChannelData:i => data[i]};
        }
    };
    const frequency = 181, rate = 24000;
    const clip = context.createBuffer(2, 2 * rate, rate);
    const left = clip.getChannelData(0), right = clip.getChannelData(1);
    for (let i=0; i<clip.length; i++) {
        left[i] = Math.sin(i * 2 * Math.PI * frequency / rate);
        right[i] = -left[i];
    }
    const original = left.slice();
    assert.equal(atSpeed(context, clip, 1), clip);
    for (const speed of [.75, .9, 1.1, 1.25, 1.5]) {
        const output = atSpeed(context, clip, speed);
        assert.equal(output.length, Math.round(clip.length/speed));
        const a = output.getChannelData(0), b = output.getChannelData(1);
        const cycles = a.reduce((n, sample, i) => n + (sample > 0 && a[i-1] <= 0), 0);
        assert.ok(Math.abs(cycles * rate / a.length - frequency) < 2);
        assert.ok(a.every((sample,i) => sample === -b[i] && Math.abs(sample) <= 1));
    }
    assert.deepEqual(left, original);
});

test("native fallback keeps its voice and applies speed locally without changing requests", async t => {
    const {assign, calls} = environment(t, () => 503);
    const voice = {name:"Offline",lang:"en",localService:true};
    let spoken;
    assign("SpeechSynthesisUtterance", class {});
    assign("speechSynthesis",{getVoices:()=>[voice], speak(item) { spoken=item; item.onstart(); item.onend(); }});
    const speaker = createSpeaker({getSpeed: () => 1.25});
    await speaker.read([lines[0]]);
    assert.equal(spoken.voice, voice);
    assert.equal(spoken.rate, browserVoice([voice], narrator).rate * 1.25);
    assert.equal(calls.length, 1);
    assert.ok(!("speed" in calls[0]) && !("rate" in calls[0]));
    speaker.dispose();
});

test("native voices lacking boundary events still report each sentence, with one attempted clip", async t => {
    const {assign, calls} = environment(t, () => 503);
    const starts = [], spoken = [], progress = [];
    assign("SpeechSynthesisUtterance", class { constructor(text) { this.text = text; } });
    assign("speechSynthesis",{getVoices:()=>[{name:"Offline",lang:"en",localService:true}],
        speak(item) { spoken.push(item.text); item.onstart(); item.onend(); }});
    const line = {voice:narrator, text:"One step. Next one. All clear.", wordStart:8,
        sentences:[{word:8}, {word:10}, {word:12}]};
    const speaker = createSpeaker({onProgress:n=>progress.push(n)});
    await speaker.read([line], started=>starts.push(started));
    assert.deepEqual(spoken, ["One step.", "Next one.", "All clear."]);
    assert.deepEqual(progress, [9,10,11,12,13,14]);
    assert.deepEqual(starts, [line]);
    assert.equal(calls.length, 1);
    assert.equal(calls[0].text, line.text);
    assert.ok(!("sentences" in calls[0]));
    speaker.dispose();
});

test("editorial pronunciation is local to the spoken copy and prep uses the same chunks", () => {
    const line = {voice:{...child, register:32, pronunciation:{Thea:"Tay-ah", Other:"Uth-er"}},
        text:"Thea saw the theater. ".repeat(30).trim()};
    const requests = [...speechRequests(line)];
    assert.equal(requests.map(r => r.text).join(" "), line.text.replaceAll("Thea","Tay-ah"));
    assert.ok(requests.every(r => r.register===32 && r.text.length <= 170 && !("pronunciation" in r)));
    assert.ok(line.text.startsWith("Thea"));
    const voice = [{name:"Neural",lang:"en-US"}];
    const role = {...child,age:"adult"};
    assert.ok(browserVoice(voice,{...role,register:20}).pitch < browserVoice(voice,{...role,register:75}).pitch);
});

test("neural cue time follows the waveform, without releasing the end of a long paragraph at its start", async t => {
    const pcm = new Float32Array(24000);
    pcm.fill(.12,4800,21600);
    const marks = wordOnsets("It started. The door shut.",{duration:1,sampleRate:24000,getChannelData:()=>pcm});
    assert.equal(marks[0],.2);
    assert.ok(marks[4] > .65 && marks[4] < .91 && marks.every((n,i)=>i===0 || n>=marks[i-1]));
    const {audio,assign} = environment(t);
    const Mock = globalThis.AudioContext;
    assign("AudioContext",class extends Mock {
        async decodeAudioData() { return {duration:1,sampleRate:24000,numberOfChannels:1,
            length:pcm.length,getChannelData:()=>pcm}; }
    });
    const progress=[], active=[];
    const speaker = createSpeaker({onProgress:n=>progress.push(n),onSpeech:on=>active.push(on)});
    const text = "It started. The door shut. ".repeat(12);
    const reading = speaker.read([{voice:narrator,text,wordStart:10}]);
    await tick();
    assert.deepEqual(progress,[]);
    speaker.pause();
    assert.equal(active.at(-1),false);
    speaker.resume();
    assert.equal(active.at(-1),true);
    audio[0].onended();
    await tick();
    assert.ok(progress[0]>10 && progress[0]<70);
    audio[1].onended();
    await reading;
    assert.equal(progress.at(-1),70);
    assert.equal(active.at(-1),false);
    speaker.dispose();
});

test("native word events, paused boundaries and a cache hit after a missing local take", async t => {
    let count=0;
    const {assign, audio} = environment(t, () => ++count === 1 ? 503 : 200);
    let spoken;
    assign("SpeechSynthesisUtterance", class { constructor(text) { this.text = text; } });
    assign("speechSynthesis",{getVoices:()=>[{name:"Offline",lang:"en",localService:true}],
        speak(value) { spoken=value; value.onstart(); }, pause(){}, resume(){}, cancel(){}});
    const progress=[];
    const speaker=createSpeaker({onProgress:value=>progress.push(value)});
    const reading=speaker.read([{voice:narrator,text:"The door swung shut.",wordStart:44},lines[0]]);
    await tick();
    assert.deepEqual(progress,[45]);
    speaker.pause();
    spoken.onboundary({charIndex:9,name:"word"});
    assert.deepEqual(progress,[45]);
    speaker.resume();
    spoken.onboundary({charIndex:9,name:"word"});
    assert.equal(progress.at(-1),47);
    spoken.onend();
    await tick();
    assert.equal(progress.at(-1),48);
    assert.equal(audio.length,1);
    audio[0].onended();
    await reading;
    speaker.dispose();
});

test("the same cast member changes delivery without switching voices or adding words", async t => {
    const voices = [{name:"Child", lang:"en-GB"}];
    const modes = ["whisper", "shout", "hesitate", "strain", "interrupt", "overlap", "indirect"];
    const parts = modes.map(delivery => ({text:"Come here.",voice:{...child, delivery}}));
    const native = parts.map(p=>browserVoice(voices,p.voice));
    assert.ok(native.every(p=>p.voice===voices[0]));
    assert.ok(native[0].volume<native[1].volume && native[2].rate<native[3].rate && native[3].pitch<native[1].pitch);
    const {calls,audio}=environment(t);
    const speaker = createSpeaker();
    const reading = speaker.read(parts);
    for (let i=0;i<parts.length;i++) {
        await tick();
        audio[i].onended();
    }
    await reading;
    assert.ok(audio[0].output.gain.value<audio[1].output.gain.value && audio[2].when>audio[1].when);
    assert.deepEqual(calls.map(c=>c.delivery),modes);
    assert.ok(calls.every(c=>c.text==="Come here." && c.key===child.key));
    speaker.dispose();
});

test("the next visible line is prepared once, pause holds it and stop cancels pending work", async t => {
    const {calls, audio} = environment(t);
    const player = createSpeaker({prepareAhead:true});
    const playing = [];
    const reading = player.read(lines, line => playing.push(line.text));
    await tick();
    assert.equal(audio.length, 1);
    assert.deepEqual(calls.map(c => c.text), [lines[0].text,"All clear!"]);
    assert.ok(calls.every(c => c.url === "/sound-library/read-aloud"));
    player.pause();
    audio[0].onended();
    await tick();
    assert.deepEqual(playing, [lines[0].text]);
    player.resume();
    await tick();
    assert.equal(calls.length, 3);
    assert.ok(audio[1].playbackRate.value > 1.1);
    assert.deepEqual(playing, lines.slice(0,2).map(l => l.text));
    player.stop();
    await assert.rejects(reading, {name:"AbortError"});
    assert.ok(calls[2].signal.aborted);
    assert.equal(audio[1].stopped, true);
    player.dispose();
});

test("failed cloud switches to local synthesis and unavailable dialect to base language", async t => {
    const {calls, audio} = environment(t, url => url.includes("openrouter") ? 503 : 200);
    const notices = [];
    const player = createSpeaker({openRouter:true,prepareAhead:true,onFallback:message => notices.push(message)});
    const reading = player.read(lines.slice(0,2));
    await tick();
    assert.equal(notices.length, 1);
    assert.equal(calls.filter(c => c.url.includes("openrouter")).length, 1);
    assert.equal(calls.at(-1).locale, "en-GB");
    audio[0].onended();
    await tick();
    audio[1].onended();
    await reading;
    player.dispose();
    const regional = environment(t, () => regional.calls.length === 1 ? 422 : 200);
    const fallback = createSpeaker();
    const english = fallback.read([lines[1]]);
    await tick();
    assert.deepEqual(regional.calls.map(c=>c.locale), ["en-GB", "en"]);
    regional.audio[0].onended();
    await english;
    fallback.dispose();
});

test("device fallback uses only local speech and never queues later lines after cancellation", async t => {
    const {assign} = environment(t, () => 503);
    const spoken = [];
    assign("SpeechSynthesisUtterance", class { constructor(text) { this.text = text; } });
    assign("speechSynthesis", {
        getVoices: () => [{name:"Neural",lang:"en",localService:false}, {name:"Offline",lang:"en",localService:true}],
        speak(speech) { spoken.push(speech); speech.onstart(); },
        cancel() {}
    });
    const player = createSpeaker();
    const reading = player.read(lines);
    await tick();
    assert.equal(spoken[0].voice.name, "Offline");
    player.dispose();
    await assert.rejects(reading, {name:"AbortError"});
    assert.equal(spoken.length, 1);
});

test("voice selection belongs to a single playback and stays out of device requests", async t => {
    const {calls,audio}=environment(t);
    const read = async openRouter => {
        const speaker=createSpeaker({openRouter});
        const reading=speaker.read(lines.slice(0,2));
        for (let i=0;i<2;i++) {
            await tick();
            audio.at(-1).onended();
        }
        await reading;
        speaker.dispose();
    };
    await read(true);
    await read(true);
    await read(false);
    assert.ok(calls[0].playback && calls[0].playback === calls[1].playback);
    assert.ok(calls[2].playback && calls[2].playback !== calls[0].playback);
    assert.equal(calls[4].playback, undefined);
});

test("lookahead is off by default and never spends cloud credits ahead of playback", async t => {
    for (const options of [{}, {openRouter:true,prepareAhead:true}]) {
        const {calls,audio}=environment(t);
        const player=createSpeaker(options);
        const reading=player.read(lines);
        await tick();
        assert.deepEqual(calls.map(c=>c.text),[lines[0].text]);
        assert.equal(calls[0].url.includes("openrouter"),!!options.openRouter);
        audio[0].onended();
        await tick();
        assert.deepEqual(calls.map(c=>c.text),[lines[0].text,"All clear!"]);
        player.dispose();
        await assert.rejects(reading,{name:"AbortError"});
    }
});
