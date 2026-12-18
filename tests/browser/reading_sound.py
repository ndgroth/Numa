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
<script type="module" src="/sound-library/reading-sound.js?v=5"></script>"""


class Handler(BaseHTTPRequestHandler):
    def respond(self, content, mime):
        self.send_response(200)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        self.wfile.write(content)

    def do_GET(self):
        if self.path == "/":
            return self.respond(PAGE, "text/html")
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
    const {ReadingMix} = await import('/sound-library/reading-mix.js?v=3');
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
        for(let i=0;i<10;i++) {
            if(!layers.start(tone(many,2,0),'effect',.2,false,'layer'+i)) throw Error('Missing layer '+i);
        }
        if(layers.start(tone(many,2,0),'effect',.21,false,'overflow')) throw Error('Allowed 11 simultaneous voices');
        const dense=await many.startRendering();
        const peak=dense.getChannelData(0).reduce((max,sample)=>Math.max(max,Math.abs(sample)),0);
        if(peak>.9 || peak<.8) throw Error('Unexpected headroom at ten voices: '+peak);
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
            duckRatio:duck,recoveredRatio:recovery,crossfadeTailMs:tail*1000,muteMs:mute*1000,externalPeak:external.level,peak};
    } finally { Math.random=random; }
}"""


def main():
    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    Thread(target=server.serve_forever, daemon=True).start()
    try:
        with sync_playwright() as pw:
            browser = pw.chromium.launch(headless=True)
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
            page.keyboard.press("Escape")
            assert not page.get_by_role("slider").count()
            page.evaluate("""() => {
                window.player=document.querySelector('numa-sound');
                window.turn=(n,plan)=>Object.assign(player.dataset,{turn:String(n),plan});
                window.voice=key=>[...player.mix.voices].find(v=>v.key===key && !v.interrupted);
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
            page.wait_for_function("player.layers.size===10 && [...player.mix.voices].filter(v=>!v.interrupted).length===10", timeout=6000)
            assert page.evaluate("player.mix.voices.size===10 && thunderLayer.controller.signal.aborted")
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
            page.wait_for_function("voice('detail') && !player.hasAttribute('data-enriching')")
            assert page.evaluate("baselineWind===voice('wind') && player.layers.size===6")
            button.click()
            assert button.get_attribute("aria-pressed") == "false"
            page.wait_for_function("document.querySelector('numa-sound').mix.voices.size===0", timeout=2500)
            assert page.locator("numa-sound img.off").is_visible()
            page.reload()
            button.focus()
            assert page.get_by_role("slider").input_value() == "73"
            assert button.get_attribute("aria-pressed") == "false"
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
