"""Run with python tests/browser/reading_sound.py and Playwright Chromium installed.
Renders real Web Audio samples and exercises the production custom element with a local sound plan.
"""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
from threading import Thread
from playwright.sync_api import sync_playwright

ASSETS = Path(__file__).resolve().parents[2] / "src/Numa.Application/SoundAssets"
IMAGE_LOADER = ASSETS.parents[1] / "Numa.Web/wwwroot/reader-image.js"
PAGE = b"""<!doctype html><meta name="viewport" content="width=device-width, initial-scale=1">
<main style="width:100%;height:130vh"><button id="outside">Other action</button></main>
<numa-sound data-plan="/plan" data-reading="probe" data-turn="2" data-active="yes"></numa-sound>
<script type="module" src="/sound-library/reading-sound.js?v=48"></script>"""
OPENING = b"""<!doctype html><html data-tv><main>
<button class="feature-action">Open book</button></main>
<script type="module" src="/sound-library/reading-sound.js?v=48"></script></html>"""


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def respond(self, content, mime):
        self.send_response(200)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        self.wfile.write(content)

    def do_GET(self):
        if self.path == "/":
            return self.respond(PAGE, "text/html")
        if self.path == "/open":
            return self.respond(OPENING, "text/html")
        if self.path == "/reader-image.js":
            return self.respond(IMAGE_LOADER.read_bytes(), "text/javascript")
        if self.path in ("/images/controls/speaker-on.svg", "/images/controls/speaker-off.svg"):
            return self.respond((ASSETS.parents[2] / self.path[1:]).read_bytes(), "image/svg+xml")
        name = self.path.removeprefix("/sound-library/").split("?", 1)[0]
        if "/" in name or name not in {p.name for p in ASSETS.iterdir()}:
            return self.send_error(404)
        path = ASSETS / name
        mime = {".js": "text/javascript", ".svg": "image/svg+xml", ".html": "text/html", ".mp3": "audio/mpeg"}
        self.respond(path.read_bytes(), mime[path.suffix])

    def do_POST(self):
        assert self.headers.get("X-Numa-Sound") == "1"
        def layer(key, source, kind, repeat, gain=1, immediate=False):
            return dict(key=key, files=[f"/sound-library/{source}-1.mp3"], kind=kind, repeat=repeat,
                        gain=gain, immediate=immediate)
        if self.path == "/garden":
            layers = [layer("birds", "birds", "background", "random", immediate=True),
                      layer("wind", "wind", "background", "loop")]
        elif self.path.startswith("/storm"):
            layers = [layer("rain", "rain", "background", "loop"),
                      layer("wind", "wind", "background", "loop", gain=.4),
                      layer("thunder", "thunder", "effect", "random", gain=.8, immediate=self.path == "/storm")]
            if self.path == "/storm-later":
                layers[0]["space"] = {"from": {"pan": -.65, "metres": 9, "material": "wood"}}
        elif self.path == "/dense":
            layers = [layer(f"layer{i}", "stream", "background", "loop") for i in range(12)]
        elif self.path == "/delayed":
            layers = [layer("room", "room", "background", "loop")]
        elif self.path == "/sparse":
            layers = [layer("birds", "birds", "background", "random")]
        elif self.path.startswith("/quiet"):
            layers = []
        else:
            layers = None
        if layers is not None:
            return self.respond(json.dumps({"layers": layers}).encode(), "application/json")
        self.respond(json.dumps({"ambient": ["/sound-library/rain-1.mp3", "/sound-library/rain-2.mp3"],
                                 "effect": ["/sound-library/thunder-1.mp3"]}).encode(), "application/json")

    def log_message(self, fmt, *args):
        pass


