import test from "node:test";
import assert from "node:assert/strict";
import { speechWindow, turnInterval, scenePerformance } from "../../src/Numa.Application/SoundAssets/reading-performance.js";
import { createSpeaker } from "../../src/Numa.Application/SoundAssets/reading-voices.js";

function buffer(channels=1, length=1000, rate=1000) {
    const data = Array.from({length:channels},()=>new Float32Array(length));
    return {duration:length/rate,length,sampleRate:rate,numberOfChannels:channels,getChannelData:i=>data[i]};
}
function line(text,key,delivery="neutral") {
    return {text,wordStart:0,voice:{locale:"en",key,delivery}};
}

test("trimmed margins include quiet consonants and preserve breath and interior silence", () => {
    const clip = buffer(2);
    clip.getChannelData(1).fill(.003,190,215);
    clip.getChannelData(0).fill(.18,230,410);
    clip.getChannelData(0).fill(.12,680,720);
    const bounds = speechWindow(clip);
    assert.ok(bounds.offset>.1 && bounds.offset<.155);
    assert.ok(bounds.offset+bounds.duration>.77 && bounds.offset+bounds.duration<.81);
    assert.ok(bounds.lead+bounds.tail<.13);
    assert.equal(speechWindow(clip),bounds);
    assert.equal(speechWindow(buffer()).duration,1);
});

test("intervals respect continuations, narrator tags, distinct actors and hesitation", () => {
    const previous={profile:{key:"1"},text:"Where is it?"};
    const reply={line:{},profile:{key:"2",delivery:"hesitate"}};
    assert.ok(turnInterval(previous,reply)>.4);
    for (const delivery of ["measured", "indirect"]) {
        const line = {...reply, profile:{key:"2",delivery}};
        assert.ok(turnInterval(previous,line) > turnInterval(previous,{...line,profile:{key:"2",delivery:"neutral"}}));
        assert.ok(turnInterval(previous,{...line,line:{continued:true}}) < .25);
        const answer = {...line, text:"No."};
        assert.ok(turnInterval(answer,{profile:{},text:"The room was quiet."}) > .32);
        assert.ok(turnInterval(answer,{line:{},profile:{},text:"she said."}) < .16);
    }
    assert.ok(turnInterval(previous,{...reply,line:undefined}) < .25);
    for(const delivery of ["interrupt","overlap"]) {
        assert.ok(turnInterval(previous,{line:{},profile:{key:"2",delivery}})<0);
        assert.ok(turnInterval(previous,{line:{},profile:{key:"1",delivery}})>0);
    }
    assert.ok(turnInterval(previous,{line:{},profile:{},text:"she asked."})<.16);
    assert.ok(turnInterval({...previous,text:"just"},{line:{continued:true},profile:{}})<.1);
});

test("performance carries between nearby lines of the same role without recasting anyone", () => {
    const act=scenePerformance();
    const speak=(key,delivery,first=true)=>act({text:"Today.",profile:{key,delivery},line:first?{}:null});
    const tired=speak("1","exhausted");
    assert.equal(speak("1","exhausted",false),tired);
    const fresh=speak("2","neutral");
    const after=speak("1","neutral");
    assert.ok(tired.pace<after.pace && after.pace<fresh.pace);
    assert.ok(speak("3","angry").energy>speak("4","hesitate").energy);
    assert.ok(speak("5","authoritative").confidence>speak("6","embarrassed").confidence);
    assert.equal(scenePerformance()({text:"Again.",line:{},profile:{key:"1"}}).pace,1);
});

function clock(t) {
    const before = [globalThis.AudioContext,globalThis.fetch];
    t.after(()=>{ [globalThis.AudioContext,globalThis.fetch]=before; });
    const requests=[], plays=[];
    let now=0;
    globalThis.fetch = async (url,options) => {
        requests.push({url,...JSON.parse(options.body)});
        return new Response(new Uint8Array(8));
    };
    globalThis.AudioContext = class {
        get currentTime(){ return now; }
        async resume(){} async suspend(){} async close(){}
        createBuffer(...args){ return buffer(...args); }
        async decodeAudioData(){
            const clip = buffer();
            clip.getChannelData(0).fill(.09,210,720);
            return clip;
        }
        createGain(){ return {gain:{setValueCurveAtTime(){}},connect(){},disconnect(){}}; }
        createBufferSource() {
            return {playbackRate:{value:1},connect(){},disconnect(){},
                start(when,offset,length){plays.push({source:this,when,offset,length});},
                stop(){this.stopped=true;}};
        }
    };
    return {requests,plays,seek:value=>{now=value;}};
}
const tick=()=>new Promise(resolve=>setImmediate(resolve));

test("an early handoff leaves both voices active and cancellation silences both",async t=>{
    const {plays,seek}=clock(t);
    const started=[];
    const speaker=createSpeaker({prepareAhead:true,onSpeech:(active,_,id)=>{if(active)started.push(id);}});
    const run=speaker.read([line("I was going to—","aa"),line("Wait!","bb","overlap")]);
    await tick();
    const a=plays[0];
    assert.ok(a.offset>.12 && a.length<.7);
    seek(.46);
    await new Promise(resolve=>setTimeout(resolve,470));
    assert.equal(plays.length,2);
    assert.ok(plays[1].when < a.length-.04);
    assert.deepEqual(started,["aa","bb"]);
    speaker.stop();
    assert.ok(plays.every(p=>p.source.stopped));
    await assert.rejects(run,{name:"AbortError"});
    speaker.dispose();
});

test("a prepared next page is reused only for an identical authorized excerpt", async t=>{
    for(const changed of [true,false]){
        const {plays,requests}=clock(t);
        const first=line("A step.","ac"), next=line("The door.","cd");
        const speaker=createSpeaker({prepareAhead:true,getNextLine:()=>next});
        const beginning=speaker.read([first]);
        await tick();
        assert.equal(requests.length,2);
        plays[0].source.onended();
        await beginning;
        const second=speaker.read([changed?line("A different page.","ab"):next]);
        await tick();
        assert.equal(requests.filter(r=>r.text==="The door.").length,2);
        assert.equal(requests.length,changed?4:3);
        assert.ok(requests.every(r=>!r.url.includes("openrouter")));
        plays[1].source.onended();
        await second;
        speaker.dispose();
    }
});

test("choice announcements cannot use a cloud voice or prepare future story text",async t=>{
    const {plays,requests}=clock(t);
    let future=0;
    const speaker=createSpeaker({openRouter:true,prepareAhead:true,getNextLine:()=>future++});
    const reading=speaker.read([line("Return to the hall.")],undefined,{localOnly:true});
    await tick();
    assert.equal(requests.length,1);
    assert.equal(requests[0].url,"/sound-library/read-aloud");
    assert.equal(future,0);
    plays[0].source.onended();
    await reading;
    speaker.dispose();
});
