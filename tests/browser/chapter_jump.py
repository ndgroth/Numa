"""Playtest a local development reader using a fresh, anonymous browser profile."""
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import expect_centred, open_book_menu, reach_scene, show_actions
from reading_tools import skip_reading_intro


def open_test_passage(page):
    """Exercise local confirmation and notice screens in a fresh test session."""
    room = page.locator(".reading-room")
    confirmation = page.locator(".reading-confirmation")
    notice = page.get_by_role("button", name="Read this passage", exact=True)
    expect(confirmation.or_(notice).or_(room).first).to_be_visible(timeout=20000)
    if confirmation.is_visible():
        expect(page.locator("[data-chapter-jump-trigger],[data-character-timeline-trigger]")).to_have_count(0)
        confirmation.get_by_role("button", name="I’m 18 or older and want to read", exact=True).click()
        expect(confirmation).to_have_count(0, timeout=20000)
        page.wait_for_url("**/read/*", timeout=20000)
    skip_reading_intro(page)
    expect(notice.or_(room).first).to_be_visible(timeout=20000)
    if notice.is_visible():
        notice.click()
    expect(room).to_be_visible(timeout=20000)


def check_shortcut(page):
    """Run the actual keyboard listener with and without the developer-only trigger."""
    page.set_content('<input aria-label="Draft"><span hidden></span><button hidden></button><dialog></dialog>')
    page.add_script_tag(path=Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot/chapter-jump.js")
    page.evaluate("""() => {
        window.opens = window.profiles = 0;
        document.querySelector("span").onclick = () => ++opens;
        document.querySelector("button").onclick = () => ++profiles;
        document.addEventListener("keydown", event => {
            if (["j","p"].includes(event.key.toLowerCase())) window.handled = event.defaultPrevented;
        });
    }""")

    def ignored(shortcut):
        page.keyboard.press(shortcut)
        assert page.evaluate("!handled && opens === 0 && profiles === 0"), shortcut

    ignored("Control+Shift+J")
    ignored("Control+Shift+P")
    page.locator("span").evaluate("el => el.dataset.chapterJumpTrigger = ''")
    page.locator("button").evaluate("el => el.dataset.characterTimelineTrigger = ''")
    for key in ("J", "P"):
        for chord in ("Alt+Shift+", "Control+Alt+Shift+", "Control+", "Shift+"):
            ignored(chord + key)
    page.get_by_label("Draft").focus()
    ignored("Control+Shift+J")
    ignored("Control+Shift+P")
    page.get_by_label("Draft").blur()
    page.locator("dialog").evaluate("el => el.showModal()")
    ignored("Control+Shift+P")
    page.locator("dialog").evaluate("el => el.close()")
    page.locator("button").evaluate("el => el.disabled = true")
    ignored("Control+Shift+P")
    page.locator("button").evaluate("el => el.disabled = false")
    page.keyboard.press("Control+Shift+J")
    assert page.evaluate("handled && opens === 1 && profiles === 0")
    page.keyboard.press("Control+Shift+P")
    assert page.evaluate("handled && opens === 1 && profiles === 1")


def check(page, base):
    page.set_default_timeout(12000)
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))

    def button(label):
        return page.get_by_role("button", name=label, exact=True)

    def shelf():
        page.goto(base + "/bookshelf")
        button("Expand readings for Nika").click()
        return page.get_by_role("region", name="Readings of Nika")

    def open_jump():
        trigger = page.locator("[data-chapter-jump-trigger]")
        # Escape closes the browser dialog before Blazor receives 'close'.
        # Wait for the previous session to release its chapter selector.
        expect(dialog.locator("#jump-chapter")).to_have_count(0)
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
        expect(page).not_to_have_url(original, timeout=20000)
        open_test_passage(page)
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
        open_test_passage(page)
        expect(page.locator(".debug-reading")).to_have_count(0)
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 ")

    page.goto(base + "/bookshelf")
    button("Start a new reading of Nika").click()
    dialog = page.locator("#chapter-jump")
    try:
        open_test_passage(page)
        page.locator(".opening-lead").click()
        expect(page.locator(".reading-room:not(.choosing-character)")).to_be_visible()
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
        action = page.locator("#reader-choices [data-choice-key]").filter(has_text="Note when Karla left")
        action.click()
        expect(action).to_have_attribute("aria-pressed", "true")
        expect(page.locator(".chapter-number:visible")).to_contain_text("Chapter 78 ")
        page.locator("[data-action-next]").click()
        destination = page.locator(".chapter-number[data-destination]", has_text="Chapter 79 ")
        # A committed decision can include bounded local conduct analysis
        # and a journal write before the next chapter is rendered.
        expect(button("Confirm decision").or_(destination)).to_be_attached(timeout=12000)
        if button("Confirm decision").is_visible():
            button("Confirm decision").click()
        expect(destination).to_be_attached(timeout=12000)
        reach_scene(page)
        expect(destination).to_be_visible()
        page.reload()
        open_test_passage(page)
        expect(page.locator(".debug-reading")).to_be_visible()
        expect(destination).to_be_visible()
        readings = shelf()
        expect(readings.get_by_text(re.compile("^Debug reading"))).to_have_count(1)
        expect(page.get_by_role("article", name="Nika", exact=True).locator(".shelf-resume")).to_have_attribute(
            "href", urlsplit(original).path)
        page.goto(late)
        open_test_passage(page)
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
            from profile_session import local_reading
            base = sys.argv[1] if len(sys.argv) > 1 else "http://127.0.0.1:5088"
            with local_reading(browser, base) as page:
                check(page, base)
            print("Passed chapter jump, journal, shelf isolation, reload, alternate viewpoint and discard.")
        browser.close()
