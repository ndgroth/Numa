"""Run with Playwright Chromium and FFmpeg. No reader, library or network required."""
import os
from pathlib import Path
import subprocess
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright


WEB = Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot"
ORIGIN = "https://numa.test"
PICTURE = '<svg xmlns="http://www.w3.org/2000/svg" width="160" height="90"/>'
FRAMES = "".join(
    f'<div data-frame {"" if index == 0 else "inert"}><div class="feature-picture" '
    f'data-video="/{index}.webm"><img src="/picture.svg"></div></div>' for index in range(4)
)
PAGE = f"""<!doctype html><html data-tv>
<style>numa-spotlight {{ display:block }} [inert] {{ position:absolute; pointer-events:none }}</style>
<div><numa-spotlight>{FRAMES}<button class="feature-sound" hidden>Sound</button></numa-spotlight></div>
<numa-backdrop></numa-backdrop>
<script src="/teaser-video.js"></script><script src="/spotlight.js"></script>
<link rel="stylesheet" href="/backdrop.css"><script type="module" src="/backdrop.js"></script></html>"""

# WebViews can grant permission to the player touched during a real gesture
# without granting it to the next player. Changing an approved player's URL
# retains its grant. Playwright's own evaluation must never count as a gesture.
TV_POLICY = r"""(() => {
    let active = false;
    for (const type of ["click", "pointerup", "keydown"]) {
        window.addEventListener(type, event => active = event.isTrusted, true);
        window.addEventListener(type, () => active = false);
    }
    const allowed = new WeakSet();
    const media = HTMLMediaElement.prototype;
    const muted = Object.getOwnPropertyDescriptor(media, "muted");
    const play = media.play;
    Object.defineProperty(media, "muted", {...muted, set(value) {
        if (!value && !this.paused) {
            if (active) allowed.add(this);
            else if (!allowed.has(this)) this.pause();
        }
        muted.set.call(this, value);
    }});
    media.play = function() {
        if (active) allowed.add(this);
        if (!this.muted && !allowed.has(this))
            return Promise.reject(new DOMException("Activate this player", "NotAllowedError"));
        return play.call(this);
    };
    // Shorten the photo wait only. Playback, decoding and the 1.8 s fades are real.
    const timer = window.setTimeout;
    window.setTimeout = (fn, delay, ...args) => timer(fn, delay === 10000 ? 4000 : delay, ...args);
})();"""


def main():
    # A quiet, non-musical signal lets Chromium decode a genuine audio track.
    clip = subprocess.run([
        os.environ.get("NUMA_FFMPEG_PATH", "ffmpeg"), "-nostdin", "-v", "error",
        "-f", "lavfi", "-i", "color=s=160x90:r=10:d=3.5",
        "-f", "lavfi", "-i", "anoisesrc=duration=3.5:amplitude=0.01:seed=2",
        "-c:v", "libvpx", "-c:a", "libopus", "-f", "webm", "pipe:1"
    ], check=True, stdout=subprocess.PIPE, timeout=15).stdout

    def serve(route):
        path = urlsplit(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=PAGE)
        if path in ("/teaser-video.js", "/spotlight.js", "/backdrop.js"):
            return route.fulfill(content_type="text/javascript", path=WEB / path[1:])
        if path == "/backdrop.css":
            return route.fulfill(content_type="text/css", path=WEB / path[1:])
        if path == "/shop-backdrops":
            return route.fulfill(json=[{"id": "tide", "title": "The Tide", "coverUrl": "/cover.svg"}])
        if path == "/cover.svg":
            return route.fulfill(content_type="image/svg+xml", body=PICTURE)
        if path == "/picture.svg":
            return route.fulfill(content_type="image/svg+xml", body=PICTURE)
        if path.endswith(".webm"):
            return route.fulfill(content_type="video/webm", body=clip)
        route.abort()

    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1280, "height": 720})
        page.set_default_timeout(7000)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.route("**/*", serve)
        page.add_init_script(TV_POLICY)
        page.goto(ORIGIN)
        sound = page.locator(".feature-sound")

        def verify(index, audible):
            visible = page.locator(f'[data-frame]:not([inert]) [data-video="/{index}.webm"] video')
            visible.wait_for(state="attached")
            page.wait_for_function("""index => {
                const v = document.querySelector('[data-frame]:not([inert]) video');
                return v && v.currentSrc.endsWith('/' + index + '.webm') && v.currentTime > .1 &&
                    !v.paused && v.webkitAudioDecodedByteCount > 0 && v.volume > .7;
            }""", arg=index)
            assert visible.evaluate("v => v.muted") != audible, f"Unexpected mute state for teaser {index}"
            expect(sound).to_have_attribute("aria-pressed", str(audible).lower())
            expect(page.locator("numa-backdrop video")).to_have_count(0)
            expect(page.locator(".backdrop-art img.showing")).to_have_attribute("src", "/cover.svg")

        verify(0, False)
        sound.click()
        for index in range(4):
            verify(index, True)
        sound.click()
        expect(sound).to_have_attribute("aria-pressed", "false")
        verify(0, True)
        assert page.evaluate("localStorage.getItem('numa.teaser.sound')") is None
        assert not errors, errors
        browser.close()
        print("One TV click kept four teasers audible. Current-clip mute, unmuted replay and cover backdrop passed.")


if __name__ == "__main__":
    main()
