"""Exercise the current chapter routes or the legacy Gold Rush 2.5.9 gate fixture."""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import reach_scene, register_reader, show_actions, show_cast


def run(base):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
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
            button("Start a new reading of Gold Rush").click()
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
            show_actions(page)
            page.locator("#custom-action").fill(action)
            button("Try action").click()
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

        register_reader(page, base, "Viewpoint")
        cover = page.get_by_role("article", name="Gold Rush", exact=True).locator(".book-cover img")
        legacy = urlsplit(cover.get_attribute("src")).path.endswith("/2.5.9")
        if legacy:
            max_name, max_photo = "Max Morrow", "opening-max-casting-headshot.jpg"
            nina_photo = "nina-da-lima-casting-headshot.jpg"
            max_memory = "Max remembers Graham stepping aside and letting him work the latch on his own."
            graham_memory = "Graham trusts the house-sitter to work the latch on his own."
            private = (max_memory, graham_memory)
        else:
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

        if legacy:
            for action in ("open-gate", "take-room", "learn-the-gate", "try-latch-yourself"):
                advance(action)
            check_profile(max_name, max_photo, "max-lesson", known=max_memory, private=(graham_memory,))
            advance("follow-graham-on-drive")
            check_profile("Graham Pike", "graham-pike.jpg", "graham", known=graham_memory,
                          private=(max_memory,), escape=True)
            advance("leave-gate-for-max")
            check_profile(max_name, max_photo, "max-return", known=max_memory, private=(graham_memory,))
        else:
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
        if not legacy:
            # The current Nina route has a portrait only. Zoom the opening plate.
            select(max_name)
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
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Active portraits, private knowledge, reading position and alternate openings passed.")
