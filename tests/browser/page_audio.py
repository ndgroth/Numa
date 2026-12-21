"""Exercise manual Next with delayed, superseded and changing Web Audio loops."""
from pathlib import Path
from urllib.parse import parse_qs, urlparse

from playwright.sync_api import sync_playwright

from cinematic_reading import CONTROLS
from read_aloud import ASSETS, READER, TEXT, WEB


def main():
    passage = " ".join(f"The path crossed clearing number {i}." for i in range(160))
    html = READER.replace(TEXT, f'<p data-voice data-word-start="0">{passage}</p>')
    html = html.replace('<script type="module" src="/read-aloud.js"></script>', CONTROLS)
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 380, "height": 520})
        page.set_default_timeout(8500)
        errors, pages = [], []
        page.on("pageerror", lambda error: errors.append(str(error)))

        def route(r):
            url = urlparse(r.request.url)
            if url.path == "/":
                return r.fulfill(body=html, content_type="text/html")
            if url.path == "/plan":
                start = int(parse_qs(url.query)["start"][0])
                if start not in pages:
                    pages.append(start)
                index = pages.index(start)
                def bed(key, file):
                    return dict(key=key, files=[f"/sound-library/{file}.mp3"], kind="background", repeat="loop")

                scenes = [("room", "room-1"), ("room", "room-2"), ("room", "wind-1"),
                          ("room", "hearth-1"), ("coast", "coast-1")]
                if index < len(scenes):
                    layers = [bed("rain", "rain-1"), bed(*scenes[index])]
                    if index == 1:
                        layers.append(bed("stream", "stream-1"))
                elif index == len(scenes):
                    layers = [dict(bed("rain", "rain-1"), repeat="once", word=start)]
                else:
                    layers = []
                music = dict(motif=4, colour=2, mood="warm", tension=.22) if index == 0 else None
                return r.fulfill(json=dict(layers=layers, music=music))
            for folder in (WEB, ASSETS):
                asset = folder / Path(url.path).name
                if asset.is_file():
                    return r.fulfill(path=asset)
            r.abort()

        page.route("**/*", route)
        page.add_init_script("""localStorage.setItem("numa.reading-audio.v1",JSON.stringify({enabled:false}))""")
        page.goto("http://numa.test/")
        page.evaluate("""async () => {
            window.sound=document.querySelector("numa-sound");
            window.live=key=>[...sound.mix.voices].find(v=>v.key===key && !v.interrupted);
            const fetchNow=window.fetch;
            window.fetch=async (url,options)=>{
                if (url==="/sound-library/stream-1.mp3") {
                    window.extraSignal=options.signal;
                    await new Promise(done=>window.finishExtra=done);
                }
                if (url==="/sound-library/room-2.mp3") await new Promise(done=>window.finishRoom=done);
                if (url==="/sound-library/wind-1.mp3") await new Promise(done=>window.finishWind=done);
                return fetchNow(url,options);
            };
            sound.setAudioMode("both");
            await sound.unlock();
        }""")
        next_page = page.locator("[data-next-page]")
        page.wait_for_function("live('room') && live('rain') && sound.ctx.currentTime>live('room').attackEnd")
        page.evaluate("window.original=live('room'); window.rain=live('rain'); window.music=sound.score.bus")
        next_page.click()
        page.wait_for_function("window.finishRoom && window.finishExtra && !sound.score.cue")
        page.wait_for_timeout(800)  # outlast the former 500 ms preload grace period
        assert page.evaluate("""live('room')===original && original.end===Infinity &&
            live('rain')===rain && music.retiringAt>sound.ctx.currentTime+.5""")
        # A late response from a skipped page cannot take over the active mix.
        next_page.click()
        page.wait_for_function("!!window.finishWind")
        assert page.evaluate("extraSignal.aborted")
        page.evaluate("finishRoom(); finishExtra()")
        page.wait_for_timeout(100)
        assert page.evaluate("live('room')===original && sound.mix.voices.size===2")
        page.evaluate("finishWind()")
        page.wait_for_function("original.interrupted && live('room')!==original")
        assert page.evaluate("""() => {
            window.wind=live('room');
            return wind && original.interrupted.time===wind.start && wind.attackEnd===original.end &&
                original.end-wind.start>=1.59 && sound.mix.voices.size===3;
        }""")
        # A third take must wait for the first tail without fading the second early.
        next_page.click()
        page.wait_for_function("sound.layers.get('room')?.transition")
        assert page.evaluate("wind.end===Infinity && live('rain')===rain")
        page.wait_for_function("wind.interrupted && live('room') && live('room')!==wind")
        assert page.evaluate("""() => {
            window.hearth=live('room');
            return wind.interrupted.time===hearth.start && hearth.start>=original.end &&
                wind.end===hearth.attackEnd && live('rain')===rain;
        }""")
        next_page.click()
        page.wait_for_function("!!live('coast')")
        assert page.evaluate("""hearth.interrupted.time===live('coast').start &&
            hearth.end===live('coast').attackEnd && live('rain')===rain""")
        # A timed sound can reuse the previous loop's key. Only the short
        # sound may play out naturally; the old native loop must be retired.
        next_page.click()
        page.wait_for_function("rain.interrupted && live('rain') && !live('rain').loop")
        next_page.click()
        page.wait_for_function("!sound.layers.size && !sound.mix.voices.size")
        assert not errors, errors
        assert len(pages)==7 and pages==sorted(pages), pages
        browser.close()
        print("Next passed across seven pages, including delayed and skipped loops, shared rain, music and silence.")


if __name__ == "__main__":
    main()
