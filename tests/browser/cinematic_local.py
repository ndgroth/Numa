"""Exercise the published local Studio edition with real Web Audio and device speech."""
import sys
from urllib.parse import urlparse
from playwright.sync_api import sync_playwright, expect


def exercise(origin):
    assert urlparse(origin).hostname in ("localhost", "127.0.0.1")
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page()
        page.set_default_timeout(12000)
        page.add_init_script("""localStorage.setItem("numa.reading-audio.v1",
            JSON.stringify({enabled:false,volume:.25,lastVolume:.25}));""")
        errors, speech, remote = [], [], []
        page.on("pageerror", lambda error: errors.append(str(error)))

        def local_only(route):
            request = route.request
            if (not request.url.startswith(origin + "/") or "openrouter-speech" in request.url or
                    request.headers.get("x-numa-sound-stage") in ("enrich", "recordings")):
                remote.append(request.url)
                route.abort()
                return
            if request.url.endswith("/sound-library/read-aloud"):
                speech.append(request.post_data_json)
            route.continue_()

        page.route("**/*", local_only)
        page.goto(origin + "/manuscripts/gold-rush/play")
        with page.expect_navigation():
            page.locator('button[name="action"][value="follow-protagonist"]').click()
        expect(page.locator("section.reader")).to_contain_text("By the time Max reached the house")
        assert page.locator("[data-pronunciation]").count() > 0
        role = page.locator(".dialogue-words").first
        assert role.evaluate("e=>Number.isInteger(JSON.parse(e.dataset.voice).register)")
        options = page.get_by_label("Listening options", exact=True)
        options.click()
        page.get_by_role("checkbox", name="Headphone spatial audio").check()
        page.get_by_role("checkbox", name="Prepare locally").check()
        options.click()
        with page.expect_response("**/sound-library/read-aloud") as wav:
            page.get_by_role("button", name="Cinematic", exact=True).click()
        assert wav.value.ok and wav.value.body().startswith(b"RIFF")
        page.evaluate("window.mix=document.querySelector('numa-sound')")
        page.wait_for_function("mix.narratedWord>=0 && mix.score?.cue && mix.mix?.headphones")
        assert page.evaluate("mix.cueWords().some(i=>i>100) && mix.speaking")
        page.get_by_role("button", name="Pause", exact=True).click()
        page.wait_for_function("mix.ctx.state==='suspended' && !mix.speaking")
        frozen = page.evaluate("mix.narratedWord")
        page.wait_for_timeout(450)
        assert page.evaluate("mix.narratedWord") == frozen
        page.get_by_role("button", name="Resume", exact=True).click()
        page.wait_for_function("start=>mix.narratedWord>start", arg=frozen)
        page.get_by_role("button", name="Stop reading").click()
        page.wait_for_function("!mix.speaking && !mix.cinema && !mix.layers.size")
        assert speech and all("pronunciation" not in request for request in speech)
        assert not errors and not remote, (errors, remote)
        print("Verified local speech, timed effects, headphone mode, pause, resume and stop.")
        browser.close()


if __name__ == "__main__":
    exercise(sys.argv[1].rstrip("/") if len(sys.argv)>1 else "http://127.0.0.1:5094")
