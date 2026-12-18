"""Shared viewport checks. Run directly for the offline pagination and notes fixture."""
import os
import re
from urllib.parse import urlparse
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright


PHONE = {"width": 390, "height": 844}
LAPTOP = {"width": 1366, "height": 855}
WIDE = {"width": 2560, "height": 1600}
VIEWPORTS = (PHONE, LAPTOP, WIDE)


def credentials(page, email, password):
    page.get_by_label("Email", exact=True).fill(email)
    page.get_by_label("Password", exact=True).fill(password)


def register_reader(page, base, purpose):
    """Create an isolated account on the disposable integration server."""
    page.goto(base + "/account/register")
    password = uuid4().hex
    page.get_by_label("First and last name").fill(purpose + " Reader")
    credentials(page, f"{purpose.lower()}-{uuid4().hex}@example.test", password)
    page.get_by_label("Confirm password").fill(password)
    page.get_by_label("Country").select_option("FR")
    page.get_by_role("button", name="Create your account", exact=True).click()
    expect(page.get_by_role("button", name="Manage account", exact=True)).to_be_visible()
    if code := os.getenv("NUMA_THEME_TEST_PROMOTION_CODE"):
        page.goto(base + "/catalogue")
        page.get_by_role("button", name=re.compile(r"^View purchase options for Gold Rush\b")).click()
        page.get_by_label("Promotion code").fill(code)
        page.get_by_role("button", name="Redeem code", exact=True).click()
        expect(page).to_have_url(re.compile(r"/bookshelf$"))
    page.goto(base + "/bookshelf")


def activate(page, control):
    """Use a real touch event on the phone and keyboard activation on desktop."""
    expect(control).to_be_enabled()
    if page.viewport_size == PHONE:
        control.tap()
    else:
        control.focus()
        expect(control).to_be_focused()
        page.keyboard.press("Enter")


def fits(page):
    assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), page.viewport_size


def shortcuts(page):
    group = page.get_by_role("group", name="Reading shortcuts")
    expect(group).to_be_visible()
    picker = group.get_by_role("combobox", name="Reading as")
    expect(picker).to_be_visible()
    tree = group.aria_snapshot()
    for label in ("Remember this page", "Recall saved passages"):
        expect(group.get_by_role("button", name=label, exact=True)).to_be_visible()
        assert f'button "{label}"' in tree, tree
    assert 'combobox "Reading as"' in tree, tree
    fits(page)
    return picker


def turn_and_return(page, *, jump=False):
    root = page.locator("[data-paginate]")
    text = root.locator("[data-page-text]")
    position = root.locator("[data-page-position]")
    forward = root.locator("[data-next-page]")
    back = root.locator("[data-previous-page]")
    expect(forward).to_be_visible()
    expect(back).to_be_disabled()
    before = text.inner_text()
    initial = position.inner_text()
    key = root.get_attribute("data-page-key")
    activate(page, forward)
    expect(position).not_to_have_text(initial)
    expect(text).to_be_focused()
    assert text.inner_text() != before
    if jump:
        back.focus()
        expect(back).to_be_focused()
        page.evaluate("key => numaNotes.seek(key, 1)", key)
        expect(text).to_be_focused()
    elif page.viewport_size == PHONE:
        back.tap()
    else:
        page.keyboard.press("ArrowLeft")
    expect(position).to_have_text(initial)
    expect(back).to_be_disabled()
    expect(root).to_have_attribute("data-page-key", key)
    assert text.inner_text() == before
    fits(page)


def offline():
    # Use the same synthetic book as the page tests. Load the production theme,
    # personal-notes and pagination modules directly, without a database.
    from literary_reader import ART, HTML, PROSE, WEB
    content = HTML.replace(PROSE, PROSE * 3 + "<p data-voice>The distant ending.</p>").replace(
        '<script type="module" src="/illustrations.js"></script>',
        '<script src="/reader-theme.js" data-themes="light dark"></script>'
        '<script type="module" src="/personal-notes.js"></script>')

    def serve(route):
        path = urlparse(route.request.url).path
        if path == "/":
            return route.fulfill(body=content, content_type="text/html; charset=utf-8")
        if path.startswith(ART):
            return route.fulfill(path=WEB.parents[2] / "images/corporate/numa-symbol.svg")
        return route.fulfill(path=WEB / path[1:])

    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        for size in VIEWPORTS:
            page = browser.new_page(viewport=size, has_touch=size == PHONE)
            errors = []
            page.on("pageerror", lambda error: errors.append(str(error)))
            page.route("**/*", serve)
            page.goto("http://numa.test/")
            root = page.locator("[data-paginate]")
            text = root.locator("[data-page-text]")
            expect(text).to_be_visible()
            if size == WIDE:
                expect(text.locator(".book-leaf")).to_have_count(2)
            # The accessibility tree must expose the current page once, without
            # announcing the complete source or the hidden measurement copy.
            tree = root.get_by_role("article").aria_snapshot()
            assert tree.count("Seven boats") == text.inner_text().count("Seven boats") > 0
            assert "The distant ending." not in tree
            page.evaluate("numaTheme.apply('dark', true)")
            page.evaluate("""() => numaNotes.bind(document.querySelector('[data-paginate]').dataset.pageKey,
                [{ start: 0, end: 2 }])""")
            mark = "() => [...(CSS.highlights.get('numa-personal') ?? [])].map(r => r.toString())"
            assert page.evaluate(mark) == ["Seven boats"], size
            turn_and_return(page)
            turn_and_return(page, jump=True)
            assert page.evaluate(mark) == ["Seven boats"], size
            page.reload()
            expect(page.locator("html")).to_have_attribute("data-theme", "dark")
            expect(root).to_have_attribute("data-sound-start", "0")
            expect(text).to_contain_text(re.compile("^Seven boats"))
            assert not errors, errors
            print(f"{size['width']} x {size['height']} passed page navigation, accessible text, highlights and theme persistence.")
            page.close()
        browser.close()


if __name__ == "__main__":
    offline()