MEASURE = r"""async () => {
    const {ReadingMix, maximumVoices} = await import('/sound-library/reading-mix.js?v=19');
    const rate = 32000;
    const random = Math.random;
    Math.random = () => .5;
    const close = (x,y,tol=0.005) => {if(Math.abs(x-y)>tol) throw Error(x + ' vs ' + y);};
    const ctx = sec => new OfflineAudioContext(2,sec*rate,rate);
    function tone(c, seconds, channel) {
        const b=c.createBuffer(2,seconds*rate,rate);b.getChannelData(channel).fill(1);return b;
    }
    function sample(b,t,ch) { return b.getChannelData(ch)[Math.round(t*rate)]; }
    try {
        const c=ctx(6), m=new ReadingMix(c,1);
        const bed=m.start(tone(c,6,0),'background',0), action=m.start(tone(c,.8,1),'effect',2);
        if(m.start(tone(c,.8,1),'effect',2.2)!==null) throw Error('Second foreground sound could overlap');
        const b=await c.startRendering();
        close(sample(b,bed.attackEnd/2,0),bed.level/2);
        close(sample(b,bed.attackEnd+.12,0),bed.level);
        close(sample(b,2+(action.attackEnd-2)/2,1),action.level/2);
        close(sample(b,(action.releaseStart+action.end)/2,1),action.level/2);
        close(sample(b,action.end+.01,1),0);
        const duck=sample(b,2.18,0)/bed.level, recovery=sample(b,3.8,0)/bed.level;
        close(duck,.68,.01); close(recovery,1,.005);
        close(sample(b,(bed.releaseStart+bed.end)/2,0),bed.level/2);
        // Let the first file wrap repeatedly while its successor is "late".
        // Independent channels make the combined crossfade power measurable.
        const joined=ctx(13), loops=new ReadingMix(joined,1);
        const a=loops.start(tone(joined,4,0),"background",0,false,"rain",1,null,{loop:true});
        const other=loops.start(tone(joined,5,1),"background",9,false,"rain",1,null,{loop:true,previous:a});
        const result=await joined.startRendering();
        let minPower=1,maxPower=0;
        for(let i=rate*2;i<rate*12;i+=8){
            const power=Math.hypot(result.getChannelData(0)[i]/a.level,result.getChannelData(1)[i]/other.level);
            minPower=Math.min(minPower,power); maxPower=Math.max(maxPower,power);
        }
        close(minPower,1,.002); close(maxPower,1,.002);
        // Change place before the outgoing room has finished fading in.
        // Both page turns and mute must start at the actual sample level.
        const early=ctx(3), change=new ReadingMix(early,1);
        const room=change.start(tone(early,5,0),"background",0,false,"room",1,null,{loop:true});
        const street=change.start(tone(early,5,1),"background",.35,false,"road",1,null,{loop:true,previous:room});
        close(room.end,street.attackEnd);
        change.release("mute",1);
        const interrupted=await early.startRendering();
        const initial=Math.sin(Math.PI*.5*.35/room.attackEnd);
        close(sample(interrupted,.35,0)/room.level,initial,.001);
        for(const channel of [0,1]) {
            for(const t of [.35,1]) close(sample(interrupted,t-1/rate,channel),sample(interrupted,t,channel),.001);
            close(sample(interrupted,1.04,channel),0);
        }
        close(Math.hypot(sample(interrupted,.8,0)/(room.level*initial),sample(interrupted,.8,1)/street.level),1,.002);
        // A page turn lets audible contacts decay but cancels future steps.
        const steps=ctx(2), walk=new ReadingMix(steps,1);
        const hit=walk.start(tone(steps,1,0),"effect",0,false,"left",1,null,{crisp:true});
        walk.start(tone(steps,1,1),"effect",.52,false,"right",1,null,{crisp:true});
        walk.release("scene",.5);
        const tails=await steps.startRendering();
        if (sample(tails,.6,0)<hit.level*.4) throw Error("Page turn muted the current contact");
        close(sample(tails,.6,1),0);
        close(sample(tails,.8,0),0);
        // Deliberately incompatible ends would click if wrapped without a blend.
        const wrap=ctx(11), single=new ReadingMix(wrap,1);
        const ramp=wrap.createBuffer(1,rate*4,rate);
        const raw=ramp.getChannelData(0);
        for(let i=0;i<raw.length;i++) raw[i]=.5-i/raw.length;
        const continuous=single.start(ramp,"background",0,false,"room",1,null,{loop:true});
        const rendered=(await wrap.startRendering()).getChannelData(0);
        let jump=0;
        for(let i=rate*2;i<rate*10;i++) jump=Math.max(jump,Math.abs(rendered[i]-rendered[i-1])/continuous.level);
        if(jump>.001 || !continuous.source.loop || raw[raw.length-1]>-.49) throw Error("audible loop edge: "+jump);
        // Independent channel samples include the user's trims, the automatic
        // music-bed duck under effects, and the optional extra speech priority.
        const scene=ctx(6), balanced=new ReadingMix(scene,1,{ambientLevel:.4,effectLevel:.2});
        const rain=balanced.start(tone(scene,6,0),'background',0);
        const gate=balanced.start(tone(scene,3,1),'effect',1.5);
        balanced.speech(true,false,2,.45);
        balanced.speech(false,false,2.5);
        const mixed=await scene.startRendering();
        close(sample(mixed,1.8,0)/rain.level,.4*.68);
        close(sample(mixed,1.8,1)/gate.level,.2);
        close(sample(mixed,2.3,0)/rain.level,.4*.68*.58*.45);
        close(sample(mixed,2.3,1)/gate.level,.2*.80*.45);
        close(sample(mixed,4.2,0)/rain.level,.4*.68);
        close(sample(mixed,4.2,1)/gate.level,.2);
        const solo=ctx(4), isolated=new ReadingMix(solo,1);
        isolated.setBalance({ambientLevel:0,effectLevel:.72});
        isolated.start(tone(solo,4,0),'background',0);
        const knock=isolated.start(tone(solo,1,1),'effect',1.5);
        const actionOnly=await solo.startRendering();
        close(sample(actionOnly,1.8,0),0,.0001);
        close(sample(actionOnly,1.8,1)/knock.level,.72);
        // Even a burst of muted effects leaves the selected ambience intact.
        const garden=ctx(6), quiet=new ReadingMix(garden,1,{effectLevel:0});
        const breeze=quiet.start(tone(garden,6,0),'background',0);
        for(let i=0;i<5;i++) quiet.start(tone(garden,3,1),'effect',1.5,false,'tap'+i);
        const ambientOnly=await garden.startRendering();
        close(sample(ambientOnly,2,0)/breeze.level,1);
        close(sample(ambientOnly,2,1),0,.0001);
        // Interrupt a settled bed and let another enter at the same time. A third
        // background is rejected until the old tail ends. Both channels are measured.
        const d=ctx(7), x=new ReadingMix(d,1);
        const first=x.start(tone(d,7,0),'background',0);
        const tail=x.release('scene',1.5);
        if(tail<2) throw Error('Retiring background was cut short');
        const next=x.start(tone(d,5,1),'background',1.5);
        if(x.start(tone(d,2,1),'background',1.55)!==null) throw Error('Third background admitted');
        const mix=await d.startRendering();
        close(sample(mix,1.5+tail/2,0),first.level/2);
        if(sample(mix,1.5+tail/2,1)<=.01) throw Error('No actual crossfade');
        close(sample(mix,1.5+tail+.001,0),0);
        const many=ctx(3), layers=new ReadingMix(many,1);
        for(let i=0;i<maximumVoices;i++) {
            if(!layers.start(tone(many,2,0),'effect',.2,false,'layer'+i)) throw Error('Missing layer '+i);
        }
        if(layers.start(tone(many,2,0),'effect',.21,false,'overflow')) throw Error('Exceeded the simultaneous voice limit');
        const dense=await many.startRendering();
        const peak=dense.getChannelData(0).reduce((max,sample)=>Math.max(max,Math.abs(sample)),0);
        if(peak>.9 || peak<.8) throw Error('Unexpected headroom at full capacity: '+peak);
        // Mute partway up two attacks. The samples immediately on either side of
        // mute must be continuous; both channels must reach zero in 35 ms.
        const z=ctx(2), short=new ReadingMix(z,1);
        short.start(tone(z,2,0),'background',0);short.start(tone(z,.4,1),'effect',.2);
        const mute=short.release('mute',.22);
        const cut=await z.startRendering();
        for(const lane of [0,1]) {
            close(sample(cut,.22-.0005,lane),sample(cut,.22+.0005,lane),.009);
            close(sample(cut,.22+mute+.001,lane),0);
        }
        // External decoding may produce a full-scale signal. The extra protection
        // is attenuation-only and does not change the user's master setting.
        const q=ctx(1), ext=new ReadingMix(q,1);
        const loud=tone(q,1,0); loud.getChannelData(1).fill(1);
        const external=ext.start(loud,'effect',0,true);
        const externalRender=await q.startRendering();
        close(sample(externalRender,.3,0),.35*.075,.002);
        const tv=ctx(4), tvMix=new ReadingMix(tv,.65);
        const air=tv.createBuffer(1,3*rate,rate);
        const data=air.getChannelData(0);
        for(let i=0;i<data.length;i++) data[i]=.011*Math.sin(i*2*Math.PI*320/rate);
        tvMix.start(air,"background",0,true,"room:continuous",.4467,null,{loop:true});
        const signal=(await tv.startRendering()).getChannelData(0).subarray(2*rate,3*rate);
        const energy=Math.sqrt(signal.reduce((s,v)=>s+v*v,0)/signal.length);
        if(energy<.002 || energy>.006) throw Error("TV room tone out of range: "+energy);
        async function spatial(from, to, frequency) {
            const c=ctx(3), mix=new ReadingMix(c,1);
            const buffer=c.createBuffer(1,3*rate,rate);
            const pcm=buffer.getChannelData(0);
            for(let i=0;i<pcm.length;i++) pcm[i]=Math.sin(i*2*Math.PI*frequency/rate);
            mix.start(buffer,"effect",0,false,"test",1,{from,to});
            const result=await c.startRendering();
            return (second,channel=0)=>{
                const values=result.getChannelData(channel).subarray(second*rate,(second+.05)*rate);
                return Math.sqrt(values.reduce((sum,v)=>sum+v*v,0)/values.length);
            };
        }
        const left={pan:-.9,metres:1,material:"open"}, right={...left,pan:.9};
        const pass=await spatial(left,right,500);
        if(pass(.12)<pass(.12,1)*3 || pass(2.5,1)<pass(2.5)*3) throw Error("Source did not move across the listener");
        const near=await spatial(left,null,5500);
        const far=await spatial({...left,metres:20},null,5500);
        const wall=await spatial({...left,material:"stone"},null,5500);
        const bass=await spatial({...left,material:"stone"},null,150);
        if(far(1)>.45*near(1) || bass(1)<wall(1)*6) throw Error("Missing range loss or material filtering");
        return {ambientAttackMs:bed.attackEnd*1000,ambientReleaseMs:(bed.end-bed.releaseStart)*1000,
            farToNear:far(1)/near(1), stoneHighToLow:wall(1)/bass(1),
            effectAttackMs:(action.attackEnd-action.start)*1000,effectReleaseMs:(action.end-action.releaseStart)*1000,
            duckRatio:duck,recoveredRatio:recovery,crossfadeTailMs:tail*1000,muteMs:mute*1000,externalPeak:external.level,peak,
            minPower,maxPower,maximumLoopStep:jump};
    } finally { Math.random=random; }
}"""


