"""Offline banner sequencing checks using Chromium and an in-memory FFmpeg clip."""
import os
import subprocess
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from teaser_rotation import ORIGIN, PICTURE, WEB


PAGE = """<!doctype html><html data-tv>
<style>numa-spotlight{display:block} [inert]{position:absolute}</style>
<div><numa-spotlight>
<div data-frame="1"><div class="feature-picture"><img src="/1.svg"></div></div>
<div data-frame="2" inert><div class="feature-picture"><img data-src="/2.svg"></div></div>
<div data-frame="3" inert><div class="feature-picture" data-video="/3.webm"><img data-src="/missing.svg"></div></div>
<div data-frame="4" inert><div class="feature-picture" data-video="/missing.webm"><img data-src="/missing.svg"></div></div>
<div data-frame="5" inert><div class="feature-picture"><img data-src="/5.svg"></div></div>
<button id="focus">Focus</button><button class="feature-sound" hidden>Sound</button>
</numa-spotlight></div>
<script>
    // Let the test fire the real photo timer without a ten-second wait.
    const timer = window.setTimeout;
    window.setTimeout = (fn, delay, ...args) => {
        if (delay === 10000) window.advance = fn;
        return timer(fn, delay, ...args);
    };
    const second = document.querySelector('[data-frame="2"] img');
    const decode = second.decode.bind(second);
    second.decode = async () => {
        await new Promise(resolve => window.resumeDecode = resolve);
        await decode();
    };
</script>
<script src="/teaser-video.js"></script><script src="/spotlight.js"></script>
"""


def main():
    movie = subprocess.run([
        os.environ.get("NUMA_FFMPEG_PATH", "ffmpeg"), "-nostdin", "-v", "error", "-f", "lavfi",
        "-i", "color=s=160x90:r=10:d=1", "-c:v", "libvpx", "-f", "webm", "pipe:1"
    ], check=True, stdout=subprocess.PIPE, timeout=15).stdout

    def serve(route):
        path = urlsplit(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=PAGE)
        if path.startswith("/missing"):
            return route.fulfill(status=404)
        if path == "/3.webm":
            return route.fulfill(content_type="video/webm", body=movie)
        if path.endswith(".svg"):
            return route.fulfill(content_type="image/svg+xml", body=PICTURE)
        return route.fulfill(path=WEB / path[1:])

    with sync_playwright() as pw:
        with pw.chromium.launch() as browser:
            page = browser.new_page()
            page.route("**/*", serve)
            page.goto(ORIGIN)
            active = page.locator("[data-frame]:not([inert])")
            page.wait_for_function("!!window.advance")
            page.evaluate("advance(); window.advance = null")
            page.wait_for_function("!!window.resumeDecode")
            page.locator("#focus").focus()
            assert not page.evaluate("!!window.advance"), "Focus rearmed the outgoing slide during decode"
            expect(active).to_have_attribute("data-frame", "1")
            page.evaluate("resumeDecode()")
            expect(active).to_have_attribute("data-frame", "2")
            page.evaluate("advance()")
            expect(active).to_have_attribute("data-frame", "3")
            expect(active.locator("video.playing")).to_have_count(1)
            # A swipe should bypass only a completely unavailable scene.
            for step, expected in [(1, "5"), (1, "1"), (-1, "5")]:
                page.locator("numa-spotlight").evaluate("""(el, step) => {
                    const point = x => new Touch({identifier: 1, target:el, clientX:x, clientY:100});
                    el.dispatchEvent(new TouchEvent("touchstart", {touches:[point(180)]}));
                    el.dispatchEvent(new TouchEvent("touchend", {changedTouches:[point(180 - 90*step)]}));
                }""", step)
                expect(active).to_have_attribute("data-frame", expected)
            # With only one usable film, an ended player must not start a
            # zero-delay cycle of requests for the broken neighbour.
            page.evaluate("""() => {
                const slot = document.querySelector("numa-spotlight").parentElement;
                slot.remove();
                window.advance = null;
                const replacement = document.createElement("div");
                replacement.innerHTML = `<numa-spotlight>
                  <div data-frame="1"><div class="feature-picture" data-video="/3.webm"><img src="/1.svg"></div></div>
                  <div data-frame="2" inert><div class="feature-picture"><img src="/missing.svg"></div></div>
                  <button class="feature-sound" hidden>Sound</button></numa-spotlight>`;
                document.body.append(replacement);
            }""")
            page.wait_for_function("document.querySelector('video.playing')?.ended", timeout=6000)
            page.evaluate("advance()")
            page.wait_for_function("document.querySelector('video.playing')?.loop", timeout=3000)
    print("Delayed decode, lazy posters, film fallback, skipped failures and swipe order passed.")


if __name__ == "__main__":
    main()
