"""Playwright transport and offline PCM checks. All network requests stay mocked."""
from urllib.parse import urlparse, parse_qs

from playwright.sync_api import expect, sync_playwright

from read_aloud import READER, STUDIO, SPEAKER, WEB, ASSETS


CONTROLS = """<numa-sound data-plan="/plan" data-reading="probe" data-turn="2" data-active="yes"></numa-sound>
<script type="module" src="/reading-sound.js"></script>"""

MEASURE = """async () => {
    const {InstrumentalScore}=await import('/reading-music.js');
    const rate=24000;
    const context=new OfflineAudioContext(1,rate*7,rate);
    const music=new InstrumentalScore(context);
    const cue={motif:4,colour:2,mood:'warm',tension:.22};
    music.follow(cue);
    const bus=music.bus;
    music.follow(cue);
    if (music.bus!==bus) throw new Error("Repeated theme restarted");
    const change=context.suspend(2);
    const mute=context.suspend(5);
    const rendering=context.startRendering();
    await change;
    music.follow({...cue,mood:'urgent',colour:7,tension:.93});
    if (music.bus===bus || music.notes.size>32) throw new Error("Score transition failed");
    await context.resume();
    await mute;
    music.stop();
    await context.resume();
    const pcm=(await rendering).getChannelData(0);
    const rms=(a,b)=>Math.sqrt(pcm.subarray(a*rate,b*rate).reduce((s,v)=>s+v*v,0)/((b-a)*rate));
    const peak=pcm.reduce((n,v)=>Math.max(n,Math.abs(v)),0);
    if (rms(.5,1.8)<.001 || rms(2,2.2)<.0002 || rms(3,4)<.001 || rms(5.3,6.8)>.00001 || peak>.2)
        throw new Error("Unexpected score level or discontinuity "+JSON.stringify([rms(.5,1.8),rms(2,2.2),rms(3,4),rms(5.3,6.8),peak]));
    return {peak,transition:rms(2,2.2),afterStop:rms(5.3,6.8)};
}"""


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 380, "height": 520})
        # This scenario begins with effects off, independently of first-run defaults.
        page.add_init_script("""if (!localStorage.getItem('numa.reading-audio.v1')) {
            localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false, volume:.25, lastVolume:.25}));
        }""")
        errors, plans, others = [], [], []
        page.on("pageerror", lambda error: errors.append(str(error)))

        def intercept(route):
            req = route.request
            url = urlparse(req.url)
            path = url.path.strip("/")
            name = path.split("/")[-1]
            if path in ("reader", "studio"):
                html = (READER if path=="reader" else STUDIO).replace("<meta ",CONTROLS+"<meta ",1)
                html = html.replace('data-reading="probe"', f'data-reading="probe-{path}"', 1)
                html = html.replace('<p data-voice>First sentence.</p>',
                    '<p data-voice data-word-start="0">First sentence.</p>'
                    '<p data-voice data-word-start="2">The latch clicked.</p>',1)
                return route.fulfill(body=html,content_type="text/html")
            if path=="plan":
                assert req.headers["x-numa-sound"] == "1"
                query = parse_qs(url.query)
                plans.append(query)
                start = int(query.get("start",["0"])[0])
                layers = [{"key":"room","kind":"background","repeat":"loop","files":["/sound-library/room-1.mp3"]}]
                if start == 0:
                    layers.append({"key":"gate:4","kind":"effect","repeat":"once","word":4,"files":["/sound-library/gate-1.mp3"]})
                return route.fulfill(json={"music":{"motif":4,"colour":2,"mood":"urgent" if start else "warm","tension":.32},
                    "layers":layers})
            if path=="reading-voices.js":
                return route.fulfill(body=SPEAKER,content_type="text/javascript")
            if path=="sound-library/speech-options":
                return route.fulfill(json={"openRouter":False})
            if path in ("images/controls/speaker-on.svg", "images/controls/speaker-off.svg", "images/controls/reader.svg"):
                return route.fulfill(path=ASSETS.parents[2] / path, content_type="image/svg+xml")
            for folder in (WEB,ASSETS):
                if (folder/name).is_file():
                    return route.fulfill(path=folder/name)
            others.append(req.url)
            route.abort()

        page.route("**/*",intercept)
        button = lambda name: page.get_by_role("button",name=name,exact=True)
        for surface in ("reader","studio"):
            plans.clear()
            if surface == "studio":
                page.evaluate("localStorage.removeItem('numa.reading-audio.v1')")
            page.goto("http://numa.test/"+surface)
            cinema=button("Cinematic")
            expect(cinema).to_be_enabled()
            page.evaluate("window.sound=document.querySelector('numa-sound')")
            assert not plans
            page.get_by_text("Listening options",exact=True).click()
            music = page.get_by_role("combobox",name="Background audio")
            expect(music).to_have_value("effects")
            ambient = page.get_by_role("slider",name="Ambience")
            effects = page.get_by_role("slider",name="Action effects")
            music_volume = page.get_by_role("slider",name="Music volume")
            priority = page.get_by_role("checkbox",name="Prioritize speech")
            speaker = button("Reading sounds")
            expect(ambient).to_have_value("100")
            expect(effects).to_have_value("100")
            expect(priority).not_to_be_checked()
            expect(music_volume).to_be_disabled()
            assert priority.evaluate("""e => {
                const panel = e.closest('.panel');
                return panel.offsetHeight < innerHeight && panel.scrollWidth <= panel.clientWidth &&
                    (panel.scrollHeight <= panel.clientHeight || getComputedStyle(panel).overflowY === 'auto');
            }"""), "Listening controls should fit a small screen and scroll vertically when needed"
            ahead=page.get_by_role("checkbox",name="Prepare locally")
            expect(ahead).not_to_be_checked()
            if surface=="reader":
                print("Instrumental score measurements",page.evaluate(MEASURE))
                music.select_option("music")
                page.wait_for_function("sound.score?.cue && sound.layers.size===0")
                assert len(plans)==1 and page.evaluate("lines.length===0 && !sound.ahead")
                expect(ambient).to_be_disabled()
                expect(effects).to_be_disabled()
                music_volume.fill("24")
                assert page.evaluate("sound.musicLevel===.24")
                expect(speaker).to_have_attribute("aria-pressed","true")
                speaker.click()
                page.wait_for_function("!sound.playing && !sound.score.cue && !sound.layers.size")
                expect(speaker).to_have_attribute("aria-pressed","false")
                dock = page.get_by_role("slider",name="Music level")
                expect(dock).to_have_value("24")
                dock.fill("30")
                assert page.evaluate("!sound.playing && sound.musicLevel===.30")
                speaker.click()
                page.wait_for_function("sound.score?.cue && sound.music && !sound.effectsEnabled")
                page.keyboard.press("Escape")
                page.get_by_text("Listening options",exact=True).click()
                expect(music_volume).to_have_value("30")
                music.select_option("effects")
                page.wait_for_function("!sound.score.cue && sound.effectsEnabled")
                ambient.fill("42")
                effects.fill("71")
                expect(ambient).to_have_attribute("aria-valuetext","42%")
                music.select_option("both")
                page.wait_for_function("sound.score?.cue && sound.effectsEnabled")
                page.wait_for_function("""Math.abs(sound.mix.ambientTrim.gain.value-.42)<.01 &&
                    Math.abs(sound.mix.effectTrim.gain.value-.71)<.01""")
                page.evaluate("sound.speech(true,'normal','guest')")
                page.wait_for_function("Math.abs(sound.score.speechGain.gain.value-.49)<.01")
                priority.check()
                page.wait_for_function("""Math.abs(sound.score.speechGain.gain.value-.49*.45)<.01 &&
                    Math.abs(sound.mix.effects.gain.value-.80*.45)<.01 &&
                    Math.abs(sound.mix.background.gain.value-.58*.45)<.01""")
                page.evaluate("sound.speech(false)")
                page.wait_for_function("sound.score.speechGain.gain.value>.98")
                plans.clear()
                ahead.check()
            page.get_by_text("Listening options",exact=True).click()
            cinema.click()
            if surface == "studio":
                page.wait_for_function("!sound.music && sound.layers.has('room') && lines.length===1")
                page.get_by_text("Listening options",exact=True).click()
                music.select_option("both")
                page.get_by_text("Listening options",exact=True).click()
            page.wait_for_function("sound.score?.cue && sound.layers.has('room') && lines.length===1")
            if surface == "reader":
                page.evaluate("""() => {
                    const panel = document.createElement('div');
                    panel.id = 'reading-text-size';
                    panel.innerHTML = `<select data-audio-mode aria-label="Audio in settings">
                        <option value="effects">Sound effects only</option><option value="music">Music only</option>
                        <option value="both">Sound effects and music</option></select>`;
                    document.body.append(panel);
                }""")
                page.add_script_tag(url="/reading-display.js", type="module")
                page.get_by_label("Audio in settings").select_option("music")
                page.wait_for_function("!sound.effectsEnabled && sound.music")
                assert page.evaluate("document.querySelector('numa-read-aloud').audioMode.value") == "music"
                page.get_by_label("Audio in settings").select_option("both")
                page.wait_for_function("sound.effectsEnabled && sound.music")
            expect(page.locator("[data-cinematic] [data-speaking]")).to_have_text("First sentence.")
            if surface=="reader":
                page.wait_for_function("sound.ahead?.plan")
                assert plans
            else:
                assert len(plans)==1
            page.get_by_text("Listening options",exact=True).click()
            audio = page.get_by_role("combobox",name="Background audio")
            audio.select_option("music")
            page.wait_for_function("!sound.effectsEnabled && sound.score?.cue && sound.layers.size === 0")
            audio.select_option("effects")
            page.wait_for_function("sound.effectsEnabled && !sound.score.cue && sound.layers.has('room')")
            if surface == "reader":
                expect(page.get_by_label("Audio in settings")).to_have_value("effects")
            audio.select_option("both")
            page.wait_for_function("sound.effectsEnabled && sound.score?.cue && sound.layers.has('room')")
            assert page.evaluate("JSON.parse(localStorage.getItem('numa.reading-audio.v1')).mode") == "both"
            page.get_by_text("Listening options",exact=True).click()
            button("Pause").click()
            page.wait_for_function("sound.ctx.state==='suspended' && !sound.ahead")
            speaker.click()
            expect(speaker).to_have_attribute("aria-pressed","false")
            assert page.evaluate("!sound.music && !sound.effectsEnabled && sound.ctx.state==='suspended'")
            speaker.click()
            expect(speaker).to_have_attribute("aria-pressed","true")
            assert page.evaluate("sound.music && sound.effectsEnabled && sound.ctx.state==='suspended'")
            button("Resume").click()
            page.wait_for_function("sound.ctx.state==='running'")
            assert page.evaluate("sound.layers.get('gate:4')?.waiting && !sound.performanceCues.has('gate:4')")
            page.evaluate("player.pending.resolve()")
            expect(page.locator("[data-cinematic] [data-speaking]")).to_have_text("The latch clicked.")
            page.wait_for_function("sound.performanceCues.has('gate:4')")
            for _ in range(90):
                if not page.locator("numa-read-aloud[data-playing]").count():
                    break
                page.evaluate("player.pending.resolve()")
                page.wait_for_timeout(16)
            expect(page.get_by_role("status")).to_have_text("Choose an action or keep reading.")
            expect(page.locator("[data-cinematic]")).to_have_count(0)
            assert page.evaluate("!sound.cinema && sound.audioMode === 'both'")
            page.get_by_text("Listening options",exact=True).click()
            audio.select_option("effects")
            page.get_by_text("Listening options",exact=True).click()
            cinema.click()
            page.wait_for_function("sound.cinema && sound.effectsEnabled && !sound.music")
            button("Stop reading").click()
            page.get_by_text("Listening options",exact=True).click()
            audio.select_option("music")
            page.get_by_text("Listening options",exact=True).click()
            cinema.click()
            page.wait_for_function("sound.cinema && sound.music && !sound.effectsEnabled")
            speaker.click()
            page.wait_for_function("sound.cinema && !sound.music && !sound.effectsEnabled && !sound.score.cue")
            assert page.evaluate("sound.pref.enabled && sound.audioMode==='music'")
            speaker.click()
            page.wait_for_function("sound.cinema && sound.music && !sound.effectsEnabled && sound.score.cue")
            button("Stop reading").click()
            assert page.evaluate("lines.some(x=>x.voice.key==='sam') && !lines.some(x=>x.text.includes('Hidden'))")
            page.reload()
            page.evaluate("window.sound=document.querySelector('numa-sound')")
            page.wait_for_function("sound.audioMode === 'music'")
            page.get_by_text("Listening options",exact=True).click()
            expect(page.get_by_role("combobox",name="Background audio")).to_have_value("music")
            if surface == "reader":
                expect(music_volume).to_have_value("30")
                expect(ambient).to_have_value("42")
                expect(effects).to_have_value("71")
                expect(priority).to_be_checked()
            page.get_by_text("Listening options",exact=True).click()
            cinema.click()
            page.wait_for_function("sound.cinema && sound.music && !sound.effectsEnabled")
            button("Stop reading").click()
            page.wait_for_function("sound.music && sound.playing")
            speaker.click()
            page.reload()
            page.evaluate("window.sound=document.querySelector('numa-sound')")
            page.wait_for_function("sound.audioMode==='music' && !sound.music && !sound.playing")
            expect(speaker).to_have_attribute("aria-pressed","false")
            speaker.click()
            page.wait_for_function("sound.score?.cue && !sound.effectsEnabled && !sound.layers.size")
            assert page.url.endswith(surface)
            assert not others, others
            assert not errors, errors
        browser.close()
        print("Cinematic playback, preparation, adaptive music, pause and decision boundaries passed.")


if __name__=="__main__":
    main()