def check_tv_sound(browser, origin):
    """Model a TV WebView which accepts a context only inside the actual OK gesture."""
    page = browser.new_page(viewport={"width": 1280, "height": 720})
    errors = []
    ambience = []
    page.on("request", lambda r: ambience.append(r.headers.get("x-numa-ambience")) if r.method == "POST" else None)
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.add_init_script("""
        let accepted = false;
        window.created = 0;
        for (const type of ["keydown", "pointerup", "click"]) {
            window.addEventListener(type, e => {
                accepted = e.isTrusted;
                setTimeout(() => accepted = false, 0);
            }, true);
        }
        window.AudioContext = class extends window.AudioContext {
            constructor() {
                if (!accepted) throw Error("No activation");
                super();
                ++created;
                window.clock = this;
            }
        }
        window.mount = () => {
            const player = document.createElement('numa-sound');
            Object.assign(player.dataset, {active:"yes",reading:"tv",plan:"/garden",turn:"1"});
            document.body.append(player);
            window.player = player;
        };
    """)
    page.goto(origin + "/open")
    button = page.get_by_role("button", name="Open book")
    button.focus()
    page.keyboard.press("Enter")
    assert page.evaluate("created === 1 && !document.querySelector('numa-sound')")
    page.evaluate("""() => {
        window.intro = document.body.appendChild(document.createElement('dialog'));
        intro.className = 'reading-intro';
        intro.showModal();
    }""")
    page.evaluate("() => new Promise(resolve => setTimeout(() => { mount(); resolve() }, 40))")
    page.wait_for_function("player.ctx === clock && player.playing")
    page.evaluate("player.refresh()")
    assert not ambience and page.evaluate("!player.plan && player.mix.voices.size === 0")
    page.evaluate("intro.close(); player.updateMedia()")
    playing = "player.playing && [...player.mix.voices].some(v=>v.key==='wind' && !v.interrupted)"
    page.wait_for_function(playing, timeout=8000)
    assert ambience and all(value == "continuous" for value in ambience), ambience
    assert page.evaluate("player.ctx===clock && player.pref.volume===.65 && player.audioMode==='effects' && !player.music")
    page.evaluate("""() => {
        window.meter = player.ctx.createAnalyser();
        player.mix.master.connect(meter);
        window.signal = new Float32Array(meter.fftSize);
    }""")
    audible = "() => {meter.getFloatTimeDomainData(signal);return signal.some(v=>Math.abs(v)>.0001)}"
    page.wait_for_function(audible, timeout=8000)
    page.evaluate("player.remove(); mount()")
    page.wait_for_function(playing, timeout=8000)
    assert page.evaluate("player.ctx===clock && created===1")
    page.evaluate("player.ctx.suspend()")
    page.wait_for_function("!player.playing")
    page.keyboard.press("ArrowRight")
    page.wait_for_function(playing, timeout=8000)
    speaker = page.get_by_role("button", name="Reading sounds", exact=True)
    speaker.focus()
    page.keyboard.press("ArrowUp")
    page.get_by_role("slider").fill("41")
    speaker.click()
    assert page.evaluate("!player.pref.enabled && player.pref.volume===.41")
    page.reload()
    page.get_by_role("button", name="Open book").click()
    page.evaluate("mount()")
    page.keyboard.press("ArrowDown")
    assert page.evaluate("!created && !player.pref.enabled && player.pref.volume===.41")
    page.get_by_role("button", name="Reading sounds", exact=True).click()
    page.wait_for_function(playing, timeout=8000)
    assert page.evaluate("player.pref.volume===.41")
    page.get_by_role("button", name="Reset levels", exact=True).click()
    assert page.evaluate("player.pref.volume===.65")
    assert not errors, errors
    page.close()
    print("TV gesture handoff, audible scene output, resume, saved levels and explicit mute passed.")


