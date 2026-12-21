"""Local-only browser fixtures for transport, private choice prompts and page boundaries."""

import io
import wave
from urllib.parse import urlparse
from playwright.sync_api import expect, sync_playwright
from read_aloud import ASSETS, WEB, DECISION, STUDIO, TEXT
from listening_options import HTML, PASSAGE

SPEAKER = """
window.spoken = [];
window.optionsLog = [];
export function createSpeaker(options) {
    optionsLog.push(options);
    let cancel;
    return {
        async read(lines, start, {localOnly = false} = {}) {
            for (const line of lines) {
                spoken.push({text:line.text, localOnly, word:line.wordStart, key:line.voice.key,
                    rate:options.getSpeed()});
                start(line);
                await new Promise((resolve, reject) => {
                    window.finish = resolve;
                    cancel = () => reject(new DOMException("Stopped", "AbortError"));
                });
            }
        },
        pause() {}, resume() {}, stop() { cancel?.(); }, dispose() {}
    };
}
"""
SETUP = """
window.actions = {};
window.lock = {setActionHandler: (action, fn) => actions[action] = fn};
Object.defineProperty(navigator, "mediaSession", {value:lock});
window.hide = hidden => {
    Object.defineProperty(document, 'hidden', {value:hidden, configurable:true});
    document.dispatchEvent(new Event('visibilitychange'));
};
localStorage.setItem("numa.reading-audio.v1", JSON.stringify({enabled:false, volume:.25, lastVolume:.25}));
window.submits = 0;
document.addEventListener("submit", e => { e.preventDefault(); submits++; });
"""
CUT = """<div class="source-intervention">
<button type="button" class="button" data-scene-request>Reply to Lee</button>
<div id="reader-choices" class="choice-list">
<button class="choice" data-scene-request>Check the map</button>
<button class="choice" data-scene-request disabled>Unavailable</button>
<button class="choice" data-scene-request hidden>Hidden label</button>
</div></div>
<button class="choice" data-scene-request>Later action</button>"""
CHOICES = """<div id="reader-choices">
<button class="choice" data-scene-request><span>Ask about the coast</span><svg><title>Next</title></svg></button>
<button class="choice" data-scene-request><span>Return the letter</span></button>
</div>"""
FOCUS = """<button class="open-actions" data-listen-choices='["Call the office", "Read the note"]'>Show choices</button>"""
LONG = '<p data-voice>First sentence. ' + ' '.join(f'Line number {n}.' for n in range(140)) + '</p>'
SHORT = '<p data-voice data-word-start="0">Stop here.</p>'


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 390, "height": 640})
        page.set_default_timeout(5000)
        page.add_init_script(SETUP)
        errors = []
        requests = []
        simulated = True
        sample = io.BytesIO()
        with wave.open(sample, "wb") as clip:
            clip.setparams((1, 2, 24000, 0, "NONE", "NONE"))
            clip.writeframes(b"\x00\x00" * 2800)
        page.on("pageerror", lambda error: errors.append(str(error)))

        def intercept(route):
            path = urlparse(route.request.url).path.strip("/")
            name = path.split("/")[-1]
            if path in ("cut", "ordinary", "focus", "long"):
                choices = {"ordinary": CHOICES, "focus": FOCUS}.get(path, CUT)
                html = HTML.replace(PASSAGE, LONG if path == "long" else SHORT).replace(DECISION, choices)
                if path in ("cut", "long"):
                    html = html.replace("<button data-reread",
                        '<button data-page-continue hidden><span>Keep reading</span></button><button data-reread')
                return route.fulfill(body=html, content_type="text/html")
            if path == "studio":
                html = STUDIO.replace(TEXT, SHORT).replace(DECISION,
                    '<form><button class="choice" name="action" value="opaque-id">Ask for help</button></form>')
                return route.fulfill(body=html, content_type="text/html")
            if name == "reading-voices.js" and simulated:
                return route.fulfill(body=SPEAKER, content_type="text/javascript")
            if name in ("openrouter-speech", "read-aloud"):
                requests.append((name, route.request.post_data_json["text"]))
                return route.fulfill(body=sample.getvalue(), content_type="audio/wav")
            if name == "speech-options":
                return route.fulfill(json={"openRouter":True})
            if name == "plan":
                return route.fulfill(json={"layers":[]})
            if path in ("images/controls/speaker-on.svg", "images/controls/speaker-off.svg", "images/controls/reader.svg"):
                return route.fulfill(path=ASSETS.parents[2] / path, content_type="image/svg+xml")
            for folder in (WEB, ASSETS):
                if (folder/name).is_file():
                    return route.fulfill(path=folder/name)
            errors.append(route.request.url)
            route.abort()

        page.route("**/*", intercept)
        button = lambda name: page.get_by_role("button", name=name, exact=True)
        options = page.get_by_label("Listening options", exact=True)
        choices = page.get_by_label("Read choices aloud", exact=True)
        background = page.get_by_label("Background playback", exact=True)
        page.goto("http://numa.test/cut")
        expect(button("Read aloud")).to_be_enabled()
        expect(button("Check the map")).to_be_visible()
        options.click()
        expect(choices).not_to_be_checked()
        expect(background).not_to_be_checked()
        page.get_by_role("combobox", name="Playback speed", exact=True).select_option("0.8")
        options.click()
        button("Read aloud").click()
        page.wait_for_function("spoken.length === 1")
        page.evaluate("hide(true)")
        expect(button("Read aloud")).to_be_enabled()
        page.evaluate("hide(false)")
        options.click()
        choices.check()
        background.check()
        page.get_by_label("Voice source").select_option("openRouter")
        options.click()
        button("Read aloud").click()
        page.wait_for_function("spoken.length === 2")
        assert page.evaluate("optionsLog.at(-1).openRouter && spoken[1].rate === .8")
        page.evaluate("hide(true); actions.pause()")
        assert page.evaluate("lock.playbackState === 'paused'")
        page.evaluate("actions.play(); hide(false)")
        assert page.evaluate("lock.playbackState === 'playing'")
        page.evaluate("finish()")
        page.wait_for_function("spoken.length === 3")
        page.evaluate("finish()")
        page.wait_for_function("spoken.length === 4")
        assert page.evaluate("spoken.slice(2).map(s => [s.text,s.localOnly,s.word])") == [
            ["1. Check the map", True, None], ["2. Keep reading", True, None]]
        page.evaluate("finish()")
        expect(button("Read aloud")).to_be_enabled()
        assert page.evaluate("Object.values(actions).every(fn => !fn) && lock.playbackState==='none' && submits===0")

        for mode, expected in (("ordinary", ["1. Ask about the coast", "2. Return the letter"]),
                               ("focus", ["1. Call the office", "2. Read the note"]),
                               ("studio", ["Ask for help"])):
            page.goto("http://numa.test/" + mode)
            button("Read aloud").click()
            page.wait_for_function("spoken.length === 1")
            for i, label in enumerate(expected):
                page.evaluate("finish()")
                page.wait_for_function("n => spoken.length === n", arg=i+2)
                assert page.evaluate("spoken.at(-1).text") == label
                assert page.evaluate("spoken.at(-1).localOnly")
            page.evaluate("finish()")
            expect(button("Read aloud")).to_be_enabled()
            assert page.evaluate("submits === 0")

        page.goto("http://numa.test/long")
        expect(button("Read aloud")).to_be_enabled()
        options.click()
        page.get_by_label("Voice source").select_option("device")
        page.get_by_label("Prepare locally").check()
        options.click()
        button("Cinematic").click()
        page.wait_for_function("spoken.length === 1")
        page.evaluate("window.before = document.querySelector('[data-page-text]').textContent; "
                      "window.ahead = optionsLog.at(-1).getNextLine().text")
        assert page.evaluate("before === document.querySelector('[data-page-text]').textContent && "
                             "before !== ahead && !ahead.includes('Check the map')")
        page.evaluate("optionsLog.at(-1).onProgress(spoken[0].text.split(/\\s+/).length); finish()")
        page.wait_for_function("spoken.length === 2")
        assert page.evaluate("spoken[1].text === ahead")
        button("Previous sentence").click()
        page.wait_for_function("spoken.length === 3")
        assert page.evaluate("spoken[2].word < spoken[1].word && spoken[2].text.startsWith('Line number') && "
                             "document.querySelector('numa-sound').firstWord === spoken[2].word")
        page.evaluate("actions.seekbackward()")
        page.wait_for_function("spoken.length === 4")
        assert page.evaluate("spoken[3].word < spoken[2].word")
        page.evaluate("actions.stop()")
        expect(button("Read aloud")).to_be_enabled()
        # Exercise the real speech dispatcher with both endpoints intercepted.
        # Paid-mode narration must not send any option text through that route.
        simulated = False
        page.goto("http://numa.test/cut")
        options.click()
        page.get_by_label("Voice source").select_option("openRouter")
        options.click()
        button("Read aloud").click()
        expect(page.get_by_role("status").filter(has_text="Choose an action or keep reading.")).to_be_visible()
        assert requests == [("openrouter-speech", "Stop here."),
                            ("read-aloud", "1. Check the map"), ("read-aloud", "2. Keep reading")], requests
        assert not errors, errors
        browser.close()
        print("Spoken decisions, local-only prompts, background controls and previous sentence passed.")


if __name__ == "__main__":
    main()

