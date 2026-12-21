"""Playtest a local development reader using a fresh, anonymous browser profile."""
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import expect_centred, open_book_menu, reach_scene, show_actions


def check_shortcut(page):
    """Run the actual keyboard listener with and without the developer-only trigger."""
    page.set_content('<input aria-label="Draft"><span hidden></span>')
    page.add_script_tag(path=Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot/chapter-jump.js")
    page.evaluate("""() => {
        window.opens = 0;
        document.querySelector("span").onclick = () => ++opens;
        document.addEventListener("keydown", event => {
            if (event.key.toLowerCase() === 'j') window.handled = event.defaultPrevented;
        });
    }""")

    def ignored(shortcut):
        page.keyboard.press(shortcut)
        assert page.evaluate("!handled && opens === 0"), shortcut

    ignored("Control+Shift+J")
    page.locator("span").evaluate("el => el.dataset.chapterJumpTrigger = ''")
    for shortcut in ("Alt+Shift+J", "Control+Alt+Shift+J", "Control+J", "Shift+J"):
        ignored(shortcut)
    page.get_by_label("Draft").focus()
    ignored("Control+Shift+J")
    page.get_by_label("Draft").blur()
    page.keyboard.press("Control+Shift+J")
    assert page.evaluate("handled && opens === 1")


def check(page, base):
    page.set_default_timeout(12000)
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))

    def button(label):
        return page.get_by_role("button", name=label, exact=True)

    def shelf():
        page.goto(base + "/bookshelf")
        button("Expand readings for Gold Rush").click()
        return page.get_by_role("region", name="Readings of Gold Rush")

    def open_jump():
        trigger = page.locator("[data-chapter-jump-trigger]")
        expect(trigger).to_be_attached()
        expect(trigger).to_be_hidden()
        expect(button("Jump to chapter")).to_have_count(0)
        page.keyboard.press("Control+Shift+J")
        expect(dialog).to_be_visible()
        expect(page.locator("#jump-chapter")).to_be_focused()
        expect_centred(dialog)

    def debug(chapter, name, reading_as=None):
        open_jump()
        page.locator("#jump-chapter").select_option(str(chapter))
        page.locator("#jump-viewpoint").select_option(label=name)
        button("Start debug reading").click()
        expect(page.locator(".debug-reading")).to_be_visible(timeout=20000)
        reach_scene(page)
        expect(page.locator(".chapter-number:visible")).to_contain_text(f"Chapter {chapter} ")
        expect(page.locator(".reading-persona option:checked")).to_have_text(reading_as or name)
        assert page.url != original
        assert page.locator(".debug-reading a").get_attribute("href") == urlsplit(original).path
        return page.url

    def discard():
        open_jump()
        button("Discard debug reading").click()
        button("Discard and return").click()
        expect(page).to_have_url(original)
        expect(page.locator(".debug-reading")).to_have_count(0)
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 ")

    page.goto(base + "/bookshelf")
    button("Start a new reading of Gold Rush").click()
    dialog = page.locator("#chapter-jump")
    try:
        open_jump()
        page.keyboard.press("Escape")
        expect(dialog).not_to_be_visible()
        page.keyboard.press("Alt+Shift+J")
        expect(dialog).not_to_be_visible()
        open_jump()
        dialog.get_by_role("button", name="Cancel", exact=True).click()
        expect(dialog).not_to_be_visible()
        open_jump()
        page.mouse.click(4, 4)
        expect(dialog).not_to_be_visible()
        page.get_by_role("button", name=re.compile("^Live the story")).click()
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 ")
        original = page.url
        revision = page.locator(".reading-room").get_attribute("data-revision")
        # Chapter 17 has a mid-passage intervention in the original narration.
        debug(17, "Original narration", "The complete book")
        passage = page.locator("[data-paginate]")
        for _ in range(40):
            if passage.get_attribute("data-more-pages") is None:
                break
            passage.locator("[data-next-page]").click()
        show_actions(page)
        cut = page.locator(".source-intervention")
        expect(cut).to_be_visible()
        expect(cut.get_by_text("Act here", exact=True)).to_have_count(0)
        expect(cut.locator("#reader-choices [data-choice-key]").first).to_be_visible()
        expect(page.locator("#custom-action")).to_be_visible()
        discard()
        late = debug(78, "Max")
        open_book_menu(page)
        button("Journal").click()
        page.locator(".chapter-checkpoints summary").click()
        expect(page.get_by_label("Find a chapter")).to_be_visible()
        page.get_by_label("Find a chapter").fill("77")
        expect(page.locator(".chapter-checkpoints li").first).to_contain_text("Chapter 77")
        button("Return to reading").click()
        reach_scene(page)
        show_actions(page)
        page.locator("#reader-choices [data-choice-key]").filter(has_text="Note when Karla left").click()
        destination = page.locator(".chapter-number[data-destination]", has_text="Chapter 79 ")
        expect(button("Confirm decision").or_(destination)).to_be_attached()
        if button("Confirm decision").is_visible():
            button("Confirm decision").click()
        expect(destination).to_be_attached()
        reach_scene(page)
        expect(destination).to_be_visible()
        page.reload()
        expect(page.locator(".debug-reading")).to_be_visible()
        expect(destination).to_be_visible()
        readings = shelf()
        expect(readings.get_by_text(re.compile("^Debug reading"))).to_have_count(1)
        expect(page.get_by_role("article", name="Gold Rush", exact=True).locator(".shelf-resume")).to_have_attribute(
            "href", urlsplit(original).path)
        page.goto(late)
        discard()
        expect(page.locator(".reading-room")).to_have_attribute("data-revision", revision)
        page.set_viewport_size({"width": 390, "height": 844})
        debug(42, "Hugo Ellery")
        assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
        discard()
        expect(shelf().locator(".reading-row")).to_have_count(1)
        assert not errors, errors
    finally:
        # This isolated context has no cookies from the developer's browser.
        rows = shelf().locator(".reading-row")
        for count in range(rows.count(), 0, -1):
            rows.first.locator(".delete-reading").click()
            rows.first.locator(".confirm-delete").click()
            expect(rows).to_have_count(count - 1)


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        check_shortcut(browser.new_page())
        print("Chapter jump respects developer access, keyboard modifiers and draft focus.")
        if sys.argv[1:] != ["--offline"]:
            check(browser.new_page(), sys.argv[1] if len(sys.argv) > 1 else "http://127.0.0.1:5088")
            print("Passed chapter jump, journal, shelf isolation, reload, alternate viewpoint and discard.")
        browser.close()
