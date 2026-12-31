"""Exercise a personal import or an assigned catalogue title with two Playwright storage states.

python tests/browser/personal_studio.py http://127.0.0.1:5088 "Book title" author.json reader.json
python tests/browser/personal_studio.py http://127.0.0.1:5088 Nika author.json reader.json nika
No edits, purchases or catalogue submissions are made.
"""
import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright


def check_review_tabs(page):
    tabs = page.get_by_role("navigation", name="Book review sections")
    expect(tabs.get_by_role("link", name="Checks", exact=True)).to_have_attribute("title", "Validation")
    for width in (1366, 1280, 1024, 375):
        page.set_viewport_size({"width": width, "height": 840})
        assert tabs.evaluate("""nav => {
            const links = Array.from(nav.querySelectorAll("a"));
            return links.every(a => a.offsetTop === links[0].offsetTop && a.scrollWidth <= a.clientWidth + 1);
        }"""), f"Book review tabs wrap or clip at {width}px"
        if width >= 1024:
            assert tabs.evaluate("nav => nav.scrollWidth <= nav.clientWidth + 1"), width
    # The last section must remain in view after the new page loads on a phone.
    last = tabs.get_by_role("link").last
    last.click()
    expect(last).to_have_attribute("aria-current", "page")
    expect(last).to_be_in_viewport(ratio=0.99)


def check(base, title, author, reader, guest, book_id=None):
    author.goto(base + "/bookshelf")
    card = author.get_by_role("article", name=title, exact=True)
    open_studio = card.get_by_role("button", name="Book Studio")
    expect(open_studio).to_be_visible(timeout=60000)
    actions = card.locator(".book-actions")
    expect(actions.locator(":scope > :is(button,a)").nth(0)).to_have_text("Start reading")
    expect(actions.locator(":scope > :is(button,a)").nth(1)).to_have_text("Book Studio")
    expect(actions.locator(":scope > :is(button,a)").nth(2)).to_have_text("Details")
    for width in (320, 375, 1366):
        author.set_viewport_size({"width": width, "height": 840})
        assert actions.evaluate("""el => {
            const items = Array.from(el.children).slice(0, 3);
            return items.every(item => Math.abs(item.offsetTop - items[0].offsetTop) <= 2 &&
                item.scrollWidth <= item.clientWidth + 1);
        }"""), f"Author actions do not fit at {width}px"
    open_studio.click()
    if book_id:
        url = f"{base}/studio/manuscripts/{book_id}"
        expect(author).to_have_url(url + "/review")
        for path in ("", "/edit/setting", "/source"):
            assert author.request.get(url + path, max_redirects=0).status == 404, path
        paths = ("/review", "/play")
        selected = "Book review"
    else:
        expect(author).to_have_url(re.compile(re.escape(base) + r"/studio/manuscripts/[0-9a-f-]{36}$"))
        url = author.url
        paths = ("", "/edit/setting", "/edit/cast/0", "/edit/scene/0", "/review", "/source", "/play")
        selected = "Manuscript"
    expect(author.locator("main h1")).to_have_text(title)
    expect(author.locator(".studio-links button[aria-current=page]")).to_have_text(selected)
    expect(author.locator(".studio-links a")).to_have_count(0)

    reader.goto(base + "/bookshelf")
    expect(reader.locator("#book-search")).to_be_visible(timeout=60000)
    expect(reader.get_by_role("article", name=title, exact=True).locator(".studio-button")).to_have_count(0)
    for path in ("", "/edit/setting", "/review", "/source", "/play", "?handler=Draft", "?handler=Export"):
        for visitor in (reader, guest):
            assert visitor.request.get(url + path, max_redirects=0).status == 404, path
    for path in paths:
        assert author.goto(url + path).status == 200
        expect(author.locator("body")).to_have_css("color-scheme", "dark")
        for width in (1366, 375):
            author.set_viewport_size({"width": width, "height": 840})
            assert author.evaluate("document.documentElement.scrollWidth <= innerWidth + 1"), (path, width)
        if path == "/review":
            check_review_tabs(author)
    author.get_by_role("button", name="Library", exact=True).click()
    expect(author).to_have_url(base + "/bookshelf")


if __name__ == "__main__":
    origin, title, author_state, reader_state, *book_ids = sys.argv[1:]
    assert urlsplit(origin).hostname in ("localhost", "127.0.0.1", "::1")
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch()
        try:
            check(origin.rstrip("/"), title, browser.new_page(storage_state=author_state),
                  browser.new_page(storage_state=reader_state), browser.new_page(), *book_ids)
        finally:
            browser.close()
    print("Book Studio access, action order, theme and responsive layout passed.")
