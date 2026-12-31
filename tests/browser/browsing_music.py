"""Exercise the browser soundtrack without a book, account or music file."""
import io
import wave
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from teaser_rotation import ORIGIN, TV_POLICY, WEB


PAGE = """<!doctype html><meta name="viewport" content="width=device-width, initial-scale=1">
<numa-browsing-music data-src="/theme.wav" hidden>
  <button type="button" aria-label="Browsing music" aria-pressed="false">Music</button>
</numa-browsing-music>
<main id="main-content"><button id="browse">Browse</button></main>
<dialog class="reading-intro"></dialog>
<script>
    const main = document.querySelector("main"), intro = document.querySelector("dialog");
    const player = document.querySelector("numa-browsing-music");
    window.Audio = class extends Audio { constructor() {super(); window.theme = this;} };
</script>
<script type="module" src="/browsing-music.js"></script>"""


ENTRY = """<!doctype html><head>
<script>
    window.players = [];
    window.Audio = class extends Audio {
        constructor() {super(); players.push(this);}
        play() {
            window.firstAttempt ??= {beforeSplash:!document.body, time:this.currentTime};
            return super.play();
        }
    };
</script>
<script src="/browsing-music.js" data-src="/theme.wav"></script></head>
<body><div id="startup-splash"><button data-startup-music hidden>Play music</button></div>
<main id="main-content"></main><dialog class="reading-intro"></dialog></body>"""


def check_entry(browser, serve):
    page = browser.new_page()
    page.route("**/*", serve)
    page.set_default_timeout(5000)
    page.goto(ORIGIN + "/entry")
    page.wait_for_function("players[0].currentTime > .3 && !document.documentElement.hasAttribute('data-music-opening')")
    assert page.evaluate("firstAttempt.beforeSplash && players.length === 1")
    expect(page.locator("[data-startup-music]")).to_have_text("Mute music")
    position = page.evaluate("players[0].currentTime")
    page.reload()
    assert page.evaluate("firstAttempt.time") >= position
    page.evaluate("""() => {
        const rail = document.createElement('numa-browsing-music');
        rail.dataset.src = '/theme.wav';
        rail.innerHTML = '<button aria-label="Browsing music">Music</button>';
        document.body.append(rail);
        document.querySelector('#startup-splash').remove();
    }""")
    button = page.get_by_role("button", name="Browsing music")
    expect(button).to_have_attribute("aria-pressed", "true")
    assert page.evaluate("players.length === 1 && !players[0].paused")
    button.click()
    page.reload()
    assert page.evaluate("!window.firstAttempt && !players[0].src")
    expect(page.locator("[data-startup-music]")).to_have_text("Play music")
    page.close()


def check_desktop(browser, serve):
    """The startup reload and native profile navigation share one decoder."""
    page = browser.new_page()
    page.route("**/*", serve)
    page.set_default_timeout(6000)
    page.goto(ORIGIN + "/desktop")
    page.evaluate("""() => {
        window.track = document.querySelector("audio");
        window.interruptions = [];
        for (const event of ["pause", "emptied", "seeking", "error"])
            track.addEventListener(event, () => interruptions.push(event));
    }""")
    page.wait_for_function("!track.paused && track.volume === .22")
    child = page.frames[1]
    for suffix in ("?profiles", "?login", "?home"):
        previous = page.evaluate("track.currentTime")
        child.goto(ORIGIN + "/entry" + suffix)
        expect(child.locator("[data-startup-music]")).to_have_text("Mute music")
        page.wait_for_function("time => track.currentTime > time + .1", arg=previous)
        assert page.evaluate("!interruptions.length && track.volume === .22 && !track.paused")
    child.locator("[data-startup-music]").click()
    child.goto(ORIGIN + "/entry")
    expect(child.locator("[data-startup-music]")).to_have_text("Play music")
    assert page.evaluate("track.paused")
    page.close()


