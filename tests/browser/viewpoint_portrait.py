"""Exercise portrait placement offline (--offline) and private knowledge on current Nika routes."""
import json
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from reading_tools import confirm_reading
from first_reader import reach_scene, register_reader, show_cast


def check_dock(page):
    context = page.locator(".viewpoint-context")
    expect(context.locator(".viewpoint-portrait")).to_be_visible()
    expect(context.locator(".viewpoint-name")).to_be_visible()
    expect(context.locator(".scene-details, .scene-location, .story-clock details")).to_have_count(0)
    positions = context.evaluate("""dock => {
        const old = scrollY;
        const end = document.documentElement.scrollHeight - innerHeight;
        const mobile = matchMedia("(max-width:760px)").matches;
        const pager = document.querySelector("[data-page-controls]");
        const parts = [...dock.querySelectorAll(".viewpoint-portrait, .viewpoint-name, numa-story-time, .story-weather img")]
            .filter(part => part.getClientRects().length);
        const buttons = mobile ? [...pager.querySelectorAll(".page-button")].filter(b => b.getClientRects().length) : [];
        if (mobile && (buttons.length !== 2 || !buttons[0].hasAttribute("data-previous-page")))
            throw new Error("Expected one back and one forward control");
        const center = r => r.top + r.height / 2;
        const positions = [0, end / 2, end].map(top => {
            scrollTo({top, behavior:"instant"});
            const face = dock.querySelector(".viewpoint-face").getBoundingClientRect();
            const changes = dock.querySelector(".changes-toggle")?.getBoundingClientRect();
            const clock = dock.querySelector(".story-clock button")?.getBoundingClientRect();
            if (mobile && changes?.width && clock?.width && changes.right > clock.left + 1)
                throw new Error("The changes indicator overlaps the calendar");
            const bounds = dock.getBoundingClientRect();
            const [back, forward] = buttons.map(button => button.getBoundingClientRect());
            return [...parts, ...buttons].map(part => {
                const r = part.getBoundingClientRect();
                const target = document.elementFromPoint(r.left + r.width / 2, center(r));
                const arrow = buttons.includes(part);
                const beside = !mobile || !part.closest(".story-clock") || r.left >= face.right - 1;
                const fits = r.left >= 0 && r.right <= innerWidth && r.top >= bounds.top - 1 && r.bottom <= bounds.bottom + 1;
                const clear = !mobile || (arrow
                    ? r.width >= 44 && r.height >= 44 && Math.abs(center(back) - center(forward)) <= 1
                    : r.left >= back.right - 1 && r.right <= forward.left + 1);
                return {part:part.className || part.localName, top:r.top, bottom:r.bottom,
                        reachable:part.disabled || part.contains(target), beside, fits, clear};
            });
        });
        scrollTo({top:old, behavior:"instant"});
        return positions;
    }""")
    height = page.viewport_size["height"]
    for parts in positions:
        for index, part in enumerate(parts):
            assert height / 2 < part["top"] < part["bottom"] <= height, (page.viewport_size, part)
            assert part["reachable"] and part["beside"] and part["fits"] and part["clear"], (page.viewport_size, part)
            assert abs(part["top"] - positions[0][index]["top"]) <= 1, positions


