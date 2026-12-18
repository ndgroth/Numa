"""Shelf and opening regressions against a disposable Numa database with Gold Rush."""
import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import LAPTOP, PHONE, VIEWPORTS, activate, fits, register_reader, shortcuts, turn_and_return


def check_first_pages(page):
    room = page.locator(".reading-room")
    revision = room.get_attribute("data-revision")
    turns = page.locator("numa-sound").get_attribute("data-turn")

    def button(name):
        return page.get_by_role("button", name=name, exact=True)

    for size in VIEWPORTS:
        page.set_viewport_size(size)
        picker = shortcuts(page)
        expect(picker.locator("option:checked")).to_have_text(re.compile("^Max"))
        expect(picker.locator("option", has_text="Karla").first).to_be_attached()
        expect(button("Read chapter 2")).to_be_visible()
        expect(button("Continue as Max")).not_to_be_visible()
        expect(page.get_by_role("article", name="Story text")).to_be_visible()
        expect(page.locator("[data-page-position]")).to_have_attribute("aria-live", "polite")
        turn_and_return(page)
        activate(page, button("Act"))
        expect(room).to_have_attribute("data-panel", "Act")
        choices = page.locator("#reader-choices [data-choice-key]")
        expect(choices.first).to_be_visible()
        assert 1 <= choices.count() <= 4
        labels = [choice.get_attribute("aria-label") for choice in choices.all()]
        assert all(labels) and len(labels) == len(set(labels)), labels
        assert not any(re.match("Continue as |Remember this page|Recall |Commit this moment|Read chapter ", label)
                       for label in labels), labels
        expect(page.get_by_label("Write your own action", exact=True)).to_be_visible()
        activate(page, button("Read"))
        expect(room).to_have_attribute("data-panel", "Read")
        expect(room).to_have_attribute("data-revision", revision)
        expect(page.locator("numa-sound")).to_have_attribute("data-turn", turns)
    page.set_viewport_size(LAPTOP)