def check_authored_atmosphere(browser, origin):
    """Run the same page in cinema and ordinary reading using real, local Web Audio."""
    page = browser.new_page()
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.add_init_script("localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false}))")
    page.goto(origin)
    page.evaluate("""async () => {
        window.player = document.querySelector("numa-sound");
        window.passage = document.body.appendChild(document.createElement("article"));
        passage.dataset.paginate = "";
        window.bed = "atmosphere:authored";
        window.activeBed = () => player.layers.get(bed)?.voice;
        window.clip = id => "/sound-library/generated-" + id.repeat(64) + ".mp3";
        window.loads = [];
        window.scene = {key:bed,kind:"background",repeat:"loop",atmosphere:true,
            word:2,files:[clip("a")],gain:.35,switches:[
                {word:4,files:[clip("a")],gain:.6},
                {word:5,files:[],gain:null},
                {word:7,files:[clip("b")],gain:.24},
                {word:9,files:["https://invalid.example/clip.mp3"]},
                {word:10,files:[],gain:null},
                {word:12,files:[clip("c")],gain:.7}
            ]};
        const original = window.fetch;
        window.fetch = (url,options) => {
            if (options?.method==="POST") return Promise.resolve(Response.json({layers:[scene]}));
            loads.push(url);
            return original("/sound-library/room-1.mp3",options);
        };
        window.display = async (start,end) => {
            Object.assign(passage.dataset,{soundStart:String(start),soundEnd:String(end)});
            await player.refresh();
            await player.settled();
        };
        await player.cinematic("start");
    }""")
    assert page.evaluate("!loads.length && !player.cueWords().length")
    page.evaluate("display(0,12)")
    assert page.evaluate("player.cueWords()") == [2, 4, 5, 7, 10]
    page.evaluate("player.narratedThrough(2)")
    assert page.evaluate("!loads.length && !activeBed()")
    page.evaluate("player.narratedThrough(3)")
    page.wait_for_function("!!activeBed()")
    page.evaluate("window.firstBed=activeBed(); player.narratedThrough(5)")
    assert page.evaluate("activeBed()===firstBed && player.layers.get(bed).effectiveGain===.6")
    page.evaluate("player.narratedThrough(6)")
    assert page.evaluate("""!activeBed() && firstBed.interrupted && firstBed.end-firstBed.interrupted.time>=2 &&
        loads.length===1 && loads[0]===clip("a")""")
    assert page.evaluate("player.cueWords()") == [7, 10]
    page.evaluate("player.narratedThrough(8)")
    page.wait_for_function("!!activeBed()")
    assert page.evaluate("""loads.length===2 && loads[1]===clip("b") &&
        Math.abs(activeBed().trim.gain.value-.24)<.001""")
    page.evaluate("player.narratedThrough(14)")
    assert page.evaluate("!player.layers.has(bed) && !player.cueWords().length && loads.length===2")
    # Seeking into a rest must keep only the visible, still upcoming changes.
    page.evaluate("player.cinematic('start',6)")
    page.wait_for_function("player.cueWords().length===2 && !player.staging")
    assert page.evaluate("!activeBed() && player.cueWords()[0]===7 && loads.length===2")
    page.evaluate("player.cinematic('end')")
    page.evaluate("""() => {
        player.buffers.clear();
        loads.length=0;
        passage.dataset.soundEnd="10";
        passage.dataset.soundPace="300";
    }""")
    page.get_by_role("button", name="Reading sounds", exact=True).click()
    page.wait_for_function("!!activeBed()")
    assert page.evaluate("""loads.length===1 && loads[0]===clip("a") && player.cueWords()[0]===4""")
    page.wait_for_function("!activeBed() && player.cueWords()[0]===7")
    page.wait_for_function("!!activeBed()")
    assert page.evaluate("""loads.length===2 && loads[1]===clip("b") && !player.cueWords().length &&
        Math.abs(activeBed().trim.gain.value-.24)<.001""")
    page.evaluate("window.lastBed=activeBed(); display(0,12)")
    assert page.evaluate("lastBed===activeBed() && player.cueWords()[0]===10")
    page.wait_for_function("lastBed.interrupted && !player.layers.has(bed)")
    assert page.evaluate("loads.length===2")
    page.evaluate("""async () => {
        Object.assign(scene,{word:null,files:[],switches:[{word:15,files:[clip('c')],gain:.7}]});
        await player.cinematic("start",12);
        await display(12,18);
    }""")
    assert page.evaluate("!activeBed() && loads.length===2 && player.cueWords()[0]===15")
    page.evaluate("player.narratedThrough(16)")
    page.wait_for_function("!!activeBed()")
    assert page.evaluate("loads.length===3 && loads[2]===clip('c') && player.layers.get(bed).gain===.7")
    # A pending replacement cannot outlive a stop. A failed download should
    # leave the next entrance intact just as a deliberate silence would.
    page.evaluate("""async () => {
        const fetchNow=window.fetch;
        window.fetch=(url,options)=>{
            if (url===clip("d")) return new Promise((resolve,reject)=>{
                window.delayedBed=options.signal;
                delayedBed.addEventListener("abort",()=>reject(delayedBed.reason),{once:true});
            });
            if (url===clip("e")) return Promise.resolve(new Response("",{status:404}));
            return fetchNow(url,options);
        };
        window.carried=activeBed();
        Object.assign(scene,{files:[clip("c")],gain:.7,switches:[
            {word:19,files:[clip("d")]},{word:20,files:[]},{word:21,files:[clip("c")]},
            {word:22,files:[clip("e")]},{word:23,files:[clip("b")],gain:.4}]});
        await display(18,24);
        player.narratedThrough(20);
    }""")
    assert page.evaluate("activeBed()===carried && !delayedBed.aborted")
    page.evaluate("player.narratedThrough(21)")
    assert page.evaluate("delayedBed.aborted && carried.interrupted && !activeBed()")
    page.evaluate("player.narratedThrough(22)")
    page.wait_for_function("!!activeBed()")
    page.evaluate("player.narratedThrough(23)")
    page.wait_for_function("!activeBed() && player.cueWords()[0]===23")
    page.evaluate("player.narratedThrough(24)")
    page.wait_for_function("!!activeBed() && player.layers.get(bed).gain===.4")
    page.evaluate("""async () => {
        Object.assign(scene,{word:26,files:[clip("b")],switches:[]});
        await display(24,28);
    }""")
    assert page.evaluate("!activeBed() && player.cueWords()[0]===26")
    assert not errors, errors
    page.close()
    print("Authored ambience timing, gain changes, silent gaps, restarts and visible-page bounds passed.")


