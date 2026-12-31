"""Play the production intro with short in-memory clips, without a book or a server."""
import os
import subprocess
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from teaser_rotation import ORIGIN, PICTURE, TV_POLICY, WEB


CONTROLS = WEB.parent / "Components/Controls"
INTRO = (CONTROLS / "ReadingIntro.razor").read_text().split("<dialog", 1)[1].split("</dialog>")[0]
SOUND = (CONTROLS / "TeaserSound.razor").read_text().split("<button", 1)[1]
TRACKS = {"voiceoverUrl": "/voiceover.mp3", "scoreUrl": "/score.mp3", "subtitlesUrl": "/subtitles.vtt"}
SUBTITLES = """WEBVTT

00:00:00.050 --> 00:00:02.100
The last train left at dawn.

dialogue-1
00:00:02.100 --> 00:00:03.900
Where was the conductor?

00:00:04.100 --> 00:00:05.800
Two tickets lay on the seat.
"""
PAGE = f"""<!doctype html><meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/bookshelf.css">
<main tabindex="-1"><button id="start">Start reading</button></main>
<dialog{INTRO.replace("<TeaserSound />", "<button" + SOUND)}</dialog>
<script src="/teaser-video.js"></script><script src="/reading-intro.js"></script>
<script src="/dialogs.js"></script>
<script>
    const intro = document.querySelector(".reading-intro");
    const slide = id => ({{text: id, imageUrl: "/poster.svg", videoUrl: "/" + id + ".webm"}});
    let slides = [slide("one"), slide("two")];
    const started = [], opening = [], overlap = [], exit = [];
    intro.addEventListener("playing", e => {{
        if (e.target.tagName === "VIDEO") started.push(e.target.getAttribute("src"));
    }}, true);
    document.querySelector("#start").onclick = async () => {{
        await numaIntro(slides);
        document.querySelector("main").innerHTML = '<div class="reading-room"><h1 tabindex="-1">The crossing</h1></div>';
    }};
    // Measure real decoder clocks while the browser is compositing each pair.
    function sample() {{
        const films = [...intro.querySelectorAll("video.playing")].filter(v => !v.paused && !v.ended);
        const film = films.at(-1);
        if (film) {{
            const opacity = el => Number(getComputedStyle(el).opacity);
            const fading = el => opacity(el) > .01 && opacity(el) < .99;
            if (fading(film.parentNode) && document.querySelector("#start")) opening.push(film.currentTime);
            if (films.length === 2 && fading(film.parentNode) && films.every(v => v.volume > 0 && !v.muted))
                overlap.push(film.currentTime);
            if (fading(intro) && document.querySelector(".reading-room") && film.volume < .99)
                exit.push(film.currentTime);
        }}
        requestAnimationFrame(sample);
    }}
    sample();
</script>"""


