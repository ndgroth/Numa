"""Run against a disposable, offline, loopback reader seeded with Nika."""
import os
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from reading_tools import confirm_reading
from disposable_readers import DisposableReaders
from first_reader import open_book_menu, reach_scene, register_reader, show_cast


def run(base):
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
        page = browser.new_page(viewport={"width": 1366, "height": 850}, has_touch=True)
        page.set_default_timeout(25000)
        expect.set_options(timeout=12000)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        text = page.locator("[data-page-text]")
        passage = page.locator("[data-paginate]")
        drawer = page.locator("dialog.notebook[open]")

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def snap(label):
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), label
            if folder := os.getenv("NUMA_UI_SNAPSHOTS"):
                page.screenshot(path=Path(folder) / (label + ".png"))

        def enter(tab):
            open_book_menu(page)
            button(tab).click()
            expect(page.locator(".reading-room")).to_have_attribute("data-panel", tab)

        def select(name):
            page.goto(base + "/bookshelf")
            button("Start a new reading of Nika").click()
            confirm_reading(page)
            expect(page.locator(".reader-opening")).to_be_visible()
            snap("opening")
            show_cast(page)
            page.locator("#persona-filter").fill(name)
            button(name).click()
            expect(page.locator(".reader-opening")).to_have_count(0)
            expect(text).to_be_visible()

        def advance(label):
            key = passage.get_attribute("data-page-key")
            reach_scene(page)
            page.locator("#custom-action").fill(label)
            page.locator("[data-action-next]").click()
            expect(passage).not_to_have_attribute("data-page-key", key)
            reach_scene(page)

        def close():
            button("Close details").click()
            expect(drawer).to_have_count(0)

        def browse(label):
            page.get_by_role("navigation", name="Explore this reading").get_by_role("button", name=label).click()
            expect(drawer).to_be_visible()
            snap("notes-" + label.lower())

        register_reader(page, base, "Experience", readers)
        select("Max")
        opening = passage.get_attribute("data-page-key")
        expect(text.locator(".prose-link").first).to_be_visible()
        enter("Explore")
        browse("Correspondence")
        expect(drawer).to_contain_text("Don’t let the house eat you.")
        expect(drawer).not_to_contain_text("The house hasn’t eaten me yet.")
        close()
        enter("Read")
        text.locator(".prose-link").filter(has_text="Max").first.click()
        expect(drawer).to_contain_text("Max")
        snap("person")
        page.keyboard.press("Escape")
        expect(drawer).to_have_count(0)
        expect(passage).to_have_attribute("data-page-key", opening)
        page.locator(".scene-plate img").click()
        expect(page.locator(".art-viewer[open]")).to_be_visible()
        button("Zoom in").click()
        expect(button("Fit to screen")).to_be_visible()
        button("Close illustration").click()
        expect(page.locator(".art-viewer")).to_have_count(0)
        button("Reading text size").click()
        page.locator('[data-appearance="layout"]').select_option("text")
        expect(page.locator(".scene-plate")).to_be_hidden()
        page.locator('[data-appearance="layout"]').select_option("wide")
        expect(page.locator(".scene-plate")).to_be_visible()
        page.locator('[data-appearance="layout"]').select_option("cinema")
        page.locator('[data-appearance="face"]').select_option("modern")
        page.locator('[data-appearance="spacing"]').select_option("open")
        page.locator('[data-appearance="margins"]').select_option("large")
        page.locator('[data-appearance="motion"]').select_option("instant")
        page.locator('[data-appearance="hints"]').check()
        snap("appearance")
        page.keyboard.press("Escape")
        page.reload()
        confirm_reading(page)
        expect(text).to_be_visible()
        expect(page.locator("html")).to_have_attribute("data-layout", "cinema")
        expect(text.locator(".prose-link").first).to_have_css("text-decoration-line", "underline")
        snap("cinema")
        button("Reading text size").click()
        button("Restore defaults").click()
        page.keyboard.press("Escape")
        expect(page.locator("html")).to_have_attribute("data-layout", "illustrated")
        expect(button("Previous page")).to_be_disabled()
        # A keyboard-focused toolbar stays available until focus returns to the book.
        text.focus()
        page.mouse.move(900, 420)
        expect(page.locator("html")).to_have_attribute("data-quiet-reading", "")
        expect(page.locator(".masthead")).to_have_css("opacity", "0")
        page.mouse.move(900, 425)
        page.mouse.move(300, 80, steps=8)
        expect(page.locator(".masthead")).to_have_css("opacity", "0")
        page.mouse.move(300, 32)
        expect(page.locator(".masthead")).to_have_css("opacity", "1")
        page.mouse.move(550, 250)
        expect(page.locator(".masthead")).to_have_css("opacity", "1")
        expect(page.locator(".masthead")).to_have_css("opacity", "0")
        expect(passage).to_have_attribute("data-page-key", opening)
        text.click(position={"x": text.bounding_box()["width"] - 6, "y": 2})
        expect(button("Previous page")).to_be_enabled()
        cdp = page.context.new_cdp_session(page)
        rect = text.bounding_box()
        for kind, delta in [("touchStart", 90), ("touchMove", 220), ("touchEnd", None)]:
            points = [] if delta is None else [{"x": rect["x"]+delta, "y":rect["y"]+35}]
            cdp.send("Input.dispatchTouchEvent", {"type":kind, "touchPoints":points})
        expect(button("Previous page")).to_be_disabled()
        expect(passage).to_have_attribute("data-page-key", opening)
        enter("Explore")
        browse("Correspondence")
        expect(drawer).to_contain_text("Don’t let the house eat you.")
        close()
        enter("Read")
        # Rehearse two published decisions from the same starting point.
        # Neither branch relies on a chapter number or internal action ID.
        select("Brooke Callahan")
        original = page.url
        advance("Let Nina hear Nika ask")
        enter("Explore")
        for label in ["People", "Places", "Possessions", "Calendar", "Discoveries"]:
            browse(label)
            assert drawer.evaluate("d => d.scrollWidth <= d.clientWidth")
            close()

        enter("Journal")
        journal = page.locator(".reading-journal")
        # In reverse chronological order the preceding turn is the selected role.
        journal.locator(".journal-summary").nth(1).click()
        button("Start a new path").click()
        expect(page).not_to_have_url(original)
        confirm_reading(page)
        expect(text).to_be_visible()
        advance("Count the cups for Nina")
        enter("Journal")
        button("Paths").click()
        page.locator(".path-item:enabled").first.click()
        expect(page.locator(".path-outcome")).to_have_count(2)
        snap("branch-compare")
        page.set_viewport_size({"width":390, "height":844})
        snap("branch-phone")
        enter("Explore")
        browse("Places")
        assert drawer.evaluate("d => d.scrollWidth <= d.clientWidth")
        close()
        page.goto(base + "/bookshelf")
        expect(page.get_by_role("article", name="Nika", exact=True)).to_be_visible()
        snap("library-phone")
        page.set_viewport_size({"width":1366,"height":850})
        snap("library")
        assert not errors, errors


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http","https"} or origin.hostname not in {"127.0.0.1","localhost","::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Interactive pages, appearance, notebook, correspondence and branch comparison passed.")
