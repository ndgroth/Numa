"""Run with python tests/browser/reading_status.py and Playwright Chromium installed."""
from pathlib import Path
from playwright.sync_api import expect, sync_playwright

SRC = Path(__file__).resolve().parents[2] / "src"
WEB = SRC / "Numa.Web/wwwroot"
STUDIO = SRC / "Numa.BookStudio/wwwroot"
HEAD = """<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="/reading-status.css">
<script type="module" src="/reading-status.js"></script>"""
READER = HEAD + """
<link rel="stylesheet" href="/app.css">
<main>
    <numa-reading-status data-reading="test" data-completed="0"></numa-reading-status>
    <button data-next-page>Next</button>
    <button data-scene-request class="button button-primary">Continue <svg class="reader-icon"></svg></button>
    <button data-scene-request class="choice"><span>Cross the river</span><span class="arrow">→</span></button>
    <form data-scene-request onsubmit="event.preventDefault()">
        <input required><button type="submit">Try action</button>
    </form>
    <numa-sound data-reading="test"></numa-sound>
</main>"""
PREVIEW = HEAD + """
<link rel="stylesheet" href="/studio.css">
<script type="module" src="/preview-progress.js"></script>
<main>
    <numa-reading-status data-reading="test" data-loading="Loading your reading…" data-progress="/stage"></numa-reading-status>
    <div class="intro"><h1>River</h1></div>
    <section class="reader">
        <numa-sound data-reading="test" data-turn="2" data-plan="/plan" data-active="yes"></numa-sound>
        <form method="post"><button name="action" value="cross" class="choice">Cross the river</button></form>
        <a href="?part=2">Keep reading</a>
    </section>
    <form class="reset"></form>
    <script>
        document.querySelector("numa-sound").playing = true;
        const fetchNow = window.fetch;
        window.fetch = (url, options) => String(url).includes("/stage") ? fetchNow(url, options)
            : new Promise(resolve => window.finish = () => resolve(fetchNow(url, options)));
    </script>
</main>"""


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 390, "height": 780})
        page.set_default_timeout(5000)
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        for name in ("reading-status.js", "reading-status.css", "app.css"):
            page.route("**/" + name, lambda r: r.fulfill(path=WEB / r.request.url.split("/")[-1]))
        for name in ("preview-progress.js", "studio.css"):
            page.route("**/" + name, lambda r: r.fulfill(path=STUDIO / r.request.url.split("/")[-1]))
        page.route("**/reader", lambda r: r.fulfill(body=READER, content_type="text/html"))
        page.route("**/stage?*", lambda r: r.fulfill(body="Writing the next passage…"))
        page.route("**/preview", lambda r: r.fulfill(body=PREVIEW, content_type="text/html"))
        page.route("**/preview?part=*", lambda r: r.fulfill(body=PREVIEW, content_type="text/html"))

        page.goto("http://127.0.0.1/reader")
        status = page.locator("numa-reading-status")
        message = page.get_by_role("status")
        pending = page.locator("[data-turn-pending]")
        ring = """e => getComputedStyle(e, '::before').animationName"""
        # A local page and a fast server turn never display loading UI.
        page.get_by_role("button", name="Next").click()
        expect(page.locator("numa-reading-status[data-preparing]")).to_have_count(0)
        page.evaluate("""() => {
            window.progress = document.querySelector("numa-reading-status");
            window.flashes = 0;
            new MutationObserver(list => flashes += list.length).observe(progress, {attributeFilter:["data-active"]});
            document.querySelector(".choice").click();
            progress.dataset.completed = 1;
        }""")
        page.wait_for_timeout(300)
        assert page.evaluate("flashes") == 0
        # The next turn can be pending before the server reports its first stage.
        button = page.get_by_role("button", name="Continue", exact=True)
        button.press("Enter")
        expect(button).to_have_attribute("aria-busy", "true")
        expect(message).to_have_text("Preparing the next passage…", timeout=900)
        expect(pending).to_have_count(1)
        assert status.evaluate(ring) == "reading-spin"
        assert button.evaluate("e => getComputedStyle(e, '::after').animationName") == "reading-spin"
        page.evaluate("progress.dataset.stage = 'Writing the next passage…'")
        expect(message).to_have_text("Writing the next passage…")
        assert status.evaluate("e=> e.getBoundingClientRect().right <= innerWidth - 60")
        page.evaluate("progress.dataset.stage = ''; progress.dataset.completed = 2")
        expect(message).to_be_empty()
        expect(pending).to_have_count(0)
        expect(button).not_to_have_attribute("aria-busy", "true")
        # A failed submission clears the indicator, even if the scene did not change.
        page.emulate_media(reduced_motion="reduce")
        page.locator("input").fill("Wait")
        page.locator("input").press("Enter")
        expect(pending).to_have_count(1)
        assert status.evaluate(ring) == "none"
        page.evaluate("progress.dataset.completed = 3")
        expect(message).to_be_empty()
        page.evaluate("document.querySelector('numa-sound').setAttribute('data-planning', '')")
        expect(message).to_have_text("Choosing scene sounds…")
        expect(pending).to_have_count(0)
        expect(page.locator("numa-reading-status[data-preparing]")).to_have_count(0)
        page.emulate_media(reduced_motion="no-preference")
        page.goto("http://127.0.0.1/preview")
        page.get_by_role("button", name="Cross the river").click()
        expect(message).to_have_text("Writing the next passage…")
        expect(pending).to_have_count(1)
        page.evaluate("finish()")
        expect(message).to_be_empty()
        expect(pending).to_have_count(0)
        page.get_by_role("link", name="Keep reading").click()
        expect(message).to_have_text("Loading your reading…")
        page.evaluate("finish()")
        expect(message).to_be_empty()
        assert page.url.endswith("?part=2")
        assert not errors, errors
        browser.close()
        print("Reader and Studio transition progress, local pagination, keyboard and reduced motion passed.")


if __name__ == "__main__":
    main()