def check_tracks(page, dialog, skip):
    captions = dialog.locator(".intro-subtitles")
    sound = dialog.get_by_role("button", name="Teaser sound")
    page.goto(ORIGIN)
    page.evaluate("intro => { slides[0].intro = intro; }", TRACKS)
    page.locator("#start").click()
    expect(captions).to_have_text("The last train left at dawn.")
    expect(captions).to_be_visible()
    page.evaluate("""() => {
        window.tracks = [...intro.querySelectorAll("audio")];
        window.hide = hidden => {
            Object.defineProperty(document, 'hidden', {value:hidden, configurable:true});
            document.dispatchEvent(new Event('visibilitychange'));
        };
    }""")
    assert page.evaluate("tracks.map(a => new URL(a.src).pathname).sort()") == ["/score.mp3", "/voiceover.mp3"]
    page.wait_for_function("tracks.every(a => !a.paused && !a.muted && a.volume > 0 && a.currentTime > .1)")
    sound.click()
    expect(sound).to_have_attribute("aria-pressed", "false")
    assert page.evaluate("tracks.every(a => a.muted)")
    sound.click()
    page.locator(".reading-room").wait_for()
    page.evaluate("hide(true)")
    page.wait_for_function("tracks.every(a => a.paused) && intro.querySelector('video').paused")
    page.evaluate("hide(false)")
    # Both original audio elements and the same cue span the dissolve. Neither
    # narration nor music should restart at the second film's local time zero.
    page.wait_for_function("overlap.length > 0", timeout=6500)
    expect(captions).to_have_text("Where was the conductor?")
    page.wait_for_function("""() => {
        const [first, second] = intro.querySelectorAll("video.playing");
        return second && first.volume > .7 && tracks.every(a => a.isConnected && !a.paused && !a.muted &&
            Math.abs(a.currentTime - first.currentTime) < .35 && a.currentTime > second.currentTime + 1.8);
    }""", timeout=2500)
    expect(captions).to_have_text("Two tickets lay on the seat.")
    page.wait_for_function("""tracks.every(a => a.currentTime > 3.8 && a.volume > 0) &&
        intro.querySelector("video")?.volume < .6""", timeout=2000)
    expect(dialog).to_be_hidden()
    assert page.evaluate("tracks.every(a => a.paused && !a.isConnected)")
    expect(captions).to_be_empty()

    page.set_viewport_size({"width": 390, "height": 700})
    page.goto(ORIGIN)
    page.evaluate("""intro => {
        document.documentElement.style.fontSize = "200%";
        localStorage.setItem("numa.teaser.sound", "off");
        slides[0].intro = intro;
    }""", TRACKS)
    page.locator("#start").tap()
    expect(captions).to_have_text("The last train left at dawn.")
    expect(sound).to_have_attribute("aria-pressed", "false")
    assert captions.evaluate("""c => {
        const r = c.getBoundingClientRect();
        const skip = intro.querySelector(".intro-skip").getBoundingClientRect();
        return getComputedStyle(c).textAlign === "center" && Math.abs(r.left + r.right - innerWidth) < 2 &&
            r.left >= 0 && r.right <= innerWidth && r.top > innerHeight / 2 && r.bottom <= skip.top &&
            c.scrollWidth <= c.clientWidth;
    }""")
    sound.tap()
    page.wait_for_function("""() => {
        window.tracks = [...intro.querySelectorAll("audio")];
        return tracks.length === 2 && tracks.every(a => !a.muted && !a.paused && a.volume > 0);
    }""")
    skip.tap()
    expect(dialog).to_be_hidden()
    assert page.evaluate("tracks.every(a => a.paused && !a.isConnected)")
    expect(captions).to_be_empty()

    # WebViews can authorize the clicked video but still deny the two tracks
    # that start after the first frame. One sound gesture should release both.
    page.goto(ORIGIN)
    page.evaluate(TV_POLICY)
    page.evaluate("""intro => {
        document.documentElement.dataset.tv = "";
        slides[0].intro = intro;
    }""", TRACKS)
    page.locator("#start").click()
    expect(sound).to_have_attribute("data-audio-prompt", "Select for sound")
    expect(captions).to_be_visible()
    sound.click()
    expect(sound).to_have_attribute("aria-pressed", "true")
    page.wait_for_function("""() => {
        const media = [...intro.querySelectorAll("audio, video.playing")];
        return media.length === 3 && media.every(a => !a.muted && !a.paused && a.currentTime > .1);
    }""", timeout=2500)
    skip.click()
    expect(dialog).to_be_hidden()

    page.goto(ORIGIN)
    page.evaluate("""() => {
        slides[0].intro = {voiceoverUrl: "/voiceover.mp3", scoreUrl: "/missing.mp3",
                           subtitlesUrl: "/missing.vtt"};
    }""")
    page.locator("#start").click()
    page.wait_for_function("intro.querySelector('.intro-voiceover')?.currentTime > .1")
    expect(captions).to_be_empty()
    page.keyboard.press("Escape")
    expect(dialog).to_be_hidden()
    expect(dialog.locator("audio")).to_have_count(0)

    page.goto(ORIGIN)
    page.evaluate("""() => {
        slides = [{imageUrl: "/poster.svg", intro: {subtitlesUrl: "/subtitles.vtt"}}];
    }""")
    page.locator("#start").click()
    expect(captions).to_have_text("The last train left at dawn.")
    expect(sound).to_be_hidden()
    expect(dialog.locator("audio, video")).to_have_count(0)
    skip.tap()
    expect(dialog).to_be_hidden()
    expect(captions).to_be_empty()