def run(base):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport=LAPTOP, has_touch=True)
        page.set_default_timeout(12000)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        register_reader(page, base, "Bookshelf")
        gold = page.get_by_role("article", name="Gold Rush", exact=True)
        expect(gold).to_be_visible()
        fits(page)
        button("Add Gold Rush to favourites").click()
        expect(button("Remove Gold Rush from favourites")).to_be_visible()
        button("Favourites").click()
        expect(page.locator("article.shelf-book")).to_have_count(1)
        gold.locator(".shelf-collections summary").click()
        gold.get_by_label("New collection for Gold Rush").fill("Weekend reading")
        gold.get_by_role("button", name="Add", exact=True).click()
        expect(gold.get_by_label("Weekend reading")).to_be_checked()
        page.reload()
        page.get_by_label("Filter by collection").select_option(label="Weekend reading")
        expect(page.locator("article.shelf-book")).to_have_count(1)
        expect(button("Remove Gold Rush from favourites")).to_be_visible()
        summary = gold.locator(".book-information .shelf-excerpt")
        expect(summary).to_be_visible()
        synopsis = summary.inner_text()

        def check_card():
            expect(summary).to_have_text(synopsis)
            expect(gold.locator(".book-information progress, .cover-progress, .book-information a[href^='/read/']")).to_have_count(0)
            expect(gold.locator(".new-reading > svg")).to_be_visible()
            expect(gold.locator(".new-reading")).to_have_attribute("title", "New reading")

        check_card()
        gold.locator(".book-cover").click()
        expect(page.locator(".opening-path")).to_have_count(3)
        expect(page.locator("#persona-filter")).to_be_visible()
        def measure_picker(width, height):
            page.set_viewport_size({"width": width, "height": height})
            fits(page)
            picker = page.locator(".reader-opening")
            assert abs(picker.bounding_box()["width"] - page.locator("main").bounding_box()["width"]) < 2
            return (page.locator(".opening-lead .dialogue-portrait").bounding_box()["width"],
                    page.locator(".scene-text").evaluate("el => parseFloat(getComputedStyle(el).fontSize)"))

        large = measure_picker(2560, 1600)
        small = measure_picker(390, 844)
        assert large[0] > small[0] and large[1] > small[1]
        measure_picker(1366, 855)
        activate(page, page.get_by_role("button", name=re.compile(r"^Live the story")))
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 of 93")
        expect(page.locator("[data-page-text]")).to_contain_text("By the time Max reached")
        check_first_pages(page)
        original = page.url

        page.goto(base + "/bookshelf")
        expect(page.get_by_role("heading", name="Gold Rush", exact=True)).to_have_count(1)
        expect(page.locator('img[src*="/book-covers/gold-rush/"]')).to_have_count(1)
        expect(gold.locator(".jacket-type")).to_have_text("Gold Rush")
        check_card()
        first = gold.locator(f'a.library-run[href="{urlsplit(original).path}"]')
        expect(first).to_have_count(0)
        gold.locator(".book-cover").click()
        expect(page.locator(".reader-opening")).to_be_visible()
        expect(page).not_to_have_url(original)
        page.goto(base + "/bookshelf")
        check_card()
        button("Expand readings for Gold Rush").click()
        expect(first.locator("progress")).to_have_attribute("max", "93")
        expect(first.locator("progress")).to_have_attribute("value", "1")
        first.click()
        expect(page).to_have_url(original)

        page.set_viewport_size(PHONE)
        page.goto(base + "/bookshelf")
        activate(page, button("Start a new reading of Gold Rush"))
        activate(page, page.get_by_role("button", name=re.compile("^Choose another perspective")))
        expect(page.locator("#persona-filter")).to_be_focused()
        page.locator("#persona-filter").fill("Nina Da Lima")
        rows = page.locator(".reader-opening .coverage-row")
        expect(rows).to_have_count(1)
        expect(rows).to_contain_text("Starts in chapter 64")
        page.get_by_label("Starts in chapter 1", exact=True).check()
        expect(page.get_by_text("No matching characters.")).to_be_visible()
        page.get_by_label("Starts in chapter 1", exact=True).uncheck()
        expect(rows.locator("img")).to_be_visible()
        fits(page)
        activate(page, button("Nina Da Lima"))
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 64")
        page.goto(base + "/bookshelf")
        check_card()
        expect(page.locator('img[src*="/book-covers/gold-rush/"]')).to_have_count(1)
        button("Expand readings for Gold Rush").click()
        expect(gold.locator(".reading-row")).to_have_count(3)
        fits(page)
        pending = gold.locator(".reading-row").filter(has_text="Choosing a viewpoint")
        pending.locator(".delete-reading").click()
        expect(pending).to_contain_text("Delete this reading?")
        fits(page)
        pending.get_by_role("button", name="Cancel", exact=True).click()
        expect(gold.locator(".reading-row")).to_have_count(3)
        expect(gold.locator(".reading-confirm")).to_have_count(0)
        pending.locator(".delete-reading").click()
        pending.get_by_role("button", name="Delete", exact=True).click()
        expect(pending).to_have_count(0)
        expect(gold.locator(".reading-row")).to_have_count(2)
        expect(button("Collapse readings for Gold Rush")).to_contain_text("Your readings (2)")
        later = gold.locator(".library-run").filter(has_text="Chapter 64")
        expect(later.locator("progress")).to_have_attribute("value", "64")
        expect(first).to_contain_text("Chapter 1 of 93")
        first.click()
        expect(page).to_have_url(original)
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 of 93")
        # A draft belongs to this viewpoint. Change seats before submitting it.
        activate(page, button("Act"))
        page.get_by_label("Write your own action", exact=True).fill("Leave this unsent for Max")
        picker = shortcuts(page)
        turn = page.locator("numa-sound")
        prior = int(turn.get_attribute("data-turn"))
        picker.select_option(label="Karla")
        expect(picker.locator("option:checked")).to_have_text(re.compile("^Karla"))
        expect(turn).to_have_attribute("data-turn", str(prior + 1))
        activate(page, button("Act"))
        expect(page.get_by_label("Write your own action", exact=True)).to_have_value("")
        action = page.locator("#reader-choices [data-choice-key]").first
        activate(page, action)
        review = page.locator(".decision-review[open]")
        expect(review.or_(page.locator(f'numa-sound[data-turn="{prior + 2}"]'))).to_be_attached()
        if review.is_visible():
            activate(page, button("Confirm decision"))
        expect(turn).to_have_attribute("data-turn", str(prior + 2))
        page.goto(base + "/bookshelf")
        check_card()
        page.set_viewport_size({"width": 320, "height": 655})
        button("Expand readings for Gold Rush").click()
        expect(gold.locator(".reading-row")).to_have_count(2)
        current = gold.locator(".reading-row").filter(has=page.locator(f'a.library-run[href="{urlsplit(original).path}"]'))
        current.locator(".delete-reading").click()
        fits(page)
        current.get_by_role("button", name="Delete", exact=True).click()
        expect(first).to_have_count(0)
        expect(later.locator("progress")).to_have_attribute("value", "64")
        expect(gold.locator(".reading-row")).to_have_count(1)
        expect(button("Collapse readings for Gold Rush")).to_have_attribute("aria-expanded", "true")
        gold.locator(".delete-reading").click()
        gold.get_by_role("button", name="Delete", exact=True).click()
        expect(gold.locator(".book-readings")).to_have_count(0)
        expand = button("Expand readings for Gold Rush")
        expect(expand).to_have_attribute("aria-expanded", "false")
        expect(expand).to_contain_text("Your readings (0)")
        check_card()
        expand.click()
        expect(gold).to_contain_text("Start reading to save your place here.")
        page.reload()
        expect(button("Expand readings for Gold Rush")).to_contain_text("Your readings (0)")
        fits(page)
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Bookshelf, favourites, collections, openings and independent resume passed.")
