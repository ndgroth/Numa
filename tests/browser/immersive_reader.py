"""Run against a disposable, offline, loopback reader seeded with Gold Rush."""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright
from reader_themes import credentials


def run(base):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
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
            button(tab).click()
            expect(page.locator(".reading-room")).to_have_attribute("data-panel", tab)

        def select(name):
            page.goto(base + "/bookshelf")
            button("Start a new reading of Gold Rush").click()
            expect(page.locator(".reader-opening")).to_be_visible()
            snap("opening")
            page.locator("#persona-filter").fill(name)
            button(name).click()
            expect(page.locator(".reader-opening")).to_have_count(0)
            expect(text).to_be_visible()

        def advance(label):
            key = passage.get_attribute("data-page-key")
            enter("Act")
            page.locator("#custom-action").fill(label)
            button("Try action").click()
            expect(passage).not_to_have_attribute("data-page-key", key)
            expect(text).to_be_visible()

        def close():
            button("Close details").click()
            expect(drawer).to_have_count(0)

        def browse(label):
            page.get_by_role("navigation", name="Explore this reading").get_by_role("button", name=label).click()
            expect(drawer).to_be_visible()
            snap("notes-" + label.lower())

        page.goto(base + "/account/register")
        password = uuid4().hex
        page.get_by_label("First and last name").fill("Reading Experience")
        credentials(page, f"experience-{uuid4().hex}@example.test", password)
        page.get_by_label("Confirm password").fill(password)
        page.get_by_label("Country").select_option("FR")
        button("Create your account").click()
        expect(button("Manage account")).to_be_visible()
        if code := os.getenv("NUMA_THEME_TEST_PROMOTION_CODE"):
            page.goto(base + "/catalogue")
            page.get_by_role("button", name=re.compile(r"^View purchase options for Gold Rush\b")).click()
            page.get_by_label("Promotion code").fill(code)
            button("Redeem code").click()
            expect(page).to_have_url(re.compile(r"/bookshelf$"))
        select("Max Morrow")
        opening = passage.get_attribute("data-page-key")
        expect(text.locator(".prose-link").first).to_be_visible()
        enter("Explore")
        browse("Correspondence")
        expect(drawer).to_contain_text("Don’t let the house eat you.")
        expect(drawer).not_to_contain_text("The house hasn’t eaten me yet.")
        close()
        enter("Read")
        text.locator(".prose-link").filter(has_text="Max").first.click()
        expect(drawer).to_contain_text("Max Morrow")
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
        expect(page.locator(".reader-nav")).to_have_css("opacity", "0")
        page.mouse.move(900, 425)
        expect(page.locator("html")).not_to_have_attribute("data-quiet-reading", "")
        expect(page.locator(".reader-nav")).to_have_css("opacity", "1")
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
        while not text.locator(".prose-link").filter(has_text=re.compile("^keys$",re.I)).count():
            button("Next page").click()
        text.locator(".prose-link").filter(has_text=re.compile("^keys$",re.I)).first.click()
        expect(drawer).to_contain_text("Use the side-gate key")
        snap("interactive-keys")
        drawer.get_by_role("button", name="Use the side-gate key").click()
        expect(passage).not_to_have_attribute("data-page-key", opening)
        expect(page.locator(".reader-heading h1")).to_contain_text("book")
        advance("take-room")
        enter("Explore")
        for label in ["People","Places","Possessions","Calendar","Discoveries"]:
            browse(label)
            if label == "Places":
                snap("room-map")
                expect(drawer).to_contain_text("Entrance hall")
                drawer.locator("button.map-room").first.click()
                expect(drawer.locator("h3").first).to_have_text("Entrance hall")
            elif label == "People":
                drawer.locator(".person-list button").filter(has_text="Graham").first.click()
                expect(drawer).to_contain_text("Graham Pike")
                drawer.locator(".note-visit button").first.click()
                expect(drawer.locator(".note-visit .journal-passage")).to_be_visible()
            close()

        enter("Act")
        page.locator("button.reader-contact").filter(has_text="Graham").click()
        expect(page.locator(".conversation")).to_be_visible()
        original = page.url
        page.locator("#custom-action").fill("Will you show me the gate?")
        button("Speak").click()
        expect(page.locator(".conversation .exchanges")).to_contain_text("show me the gate")
        snap("conversation")
        button("Stay silent").first.click()
        expect(page.locator(".exchange")).to_have_count(2)
        button("Do something else").click()
        expect(button("Try action")).to_be_visible()
        expect(button("Return to conversation")).to_be_visible()
        page.locator("#custom-action").fill("wait 1 minute")
        button("Try action").click()
        expect(page.locator(".exchange")).to_have_count(3)
        button("Return to conversation").click()
        expect(button("Speak")).to_be_visible()
        end = passage.get_attribute("data-page-key")
        button("End conversation").click()
        expect(page.locator(".conversation")).to_have_count(0)
        expect(passage).to_have_attribute("data-page-key", end)
        enter("Journal")
        page.locator(".journal-summary").nth(2).click()
        button("Start a new path").click()
        expect(page).not_to_have_url(original)
        expect(text).to_be_visible()
        advance("wait 2 minutes")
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
        expect(page.get_by_role("article", name="Gold Rush", exact=True)).to_be_visible()
        snap("library-phone")
        page.set_viewport_size({"width":1366,"height":850})
        snap("library")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http","https"} or origin.hostname not in {"127.0.0.1","localhost","::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Interactive pages, appearance, map, conversations, correspondence and branch comparison passed.")
