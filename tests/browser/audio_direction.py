"""Offline audio checks. Synthesize real PCM in Chromium with all requests intercepted."""
from pathlib import Path
from urllib.parse import urlparse
from playwright.sync_api import sync_playwright

ASSETS = Path(__file__).resolve().parents[2] / "src/Numa.Application/SoundAssets"
PAGE = """<numa-sound data-plan="/plan" data-reading="test" data-turn="2" data-active="yes"></numa-sound>
<script type="module" src="/reading-sound.js"></script>"""

MEASURE = """async () => {
    const {ReadingMix,measure}=await import('/reading-mix.js?v=12');
    const {dialogueBus}=await import('/reading-dialogue.js?v=3');
    const {InstrumentalScore}=await import('/reading-music.js?v=3');
    const rate=24000;
    const ctx = sec => new OfflineAudioContext(2,sec*rate,rate);
    const power=(clip,start,end,ch=0)=>{
        const pcm=clip.getChannelData(ch).subarray(Math.round(start*rate),Math.round(end*rate));
        return Math.sqrt(pcm.reduce((sum,v)=>sum+v*v,0)/pcm.length);
    };
    const tone=(context,sec,gain=.13)=>{
        const buffer=context.createBuffer(1,sec*rate,rate);
        const pcm=buffer.getChannelData(0);
        for(let i=0;i<pcm.length;i++) pcm[i]=gain*Math.sin(i*2*Math.PI*440/rate);
        return buffer;
    };
    const speech=ctx(8), mix=new ReadingMix(speech,1);
    const background=tone(speech,8);
    const measured=measure(background);
    if(measure(background)!==measured || !(measured.level>.08 && measured.level<.11))
        throw Error("Missing level calibration or measurement cache");
    mix.start(background,'background',0,false,'wind',1,null,{steady:true});
    mix.speech(true,false,2); mix.speech(false,false,2.7);
    mix.speech(true,true,2.86); mix.speech(false,true,4.0);
    const pcm=await speech.startRendering();
    const ref=power(pcm,1.5,1.85);
    const regular=power(pcm,2.3,2.6)/ref;
    const gap=power(pcm,2.75,2.84)/ref;
    const quiet=power(pcm,3.3,3.6)/ref;
    const release=power(pcm,5.7,6)/ref;
    if(Math.abs(regular-.58)>.015 || Math.abs(regular-gap)>.015 ||
        Math.abs(quiet-.29)>.015 || Math.abs(release-1)>.02)
        throw Error("Speech envelope " + JSON.stringify({regular,gap,quiet,release}));
    async function room(profile) {
        const c=ctx(1), mixer=new ReadingMix(c,1);
        mixer.room(profile,0);
        const b=c.createBuffer(1,rate,rate);
        b.getChannelData(0)[rate*.4]=1;
        mixer.start(b,"effect",0);
        const result=await c.startRendering();
        return power(result,.441,.50);
    }
    const hall=await room("hall"), soft=await room("soft"), open=await room("open");
    if(!(hall>.00001 && soft<.000001 && open===0)) throw Error("Room reflections did not follow location");
    // Measure the same recording at the same trim outside and behind glass.
    const rainBytes = await (await fetch("/sound-library/rain-1.mp3")).arrayBuffer();
    const rain = await ctx(1).decodeAudioData(rainBytes);
    async function rainfall(space) {
        const c = ctx(4), mixer = new ReadingMix(c, 1);
        mixer.room(space ? "hall" : "open", 0);
        mixer.start(rain, "background", 0, false, "rain", 1, space, {steady:true});
        return power(await c.startRendering(), 1.4, 3.2);
    }
    const outdoors = await rainfall(null);
    const indoors = await rainfall({roomBoundary:true, from:{metres:3, pan:0, material:"glass"}});
    if (!(indoors > 0 && indoors < outdoors * .8))
        throw Error("Rain screening failed " + JSON.stringify({indoors, outdoors}));
    // Send a real speech-level signal through the actor bus. Independent
    // scene volume is zero. Only the narrator bypasses room reflections.
    async function spoken({placement={},key="aa",delivery="neutral",profile="open",impulse=false,door=false}={}) {
        const c=ctx(2), scene=new ReadingMix(c,0);
        const plan=new EventTarget();
        const state={room:profile,doorOpen:false};
        plan.dialogueAt=()=>state;
        const dialogue=dialogueBus(c,plan);
        const voice=c.createBufferSource(), level=c.createGain();
        voice.buffer=impulse ? c.createBuffer(1,rate*2,rate) : tone(c,2,.1);
        if(impulse) voice.buffer.getChannelData(0)[rate*.4]=1;
        else {
            const values=voice.buffer.getChannelData(0);
            for(let i=0;i<values.length;i++) values[i]=.1*Math.sin(i*2*Math.PI*6200/rate);
        }
        voice.connect(level);
        const stop=dialogue.connect(level,{profile:{key,delivery},placement,word:8});
        if(!stop) level.connect(c.destination);
        voice.start(0);
        const half=door && c.suspend(1);
        const result=c.startRendering();
        if(door){
            await half;
            state.doorOpen=true;
            plan.dispatchEvent(new Event('numa-acoustics'));
            await c.resume();
        }
        const pcm=await result;
        stop?.();
        dialogue.dispose();
        return pcm;
    }
    const actorHall=await spoken({profile:"hall",impulse:true});
    const narration=await spoken({profile:"hall",key:null,impulse:true});
    if(power(actorHall,.442,.505)<.00001 || power(narration,.442,.505)>0)
        throw Error("Narrator did not bypass the actor path");
    const behindDoor=await spoken({placement:{obstacle:"door",pan:-.38},door:true});
    const closed=power(behindDoor,.5,.75), opened=power(behindDoor,1.7,1.95);
    if(!(closed>.002 && opened>closed*2 && opened>1.3*power(behindDoor,1.7,1.95,1)))
        throw Error("Door or audible speaker position failed");
    const direct=power(await spoken(),.4,.8);
    const phone=power(await spoken({placement:{channel:"phone"}}),.4,.8);
    const house=power(await spoken({placement:{channel:"speaker"}}),.4,.8);
    const distant=power(await spoken({placement:{distance:"far"}}),.4,.8);
    if(!(phone>0 && phone<house && house<direct && distant<direct && direct>.02))
        throw Error("Dialogue colour or speech independence failed "+JSON.stringify({direct,phone,house,distant}));
    const ears=ctx(2), spatial=new ReadingMix(ears,1);
    spatial.setHeadphones(true);
    const voice=spatial.start(tone(ears,2),"effect",0,false,"test",1,
        {from:{pan:-.85,metres:1},to:{pan:.85,metres:1}});
    if(voice.hrtf.panningModel!=="HRTF") throw Error("Missing binaural processing");
    const stereo=await ears.startRendering();
    const left=power(stereo,.09,.19,0), right=power(stereo,1.45,1.55,1);
    if(left<=power(stereo,.09,.19,1) || right<=power(stereo,1.45,1.55,0))
        throw Error("HRTF movement did not pass across the listener");
    const musical=ctx(27), score=new InstrumentalScore(musical);
    score.follow({motif:3,colour:1,mood:"urgent",tension:1,variation:1});
    const instruments=new Set([...score.notes].map(n=>n.instrument));
    if(!['felt','bow','glass','drum'].every(name=>instruments.has(name)))
        throw Error("Incomplete score arrangement");
    clearInterval(score.timer);
    const stops=[];
    for (let i=1;i<72;i++) stops.push(musical.suspend(i*.37));
    const rendering=musical.startRendering();
    for(const stop of stops) {
        await stop; score.schedule();
        if(score.notes.size>32) throw Error("Unbounded number of score voices");
        await musical.resume();
    }
    const music=await rendering;
    score.stop();
    const phrase=power(music,7.9,10), rest=power(music,15,19), returnLevel=power(music,21,24);
    if(phrase<.001 || rest>.00001 || returnLevel<.001)
        throw Error("Expected an extended rest and return "+JSON.stringify({phrase,rest,returnLevel}));
    const orchestra=ctx(5), sampled=new InstrumentalScore(orchestra);
    await sampled.prepare();
    const bank=sampled.samples;
    for (const [offset,duration,count] of [[0,4,5],[20,7.25,5],[56.25,8.75,2],[73.75,1,1]])
        for(let n=0;n<count;n++) {
            const start=offset+n*duration;
            if(power(bank,start,start+.35)<.03) throw Error("Empty sampled note");
        }
    sampled.follow({motif:3,colour:1,mood:"urgent",tension:1,variation:1});
    const notes=[...sampled.notes];
    if(!sampled.samples || notes.length<5 || notes.some(n=>n.voice.buffer!==sampled.samples))
        throw Error("Instrument samples did not load");
    sampled.speaker(null);
    if(sampled.notes.size!==notes.length) throw Error("No motif for an unassigned speaker");
    sampled.speaker("deafbead1234567812345678");
    sampled.speaker("deafbead1234567812345678");
    if(sampled.notes.size!==notes.length+2) throw Error("Repeated a speaker motif during the same phrase");
    clearInterval(sampled.timer);
    const recording=await orchestra.startRendering();
    sampled.dispose();
    const sampledPower=power(recording,1,1.9);
    if(sampledPower<.001 || sampledPower>.09 || power(recording,4.7,5)>.00001)
        throw Error("Bad sample level or spill into the next recording "+sampledPower);
    return {regular,gap,quiet,release,hall,soft,open,left,right,phrase,rest,returnLevel,sampledPower,
        direct,phone,house,distant,closed,opened,indoors,outdoors};
}"""


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page()
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        clips = []
        def intercept(route):
            path = urlparse(route.request.url).path
            if path == "/":
                return route.fulfill(body=PAGE, content_type="text/html")
            if path == "/plan":
                layers = [dict(key=f"door:{i}", kind="effect", repeat="once", word=i,
                    files=["/sound-library/door-1.mp3", "/sound-library/door-3.mp3"]) for i in [3, 62]]
                return route.fulfill(json=dict(layers=layers, acoustics="hall",
                    music=dict(motif=2, colour=1, mood="urgent", tension=.9, leadMood="still", leadTension=.2),
                    changes=[dict(word=5,room="tile"),dict(word=9,urgent=True),
                        dict(word=17,hush=True),dict(word=51,room="soft")]))
            if path == "/threshold":
                return route.fulfill(json=dict(acoustics="open", layers=[
                    dict(key="rain",kind="background",repeat="loop",outdoors=True,files=["/sound-library/rain-1.mp3"]),
                    dict(key="room",kind="background",repeat="loop",indoorBed=True,gain=.35,files=["/sound-library/room-1.mp3"]),
                    dict(key="ventilation",kind="background",repeat="loop",roomProfile="tight",word=17,
                         space={"from":dict(pan=0,metres=1,material="panel")},files=["/sound-library/ventilation-1.mp3"])
                ], changes=[dict(word=2,room="shelter"),dict(word=6,room="hall",exteriorDoorOpen=True),
                            dict(word=10,exteriorDoorOpen=False),dict(word=14,exteriorDoorOpen=True),
                            dict(word=17,room="tight"),dict(word=21,room="open")]))
            name = ASSETS / Path(path).name
            if name.is_file():
                if name.suffix == ".mp3" and not name.name.startswith("numa-chamber-"):
                    clips.append(name.name)
                return route.fulfill(path=name)
            route.abort()
        page.route("**/*", intercept)
        page.add_init_script("""localStorage.setItem('numa.reading-audio.v1',
            JSON.stringify({enabled:false,volume:.25,lastVolume:.25,mode:'both'})); Math.random=()=>.25;""")
        page.goto("http://numa.test/")
        print("Speech, spatial and score measurements", page.evaluate(MEASURE))
        clips.clear()
        page.evaluate("""async () => {
            window.sound=document.querySelector('numa-sound');
            sound.headphones=true;
            await sound.cinematic('start');
            sound.speech(true,"whisper");
        }""")
        page.wait_for_function("sound.score.speechGain.gain.value<.26 && sound.buffers.size===1")
        assert page.evaluate("sound.mix.headphones && JSON.parse(localStorage.getItem('numa.reading-audio.v1')).headphones")
        assert page.evaluate("sound.cueWords()") == [3, 62]
        page.evaluate("sound.narratedThrough(3)")
        assert page.evaluate("sound.played.size===0")
        page.evaluate("sound.narratedThrough(4)")
        page.wait_for_function("sound.played.size===1 && sound.buffers.size===2")
        assert page.evaluate("sound.cueWords()") == [62]
        assert len(set(clips)) == 2, clips
        assert page.evaluate("sound.mix.profile==='hall' && sound.score.cue.mood==='still'")
        page.evaluate("sound.narratedThrough(6)")
        assert page.evaluate("sound.mix.profile==='tile' && sound.score.cue.mood==='still'")
        page.evaluate("sound.narratedThrough(10)")
        assert page.evaluate("sound.score.cue.mood==='urgent'")
        page.evaluate("sound.narratedThrough(18)")
        assert page.evaluate("!sound.score.cue && sound.mix.quiet")
        page.evaluate("sound.narratedThrough(63)")
        assert page.evaluate("sound.mix.profile==='soft' && !sound.mix.quiet && sound.score.cue.mood==='still'")
        page.wait_for_function("sound.played.size===2")
        page.evaluate("sound.speech(false)")
        page.wait_for_function("sound.score.speechGain.gain.value>.94")
        page.evaluate("sound.cinematic('end')")
        page.wait_for_function("!sound.layers.size")
        page.evaluate("sound.cinematic('start')")
        page.wait_for_function("sound.cueWords().length===2")
        assert page.evaluate("!sound.performanceCues.size")
        page.evaluate("sound.cinematic('end')")
        page.evaluate("sound.cinematic('start',62)")
        page.wait_for_function("sound.cueWords().length===1")
        assert page.evaluate("sound.cueWords()[0]===62 && sound.mix.profile==='soft'")
        page.evaluate("""() => {
            sound.backgroundPlayback=true;
            Object.defineProperty(document,"hidden",{value:true, configurable:true});
            document.dispatchEvent(new Event('visibilitychange'));
        }""")
        assert page.evaluate("sound.cueWords()[0]===62 && sound.score.cue!==undefined")
        page.evaluate("sound.backgroundPlayback=false")
        page.wait_for_function("!sound.layers.size && !sound.score.cue")
        page.goto("http://numa.test/")
        page.evaluate("""() => {
            window.sound=document.querySelector('numa-sound');
            sound.dataset.plan='/threshold';
            window.voice=key=>[...sound.mix.voices].find(v=>v.key===key && !v.interrupted);
            return sound.cinematic('start');
        }""")
        page.wait_for_function("voice('rain') && voice('room') && !voice('ventilation')")
        page.evaluate("window.rain=sound.layers.get('rain')")
        assert page.evaluate("voice('room').trim.gain.value===0")
        page.evaluate("sound.narratedThrough(3)")
        page.wait_for_function("sound.mix.profile==='shelter' && voice('rain')?.filter.gain.value<-2")
        page.evaluate("sound.narratedThrough(7)")
        page.wait_for_function("sound.mix.profile==='hall' && voice('room')?.trim.gain.value>.2 && voice('rain')?.filter.gain.value>-.5")
        page.evaluate("sound.narratedThrough(11)")
        page.wait_for_function("voice('rain')?.filter.gain.value<-14 && voice('rain')?.range.gain.value<.71")
        page.evaluate("sound.narratedThrough(15)")
        page.wait_for_function("voice('rain')?.filter.gain.value>-.5")
        page.evaluate("sound.narratedThrough(18)")
        page.wait_for_function("sound.mix.profile==='tight' && voice('rain')?.filter.gain.value<-23 && voice('ventilation')")
        page.evaluate("sound.narratedThrough(22)")
        page.wait_for_function("sound.mix.profile==='open' && voice('room')?.trim.gain.value<.01 && voice('ventilation')?.trim.gain.value<.24")
        assert page.evaluate("sound.layers.get('rain')===rain && sound.mix.voices.size<=10")
        assert not errors, errors
        browser.close()
        print("Timed cues, room crossings, filter and gain continuity, headphone preference and speech ducking passed.")


if __name__ == "__main__":
    main()
