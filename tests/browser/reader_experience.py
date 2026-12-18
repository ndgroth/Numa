"""Offline UX regression against a disposable Numa database seeded with Gold Rush.

Run python tests/browser/reader_experience.py http://127.0.0.1:16697
Set NUMA_THEME_TEST_PROMOTION_CODE for an edition requiring redemption.
"""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright
from read_aloud import SPEAKER
from reader_themes import credentials


def run(base):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1366, "height": 850})
        page.set_default_timeout(30000)
        # Leave speech pending so a focus change can't silently cut it off.
        page.route("**/reading-voices.js*", lambda route: route.fulfill(body=SPEAKER, content_type="text/javascript"))
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def check_layout(label):
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), label
            for picture in page.locator(".explore-portraits img:visible, .reader-contact img:visible").all():
                picture.evaluate("img => img.decode()")
            if folder := os.getenv("NUMA_UI_SNAPSHOTS"):
                page.screenshot(path=Path(folder) / (label + ".png"))

        def enter(tab):
            button(tab).click()
            expect(page.locator(".reading-room")).to_have_attribute("data-panel", tab)

        def start(person, title="Gold Rush"):
            page.goto(base + "/bookshelf")
            button(f"Start a new reading of {title}").click()
            page.locator("#persona-filter").fill(person)
            button(person).click()
            expect(page.locator(".persona-picker")).to_have_count(0)
            expect(page.locator("[data-page-text]")).to_be_visible()

        def act():
            # A change of scene can start with words still in the previous room.
            while page.locator("[data-before-arrival]").count():
                button("Next page").click()
            enter("Act")
            expect(page.locator(".scene-decisions")).to_be_visible()
            assert page.locator("#reader-choices .choice").count() <= 4

        def submit(text):
            original = passage.get_attribute("data-page-key")
            page.locator("#custom-action").fill(text)
            button("Try action").click()
            expect(passage).not_to_have_attribute("data-page-key", original)
            expect(page.locator("[data-page-text]")).to_be_visible()

        page.goto(base + "/account/register")
        password = uuid4().hex
        page.get_by_label("First and last name").fill("Reader Regression")
        credentials(page, f"ui-{uuid4().hex}@example.test", password)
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

        start("Max Morrow")
        passage = page.locator("[data-paginate]")
        text = page.locator("[data-page-text]")
        expect(page.locator(".chapter-number")).to_have_text("Chapter 1 of 93")
        expect(button("Previous page")).to_be_disabled()
        top = page.get_by_role("navigation", name="Main navigation")
        for label in ("Read aloud", "Cinematic", "Reading sounds", "Focus", "Bookmark"):
            expect(top.get_by_role("button", name=label, exact=True)).to_be_visible()
        expect(page.locator(".scene-text button:not(.prose-link)")).to_have_count(0)
        expect(page.locator(".scene-column numa-read-aloud")).to_be_hidden()
        settings = top.locator('summary[aria-label="Listening options"]')
        settings.click()
        expect(page.get_by_role("slider", name="Music volume")).to_be_visible()
        music = page.get_by_role("combobox", name="Background audio", exact=True)
        music.select_option("both")
        expect(music).to_have_value("both")
        music.select_option("effects")
        expect(music).to_have_value("effects")
        check_layout("listening")
        page.keyboard.press("Escape")
        expect(settings).to_be_focused()
        expect(page.get_by_role("slider", name="Music volume")).to_be_hidden()
        sms = text.locator(".correspondence").first
        expect(sms).to_have_text("Don’t let the house eat you.")
        expect(sms).to_have_css("font-style", "italic")
        assert sms.evaluate("p => parseFloat(getComputedStyle(p).marginInlineStart) > 0")
        expect(text.locator("p").first).to_have_css("font-style", "normal")
        text.focus()
        check_layout("read")
        button("Cinematic").click()
        expect(page.locator("[data-cinematic] [data-speaking]")).to_be_visible()
        button("Pause").click()
        button("Resume").click()
        button("Stop reading").click()
        expect(page.locator("[data-cinematic]")).to_have_count(0)
        opening = text.text_content()
        key = passage.get_attribute("data-page-key")
        button("Next page").click()
        second = text.text_content()
        assert opening != second
        button("Previous page").click()
        expect(text).to_have_text(opening)
        page.keyboard.press("ArrowRight")
        expect(text).to_have_text(second)
        page.keyboard.press("ArrowLeft")
        expect(text).to_have_text(opening)
        button("Next page").click()
        button("Focus").click()
        expect(page.locator(".reader-nav")).to_be_hidden()
        expect(button("Cinematic")).to_be_visible()
        check_layout("focus")
        page.keyboard.press("Escape")
        expect(page.locator(".reader-nav")).to_be_visible()
        expect(text).to_have_text(second)
        button("Read aloud").click()
        expect(button("Pause")).to_be_visible()
        button("Focus").click()
        expect(page.locator(".reader-nav")).to_be_hidden()
        expect(page.locator("[data-speaking]")).to_be_visible()
        button("Stop reading").click()
        expect(button("Read aloud")).to_be_visible()
        button("Exit focus").click()
        expect(text).to_have_text(second)

        act()
        expect(button("Cinematic")).to_be_hidden()
        check_layout("act")
        page.locator("#custom-action").fill("the side gate")
        enter("Explore")
        expect(page.locator(".reader-explore")).to_contain_text("Carried items")
        check_layout("explore")
        enter("Act")
        expect(page.locator("#custom-action")).to_have_value("the side gate")
        enter("Read")
        expect(text).to_have_text(second)
        expect(passage).to_have_attribute("data-page-key", key)
        button("Bookmark").click()
        expect(button("Bookmarked")).to_be_visible()
        page.reload()
        expect(text).to_have_text(second)

        act()
        button("Use the side-gate key").click()
        expect(text).to_be_visible()
        expect(page.locator(".reader-heading h1")).to_contain_text("book")
        act()
        submit("take-room")
        act()
        contact = page.locator(".reader-contact").filter(has_text="Graham").first
        page.locator("#custom-action").fill("look around")
        contact.click()
        expect(contact).to_have_attribute("aria-pressed", "true")
        expect(page.locator("#custom-action")).to_have_attribute("aria-label", "Your words")
        expect(page.locator("#custom-action")).to_have_value("")
        page.locator("#custom-action").fill("When will you be back?")
        page.locator("#dialogue-mode").select_option(label="Gesture or signal")
        expect(page.locator("#custom-action")).to_have_attribute("aria-label", "Your signal")
        expect(page.locator("#custom-action")).to_have_value("")
        enter("Explore")
        button("Speak to Graham Pike").click()
        expect(page.locator("#custom-action")).to_be_focused()
        expect(page.locator("#custom-action")).to_have_value("When will you be back?")
        check_layout("contact")
        contact.click()
        expect(page.locator("#prompt-mode")).to_have_value("")
        expect(page.locator("#custom-action")).to_have_value("look around")
        submit("ask Graham about the latch")
        act()
        submit("try-latch-yourself")
        act()
        submit("switch to Graham")
        enter("Explore")
        expect(page.locator(".reader-explore")).to_contain_text("Relationships")
        check_layout("relationships")
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(7)
        check_layout("journal")
        page.get_by_role("button", name=re.compile("^Bookmarks")).click()
        expect(page.locator(".journal-summary")).to_have_count(1)
        page.locator(".journal-summary").click()
        expect(page.locator(".journal-passage")).to_contain_text("By the time Max reached")
        expect(page.locator(".journal-passage p.correspondence").first).to_have_css("font-style", "italic")
        button("Close passage").click()
        expect(page.locator(".journal-summary")).to_be_focused()
        page.locator(".journal-summary").click()
        original_url = page.url
        button("Start a new path").click()
        expect(page).not_to_have_url(original_url)
        expect(text).to_have_text(opening)
        act()
        page.locator("#prompt-mode").select_option(label="Change environment")
        page.locator("#custom-action").fill("It starts raining")
        button("Apply change").click()
        expect(text).to_be_visible()
        expect(page.locator("[data-weather-now]")).to_have_attribute("data-weather-now", "rain")
        expect(page.locator("[data-weather-tomorrow]")).to_have_attribute("data-weather-tomorrow", "storm")
        act()
        rain_key = passage.get_attribute("data-page-key")
        button("Follow-up actions").click()
        expect(page.locator("#reader-choices")).to_contain_text("Listen for a break in the rain")
        expect(page.locator(".feedback")).to_have_count(0)
        check_layout("follow-ups")
        button("Back to choices").click()
        expect(button("Follow-up actions")).to_be_visible()
        expect(passage).to_have_attribute("data-page-key", rain_key)
        button("Follow-up actions").click()
        page.locator("#reader-choices .choice").filter(has_text="break in the rain").click()
        expect(passage).not_to_have_attribute("data-page-key", rain_key)
        page.goto(original_url)
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(7)
        for _ in range(6):
            act()
            submit("wait 1 minute")
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(12)
        expect(page.locator(".journal-summary").first).to_contain_text("Turn 12")
        button("Older").click()
        expect(page.locator(".journal-summary")).to_have_count(1)
        expect(page.locator(".journal-summary")).to_contain_text("Opening")
        button("Newer").click()
        expect(page.locator(".journal-summary")).to_have_count(12)

        page.set_viewport_size({"width": 390, "height": 844})
        check_layout("journal-phone")
        start("Nina Da Lima")
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 64")
        check_layout("read-phone")
        button("Menu").click()
        expect(top.get_by_role("link", name="Settings")).to_be_visible()
        page.keyboard.press("Escape")
        expect(top.get_by_role("link", name="Settings")).to_be_hidden()
        settings.click()
        expect(page.get_by_role("checkbox", name="Prepare locally")).to_be_visible()
        check_layout("listening-phone")
        page.keyboard.press("Escape")
        button("Focus").click()
        expect(button("Show choices")).to_be_visible()
        button("Show choices").click()
        expect(page.locator("#reader-choices")).to_be_visible()
        enter("Read")
        button("Exit focus").click()
        enter("Explore")
        check_layout("explore-phone")
        enter("Act")
        check_layout("act-phone")
        page.set_viewport_size({"width": 320, "height": 655})
        check_layout("act-small")
        enter("Read")
        check_layout("read-small")
        page.set_viewport_size({"width": 390, "height": 844})
        start("Pierre Bezukhov", "War and Peace")
        expect(page.locator(".chapter-number")).to_contain_text("of 365")
        check_layout("pierre")
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(2)
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Gold Rush reader controls, perspectives, bookmark and independent path passed.")
