"""Run with python tests/browser/reading_status.py and Playwright Chromium installed."""
from pathlib import Path
from playwright.sync_api import expect, sync_playwright

SRC = Path(__file__).resolve().parents[2] / "src"
WEB = SRC / "Numa.Web/wwwroot"
STUDIO = SRC / "Numa.BookStudio.UI/wwwroot"
HEAD = """<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="/reading-status.css">
<script type="module" src="/reading-status.js"></script>
<script type="module" src="/button-progress.js"></script>"""
READER = HEAD + """
<link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css">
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
<link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/studio.css">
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
        for name in ("reading-status.js", "button-progress.js", "reading-status.css", "numa.css", "app.css"):
            page.route("**/" + name, lambda r: r.fulfill(path=WEB / r.request.url.split("/")[-1]))
        for name in ("preview-progress.js", "studio.css"):
            page.route("**/" + name, lambda r: r.fulfill(path=STUDIO / r.request.url.split("/")[-1]))
        page.route("**/reader", lambda r: r.fulfill(body=READER, content_type="text/html"))
        page.route("**/stage?*", lambda r: r.fulfill(body="Writing the next passage…"))
        page.route("**/preview", lambda r: r.fulfill(body=PREVIEW, content_type="text/html"))
        page.route("**/preview?part=*", lambda r: r.fulfill(body=PREVIEW, content_type="text/html"))

        login = HEAD + """
        <link rel="stylesheet" href="/numa.css">
        <form method="post"><input required><button class="button" type="submit">Sign in</button></form>
        <button type="button" onclick="this.disabled = true">Save</button>
        <button type="button" disabled>Other</button>"""
        page.route("**/login", lambda r: r.fulfill(body=login, content_type="text/html"))
        page.goto("http://127.0.0.1/login")
        submit = page.get_by_role("button", name="Sign in")
        submit.click()
        expect(submit).not_to_have_attribute("aria-busy", "true")
        # Observe after native validation and before the browser leaves the page.
        page.evaluate("""() => window.addEventListener("submit", e => {
            e.preventDefault();
            window.posted = [e.submitter.getAttribute("aria-busy"),
                getComputedStyle(e.submitter, "::before").animationName, e.submitter.disabled];
        })""")
        page.locator("input").fill("example")
        page.locator("input").press("Enter")
        assert page.evaluate("window.posted") == ["true", "numa-wait", False]
        page.evaluate("window.dispatchEvent(new Event('pageshow'))")
        expect(submit).not_to_have_attribute("aria-busy", "true")
        save = page.get_by_role("button", name="Save")
        save.click()
        expect(save).to_have_attribute("aria-busy", "true")
        expect(page.locator("button[aria-busy=true]")).to_have_count(1)
        save.evaluate("el => el.disabled = false")
        expect(save).not_to_have_attribute("aria-busy", "true")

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
        assert button.locator(".reader-icon").evaluate("e => getComputedStyle(e).animationName") == "reading-spin"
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
        # A committed decision has to match the request, reading and turn.
        # Extra layout events, failed submissions and navigation add no samples.
        page.evaluate("""async () => {
            const page = document.createElement('div');
            page.dataset.paginate = '';
            page.dataset.pageKey = 'test/3/0';
            page.dataset.pageTurn = '1';
            page.innerHTML = '<div data-page-text>Visible passage</div>';
            progress.root.append(page);
            const render = () => page.dispatchEvent(new CustomEvent('numa-reader-page', {bubbles:true}));
            document.querySelector('.choice').click();
            progress.dataset.completed = 4;
            page.dataset.turnRequest = '3';
            page.dataset.turnDelivery = 'Choice';
            page.dataset.pageTurn = '2';
            render();
            await new Promise(requestAnimationFrame);
            if (progress.turnTimings().length) throw new Error('Counted stale request');
            for (let i=0; i<65; i++) {
                if (i===64) document.querySelector('form').requestSubmit();
                else document.querySelector('.choice').click();
                progress.dataset.completed = String(i+5);
                page.dataset.turnRequest = String(i+5);
                page.dataset.turnDelivery = i===64 ? 'Custom' : i ? 'Prepared' : 'Choice';
                page.toggleAttribute("data-long-request", i===64);
                page.dataset.pageTurn = String(i+3);
                render();
                render();
                await new Promise(requestAnimationFrame);
            }
        }""")
        results = page.evaluate("progress.turnTimings()")
        assert [(r["kind"], r["count"]) for r in results] == [("All", 64), ("Prepared", 63), ("Custom", 1)]
        assert all(0 <= r["p50"] <= r["p95"] for r in results)
        assert [(r["kind"], r["count"]) for r in page.evaluate("progress.goalTimings()")] == [("Prepared", 63), ("Long", 1)]
        page.evaluate("""async () => {
            const page = document.querySelector('[data-paginate]');
            const button = document.createElement('button');
            button.dataset.nextPage = '';
            progress.root.append(button);
            button.click();
            page.dispatchEvent(new CustomEvent('numa-reader-page', {bubbles:true, detail:{reason:'manual'}}));
            await new Promise(requestAnimationFrame);
            await new Promise(requestAnimationFrame);
            button.remove();
        }""")
        assert page.evaluate("progress.goalTimings().at(-1).kind") == "Page"
        page.evaluate("""async () => {
            for (const [type,delay] of [["data-ai-cancel",0],["data-ai-timeline-stop",65]]) {
                const button = document.createElement('button');
                button.setAttribute(type,"");
                button.dataset.cancelId=type;
                progress.root.append(button);
                button.click();
                button.remove();
                if (delay) await new Promise(resolve=>setTimeout(resolve,delay));
                const status = document.createElement('p');
                status.textContent='Cancelled';
                status.dataset.acknowledged=type;
                progress.root.append(status);
                for(let i=0;i<3;i++) await new Promise(requestAnimationFrame);
                status.remove();
            }
        }""")
        cancelled = page.evaluate("progress.goalTimings().find(t=>t.kind==='Cancel')")
        assert cancelled["count"] == 2 and cancelled["p95"] >= 60
        page.evaluate("progress.dataset.reading = 'elsewhere'")
        assert page.evaluate("progress.turnTimings()") == []
        assert page.evaluate("progress.goalTimings()") == []
        page.evaluate("progress.dataset.reading = 'test'")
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
