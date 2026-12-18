"""Run with python tests/browser/listening_options.py. Only local fixtures are served."""
from urllib.parse import urlparse

from playwright.sync_api import expect, sync_playwright

from read_aloud import READER, TEXT, ASSETS, WEB
from cinematic_reading import CONTROLS

# Keep speech under test control while exercising the actual player, mixer and pager.
SPEAKER = """
window.lines = [];
export function createSpeaker(options) {
    window.progress = options.onProgress;
    return {
        async read(page, start) {
            for (const line of page) {
                lines.push([line.text, line.voice.key ?? "narrator", options.getSpeed()]);
                start(line);
                await new Promise((resolve,reject) => window.line = {resolve,reject});
            }
        },
        pause() {}, resume() {}, dispose() {},
        stop() { window.line?.reject(new DOMException("Stopped", "AbortError")); }
    };
}
"""
QUOTE = "One moment. Meet me at the gate. Wait there."
PASSAGE = f"""<div class="dialogue-line">
    <span class="dialogue-portrait">S</span>
    <div class="dialogue-copy">
        <span class="dialogue-speaker">Sam</span>
        <p class="dialogue-words" data-voice='{{"key":"sam"}}' data-voiced-length="{len(QUOTE)}">{QUOTE} she said.</p>
    </div>
</div>
<p data-voice>Last line.</p>"""
HTML = (READER.replace(TEXT, PASSAGE).replace('<span class="reader-cast">Next room cast</span>',
        '<nav id="reading-playback"></nav><link rel="stylesheet" href="/cinematic.css">' + CONTROLS)
        .replace("<numa-read-aloud ", '<numa-read-aloud data-toolbar="reading-playback" '))