def main():
    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    Thread(target=server.serve_forever, daemon=True).start()
    try:
        with sync_playwright() as pw:
            browser = pw.chromium.launch(headless=True)
            check_authored_atmosphere(browser, f"http://127.0.0.1:{server.server_port}")
            check_tv_sound(browser, f"http://127.0.0.1:{server.server_port}")
            ctx = browser.new_context(viewport={"width": 1366, "height": 768})
            page = ctx.new_page()
            # This scenario begins with effects off, independently of first-run defaults.
            page.add_init_script("""if (!localStorage.getItem('numa.reading-audio.v1')) {
                localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false, volume:.25, lastVolume:.25}));
            }""")
            errors = []
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.goto(f"http://127.0.0.1:{server.server_port}")
            measured = page.evaluate(MEASURE)
            print("Offline PCM measurements:", json.dumps(measured, indent=2))
            button = page.get_by_role("button", name="Reading sounds", exact=True)
            for width in [1366, 390]:
                page.set_viewport_size({"width":width, "height":768})
                bounds = button.bounding_box()
                assert bounds and bounds["width"] >= 44 and bounds["height"] >= 44
                assert width-18 <= bounds["x"]+bounds["width"] <= width-7
                assert 750 <= bounds["y"]+bounds["height"] <= 761
                page.evaluate("window.scrollTo(0, 100000)")
                assert abs(button.bounding_box()["y"] - bounds["y"]) <= 1
            button.focus()
            page.keyboard.press("Space")
            # Audio continues when Chromium throttles repaint callbacks.
            # Poll the actual Web Audio state independently of animation frames.
            page.wait_for_function("document.querySelector('numa-sound').mix?.voices.size===2", polling=25)
            assert button.get_attribute("aria-pressed") == "true"
            assert page.locator("numa-sound img.on").is_visible()
            page.keyboard.press("Tab")
            assert page.get_by_role("slider", name="Volume").evaluate("e => e.getRootNode().activeElement===e")
            assert page.get_by_role("slider").input_value() == "25"
            page.get_by_role("slider").fill("73")
            assert page.get_by_role("slider").get_attribute("aria-valuetext") == "73%"
            assert page.locator("numa-sound label strong").text_content() == "73%"
            assert button.get_attribute("aria-expanded") == "true"
            page.keyboard.press("Escape")
            assert button.get_attribute("aria-expanded") == "false"
            assert not page.get_by_role("slider").count()
            page.evaluate("""async () => {
                window.player=document.querySelector('numa-sound');
                window.turn=(n,plan)=>Object.assign(player.dataset,{turn:String(n),plan});
                window.voice=key=>[...player.mix.voices].find(v=>v.key===key && !v.interrupted);
                // This transition checks the crossfade itself. Decode the two storm
                // clips first so disk latency cannot consume the old bird sample.
                // Delayed and superseded downloads have separate checks below.
                const signal = new AbortController().signal;
                for (const clip of ['rain', 'thunder'])
                    await player.load({files:['/sound-library/' + clip + '-1.mp3']}, signal);
                turn(3,'/garden');
            }""")
            # Queue the storm while both beds are actually established. A
            # fixed browser sleep can outlast the remaining bird sample when
            # loading/decoding wind is slow, making a long fade impossible.
            page.wait_for_function("""() => {
                const b=voice('birds'), w=voice('wind'), t=player.ctx.currentTime;
                if(!b || !w || t<b.attackEnd || b.end-t<4 || w.end-t<5) return false;
                window.oldBird=b; window.oldWind=w;
                turn(4,'/storm');
                return true;
            }""", polling=25)
            page.wait_for_function("voice('rain') && voice('thunder') && oldBird.interrupted", polling=25)
            assert page.evaluate("""() => {
                window.rain=voice('rain');
                window.thunder=voice('thunder');
                window.thunderLayer=player.layers.get('thunder');
                return oldBird.end-oldBird.interrupted.time>=2 && oldBird.end>rain.start &&
                    !player.layers.has('birds') && oldWind===voice('wind') && player.layers.get('wind').gain===.4;
            }""")
            page.evaluate("turn(5,'/storm-later')")
            page.wait_for_function("player.turnKey==='probe/5'")
            assert page.evaluate("""rain===voice('rain') && thunder===voice('thunder') &&
                thunderLayer===player.layers.get('thunder')""")
            page.wait_for_function("!player.mix.voices.has(oldBird)", timeout=5500)
            assert page.evaluate("""!voice('birds') && rain===voice('rain') && oldWind===voice('wind') &&
                rain.pan.pan.value<-.6 && rain.range.gain.value<.5 && rain.filter.gain.value<-14""")
            # A slow download from a superseded scene cannot switch the
            # environment back or interrupt the current wind and rain.
            page.evaluate("""() => {
                const fetchNow=window.fetch;
                window.fetch=async (url,options)=>{
                    if(String(url).endsWith('/room-1.mp3')) {
                        await new Promise(resolve=>window.releaseRoom=resolve);
                    }
                    return fetchNow(url,options);
                };
                turn(6,'/delayed');
            }""")
            page.wait_for_function("!!window.releaseRoom")
            assert page.evaluate("rain===voice('rain') && !voice('room')")
            page.evaluate("turn(7,'/storm-later')")
            page.wait_for_function("player.turnKey==='probe/7'")
            page.evaluate("releaseRoom()")
            page.wait_for_timeout(80)
            assert page.evaluate("rain===voice('rain') && !voice('room')")
            page.evaluate("turn(8,'/dense')")
            page.wait_for_function("player.layers.size===12 && [...player.mix.voices].filter(v=>!v.interrupted).length===12", timeout=6000)
            page.wait_for_function("player.mix.voices.size===12 && thunderLayer.controller.signal.aborted")
            page.evaluate("turn(9,'/quiet')")
            page.wait_for_function("player.layers.size===0 && [...player.mix.voices].every(v=>v.interrupted)")
            page.wait_for_function("player.mix.voices.size===0")
            page.evaluate("turn(10,'/sparse')")
            page.wait_for_function("player.layers.has('birds')")
            assert page.evaluate("!voice('birds')")
            page.wait_for_function("!!voice('birds')", timeout=8000)
            # The replacement has not decoded yet. The obsolete layer should
            # still begin retiring rather than staying audible indefinitely.
            page.evaluate("window.lateBird=voice('birds'); window.releaseRoom=null; turn(11,'/delayed')")
            page.wait_for_function("!!window.releaseRoom && !!lateBird.interrupted", timeout=2500)
            assert page.evaluate("!player.layers.has('birds') && !voice('room')")
            page.evaluate("releaseRoom()")
            page.wait_for_function("!!voice('room')", timeout=4000)
            # Studio can change the displayed segment without taking a new turn.
            page.evaluate("turn(11,'/quiet?part=1')")
            page.wait_for_function("player.layers.size===0 && !voice('room')")
            # The reader must wait for the real page bounds even with autoplay
            # enabled. Reloading a new segment at the same offsets replaces it.
            page.evaluate("""() => {
                window.plans=[];
                const fetchNow=window.fetch;
                window.fetch=(url,options)=>{
                    if(options?.method==='POST') plans.push(String(url));
                    return fetchNow(url,options);
                };
                window.passage=document.createElement('article');
                passage.dataset.paginate='';
                document.body.append(passage);
                turn(12,'/storm?source=paused');
            }""")
            page.wait_for_timeout(120)
            assert page.evaluate("plans.length===0")
            page.evaluate("""() => {
                Object.assign(passage.dataset,{soundStart:'7',soundEnd:'19'});
                passage.dispatchEvent(new CustomEvent('numa-reader-page',{bubbles:true}));
            }""")
            page.wait_for_function("player.layers.has('rain')")
            assert page.evaluate("plans.length===1 && plans[0].endsWith('?source=paused&start=7&end=19')")
            page.evaluate("turn(12,'/quiet?source=continued')")
            page.wait_for_function("player.layers.size===0")
            assert page.evaluate("plans.length===2 && plans[1].endsWith('?source=continued&start=7&end=19')")
            # A rain bed spans the page turn. The next explicit roll must follow
            # its new word even if a random roll is already scheduled.
            page.evaluate("""async () => {
                const original = window.fetch;
                const rain = {key:"rain", files:["/sound-library/rain-1.mp3","/sound-library/rain-2.mp3"],
                    kind:"background", repeat:"loop"};
                const roll = {key:"thunderroll", files:["/sound-library/thunderroll-1.mp3"],
                    kind:"background", repeat:"random", variation:{minGap:8,maxGap:38,
                    minIntensity:.44,maxIntensity:1.22,minRate:.84,maxRate:1.05}};
                window.fetch = (url,options) => {
                    if (url.pathname !== "/rolls") return original(url,options);
                    const start=Number(url.searchParams.get("start"));
                    const word=start===0 ? 2 : start===8 ? 10 : null;
                    const room = {key:"room",kind:"background",repeat:"loop",atmosphere:true,
                        files:["/sound-library/atmolibrary-1.mp3"],
                        switches:start===8 ? [{word:12,files:["/sound-library/atmokitchen-2.mp3"]}] : []};
                    return Promise.resolve(Response.json({layers:[rain,room,{...roll,word,immediate:word!==null}]}));
                };
                window.words = (a,b) => {
                    Object.assign(passage.dataset,{soundStart:String(a),soundEnd:String(b)});
                    passage.dispatchEvent(new CustomEvent("numa-reader-page",{bubbles:true}));
                };
                player.dataset.plan="/rolls";
                Object.assign(passage.dataset,{soundStart:"0",soundEnd:"3"});
                await player.cinematic("start");
                await player.settled();
                player.narratedThrough(3);
            }""")
            page.wait_for_function("() => !!voice('rain') && !!voice('thunderroll') && !!voice('room')", polling=30)
            assert page.evaluate("""() => {
                window.firstRoom = voice('room');
                const length = firstRoom.source.buffer.duration;
                return length > 67 && firstRoom.naturalEnd - firstRoom.start < length*.97;
            }""")
            page.evaluate("window.firstRain=voice('rain'); window.firstRoll=voice('thunderroll'); words(3,8)")
            page.wait_for_function("player.key.endsWith('/3/8') && player.plan && !player.staging")
            assert page.evaluate("firstRain===voice('rain') && firstRoll===voice('thunderroll')")
            page.evaluate("words(8,15)")
            page.wait_for_function("player.layers.get('thunderroll')?.waiting")
            page.evaluate("player.narratedThrough(10)")
            assert page.evaluate("player.cueWords().includes(10) && !firstRoll.interrupted")
            page.evaluate("player.narratedThrough(11)")
            page.wait_for_function("""[...player.mix.voices].some(v=>v.key==='thunderroll' && v!==firstRoll &&
                !v.interrupted && v.source.playbackRate.value >= .839 && v.source.playbackRate.value <= 1.051)""")
            assert page.evaluate("firstRain===voice('rain') && player.cueWords().includes(12) && firstRoom===voice('room')")
            page.evaluate("player.narratedThrough(13)")
            page.wait_for_function("""[...player.mix.voices].some(v=>v.key==='room' && v!==firstRoom &&
                !v.interrupted && v.source.buffer.duration>78)""")
            assert page.evaluate("firstRain===voice('rain') && !player.cueWords().includes(12)")
            page.wait_for_function("""() => [...player.mix.voices].some(v=>v.key==='rain' && v.start>firstRain.start &&
                v.start<=firstRain.releaseStart+.15 && v.source.buffer!==firstRain.source.buffer)""", polling=40, timeout=12000)
            page.evaluate("player.cinematic('end')")
            page.evaluate("""() => {
                const original = window.fetch;
                const layer = (key, file) => ({key, files:[file], kind:'background', repeat:'loop', gain:.5});
                const baseline = ['wind','hearth','stream','rain','ventilation'].map(key => layer(key,`/sound-library/${key}-1.mp3`));
                const file = `/sound-library/generated-${'1'.repeat(64)}.mp3`;
                window.fetch = async (url, options) => {
                    if (String(url).endsWith('/enrichment')) {
                        if (options.headers['X-Numa-Sound-Stage'] === 'baseline') return Response.json({layers:baseline,canEnrich:true});
                        await new Promise(resolve => window.finishDetail=resolve);
                        return Response.json({layers:[...baseline,layer('detail',file)]});
                    }
                    return original(url===file ? '/sound-library/coast-1.mp3' : url,options);
                };
                passage.remove();
                turn(13,'/enrichment');
            }""")
            page.wait_for_function("window.finishDetail && voice('wind') && player.layers.size===5")
            assert page.get_by_role("status", name="Preparing scene sounds").is_visible()
            page.evaluate("window.baselineWind=voice('wind'); finishDetail()")
            page.wait_for_function("() => !!voice('detail') && !player.hasAttribute('data-enriching')",polling=30)
            assert page.evaluate("baselineWind===voice('wind') && player.layers.size===6")
            # A failed or evicted CC0 preview must leave its own local recording available.
            assert page.evaluate("""async () => {
                const original = window.fetch;
                try {
                    for (const id of ['freesound-33','commons-10000000033'])
                    for (const response of [() => new Response('',{status:404}), () => new Response('corrupt')]) {
                        window.fetch = (url,options) => String(url).includes(id) ?
                            Promise.resolve(response()) : original(url,options);
                        const clip = await player.load({files:['/sound-library/'+id+'.mp3'],
                            fallbackFiles:['/sound-library/doorknock-1.mp3']},new AbortController().signal);
                        if (!clip?.file.endsWith('/doorknock-1.mp3') || !clip.buffer.duration) return false;
                    }
                    return true;
                } finally { window.fetch = original; }
            }""")
            page.evaluate("""() => {
                const original = window.fetch;
                const file = '/sound-library/freesound-900.mp3';
                window.fetch = async (url,options) => {
                    if (String(url).endsWith('/late-preview')) {
                        const base = options.headers['X-Numa-Sound-Stage'] === 'baseline';
                        if (!base) await new Promise(resolve=>window.releasePreview=resolve);
                        return Response.json({layers:[{key:'custom:6',files:[base ? '/sound-library/heels-1.mp3' : file],
                            kind:'effect',repeat:'once',gain:.5,immediate:true}],canEnrich:base});
                    }
                    return original(url===file ? '/sound-library/heels-2.mp3' : url,options);
                };
                turn(14,'/late-preview');
            }""")
            page.wait_for_function("window.releasePreview && voice('custom:6')")
            page.evaluate("window.originalContact=voice('custom:6'); releasePreview()")
            page.wait_for_function("!player.hasAttribute('data-enriching')")
            assert page.evaluate("originalContact===voice('custom:6')")
            button.click()
            assert button.get_attribute("aria-pressed") == "false"
            page.wait_for_function("document.querySelector('numa-sound').mix.voices.size===0", timeout=2500)
            assert page.locator("numa-sound img.off").is_visible()
            page.reload()
            button.focus()
            assert page.get_by_role("slider").input_value() == "73"
            assert button.get_attribute("aria-pressed") == "false"
            page.evaluate("""() => {
                const sound=document.querySelector('numa-sound');
                sound.setMixLevel('ambientLevel', .38);
                sound.setMixLevel('effectLevel', .61);
                sound.setSpeechPriority(true);
                sound.headphones = true;
            }""")
            ambience = page.get_by_role("button", name="Ambience", exact=True)
            effects = page.get_by_role("button", name="Action effects", exact=True)
            reset = page.get_by_role("button", name="Reset levels", exact=True)
            assert "38%" in ambience.inner_text() and "61%" in effects.inner_text()
            ambience.press("Space")
            assert ambience.get_attribute("aria-pressed") == "false"
            assert "Muted" in ambience.inner_text() and "61%" in effects.inner_text()
            effects.click()
            assert effects.get_attribute("aria-pressed") == "false"
            assert button.get_attribute("aria-pressed") == "false"
            page.reload()
            button.focus()
            page.keyboard.press("ArrowUp")
            assert page.get_by_role("slider").evaluate("e => e.getRootNode().activeElement===e")
            assert "Muted" in ambience.inner_text() and "Muted" in effects.inner_text()
            effects.click()
            assert "Muted" in ambience.inner_text() and "61%" in effects.inner_text()
            ambience.click()
            assert "38%" in ambience.inner_text() and ambience.get_attribute("aria-pressed") == "true"
            reset.click()
            assert page.get_by_role("slider").input_value() == "25"
            assert "100%" in ambience.inner_text() and "100%" in effects.inner_text()
            assert page.evaluate("""() => {
                const p=JSON.parse(localStorage.getItem('numa.reading-audio.v1'));
                return !p.enabled && p.headphones && p.speechPriority && p.mode==='effects' &&
                    p.lastAmbientLevel===1 && p.lastEffectLevel===1 && p.musicLevel===.35;
            }""")
            page.evaluate("""() => {
                const key='numa.reading-audio.v1';
                localStorage.setItem(key,JSON.stringify({...JSON.parse(localStorage.getItem(key)),
                    ambientLevel:-2,effectLevel:9,musicLevel:'loud',speechPriority:'no',lastVolume:'invalid'}));
            }""")
            page.reload()
            assert page.evaluate("""() => {
                const p=document.querySelector('numa-sound').pref;
                return !p.enabled && p.ambientLevel===0 && p.effectLevel===1 && p.musicLevel===.35 &&
                    !p.speechPriority && p.lastVolume===.25;
            }""")
            page.evaluate("""async () => {
                await import('/reader-image.js');
                const loader = document.body.appendChild(document.createElement('numa-reader-image'));
                const panel = document.body.appendChild(document.createElement('img'));
                panel.alt = 'Baseline';
                const previousFetch = window.fetch;
                window.fetch = async (url, options) => {
                    if (url === '/candidate/1' && options.headers['X-Numa-Image'] === '1') {
                        return new Response(null,{status:202,headers:{Location:'/candidate/status'}});
                    }
                    if (String(url).endsWith('/candidate/status') || url === '/candidate/3') return Response.json({url:'/ready'});
                    if (String(url).endsWith('/ready')) {
                        await new Promise(resolve => window.finishImage=resolve);
                        return new Response('<svg xmlns="http://www.w3.org/2000/svg" width="2" height="2"/>', {headers:{'Content-Type':'image/svg+xml'}});
                    }
                    if (url === '/candidate/2') return new Response(null,{status:204});
                    return previousFetch(url, options);
                };
                window.imageFixture = {loader,panel, receiver:{async invokeMethodAsync(_, reading, turn, url, pending) {
                    panel.dataset.pending = String(pending);
                    if(url) { panel.src=url; panel.alt=String(turn); }
                }}};
                numaReaderImage.start(loader,'/candidate/1',imageFixture.receiver,'reading',1);
            }""")
            page.wait_for_function("imageFixture.panel.dataset.pending==='true' && !!window.finishImage")
            assert page.evaluate("imageFixture.panel.alt==='Baseline'")
            page.evaluate("finishImage()")
            page.wait_for_function("imageFixture.panel.alt==='1' && imageFixture.panel.naturalWidth===2")
            assert page.evaluate("imageFixture.panel.dataset.pending==='false'")
            page.evaluate("window.finishImage=null; numaReaderImage.start(imageFixture.loader,'/candidate/3',imageFixture.receiver,'reading',3)")
            page.wait_for_function("!!window.finishImage")
            page.evaluate("numaReaderImage.start(imageFixture.loader,'/candidate/2',imageFixture.receiver,'reading',2); finishImage()")
            page.wait_for_timeout(80)
            assert page.evaluate("imageFixture.panel.alt==='1'")
            assert not errors, errors
            ctx.close()
            browser.close()
            print("Layer continuity, fades, random cue timing, cancellation, overlap cap and sound controls passed.")
    finally:
        server.shutdown()
        server.server_close()


if __name__ == "__main__":
    main()
