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
    email = f"{purpose.lower()}-{uuid4().hex}@example.test"
    password = uuid4().hex
    page.get_by_label("First and last name").fill(purpose + " Reader")
    credentials(page, email, password)
    page.get_by_label("Confirm password").fill(password)
    page.get_by_label("Country").select_option("FR")
    page.get_by_role("button", name="Create your account", exact=True).click()
    expect(page.get_by_role("button", name="Manage account", exact=True)).to_be_visible()
    if code := os.getenv("NUMA_TEST_PROMOTION_CODE") or os.getenv("NUMA_THEME_TEST_PROMOTION_CODE"):
        page.goto(base + "/catalogue")
        page.get_by_role("button", name=re.compile(r"^Start reading Gold Rush\b")).click()
        page.get_by_label("Promotion code").fill(code)
        page.get_by_role("button", name="Redeem code", exact=True).click()
        expect(page).to_have_url(re.compile(r"/bookshelf$"))
    page.goto(base + "/bookshelf")
    return email, password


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


def expect_centred(layer):
    expect(layer).to_be_visible()
    bounds = layer.evaluate("""element => {
        const box = element.getBoundingClientRect();
        return [box.left, box.top, document.documentElement.clientWidth - box.right, innerHeight - box.bottom];
    }""")
    left, top, right, bottom = bounds
    assert min(bounds) > 0 and abs(left - right) <= 1 and abs(top - bottom) <= 1, bounds


def expect_light(page):
    expect(page.locator("html")).to_have_css("color-scheme", "light")
    expect(page.locator("body")).to_have_css("background-color", "rgb(247, 249, 252)")
    expect(page.locator("html[data-theme], html[data-account-theme]")).to_have_count(0)


def open_book_menu(page):
    menu = page.locator("#book-menu")
    if not menu.is_visible():
        page.locator("[data-book-menu]").click()
    expect(menu).to_be_visible()
    return menu


def check_reading_settings(page):
    passage = page.locator("[data-paginate]")
    room = page.locator(".reading-room")
    original = page.url
    revision = room.get_attribute("data-revision")
    key = passage.get_attribute("data-page-key")
    word = passage.get_attribute("data-sound-start")
    menu = open_book_menu(page)
    menu.get_by_role("button", name="Settings", exact=True).click()
    popup = page.get_by_role("dialog", name="Settings", exact=True)
    expect_centred(popup)
    expect(menu).to_be_hidden()
    expect(page).to_have_url(original)
    page.keyboard.press("Escape")
    expect(popup).to_have_count(0)
    expect(page).to_have_url(original)
    expect(room).to_have_attribute("data-revision", revision)
    expect(passage).to_have_attribute("data-page-key", key)
    expect(passage).to_have_attribute("data-sound-start", word)


def open_more_tools(page):
    menu = open_book_menu(page)
    if not menu.locator(".book-extras details[open]").count():
        menu.locator(".book-extras summary").click()
    expect(menu.locator(".book-extras details[open]")).to_be_visible()
    return menu


def show_cast(page):
    cast = page.locator("#opening-characters")
    if not cast.is_visible():
        page.locator('[aria-controls="opening-characters"]').click()
    expect(cast).to_be_visible()
    return cast


def show_actions(page):
    sheet = page.locator(".scene-decisions")
    expect(sheet).to_be_visible()
    if sheet.get_attribute("data-actions-open") is None:
        page.locator("[data-show-choices]").click()
    expect(sheet.locator("[data-close-choices]")).to_be_visible()
    return sheet


def shortcuts(page):
    if page.locator(".reading-room").count():
        open_book_menu(page)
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


def reach_scene(page):
    """Only turn past a previous scene's outcome, never skip ordinary story pages."""
    passage = page.locator("[data-paginate]")
    expect(page.locator(".reading-room")).to_have_attribute("data-panel", "Read")
    expect(passage.locator("[data-page-text]")).to_be_visible()
    expect(passage).to_have_attribute("data-sound-end", re.compile(r"\d+"))
    while passage.get_attribute("data-before-arrival") is not None:
        expect(passage.locator(".scene-decisions")).to_be_hidden()
        passage.locator("[data-next-page]").click()
    expect(passage.locator(".scene-decisions")).to_be_visible()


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
    # Use the same synthetic book as the page tests. Load the production text size,
    # personal-notes and pagination modules directly, without a database.
    from literary_reader import ART, HTML, PROSE, WEB
    content = HTML.replace(PROSE, PROSE * 3 + "<p data-voice>The distant ending.</p>").replace(
        '<script type="module" src="/illustrations.js"></script>',
        '<script src="/reader-text-size.js"></script>'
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
            page.evaluate("""() => numaNotes.bind(document.querySelector('[data-paginate]').dataset.pageKey,
                [{ start: 0, end: 2 }])""")
            mark = "() => [...(CSS.highlights.get('numa-personal') ?? [])].map(r => r.toString())"
            assert page.evaluate(mark) == ["Seven boats"], size
            turn_and_return(page)
            turn_and_return(page, jump=True)
            assert page.evaluate(mark) == ["Seven boats"], size
            # TV mode used to be restored in the same script as colour choices.
            page.evaluate("""() => {
                localStorage.setItem('numa.theme', 'dark');
                localStorage.setItem('numa.tv', 'on');
            }""")
            page.reload()
            expect_light(page)
            expect(page.locator("html")).to_have_attribute("data-tv", "")
            expect(root).to_have_attribute("data-sound-start", "0")
            expect(text).to_contain_text(re.compile("^Seven boats"))
            assert not errors, errors
            print(f"{size['width']} x {size['height']} passed page navigation, accessible text, highlights and light defaults.")
            page.close()
        browser.close()


if __name__ == "__main__":
    offline()