def offline():
    from literary_reader import WEB

    root = Path(__file__).resolve().parents[2]
    icons = json.loads((root / "images/icons/Streamline/streamline-ultimate-duotone.assets.json").read_text(encoding="utf-8"))

    def arrow(direction):
        icon = next(i for i in icons["assets"] if i["assetId"] == f"Arrows Diagrams/Arrows/Arrow {direction}")
        return (f'<svg class="reader-icon" viewBox="{icon["viewBox"]}" width="1em" height="1em" '
                f'aria-hidden="true" focusable="false">{icon["markup"]}</svg>')

    icon = (WEB.parent / "Components/Pages/Story/TimeOfDayIcon.razor").read_text(encoding="utf-8").split("\n", 1)[1]
    css = "".join(f'<link rel="stylesheet" href="/{name}.css">' for name in
                  ["numa", "app", "dialogue", "reading-status", "reader", "reading-display", "viewpoint", "reading-context",
                   "reader-tools", "literary", "ambient-light", "solo", "navigation"])
    html = f"""<!doctype html><meta charset="utf-8">{css}
        <script type="module" src="/reading-display.js"></script>
        <script type="module" src="/fullscreen.js"></script>
        <header class="masthead"><div class="masthead-inner"><button>Menu</button></div></header>
        <main class="page-width">
        <numa-reading-status data-reading="sample" data-active>Choosing scene sounds…</numa-reading-status>
        <div class="reading-room" data-panel="Read">
        <header class="reader-heading"><div class="scene-title">
            <p class="edition">The ferry <span data-mobile-position aria-hidden="true">12 / 127</span></p>
            <h1>The crossing</h1></div></header>
        <div class="scene-grid"><aside class="scene-rail">
        <figure class="scene-plate"><a href="#"><img alt="" src="/art.svg"></a></figure>
        <div class="viewpoint-context reader-cast"><div class="viewpoint-face">
        <button class="viewpoint-card"><span class="viewpoint-portrait">J.</span>
        <span class="viewpoint-name">Jessica Eldridge</span></button><button class="changes-toggle">?</button></div>
        <div class="story-clock"><div class="story-moment">
        <button title="Open calendar" aria-label="Open calendar, Day 1 · 12:30">
            {icon}<numa-story-time data-phase="Afternoon">Day 1 · 12:30</numa-story-time></button>
        <span class="story-weather" role="img" aria-label="Now · Cloudy. Tomorrow · Thunderstorms.">
            <img src="/cloudy.svg" width="24" height="24" alt=""><span class="weather-divider">/</span>
            <img src="/storm.svg" width="24" height="24" alt=""></span>
        </div></div>
        </div></aside><div class="scene-column" data-paginate>
        <article class="scene-text"><div data-page-text tabindex="-1"><p>The boat approaches.</p></div></article>
        <nav class="page-controls" aria-label="Passage pages" data-page-controls>
        <button type="button" data-previous-page class="page-button" aria-label="Previous page" aria-keyshortcuts="ArrowLeft">
            {arrow("Left")}<span>Previous</span></button>
        <span data-page-position aria-live="polite" aria-atomic="true">Page 12 of 127</span>
        <button type="button" data-next-page class="page-button" aria-label="Next page" aria-keyshortcuts="ArrowRight">
            <span>Next</span>{arrow("Right")}</button>
        <button type="button" data-action-next data-scene-request class="page-button" aria-label="Next"
                aria-description="Confirm selected action" hidden>
            <span>Next</span>{arrow("Right")}</button>
        <button type="button" data-page-continue data-scene-request class="page-button" aria-label="Next chapter" hidden>
            <span>Next chapter</span>{arrow("Right")}</button></nav>
        </div></div></div></main>"""

    def serve(route):
        path = urlsplit(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=html)
        if path == "/art.svg":
            return route.fulfill(content_type="image/svg+xml",
                                 body='<svg xmlns="http://www.w3.org/2000/svg" width="600" height="900"/>')
        if path in {"/cloudy.svg", "/storm.svg"}:
            return route.fulfill(path=root / "images/weather" / path[1:])
        return route.fulfill(path=WEB / path[1:])

    with sync_playwright() as pw, pw.chromium.launch() as browser:
        page = browser.new_page(has_touch=True, reduced_motion="reduce")
        page.route("**/*", serve)
        page.clock.install()
        page.add_init_script("Element.prototype.requestFullscreen = async options => window.requested = options")
        page.goto("http://numa.test/")
        assert page.evaluate("window.requested.navigationUI") == "hide"
        page.mouse.move(350, 250)
        page.clock.fast_forward(8000)
        bar = page.locator(".masthead")
        expect(bar).to_have_css("opacity", "0")
        controls = page.locator(".page-controls")
        expect(controls).to_have_css("opacity", "1")
        expect(controls).to_have_css("pointer-events", "auto")
        page.mouse.move(350, 32)
        expect(bar).to_have_css("opacity", "1")
        for width, height, size in [(1366, 850, 100), (900, 530, 100), (761, 640, 100),
                                    (760, 640, 100), (640, 360, 100), (320, 640, 100),
                                    (390, 844, 100), (320, 640, 200), (390, 844, 200)]:
            page.set_viewport_size({"width": width, "height": height})
            page.locator("html").evaluate("(root, size) => root.style.fontSize = size + '%'", size)
            expect(page.locator(".viewpoint-name")).to_have_text("Jessica Eldridge")
            expect(page.locator(".story-clock numa-story-time")).to_have_text("Day 1 · 12:30")
            expect(page.locator(".story-clock numa-story-time")).to_be_visible()
            weather = page.get_by_role("img", name="Now · Cloudy. Tomorrow · Thunderstorms.")
            expect(weather.locator("img:visible")).to_have_count(2)
            for length in ("auto", "220dvh"):
                page.locator("article").evaluate("(article, height) => article.style.height = height", length)
                check_dock(page)
                expect(page.locator("[data-next-page]")).to_be_in_viewport(ratio=1)
                assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
            if width <= 760:
                expect(page.locator("[data-mobile-position]")).to_be_visible()
                assert controls.evaluate("""pager =>
                    document.querySelector("numa-reading-status").getBoundingClientRect().bottom
                    <= pager.getBoundingClientRect().top""")
                # The same right-hand slot confirms an action or continues a chapter.
                for selector, name in [("[data-previous-page]", "Previous page"), ("[data-action-next]", "Next"),
                                       ("[data-page-continue]", "Next chapter"), ("[data-next-page]", "Next page")]:
                    control = controls.locator(selector)
                    if selector != "[data-previous-page]":
                        control.evaluate("""button => {
                            for (const other of button.parentElement.querySelectorAll("button:not([data-previous-page])"))
                                other.hidden = other !== button;
                        }""")
                        check_dock(page)
                    expect(control).to_have_accessible_name(name)
                    expect(control.locator("svg.reader-icon")).to_be_visible()
                    expect(control.locator("span")).to_be_hidden()
                    control.tap()
                    expect(control).to_be_focused()
                expect(controls.locator("[data-page-position]")).to_have_attribute("aria-live", "polite")
            else:
                expect(page.locator("[data-mobile-position]")).to_be_hidden()
                expect(controls.locator("[data-next-page] span")).to_be_visible()
                expect(controls.locator("[data-previous-page] span")).to_be_visible()
            calendar = page.get_by_role("button", name="Open calendar, Day 1 · 12:30")
            calendar.tap()
            expect(calendar).to_be_focused()
            page.locator(".viewpoint-card").tap()
            expect(page.locator(".viewpoint-card")).to_be_focused()
        page.locator(".scene-plate").evaluate("plate => plate.remove()")
        check_dock(page)
        page.locator("html").evaluate("root => root.dataset.layout = 'text'")
        expect(page.locator(".viewpoint-portrait")).to_be_hidden()