def main():
    clip = subprocess.run([
        os.environ.get("NUMA_FFMPEG_PATH", "ffmpeg"), "-nostdin", "-v", "error",
        "-f", "lavfi", "-i", "testsrc2=s=160x90:r=24:d=3.6",
        "-f", "lavfi", "-i", "anoisesrc=duration=3.6:amplitude=0.01:seed=2",
        "-t", "3.6", "-c:v", "libvpx", "-c:a", "libopus", "-f", "webm", "pipe:1"
    ], check=True, stdout=subprocess.PIPE, timeout=15).stdout
    audio = subprocess.run([
        os.environ.get("NUMA_FFMPEG_PATH", "ffmpeg"), "-nostdin", "-v", "error",
        "-f", "lavfi", "-i", "anoisesrc=duration=6:amplitude=0.01:seed=3",
        "-c:a", "libmp3lame", "-f", "mp3", "pipe:1"
    ], check=True, stdout=subprocess.PIPE, timeout=15).stdout

    def serve(route):
        path = urlsplit(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=PAGE)
        if path.startswith("/missing"):
            return route.fulfill(status=404)
        if path.endswith(".mp3"):
            return route.fulfill(content_type="audio/mpeg", body=audio)
        if path == "/subtitles.vtt":
            return route.fulfill(content_type="text/vtt", body=SUBTITLES)
        if path.endswith(".webm"):
            return route.fulfill(content_type="video/webm", body=clip)
        if path == "/poster.svg":
            return route.fulfill(content_type="image/svg+xml", body=PICTURE)
        return route.fulfill(path=WEB / path[1:])

    with sync_playwright() as pw, pw.chromium.launch() as browser:
        page = browser.new_page(has_touch=True)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.route("**/*", serve)
        dialog = page.locator(".reading-intro")
        skip = dialog.get_by_role("button", name="Skip", exact=True)
        page.goto(ORIGIN)
        page.locator("#start").click()
        expect(skip).to_be_focused()
        page.wait_for_function("exit.length && !intro.open", timeout=12000)
        assert page.evaluate("started") == ["/one.webm", "/two.webm"]
        assert page.evaluate("[opening, overlap, exit].every(a => a.at(-1) - a[0] > .35)")
        expect(dialog.locator("video, img")).to_have_count(0)
        expect(page.locator("h1")).to_be_focused()

        check_tracks(page, dialog, skip)
        page.set_viewport_size({"width": 390, "height": 700})
        page.goto(ORIGIN)
        page.evaluate("document.documentElement.style.fontSize = '200%'")
        page.locator("#start").tap()
        page.locator(".reading-room").wait_for()
        assert skip.evaluate("""b => {
            const r = b.getBoundingClientRect();
            return r.width >= 44 && r.height >= 44 && innerWidth - r.right <= 32 &&
                innerHeight - r.bottom <= 32 && r.bottom <= innerHeight && r.right <= innerWidth;
        }""")
        skip.tap()
        expect(dialog).to_be_hidden()
        assert page.evaluate("exit.at(-1) - exit[0] > .25 && started.length === 1")
        expect(dialog.locator("video")).to_have_count(0)

        page.goto(ORIGIN)
        page.evaluate("slides.unshift({imageUrl:'/missing.svg', videoUrl:'/missing.webm'})")
        page.locator("#start").click()
        page.wait_for_function("overlap.length > 0", timeout=6500)
        page.keyboard.press("Escape")
        expect(dialog).to_be_hidden()
        assert page.evaluate("exit.at(-1) - exit[0] > .25")

        for slides in ([], [{"imageUrl": "/missing.svg", "videoUrl": "/missing.webm"}]):
            page.goto(ORIGIN)
            page.evaluate("items => { slides = items; }", slides)
            page.locator("#start").click()
            expect(page.locator(".reading-room")).to_be_visible()
            expect(dialog).to_be_hidden()
            assert not page.evaluate("started.length")

        page.emulate_media(reduced_motion="reduce")
        page.goto(ORIGIN)
        page.evaluate("intro => { slides[0].intro = intro; }", TRACKS)
        page.locator("#start").click()
        expect(page.locator(".reading-room")).to_be_visible()
        expect(dialog).to_be_hidden()
        assert not page.evaluate("started.length")
        expect(dialog.locator("audio")).to_have_count(0)
        assert not errors, errors
    print("Moving intro, crossfades, narration, score, subtitles, mute, visibility, exits and fallbacks passed.")


if __name__ == "__main__":
    main()
