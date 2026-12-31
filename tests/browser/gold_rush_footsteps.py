"""Offline Chromium check for the hall and the paired crossing in Nika.

Pass the edition directory. All audio requests use local recordings.
"""

import json
from pathlib import Path
import sys
from urllib.parse import urlparse

from playwright.sync_api import sync_playwright


ASSETS = Path(__file__).resolve().parents[2] / "src/Numa.Application/SoundAssets"
PAGE = """<numa-sound data-plan="/plan" data-reading="nika" data-turn="69" data-active="yes"></numa-sound>
<script type="module" src="/reading-sound.js"></script>"""


def main():
    book = json.loads((Path(sys.argv[1]) / "book.json").read_bytes())
    assert book["id"] == "nika"
    # Keep the crossing as the fixture when a recompile renumbers chapters.
    scene, = [s for s in book["scenes"] if s.get("viewpointId") == "source-narrator" and all(
        phrase in s["passage"] for phrase in ("Her heel struck", "On the runner the sound dulled",
                                              "His heel caught the edge", "by the third step"))]
    text = scene["passage"]
    word = len(text[:text.index("Her heel struck")].split())
    files = ["/sound-library/generated-" + digit * 64 + ".mp3" for digit in "abcde"]
    recordings = dict(zip(files, ("woodheels-1.mp3", "softheels-1.mp3", "shuffle-1.mp3", "stoneheels-1.mp3")))

    def part(track, at, take, material):
        return dict(track=track, atMs=at, file=files[take], gain=.6 if track else .9, rate=.9 if track else 1.1,
                    pan=.1 if track else -.55, toPan=.1 if track else -.15, distance=.5 if track else 2,
                    toDistance=.5 if track else 4, material=material)

    # One walker briefly catches the runner while the other carries on.
    parts = [part(0, 0, 0, "wood"), part(1, 0, 0, "wood"), part(0, 600, 1, "carpet"),
             part(1, 600, 2, "carpet"), part(1, 1800, 1, "carpet")]
    # A curated plan can supply only the staged tracks. No old walking
    # recording may be required to make an otherwise complete layer audible.
    cue = dict(key="footsteps:69", kind="effect", repeat="once", word=word, gain=.8,
               files=[], performance=parts)
    layers = [cue]
    requested = []
    errors = []

    def route(request):
        path = urlparse(request.request.url).path
        if path == "/":
            return request.fulfill(body=PAGE, content_type="text/html")
        if path == "/plan":
            return request.fulfill(json=dict(acoustics="hall", layers=layers))
        if path.startswith("/sound-library/generated-"):
            requested.append(path)
            if path not in recordings:
                return request.fulfill(status=404)
            assert request.request.headers.get("x-numa-sound") == "1"
            return request.fulfill(path=ASSETS / recordings[path])
        asset = ASSETS / Path(path).name
        return request.fulfill(path=asset) if asset.is_file() else request.abort()

    with sync_playwright() as pw:
        browser = pw.chromium.launch(args=["--mute-audio"])
        page = browser.new_page()
        page.on("pageerror", lambda exc: errors.append(str(exc)))
        page.route("**/*", route)
        page.add_init_script("localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false}))")
        page.goto("http://numa.test/")
        page.evaluate("""async word => {
            window.sound = document.querySelector("numa-sound");
            await sound.cinematic("start");
            sound.speech(true,"whisper");
            window.starts = [];
            const start = sound.mix.start.bind(sound.mix);
            sound.mix.start = (...args) => {
                const voice = start(...args);
                if (voice) starts.push(voice);
                return voice;
            };
            sound.narratedThrough(word);
        }""", word)
        assert page.evaluate("starts.length===0 && sound.cueWords().length===1")
        page.evaluate("word => sound.narratedThrough(word+1)", word)
        page.wait_for_function("starts.length>0")
        assert sorted(requested) == files[:3], requested
        assert page.evaluate("""() => {
            const [a,b,c,d,e] = starts;
            return starts.length === 5 && a.key !== b.key && a.key === c.key && b.key === d.key && b.key === e.key &&
                a.start === b.start && c.start === d.start && a.end <= c.start && d.end < e.start &&
                Math.abs(e.start-b.start-1.8)<1e-6 && a.destination === -.15 && b.destination === .1 &&
                Math.abs(b.trim.gain.value-.48)<.001 && Math.abs(a.source.playbackRate.value-1.1)<.001 &&
                a.route === sound.mix.effects && sound.mix.profile === 'hall';
        }""")
        page.wait_for_function("starts[0].filter.gain.value < -1 && starts[0].range.gain.value < starts[1].range.gain.value")
        page.evaluate("sound.cinematic('pause')")
        page.wait_for_function("sound.ctx.state==='suspended'")
        page.evaluate("sound.cinematic('resume')")
        page.wait_for_function("sound.ctx.state==='running'")
        page.evaluate("sound.reconcile(sound.currentLayers(sound.plan),sound.turnKey,sound.controller.signal)")
        assert page.evaluate("starts.length===5")
        page.evaluate("sound.button.click()")
        page.wait_for_function("!sound.layers.size && !sound.mix.voices.size")

        # A missing part must play only the bundled baseline. Reject malformed
        # part locations before any request, even with cached valid neighbours.
        cue["files"] = ["/sound-library/woodheels-1.mp3"]
        for bad in [files[4], "https://example.invalid/clip.mp3"]:
            cue["performance"] = [parts[0], dict(parts[1], file=bad)]
            page.evaluate("async () => { starts.length = 0; await sound.cinematic('start'); }")
            page.evaluate("word => sound.narratedThrough(word+1)", word)
            page.wait_for_function("starts.length>0")
            assert page.evaluate("starts.length===1 && starts[0].key==='footsteps:69' && !starts[0].part")
        assert requested.count(files[4]) == 1

        # Chapter 34 changes from a hard hall floor to a carpet scuff.
        hall = next(s for s in book["scenes"] if s.get("viewpointId") == "source-narrator" and s["chapter"] == 34)
        word = len(hall["passage"][:hall["passage"].index("stone in the hall")].split())
        cue.update(key="footsteps:34", word=word, performance=[part(0, 0, 3, "marble"), part(0, 800, 2, "carpet")])
        page.evaluate("async () => { starts.length = 0; sound.dataset.turn='34'; await sound.cinematic('start'); }")
        page.evaluate("word => sound.narratedThrough(word+1)", word)
        page.wait_for_function("starts.length===2 && starts[0].filter.gain.value > 0")
        page.wait_for_function("starts[1].filter.gain.value < -3")

        # Stress the same crossing with a full scene. A sequence of contacts
        # reserves one slot at a time, even while the next steps are queued.
        assert page.evaluate("""async () => {
            const {ReadingMix} = await import('/reading-mix.js?v=14');
            const layer = sound.plan.layers[0], take = layer.performance[0];
            const buffer = sound.buffers.get(take.file);
            const run = Array.from({length:8},(_,i) => ({...take,atMs:i*250}));
            const entries = Array.from({length:25},(_,i) => ({...layer,key:'footsteps:'+i,performance:run}));
            const layers = [...sound.currentLayers({layers:entries}).values()];
            if (layers.length!==24 || layers.filter(l=>l.performance).length!==4 || !layers[4].files.length)
                throw Error("The page did not bound layers and performance parts independently");
            const ctx = new OfflineAudioContext(2,24000,24000), mix = new ReadingMix(ctx,.25);
            for(let i=0;i<18;i++)
                if (!mix.start(buffer,'background',0,true,'hall:'+i,.1,null,{loop:true,steady:true}))
                    throw Error("Rejected a background below the voice limit");
            const play = (i,offset) => sound.startPerformance.call({ctx,mix},layers[i],
                run.map(p=>({...p,buffer,atMs:p.atMs+offset})));
            if (!play(0,0) || !play(1,100) || mix.voices.size!==34) throw Error("Sequential steps used concurrent slots");
            if (play(2,300) || mix.voices.size!==34) throw Error("Partial or excessive overlap");
            if (!play(2,7500) || !play(3,7600) || mix.voices.size!==50 || play(4,11000))
                throw Error("Queued parts exceeded their independent bound");
            if (mix.admissionDelay('effect',0,'extra',.02) || !mix.admissionDelay('effect',0,'extra',1))
                throw Error("Future contacts did not protect the requested playback interval");
            const pcm = (await ctx.startRendering()).getChannelData(0);
            return pcm.some(v=>Math.abs(v)>.00001) && pcm.every(v=>Number.isFinite(v) && Math.abs(v)<1);
        }""")
        # With one slot free, the two walkers fall back atomically to the
        # single ordinary cue. No part of the pair should sound twice.
        page.evaluate("sound.button.click()")
        page.wait_for_function("!sound.mix.voices.size")
        cue.update(key="footsteps:69", performance=parts)
        page.evaluate("""async word => {
            await sound.cinematic('start');
            const buffer = sound.buffers.get(sound.plan.layers[0].performance[0].file);
            for(let i=0;i<19;i++)
                sound.mix.start(buffer,'background',sound.ctx.currentTime,true,'hall:'+i,.1,null,{loop:true,steady:true});
            starts.length = 0;
            sound.narratedThrough(word+1);
        }""", word)
        page.wait_for_function("starts.length>0")
        assert page.evaluate("starts.length===1 && !starts[0].part && sound.mix.voices.size===20")
        page.evaluate("sound.button.click()")
        page.wait_for_function("!sound.mix.voices.size")

        # Ordinary reading receives all three stages of the crossing at once.
        # Scramble them and omit one take to check word order and recovery.
        def movement(key, phrase, takes):
            return dict(cue, key=key, word=len(text[:text.index(phrase)].split()), performance=takes)

        layers[:] = [
            movement("heels:2543:55", "His heel caught the edge", [parts[3], parts[4]]),
            movement("heels:2295", "On the runner the sound dulled", [dict(parts[2], atMs=0), dict(parts[4], atMs=0)]),
            dict(movement("heels:2210", "by the third step", [dict(parts[0], file=files[4])]),
                 files=["/sound-library/missing-1.mp3"]),
            movement("heels:2156", "Her heel struck", parts[:2]),
            dict(key="room", kind="background", repeat="loop", files=["/sound-library/room-1.mp3"]),
            dict(key="snap:69", kind="effect", repeat="once", files=["/sound-library/snap-1.mp3"]),
        ]
        page.evaluate("""async () => {
            await sound.cinematic('end');
            sound.dataset.reading = 'nika-ordinary';
            sound.dataset.turn = '69';
            starts.length = 0;
            sound.button.click();
        }""")
        page.wait_for_function("starts.some(v => v.owner === 'heels:2156')")
        page.evaluate("sound.reconcile(sound.currentLayers(sound.plan),sound.turnKey,sound.controller.signal)")
        page.wait_for_function("starts.some(v => v.owner === 'heels:2543:55')", timeout=15000)
        assert page.evaluate("""() => {
            const steps = starts.filter(v => v.part);
            const [a,b,c,d,e] = steps;
            const snap = starts.find(v => v.key === 'snap:69'), room = starts.find(v => v.key === 'room');
            return steps.length===6 && a.owner==='heels:2156' && a.start===b.start &&
                c.owner==='heels:2295' && c.start===d.start && c.start>Math.max(a.end,b.end)+.1 &&
                e.owner==='heels:2543:55' && e.start>Math.max(c.end,d.end)+.1 &&
                snap.start<a.end && room.start<a.end && sound.played.size>=3;
        }""")
        page.evaluate("sound.button.click()")
        page.wait_for_function("!sound.mix.voices.size && !sound.layers.size && !sound.movementQueue")
        assert not errors, errors
        browser.close()
    print("Nika paired footfalls, timing, interruption and fallback passed.")


if __name__ == "__main__":
    main()