def run(base):
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
        page = browser.new_page(viewport={"width": 1366, "height": 850}, has_touch=True)
        page.set_default_timeout(25000)
        expect.set_options(timeout=12000)
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        passage = page.locator("[data-paginate]")
        sound = page.locator("numa-sound[data-turn]")
        card = page.locator("button.viewpoint-card")
        profile = page.locator("dialog.viewpoint-profile[open]")
        viewer = page.locator("dialog.art-viewer[open]")

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def snap(label):
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), label
            if folder := os.getenv("NUMA_UI_SNAPSHOTS"):
                page.screenshot(path=Path(folder) / ("viewpoint-" + label + ".png"))

        def select(name):
            page.goto(base + "/bookshelf")
            button("Start a new reading of Nika").click()
            confirm_reading(page)
            expect(page.locator(".reader-opening")).to_be_visible()
            expect(card).to_have_count(0)
            expect(profile).to_have_count(0)
            if name is None:
                page.get_by_role("button", name=re.compile("^Read the novel")).click()
            else:
                cast = show_cast(page)
                page.locator("#persona-filter").fill(name)
                cast.get_by_role("button", name=re.compile(rf"^{re.escape(name)}( \(Authored route\))?$")).click()
            expect(page.locator(".reader-opening")).to_have_count(0)
            reach_scene(page)

        def advance(action):
            key = passage.get_attribute("data-page-key")
            page.locator("#custom-action").fill(action)
            page.locator("[data-action-next]").click()
            expect(passage).not_to_have_attribute("data-page-key", key)
            reach_scene(page)

        def position():
            return (page.url, passage.get_attribute("data-page-key"), sound.get_attribute("data-turn"),
                    passage.get_attribute("data-sound-start"))

        def midpoint(box):
            return box["x"] + box["width"] / 2

        def check_profile(name, photo, label, *, known=None, private=(), escape=False):
            expect(card).to_have_count(1)
            expect(card).to_be_visible()
            caption = card.locator(".viewpoint-name")
            expect(caption).to_have_text(name)
            picture = card.locator(".viewpoint-portrait img")
            expect(picture).to_have_attribute("src", re.compile(re.escape(photo) + r"(?:\?|$)"))
            expect(picture).to_be_visible()
            picture.evaluate("img => img.decode()")
            assert picture.evaluate("img => img.naturalWidth > 0 && img.naturalHeight > 0")
            frame = card.locator(".viewpoint-portrait").bounding_box()
            name_box = caption.bounding_box()
            expect(caption).to_have_css("text-align", "center")
            rail = page.locator(".scene-rail")
            bounds = rail.bounding_box()
            if bounds is None:
                expect(rail).to_have_css("display", "contents")
                assert (name_box["x"] >= frame["x"] + frame["width"] - 1 or
                        name_box["y"] >= frame["y"] + frame["height"] - 1), label
            else:
                assert name_box["y"] >= frame["y"] + frame["height"] - 1, label
                assert abs(midpoint(name_box) - midpoint(frame)) <= 1, label
                assert abs(midpoint(frame) - midpoint(bounds)) <= 1, label
            if page.locator(".scene-plate").is_visible():
                plate = page.locator(".scene-plate").bounding_box()
                if bounds:
                    assert abs(midpoint(frame) - midpoint(plate)) <= 1, label
                assert frame["y"] >= plate["y"] + plate["height"], label
            check_dock(page)
            snap(label)
            before = position()
            card.click()
            expect(profile).to_be_visible()
            expect(viewer).to_have_count(0)
            expect(profile).to_contain_text(name)
            expect(profile).to_contain_text("Progress")
            expect(profile).to_contain_text("Knowledge")
            if name == "Nina Da Lima":
                expect(profile.locator("progress")).to_have_attribute("value", "1")
                expect(profile.locator("progress")).to_have_attribute("max", "6")
            if known:
                expect(profile).to_contain_text(known)
            for hidden in private:
                expect(profile).not_to_contain_text(hidden)
            assert profile.evaluate("dialog => dialog.scrollWidth <= dialog.clientWidth"), label
            snap(label + "-profile")
            if escape:
                page.keyboard.press("Escape")
            else:
                button("Close character details").click()
            expect(profile).to_have_count(0)
            expect(card).to_be_visible()
            assert position() == before, f"Opening {name} changed the reading or current page"

        register_reader(page, base, "Viewpoint", readers)
        max_name = "Max"
        max_photo = "cast-8748d6f552597099f985917a9b7e542351223616c587448d4a8729628435c2d1.jpg"
        nina_photo = "cast-7d57e6a616267f4dea1c9e8d4a2c2dc630764f6836ed2dfaea171bb20526c783.jpg"
        brooke_photo = "cast-95f0e93fe494831d3e2e75eb8c629f9005c01395f6da6b08850384d8705ecf13.jpg"
        question = "Nina heard Nika ask whether Brooke was satisfied with her."
        cups = "Brooke kept the three photographs of the cups on her phone."
        private = (question, cups)
        select(max_name)
        check_profile(max_name, max_photo, "max", private=private, escape=True)
        before = position()
        page.locator(".scene-plate a").click()
        expect(viewer).to_be_visible()
        expect(profile).to_have_count(0)
        button("Close illustration").click()
        expect(viewer).to_have_count(0)
        assert position() == before, "The illustration viewer changed the reading"

        for command, known, hidden in [("brooke-ask", question, cups), ("brooke-count", cups, question)]:
            select("Brooke Callahan")
            expect(page.locator(".chapter-number")).to_contain_text("Chapter 70")
            check_profile("Brooke Callahan", brooke_photo, "brooke-first", private=private)
            advance(command)
            expect(page.locator(".chapter-number:visible")).to_contain_text("Chapter 72")
            check_profile("Brooke Callahan", brooke_photo, command, known=known, private=(hidden,))

        page.set_viewport_size({"width": 390, "height": 844})
        select("Nina Da Lima")
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 64")
        check_profile("Nina Da Lima", nina_photo, "nina-phone", private=private)
        # Nina has a portrait only. Zoom the opening plate.
        select(max_name)
        expect(page.locator(".story-clock numa-story-time")).to_have_text("Day 1 · 12:30")
        expect(page.locator(".story-clock .story-weather:visible img:visible")).to_have_count(2)
        check_dock(page)
        before = position()
        forward = page.get_by_role("button", name="Next page", exact=True)
        previous = page.get_by_role("button", name="Previous page", exact=True)
        position_label = page.locator("[data-mobile-position]")
        expect(position_label).to_have_text(re.compile(r"^1 / \d+$"))
        expect(previous).to_be_disabled()
        forward.tap()
        expect(position_label).to_have_text(re.compile(r"^2 / \d+$"))
        expect(passage).not_to_have_attribute("data-sound-start", before[-1])
        assert position()[:3] == before[:3], "A local page turn committed a story action"
        check_dock(page)
        previous.tap()
        expect(position_label).to_have_text(re.compile(r"^1 / \d+$"))
        expect(passage).to_have_attribute("data-sound-start", before[-1])
        assert position() == before
        page.locator(".story-clock button[title='Open calendar']").tap()
        calendar = page.get_by_role("dialog", name="Calendar", exact=True)
        expect(calendar).to_be_visible()
        page.keyboard.press("Escape")
        expect(calendar).to_have_count(0)
        assert position() == before, "The calendar changed the reading or current page"
        page.locator(".scene-plate img").click()
        expect(viewer).to_be_visible()
        expect(profile).to_have_count(0)
        button("Zoom in").click()
        expect(button("Fit to screen")).to_be_visible()
        page.keyboard.press("Escape")
        expect(viewer).to_have_count(0)
        select(None)
        expect(card).to_have_count(0)
        expect(profile).to_have_count(0)
        expect(page.locator(".viewpoint-name")).to_have_count(0)
        snap("narrator-phone")
        assert not errors, errors


if __name__ == "__main__":
    if sys.argv[1:] == ["--offline"]:
        offline()
        print("Mobile reading bar, portrait docking, touch, fullscreen, masthead and idle pager passed.")
        sys.exit()
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Active portraits, private knowledge, reading position and alternate openings passed.")
