"""Run with python tests/browser/read_aloud.py and Playwright Chromium installed."""
from pathlib import Path
from playwright.sync_api import expect, sync_playwright

SRC = Path(__file__).resolve().parents[2] / "src"
WEB = SRC / "Numa.Web/wwwroot"
ASSETS = SRC / "Numa.Application/SoundAssets"

# Resolve each utterance explicitly so the test can change pages during speech.
SPEAKER = """
window.events = [];
window.lines = [];
window.sources = [];
export function createSpeaker(options) {
    sources.push(options.openRouter);
    return window.player = {
        fallback: options.onFallback,
        async read(page, start) {
            for (const line of page) {
                lines.push({text:line.text, voice:line.voice});
                start(line);
                options.onProgress?.(line.wordStart + line.text.trim().split(/\\s+/u).length);
                await new Promise((resolve, reject) => this.pending = {resolve, reject});
            }
        },
        pause() { events.push("pause"); },
        resume() { events.push("resume"); },
        stop() { events.push("stop"); this.pending?.reject(new DOMException("Stopped", "AbortError")); },
        dispose() { events.push("dispose"); }
    };
}
"""
HEAD = """<!doctype html><meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="/dialogue.css">
<script type="module" src="/read-aloud.js"></script>"""
CONTROL = """<numa-read-aloud data-narrator='{"locale":"en-GB"}'></numa-read-aloud>"""
QUOTE = " ".join(f"word{i}" for i in range(160))
TEXT = f"""<p data-voice>First sentence.</p>
<div class="dialogue-line">
    <span class="dialogue-portrait">S</span>
    <div class="dialogue-copy">
        <span class="dialogue-speaker">Sam</span>
        <p class="dialogue-words" data-voice='{{"key":"sam"}}' data-voiced-length="{len(QUOTE)}">{QUOTE} she said.</p>
    </div>
</div>
<p data-voice data-arrival>The end.</p>"""
DECISION = """<div class="source-intervention">
    <form onsubmit="event.preventDefault()"><button>Act here</button></form>
    <a href="/later">Keep reading</a>
</div><p data-voice hidden>Hidden words.</p>"""
READER = HEAD + f"""
<link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css">
<script type="module" src="/reader-pages.js"></script>
<span class="reader-cast">Next room cast</span>
<main class="scene-grid text-only">
    <div class="scene-column" data-paginate data-page-key="reading/2/0" data-page-turn="2">{CONTROL}
        <article class="scene-text">
            <div data-passage>{TEXT}</div>
            <div data-page-text tabindex="-1" hidden></div>
        </article>
        <div data-page-controls hidden>
            <span data-page-position></span><button data-next-page>Next</button>
            <button data-reread hidden>Reread passage</button>
        </div>
        <div class="scene-decisions">{DECISION}</div>
    </div>
</main>"""
STUDIO = HEAD + f'<section class="paper reader">{CONTROL}{TEXT}{DECISION}</section>'


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 350, "height": 420})
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.route("**/images/controls/reader.svg*", lambda r: r.fulfill(path=SRC.parent / "images/controls/reader.svg"))
        page.route("**/numa.css", lambda r: r.fulfill(path=WEB / "numa.css"))
        page.route("**/app.css", lambda r: r.fulfill(path=WEB / "app.css"))
        page.route("**/dialogue.css", lambda r: r.fulfill(path=WEB / "dialogue.css"))
        page.route("**/reader-pages.js", lambda r: r.fulfill(path=WEB / "reader-pages.js"))
        page.route("**/read-aloud.js", lambda r: r.fulfill(path=ASSETS / "read-aloud.js"))
        page.route("**/reading-voices.js*", lambda r: r.fulfill(body=SPEAKER, content_type="text/javascript"))
        page.route("**/sound-library/speech-options", lambda r: r.fulfill(json={"openRouter": False}))
        page.route("**/reader", lambda r: r.fulfill(body=READER, content_type="text/html"))
        page.route("**/studio", lambda r: r.fulfill(body=STUDIO, content_type="text/html"))

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        start = button("Read aloud")
        for surface in ("reader", "studio"):
            page.goto("http://numa.test/" + surface)
            expect(start).to_be_enabled()
            if surface == "reader":
                expect(page.locator(".reader-cast")).to_be_hidden()
            assert page.evaluate("lines.length") == 0
            start.focus()
            page.keyboard.press("Space")
            assert page.evaluate("sources") == [False]
            expect(page.locator("[data-speaking]")).to_have_text("First sentence.")
            button("Pause").click()
            button("Resume").click()
            assert page.evaluate("events") == ["pause", "resume"]
            page.evaluate("""async () => {
                for (let i = 0; i < 80 && document.querySelector("numa-read-aloud[data-playing]"); i++) {
                    player.pending.resolve();
                    await Promise.resolve();
                }
            }""")
            expect(start).to_be_enabled()
            expect(page.get_by_role("status")).to_have_text("Choose an action or keep reading.")
            expect(page.locator("[data-speaking]")).to_have_count(0)
            spoken = page.evaluate("lines")
            dialogue = [line["text"] for line in spoken if line["voice"] == {"key": "sam"}]
            prose = [line["text"] for line in spoken if line["voice"] == {"locale": "en-GB"}]
            assert " ".join(dialogue) == QUOTE
            assert " ".join(prose) == "First sentence. she said. The end."
            assert len(spoken) == len(dialogue) + len(prose)
            assert page.url.endswith(surface)
            if surface == "reader":
                assert len(dialogue) > 1
                expect(page.locator(".reader-cast")).to_be_visible()
                saved = page.evaluate("JSON.parse(localStorage.getItem('numa.page.reading'))")
                assert saved["turn"] == 2 and saved["active"] == 0 and saved["parts"][0]["word"] > 0
                button("Reread passage").click()
                expect(page.locator(".reader-cast")).to_be_hidden()
                start.click()
                button("Next").click()
            else:
                start.click()
                button("Act here").click()
            expect(start).to_be_enabled()
            assert page.evaluate("events.slice(-2)") == ["stop", "dispose"]
            start.click()
            button("Stop reading").click()
            expect(start).to_be_focused()
            start.click()
            page.evaluate("player.pending.reject(new Error('Voice unavailable.'))")
            expect(page.get_by_role("status")).to_have_text("Voice unavailable.")
            start.click()
            page.evaluate("document.querySelector('numa-read-aloud').remove()")
            assert page.evaluate("events.slice(-2)") == ["stop", "dispose"]
            expect(page.locator("[data-speaking]")).to_have_count(0)
        page.route("**/sound-library/speech-options", lambda r: r.fulfill(json={"openRouter": True}))
        page.goto("http://numa.test/studio")
        source = page.get_by_role("combobox", name="Voice source")
        expect(source).to_have_value("device")
        source.select_option("openRouter")
        expect(page.get_by_text("OpenRouter receives", exact=False)).to_be_visible()
        start.click()
        expect(page.locator('numa-read-aloud select[aria-label="Voice source"]')).to_be_disabled()
        assert page.evaluate("sources") == [True]
        page.evaluate("player.fallback('Using a device voice.')")
        expect(page.get_by_role("status")).to_have_text("Using a device voice.")
        button("Stop reading").click()
        page.goto("http://numa.test/reader")
        expect(source).to_have_value("openRouter")
        source.select_option("device")
        start.click()
        assert page.evaluate("sources") == [False]
        assert not errors, errors
        browser.close()
        print("Read aloud controls passed on paginated and Studio passages.")


if __name__ == "__main__":
    main()
