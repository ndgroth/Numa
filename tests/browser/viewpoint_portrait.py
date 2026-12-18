"""Check the active viewpoint on a disposable offline reader seeded with Gold Rush."""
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
        page.on("pageerror", lambda error: errors.append(str(error)))
        passage = page.locator("[data-paginate]")
        text = page.locator("[data-page-text]")
        sound = page.locator("numa-sound[data-turn]")
        card = page.locator("button.viewpoint-card")
        profile = page.locator("dialog.viewpoint-profile[open]")
        viewer = page.locator("dialog.art-viewer[open]")
        max_photo = "opening-max-casting-headshot.jpg"
        max_memory = "Max remembers Graham stepping aside and letting him work the latch on his own."
        graham_memory = "Graham trusts the house-sitter to work the latch on his own."

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def snap(label):
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), label
            if folder := os.getenv("NUMA_UI_SNAPSHOTS"):
                page.screenshot(path=Path(folder) / ("viewpoint-" + label + ".png"))

        def ready():
            expect(text).to_be_visible()
            expect(passage).to_have_attribute("data-sound-end", re.compile(r"\d+"))
            while passage.get_attribute("data-before-arrival") is not None:
                button("Next page").click()

        def select(name):
            page.goto(base + "/bookshelf")
            button("Start a new reading of Gold Rush").click()
            expect(page.locator(".reader-opening")).to_be_visible()
            expect(card).to_have_count(0)
            expect(profile).to_have_count(0)
            page.locator("#persona-filter").fill(name)
            page.locator(".reader-opening").get_by_role("button", name=name, exact=True).click()
            expect(page.locator(".reader-opening")).to_have_count(0)
            ready()

        def advance(action):
            key = passage.get_attribute("data-page-key")
            button("Act").click()
            expect(page.locator(".reading-room")).to_have_attribute("data-panel", "Act")
            page.locator("#custom-action").fill(action)
            button("Try action").click()
            expect(passage).not_to_have_attribute("data-page-key", key)
            ready()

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
            assert name_box["y"] >= frame["y"] + frame["height"] - 1, label
            expect(caption).to_have_css("text-align", "center")
            assert abs(midpoint(name_box) - midpoint(frame)) <= 1, label
            # On phones the rail uses display:contents, so the picture and face
            # share a grid column while the clock spans the whole screen.
            rail = page.locator(".scene-rail")
            bounds = rail.bounding_box()
            if bounds is None:
                expect(rail).to_have_css("display", "contents")
                bounds = rail.locator(".viewpoint-face").bounding_box()
            assert abs(midpoint(frame) - midpoint(bounds)) <= 1, label
            if page.locator(".scene-plate").is_visible():
                plate = page.locator(".scene-plate").bounding_box()
                assert abs(midpoint(frame) - midpoint(plate)) <= 1, label
                assert frame["y"] >= plate["y"] + plate["height"], label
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

        page.goto(base + "/account/register")
        password = uuid4().hex
        page.get_by_label("First and last name").fill("Viewpoint Reader")
        credentials(page, f"viewpoint-{uuid4().hex}@example.test", password)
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
        check_profile("Max Morrow", max_photo, "max", private=(max_memory, graham_memory), escape=True)
        before = position()
        page.locator(".scene-plate a").click()
        expect(viewer).to_be_visible()
        expect(profile).to_have_count(0)
        button("Close illustration").click()
        expect(viewer).to_have_count(0)
        assert position() == before, "The illustration viewer changed the reading"

        for action in ("open-gate", "take-room", "learn-the-gate", "try-latch-yourself"):
            advance(action)
        check_profile("Max Morrow", max_photo, "max-lesson", known=max_memory, private=(graham_memory,))
        advance("follow-graham-on-drive")
        check_profile("Graham Pike", "graham-pike.jpg", "graham", known=graham_memory,
                      private=(max_memory,), escape=True)
        advance("leave-gate-for-max")
        check_profile("Max Morrow", max_photo, "max-return", known=max_memory, private=(graham_memory,))

        page.set_viewport_size({"width": 390, "height": 844})
        select("Nina Da Lima")
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 64")
        check_profile("Nina Da Lima", "nina-da-lima-casting-headshot.jpg", "nina-phone",
                      private=(max_memory, graham_memory))
        page.locator(".scene-plate img").click()
        expect(viewer).to_be_visible()
        expect(profile).to_have_count(0)
        button("Zoom in").click()
        expect(button("Fit to screen")).to_be_visible()
        page.keyboard.press("Escape")
        expect(viewer).to_have_count(0)
        select("Complete manuscript")
        expect(card).to_have_count(0)
        expect(profile).to_have_count(0)
        expect(page.locator(".viewpoint-name")).to_have_count(0)
        snap("narrator-phone")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Active portraits, private gate knowledge, reading position and alternate openings passed.")
