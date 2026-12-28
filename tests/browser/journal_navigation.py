"""Run through Numa.Checks --journal-browser with its in-memory reading."""
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import LAPTOP, PHONE, fits


def check_search(page):
    page.get_by_role("button", name="Search", exact=True).click()
    dialog = page.get_by_role("dialog", name="Personal notes")
    query = dialog.get_by_label("Search read text")
    whole = dialog.get_by_label("Whole words")
    saved = dialog.get_by_label("Journal bookmarks only")
    order = dialog.get_by_label("Passage order")
    hits = dialog.locator(".personal-mark")
    preview = dialog.locator(".personal-context")

    def button(name):
        return dialog.get_by_role("button", name=name, exact=True)

    query.fill("minute pass")
    button("Search passages").click()
    expect(hits).to_have_count(12)
    whole.check()
    expect(dialog).to_contain_text("No matches")
    query.fill("minute passes")
    button("Search passages").click()
    expect(hits.first.locator("small")).to_contain_text("Turn 13")
    button("Read passage").last.click()
    expect(preview.locator("strong")).to_contain_text("Turn 2")
    button("Next match").click()
    expect(hits).to_have_count(1)
    expect(preview.locator("mark")).to_have_text("minute passes")
    expect(button("Next match")).to_be_disabled()
    button("Previous match").click()
    expect(hits).to_have_count(12)
    button("Close passage").click()
    expect(button("Read passage").last).to_be_focused()
    saved.check()
    expect(hits).to_have_count(2)
    expect(hits.first.locator("small")).to_contain_text("Turn 12")
    order.select_option("reading")
    expect(hits.first.locator("small")).to_contain_text("Turn 2")
    button("Read passage").first.click()
    expect(preview).to_be_visible()
    button("Clear search").click()
    expect(preview).to_have_count(0)
    expect(hits).to_have_count(0)
    expect(query).to_have_value("")
    expect(order).to_have_value("newest")
    expect(whole).not_to_be_checked()
    expect(saved).not_to_be_checked()
    button("Close personal notes").click()
    expect(dialog).not_to_be_visible()


def check_shared_pages(page):
    history = page.locator(".shared-history")
    first = history.locator("summary").first
    second = history.locator("summary").nth(1)
    previous_title = second.inner_text().strip()
    first.tap()
    history.get_by_role("button", name="Save this page", exact=True).tap()
    expect(history).to_contain_text("1 of 200 pages saved privately")
    history.get_by_role("button", name="Search saved pages").tap()
    query = history.get_by_role("searchbox", name="Find a saved page")
    query.fill("Page 1")
    history.get_by_role("button", name="Find", exact=True).tap()
    expect(first.locator("mark")).to_have_text("Page 1")
    page.get_by_role("button", name="Simulate another tab").tap()
    expect(first).to_contain_text(previous_title)
    expect(query).to_have_value("Page 1")
    first.tap()
    history.get_by_role("button", name="Remove saved page", exact=True).tap()
    expect(history).to_contain_text("0 of 200 pages saved privately")
    expect(history.locator("details")).to_have_count(0)
    fits(page)


def run(origin):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        try:
            page = browser.new_page(viewport=LAPTOP, has_touch=True)
            page.set_default_timeout(10000)
            errors = []
            page.on("pageerror", lambda error: errors.append(str(error)))
            page.route("**/*", lambda route: route.continue_()
                       if route.request.url.startswith(origin + "/") else route.abort())
            page.goto(origin)
            summaries = page.locator(".journal-summary")
            bookmarks = page.locator('[data-observe="journal-bookmarks"]')
            order = page.get_by_role("combobox", name="Journal order")

            def button(label):
                return page.get_by_role("button", name=label, exact=True)

            def summary(turn):
                return page.locator(f'button[aria-controls="journal-passage-{turn}"]')

            def selected(turn):
                expect(summary(turn)).to_have_attribute("aria-expanded", "true")
                expect(summary(turn)).to_be_focused()
                expect(page.locator(f"#journal-passage-{turn} .journal-passage")).to_be_visible()
                fits(page)

            def jump(turn):
                page.get_by_role("spinbutton", name="Turn number").fill(str(turn))
                button("Go to turn").click()
                selected(turn)

            expect(summaries).to_have_count(12)
            expect(summaries.first).to_have_attribute("aria-controls", "journal-passage-14")
            jump(3)
            button("Earlier turn").press("Enter")
            selected(2)
            expect(summaries).to_have_count(3)
            button("Later turn").press("Enter")
            selected(3)
            jump(2)
            button("Bookmark this turn").click()
            expect(bookmarks).to_have_text("Bookmarks 1")
            selected(2)
            jump(12)
            button("Bookmark this turn").click()
            expect(bookmarks).to_have_text("Bookmarks 2")
            check_search(page)
            bookmarks.click()
            expect(summaries).to_have_count(2)
            summary(12).click()
            button("Earlier bookmark").click()
            selected(2)

            page.set_viewport_size(PHONE)
            button("Show in timeline").tap()
            expect(bookmarks).to_have_attribute("aria-pressed", "false")
            selected(2)
            order.select_option("reading")
            expect(summaries.first).to_have_attribute("aria-controls", "journal-passage-0")
            selected(2)
            button("Back to previous entry").tap()
            expect(bookmarks).to_have_attribute("aria-pressed", "true")
            expect(order).to_have_value("newest")
            selected(2)
            button("Remove bookmark").tap()
            expect(bookmarks).to_have_text("Bookmarks 1")
            expect(summary(12)).to_be_focused()
            summary(12).tap()
            button("Remove bookmark").tap()
            expect(bookmarks).to_have_text("Bookmarks 0")
            expect(bookmarks).to_be_focused()
            expect(summaries).to_have_count(0)
            fits(page)
            check_shared_pages(page)
            trace = page.locator(".decision-trace")
            expect(trace.get_by_role("button")).to_have_count(2)
            expect(trace.locator('[aria-current="step"]')).to_contain_text("Turn 1")
            expect(trace).to_contain_text("Chapter 30")
            suggestion = page.locator(".preview-options button").first
            expect(page.locator(".preview-result")).to_have_count(0)
            suggestion.tap()
            expect(suggestion).to_have_attribute("aria-pressed", "true")
            expect(page.locator(".preview-result")).to_contain_text("turn 4")
            fits(page)
            page.set_viewport_size(LAPTOP)
            suggestion.press("Enter")
            expect(page.locator(".preview-result")).to_have_count(0)
            expect(suggestion).to_have_attribute("aria-pressed", "false")
            fits(page)
            assert not errors, errors
        finally:
            browser.close()


if __name__ == "__main__":
    address = urlsplit(sys.argv[1])
    if address.scheme != "http" or address.hostname != "127.0.0.1" or not address.port:
        raise SystemExit("Use the temporary loopback journal test host.")
    run(f"http://127.0.0.1:{address.port}")