def main():
    signal = io.BytesIO()
    with wave.open(signal, "wb") as silence:
        silence.setparams((1, 2, 8000, 0, "NONE", "NONE"))
        silence.writeframes(bytes(8000 * 2 * 8))
    requests, errors = [], []

    def serve(route):
        path = urlsplit(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=PAGE)
        if path == "/entry":
            return route.fulfill(content_type="text/html", body=ENTRY)
        if path == "/desktop":
            return route.fulfill(content_type="text/html", body="""
                <audio data-browsing-track preload="none"></audio>
                <iframe data-numa-reader src="/entry"></iframe>
                <script src="/reader-window.js"></script>""")
        if path in ("/browsing-music.js", "/reader-window.js"):
            return route.fulfill(content_type="text/javascript", path=WEB / path[1:])
        if path == "/theme.wav":
            requests.append(path)
            return route.fulfill(content_type="audio/wav", body=signal.getvalue())
        route.abort()

    with sync_playwright() as pw:
        browser = pw.chromium.launch(args=["--autoplay-policy=no-user-gesture-required"])
        check_entry(browser, serve)
        check_desktop(browser, serve)
        requests.clear()
        page = browser.new_page(has_touch=True, viewport={"width": 320, "height": 640})
        page.set_default_timeout(6000)
        page.route("**/*", serve)
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.add_init_script(TV_POLICY)
        page.goto(ORIGIN)
        button = page.get_by_role("button", name="Browsing music")
        # A reading opened from a saved URL never requests the recording.
        assert page.evaluate("theme.paused && !theme.src") and not requests
        page.evaluate("player.hidden = false")
        expect(button).to_have_attribute("aria-pressed", "false")
        page.locator("#browse").click()
        page.wait_for_function("theme.currentTime > .1 && theme.volume > .2")
        assert page.evaluate("theme.loop && !theme.paused")
        page.evaluate("""() => {
            window.original = theme;
            main.innerHTML = '<section class="book-extras-page"><audio controls src="/theme.wav"></audio><button>Play preview</button></section>';
            main.querySelector("button").onclick = () => main.querySelector("audio").play();
        }""")
        page.wait_for_function("theme.volume < .19 && theme.volume > .17")
        page.evaluate("""() => {
            window.breaks = [];
            for (const event of ["pause", "emptied", "seeking", "waiting"])
                theme.addEventListener(event, () => breaks.push(event));
        }""")
        page.get_by_text("Play preview").click()
        page.wait_for_function("!theme.paused && !theme.volume")
        page.evaluate("main.querySelector('audio').muted = true")
        page.wait_for_function("theme.volume > .17 && !theme.paused")
        page.evaluate("main.replaceChildren()")
        page.wait_for_function("theme.volume === .22 && !theme.paused && theme === original")
        page.evaluate("""() => {
            window.before = theme.currentTime;
            main.innerHTML = '<numa-spotlight><button class="feature-sound" aria-pressed="true"></button></numa-spotlight>';
            player.replaceWith(player.cloneNode(true));
        }""")
        page.wait_for_function("theme.currentTime > before + .45")
        assert page.evaluate("theme === original && !theme.paused && theme.volume === .22 && !breaks.length")
        page.evaluate("""() => {
            main.querySelector("button").setAttribute("aria-pressed", "false");
            document.querySelector("numa-browsing-music").replaceWith(player);
        }""")
        assert page.evaluate("theme === original && !theme.paused && !breaks.length")
        page.evaluate("intro.showModal()")
        assert page.evaluate("theme.paused && !theme.volume")
        page.evaluate("player.hidden = true; intro.close()")
        expect(button).to_be_hidden()
        assert page.evaluate("theme.paused && !theme.volume")
        page.evaluate("player.hidden = false")
        page.wait_for_function("theme === original && !theme.paused && theme.volume > .03")
        page.evaluate("theme.currentTime = theme.duration - .4")
        page.wait_for_function("theme.currentTime > .05 && theme.currentTime < 1 && !theme.paused")
        button.tap()
        assert page.evaluate("theme.paused && !theme.volume")
        page.reload()
        page.evaluate("player.hidden = false")
        expect(button).to_have_attribute("aria-pressed", "false")
        assert page.evaluate("theme.paused && !theme.src")
        button.press("Enter")
        page.wait_for_function("theme.currentTime > .1")
        page.evaluate("""() => {
            Object.defineProperty(document, 'hidden', {value:true, configurable:true});
            document.dispatchEvent(new Event('visibilitychange'));
        }""")
        assert page.evaluate("theme.paused && !theme.volume")
        page.evaluate("delete document.hidden; document.dispatchEvent(new Event('visibilitychange'))")
        page.wait_for_function("!theme.paused && theme.volume > .01")
        page.evaluate("player.remove()")
        page.wait_for_function("theme.paused")
        assert page.evaluate("!theme.volume")

        page.route("**/theme.wav", lambda route: route.fulfill(status=404), times=1)
        page.reload()
        page.evaluate("player.hidden = false")
        expect(button).to_have_attribute("title", "Retry browsing music")
        page.locator("#browse").click()
        expect(button).to_have_attribute("aria-pressed", "false")
        button.tap()
        page.wait_for_function("theme.currentTime > .1 && !theme.paused")
        assert not errors, errors
        browser.close()
    print("Browsing continuity, independent teaser audio, trailer fades, reading silence, looping and mute passed.")


if __name__ == "__main__":
    main()