SENTENCE = """() => Array.from(CSS.highlights.get("numa-sentence") ?? [], r => r.toString())"""


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 390, "height": 844})
        page.set_default_timeout(4500)
        page.add_init_script("""localStorage.setItem("numa.reading-audio.v1",
            JSON.stringify({enabled:false, volume:.25, lastVolume:.25}));""")
        errors, unknown = [], []
        page.on("pageerror", lambda error: errors.append(str(error)))

        def intercept(route):
            path = urlparse(route.request.url).path.strip("/")
            name = path.split("/")[-1]
            if path in ("passage", "other", "long"):
                html = HTML
                if path == "other":
                    html = html.replace('data-turn="2"', 'data-turn="3"')
                if path == "long":
                    html = html.replace(PASSAGE, '<p data-voice>Before. One long ' + 'word ' * 500 + 'sentence.</p>')
                return route.fulfill(body=html, content_type="text/html")
            if path == "plan":
                return route.fulfill(json={"layers":[{"key":"gate:0", "kind":"effect",
                    "repeat":"once", "word":0, "files":["/sound-library/gate-1.mp3"]}]})
            if name == "reading-voices.js":
                return route.fulfill(body=SPEAKER, content_type="text/javascript")
            if name == "speech-options":
                return route.fulfill(json={"openRouter":True})
            if path in ("images/controls/speaker-on.svg", "images/controls/speaker-off.svg", "images/controls/reader.svg"):
                return route.fulfill(path=ASSETS.parents[2] / path, content_type="image/svg+xml")
            for folder in (WEB, ASSETS):
                if (folder/name).is_file():
                    return route.fulfill(path=folder/name)
            unknown.append(path)
            route.abort()

        page.route("**/*", intercept)
        button = lambda name: page.get_by_role("button", name=name, exact=True)
        options = page.get_by_label("Listening options", exact=True)
        speed = page.get_by_role("combobox", name="Playback speed", exact=True)
        sleep = page.get_by_role("combobox", name="Sleep timer", exact=True)
        resume = page.get_by_label("Resume at the saved sentence", exact=True)
        page.goto("http://numa.test/passage")
        expect(button("Read aloud")).to_be_enabled()
        page.evaluate("""() => numaPages.bindProse(document.querySelector('[data-paginate]'), {}, ["gate"])""")
        options.click()
        expect(speed).to_have_value("1")
        expect(sleep).to_have_value("0")
        speed.select_option("1.25")
        page.get_by_label("Highlight the current sentence").check()
        page.get_by_label("Voice source").select_option("openRouter")
        expect(page.get_by_text("OpenRouter receives", exact=False)).to_be_visible()
        expect(button("Cinematic")).to_have_attribute("aria-describedby", "voice-cost")
        page.get_by_label("Voice source").select_option("device")
        options.click()
        button("Read aloud").click()
        assert page.evaluate("lines[0]") == [QUOTE, "sam", 1.25]
        assert page.evaluate(SENTENCE) == ["One moment."]
        page.evaluate("progress(3)")
        assert page.evaluate(SENTENCE) == ["Meet me at the gate."]
        assert page.evaluate("localStorage.getItem('numa.page.reading')") == "reading/2/0|2"
        expect(page.locator("button.prose-link")).to_have_text("gate")
        button("Pause").click()
        page.evaluate("progress(8)")
        assert page.evaluate(SENTENCE) == ["Meet me at the gate."]
        assert page.evaluate("localStorage.getItem('numa.page.reading')") == "reading/2/0|2"
        page.reload()
        expect(button("Cinematic")).to_be_enabled()
        assert page.evaluate("lines") == []
        options.click()
        expect(speed).to_have_value("1.25")
        expect(resume).to_be_checked()
        options.click()
        button("Cinematic").click()
        page.wait_for_function("lines.length === 1")
        assert page.evaluate("lines[0]") == ["Meet me at the gate. Wait there.", "sam", 1.25]
        assert page.evaluate(SENTENCE) == ["Meet me at the gate."]
        page.evaluate("progress(4)")
        assert page.evaluate("!document.querySelector('numa-sound').layers.has('gate:0')")
        # Fast-forward only the selected sleep timeout.
        page.evaluate("""() => {
            const later = window.setTimeout;
            window.setTimeout = (fn, delay, ...args) => delay>299000 && delay<=300000
                ? (window.expireSleep = fn, 0) : later(fn, delay, ...args);
        }""")
        options.click()
        speed.select_option("0.9")
        sleep.select_option("5")
        expect(page.locator(".sleep-until")).to_be_visible()
        page.evaluate("line.resolve()")
        page.wait_for_function("lines.length===2")
        assert page.evaluate("lines[1]") == ["she said.", "narrator", 0.9]
        assert page.evaluate(SENTENCE) == ["she said."]
        page.evaluate("expireSleep()")
        expect(page.get_by_role("status").filter(has_text="Sleep timer ended.")).to_be_visible()
        expect(sleep).to_have_value("0")
        assert page.evaluate(SENTENCE) == []
        page.wait_for_function("document.querySelector('numa-sound').ctx.state === 'suspended'")
        expect(page.locator("[data-cinematic]")).to_have_count(0)
        page.goto("http://numa.test/other")
        options.click()
        expect(resume).to_be_hidden()
        options.click()
        button("Read aloud").click()
        assert page.evaluate("lines[0][0]") == QUOTE
        button("Stop reading").click()
        page.goto("http://numa.test/long")
        button("Read aloud").click()
        page.evaluate("progress(3)")
        page.evaluate("line.resolve()")
        page.wait_for_function("lines.length === 2")
        assert page.evaluate("lines[1][0].startsWith('word ')")
        # A long sentence crosses the screen boundary. The reader should stay
        # on this page even though resuming the audio starts the sentence over.
        saved = page.locator("[data-paginate]").get_attribute("data-sound-start")
        assert int(saved) > 1
        assert page.evaluate("localStorage.getItem('numa.page.reading')") == f"reading/2/0|{saved}"
        page.reload()
        expect(button("Read aloud")).to_be_enabled()
        expect(page.locator("[data-paginate]")).to_have_attribute("data-sound-start", saved)
        assert page.evaluate("lines.length === 0")
        button("Read aloud").click()
        assert page.evaluate("lines[0][0].startsWith('One long ')")
        button("Next").click()
        options.click()
        expect(resume).to_be_hidden()
        assert not errors and not unknown, (errors, unknown)
        browser.close()
        print("Masthead speed, sleep, sentence highlights, cue boundaries and explicit resume passed.")


if __name__ == "__main__":
    main()
