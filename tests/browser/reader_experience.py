"""Check reader controls, bookmarks and mobile layouts on current development editions.

Use a disposable loopback library with the current Nika publication.
Run python tests/browser/reader_experience.py http://127.0.0.1:16697
Set NUMA_TEST_PROMOTION_CODE for an edition requiring redemption.
"""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from reading_tools import confirm_reading
from first_reader import check_reading_settings, open_book_menu, reach_scene, register_reader, show_actions, show_cast
from read_aloud import SPEAKER


def run(base):
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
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
            open_book_menu(page)
            button(tab).click()
            expect(page.locator(".reading-room")).to_have_attribute("data-panel", tab)

        def start(person, title="Nika"):
            page.goto(base + "/bookshelf")
            button(f"Start a new reading of {title}").click()
            confirm_reading(page)
            cast = show_cast(page)
            page.locator("#persona-filter").fill(person)
            cast.get_by_role("button", name=re.compile(rf"^{re.escape(person)}( \(Authored route\))?$")).click()
            expect(page.locator(".persona-picker")).to_have_count(0)
            expect(page.locator("[data-page-text]")).to_be_visible()

        def inline_actions():
            reach_scene(page)
            show_actions(page)
            expect(button("Act")).to_have_count(0)
            expect(page.locator(".scene-decisions #custom-action")).to_be_visible()
            expect(page.locator(".scene-decisions .intentions")).to_have_count(0)
            expect(page.locator(".scene-decisions ~ [data-page-controls]")).to_be_visible()
            expect(page.locator("#custom-action")).to_have_attribute("placeholder", "Write your own action")
            expect(page.locator("#reader-choices .choice .reader-icon")).to_have_count(0)

        def open_plans(saved=0):
            enter("Explore")
            explore = page.locator(".reader-explore")
            expect(explore.get_by_role("heading", name="Plans and time", exact=True)).to_be_visible()
            summary = explore.locator(".intentions > summary")
            expect(summary).to_have_text("Wait and plan" + (f" · {saved} saved" if saved else ""))
            summary.click()
            plans = explore.locator(".intentions[open]")
            expect(plans.get_by_role("button", name="Wait", exact=True)).to_be_enabled()
            expect(plans.locator(".saved-intention")).to_have_count(saved)
            return plans

        def submit(text):
            original = passage.get_attribute("data-page-key")
            page.locator("#custom-action").click()
            page.locator("#custom-action").fill(text)
            expect(page.locator("#custom-action")).to_have_attribute("data-action-selected", "true")
            expect(passage).to_have_attribute("data-page-key", original)
            page.locator("[data-action-next]").click()
            expect(passage).not_to_have_attribute("data-page-key", original)
            expect(page.locator("[data-page-text]")).to_be_visible()

        register_reader(page, base, "Regression", readers)

        start("Max")
        passage = page.locator("[data-paginate]")
        text = page.locator("[data-page-text]")
        expect(page.locator(".chapter-number[data-destination]")).to_have_text(re.compile(r"^Chapter 1 of [1-9]\d*$"))
        expect(page.locator("[data-previous-page]")).to_be_disabled()
        inline_actions()
        for label in ("What can I do?", "Browse actions", "Try action", "Show choices"):
            expect(button(label)).to_have_count(0)
        for label in ("Writing tips", "Change environment"):
            expect(page.locator(".scene-decisions").get_by_text(label, exact=True)).to_have_count(0)
        top = page.get_by_role("navigation", name="Main navigation")
        for label in ("Read aloud", "Cinematic", "Reading sounds", "Focus"):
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
        # The current opening contains an italicized message across layouts.
        sms = text.locator(".correspondence").first
        for _ in range(3):
            if sms.is_visible():
                break
            button("Next page").click()
        expect(sms).to_have_text("Don’t let the house eat you.")
        expect(sms).to_have_css("font-style", "italic")
        assert sms.evaluate("p => parseFloat(getComputedStyle(p).marginInlineStart) > 0")
        for _ in range(3):
            if not page.locator("[data-previous-page]").is_enabled():
                break
            page.locator("[data-previous-page]").click()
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
        inline_actions()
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
        expect(button("Focus")).to_be_visible()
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

        inline_actions()
        expect(button("Cinematic")).to_be_visible()
        check_layout("actions")
        page.locator("#custom-action").fill("Leave this unsent for Max")
        open_plans()
        check_layout("explore")
        enter("Read")
        expect(page.locator("#custom-action")).to_have_value("Leave this unsent for Max")
        expect(text).to_have_text(second)
        expect(passage).to_have_attribute("data-page-key", key)
        enter("Journal")
        page.locator(".journal-summary").first.click()
        button("Bookmark this turn").click()
        expect(page.locator(".journal-summary").first).to_contain_text("Bookmarked")
        enter("Read")
        page.reload()
        confirm_reading(page)
        expect(text).to_have_text(second)

        # Exercise the shared journal on ordinary time advances. The
        # opening and selected role already occupy the first two entries.
        for _ in range(5):
            inline_actions()
            submit("wait 1 minute")
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(7)
        check_layout("journal")
        # A pin belongs to its original turn even after the reading advances.
        journal = page.locator(".reading-journal")
        journal.locator(".journal-summary").nth(2).click()
        button("Bookmark this turn").click()
        expect(journal.locator(".journal-summary").nth(2)).to_contain_text("Bookmarked")
        page.get_by_role("button", name=re.compile("^Bookmarks")).click()
        expect(journal.locator(".journal-summary")).to_have_count(2)
        journal.locator(".journal-summary").first.click()
        button("Show in timeline").click()
        expect(journal.locator(".journal-summary").nth(2)).to_have_attribute("aria-expanded", "true")
        button("Back to previous entry").click()
        expect(journal.locator(".journal-summary").first).to_have_attribute("aria-expanded", "true")
        button("Earlier bookmark").click()
        expect(journal.locator(".journal-summary").last).to_have_attribute("aria-expanded", "true")
        button("Later bookmark").click()
        button("Remove bookmark").click()
        expect(journal.locator(".journal-summary")).to_have_count(1)
        expect(journal.locator(".journal-summary")).to_be_focused()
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
        confirm_reading(page)
        expect(text).to_have_text(opening)
        inline_actions()
        # Select a suggestion, switch to a draft and back, and confirm only the
        # final selection. Local page turns must preserve the reading revision.
        fork_key = passage.get_attribute("data-page-key")
        choice = page.locator("#reader-choices .choice:visible").first
        forward = page.locator("[data-next-page]")
        for _ in range(100):
            if choice.is_visible() or not forward.is_visible():
                break
            forward.click()
        expect(choice).to_be_visible()
        choice.press("Space")
        expect(choice).to_have_attribute("aria-pressed", "true")
        expect(choice.locator(".choice-box, svg, input")).to_have_count(0)
        expect(page.locator("[data-action-next]")).to_be_enabled()
        draft = page.locator("#custom-action")
        draft.fill("wait 1 minute")
        draft.press("Enter")
        expect(choice).to_have_attribute("aria-pressed", "false")
        expect(page.locator("#custom-action")).to_have_attribute("data-action-selected", "true")
        choice.click()
        expect(choice).to_have_attribute("aria-pressed", "true")
        expect(draft).to_have_value("wait 1 minute")
        expect(page.locator("#custom-action")).to_have_attribute("data-action-selected", "false")
        expect(passage).to_have_attribute("data-page-key", fork_key)
        check_layout("selected-action")
        submit("wait 1 minute")
        expect(page.locator(".feedback")).to_have_count(0)
        inline_actions()
        plans = open_plans()
        plan_key = passage.get_attribute("data-page-key")
        goal = "Check the weather before leaving"
        plans.get_by_label("Goal", exact=True).fill(goal)
        plans.get_by_role("button", name="Save", exact=True).click()
        expect(passage).not_to_have_attribute("data-page-key", plan_key)
        inline_actions()
        plans = open_plans(saved=1)
        expect(plans.locator(".saved-intention")).to_contain_text(goal)
        plans.get_by_role("button", name="Insert study prompt").click()
        expect(page.locator("#custom-action")).to_be_focused()
        expect(page.locator("#custom-action")).to_have_value("study: ")
        page.goto(original_url)
        confirm_reading(page)
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(7)
        enter("Read")
        for _ in range(6):
            inline_actions()
            submit("wait 1 minute")
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(12)
        expect(page.locator(".journal-summary").first).to_contain_text("Turn 12")
        button("Older").click()
        expect(page.locator(".journal-summary")).to_have_count(1)
        expect(page.locator(".journal-summary")).to_contain_text("Opening")
        button("Newer").click()
        expect(page.locator(".journal-summary")).to_have_count(12)
        journal.get_by_label("Turn number").fill("1")
        button("Go to turn").click()
        expect(journal.locator("#journal-passage-1")).to_be_visible()
        button("Earlier turn").click()
        expect(journal.locator("#journal-passage-0")).to_be_visible()
        journal.get_by_label("Journal order").select_option(label="Reading order")
        expect(journal.locator(".journal-summary").first).to_contain_text("Opening")
        button("Latest turn").click()
        expect(journal.locator("#journal-passage-12")).to_be_visible()
        button("Back to previous entry").click()
        expect(journal.locator("#journal-passage-0")).to_be_visible()

        page.set_viewport_size({"width": 390, "height": 844})
        check_layout("journal-phone")
        start("Nina Da Lima")
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 64")
        check_layout("read-phone")
        check_reading_settings(page)
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 64")
        settings.click()
        expect(page.get_by_role("checkbox", name="Prepare locally")).to_be_visible()
        check_layout("listening-phone")
        page.keyboard.press("Escape")
        button("Focus").click()
        expect(page.locator("#custom-action")).to_be_visible()
        expect(button("Show choices")).to_have_count(0)
        expect(button("Exit focus")).to_be_visible()
        inline_actions()
        enter("Explore")
        check_layout("explore-phone")
        enter("Read")
        inline_actions()
        check_layout("actions-phone")
        page.set_viewport_size({"width": 320, "height": 655})
        inline_actions()
        check_layout("read-small")
        page.set_viewport_size({"width": 390, "height": 844})
        start("Karla")
        expect(page.locator(".chapter-number[data-destination]")).to_contain_text(re.compile(r"of \d+"))
        check_layout("alternate-viewpoint")
        enter("Journal")
        expect(page.locator(".journal-summary")).to_have_count(2)
        assert not errors, errors


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Nika reader controls, perspectives, bookmark and independent path passed.")
