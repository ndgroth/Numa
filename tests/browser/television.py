"""Directional controls and the private-phone/shared-screen boundary on disposable loopback data."""
import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import LAPTOP, PHONE, expect_centred, fits, register_reader
from read_together import click


def check_alignment(page, selector):
    """Horizontal pairs share a centre line. Narrow navigation stacks the label below its icon."""
    pairs = page.locator(selector).evaluate_all("""controls => controls.map(control => {
        const icon = control.querySelector(':scope > svg, :scope > .brand-symbol').getBoundingClientRect();
        const label = control.querySelector(':scope > span, :scope > .brand-wordmark').getBoundingClientRect();
        const stacked = getComputedStyle(control).flexDirection === 'column';
        const center = box => stacked ? box.x + box.width / 2 : box.y + box.height / 2;
        return [control.innerText || control.className, icon.width, label.width, center(icon) - center(label)];
    })""")
    assert pairs, selector
    for name, icon, label, difference in pairs:
        assert icon > 0 and label > 0 and abs(difference) < .1, (name, difference, page.viewport_size)


def check_remote(browser, origin):
    page = browser.new_page(viewport=LAPTOP)
    page.goto(origin + "/settings")
    page.locator(".device-settings [data-tv-toggle]").click()
    expect(page.locator("html")).to_have_attribute("data-tv", "")
    page.goto(origin + "/")
    feature = page.locator(".home-feature [data-remote-start]")
    expect(feature).to_be_visible()
    wordmark = page.locator(".brand .brand-wordmark")
    expect(wordmark).to_have_attribute("src", re.compile(r"/?images/corporate/numa-wordmark(?:\.[a-z0-9]+)?\.svg$"))
    wordmark.evaluate("image => image.decode()")
    for size in (PHONE, {"width": 1920, "height": 1080}, LAPTOP):
        page.set_viewport_size(size)
        fits(page)
        check_alignment(page, ".destinations .destination, .feature-action")
        if size != PHONE:
            check_alignment(page, ".masthead .brand")
    page.keyboard.press("ArrowDown")
    expect(feature).to_be_focused()
    page.goto(origin + "/bookshelf")
    expect(page.locator(".new-reading").first).to_be_visible()
    check_alignment(page, ".library-page :is(.new-reading,.read-together,.catalogue-link,[data-observe=reading-list])")
    page.get_by_role("button", name="Start a new reading of Gold Rush").click()
    expect(page.locator(".opening-lead")).to_be_visible()
    expect(page.locator("#opening-characters")).to_be_hidden()
    page.keyboard.press("ArrowDown")
    expect(page.locator(".opening-lead")).to_be_focused()
    page.keyboard.press("Enter")
    expect(page.locator("[data-show-choices]")).to_be_visible()
    text = page.locator("[data-page-text]")
    expect(text).to_be_visible()
    passage = page.locator("[data-paginate]")
    turn = passage.get_attribute("data-page-turn")
    for w, h in [(1280, 720), (1920, 1080), (2560, 1440)]:
        page.set_viewport_size({"width": w, "height": h})
        page.wait_for_function("""() => {
            const b = document.querySelector('[data-show-choices]').getBoundingClientRect();
            return b.top > innerHeight * .6 && b.bottom <= innerHeight;
        }""")
        fits(page)
        check_alignment(page, ".book-tools :is([data-book-menu],.focus-button), .page-button:visible")
        initial = text.text_content()
        page.keyboard.press("ArrowRight")
        expect(text).not_to_have_text(initial)
        page.keyboard.press("ArrowLeft")
        expect(text).to_have_text(initial)
        expect(passage).to_have_attribute("data-page-turn", turn)
    page.keyboard.press("ArrowUp")
    expect(page.locator("[data-book-menu]")).to_be_focused()
    page.keyboard.press("Enter")
    menu = page.locator("#book-menu")
    expect(menu).to_be_visible()
    check_alignment(page, "#book-menu .reading-shortcuts button:visible, #book-menu .book-links > *")
    expect(menu.locator(".reader-tab.selected")).to_be_focused()
    page.keyboard.press("Escape")
    expect(menu).to_be_hidden()
    page.keyboard.press("ArrowDown")
    expect(text).to_be_focused()
    page.keyboard.press("ArrowDown")
    panel = page.locator(".scene-decisions[data-actions-open]")
    expect_centred(panel)
    expect(panel.locator(":focus")).to_have_count(1)
    page.keyboard.press("ArrowRight")
    expect(passage).to_have_attribute("data-page-turn", turn)
    page.keyboard.press("Escape")
    expect(panel).to_have_count(0)
    expect(page.locator("[data-show-choices]")).to_be_focused()
    page.locator("[data-show-choices]").click()
    expect_centred(panel)
    page.mouse.click(4, 4)
    expect(panel).to_have_count(0)
    expect(page.locator("[data-show-choices]")).to_be_focused()
    page.keyboard.press("ArrowRight")
    expect(passage).not_to_have_attribute("data-sound-start", "0")
    expect(passage).to_have_attribute("data-page-turn", turn)
    page.close()
    print("TV page sizing, menu focus and choice isolation passed.")


def check_display(browser, origin, chapters):
    member = browser.new_context(viewport=PHONE, is_mobile=True, has_touch=True)
    phone = member.new_page()
    partner = browser.new_page(viewport=LAPTOP)
    tv = member.new_page()
    tv.set_viewport_size({"width": 1920, "height": 1080})
    outsider = browser.new_page()
    if chapters:
        for reader in (phone, partner):
            register_reader(reader, origin, "Display")
    else:
        phone.goto(origin + "/bookshelf")
    title = "Gold Rush" if chapters else "Tom Sawyer"
    phone.locator("article.shelf-book", has_text=title).locator(".read-together").click()
    click(phone, "Create invitation")
    click(phone, "Invite a friend")
    expect_centred(phone.get_by_role("dialog"))
    link = phone.get_by_role("dialog").locator("[data-book-url]").input_value()
    assert link.startswith(origin + "/together/")
    phone.touchscreen.tap(4, 4)
    expect(phone.get_by_role("dialog")).to_have_count(0)
    display = phone.get_by_role("link", name="Shared screen").get_attribute("href")
    tv.goto(origin + display)
    expect(tv.locator(".screen-stage")).to_contain_text("Join on your phones")
    outsider.goto(origin + display)
    expect(outsider.locator("h1")).to_have_text("Shared screen unavailable")
    partner.goto(link)
    partner.get_by_role("button", name=re.compile("^Join as ")).first.click()
    if chapters:
        click(phone, "Start reading")
    for p in (phone, partner):
        expect(p.locator(".pair-text")).to_be_visible()
    if chapters:
        expect(tv.locator(".pair-text")).to_be_visible()
        expect(tv.locator(".screen-progress .time-of-day")).to_be_visible()
        expect(tv.locator(".screen-progress .story-weather:visible")).to_have_count(1)
        for p in (phone, partner):
            assert tv.locator(".pair-text").inner_text() in p.locator(".pair-text").inner_text()
        tv.keyboard.press("ArrowRight")
        for p in (phone, partner):
            expect(p.get_by_role("progressbar", name="Your page")).to_have_attribute("value", "1")
        click(phone, "Next page →")
        expect(tv.locator(".screen-progress")).to_contain_text("Page 1")
        click(partner, "Next page →")
        expect(tv.locator(".screen-progress")).to_contain_text("Page 2")
    else:
        expect(tv.locator(".screen-stage")).to_contain_text("Read your parts on your phones")
        for p in (phone, partner):
            expect(tv.locator("body")).not_to_contain_text(p.locator(".pair-text").inner_text())
            click(p, "Next page →")
        phone.locator(".pair-actions button").first.click()
        expect(phone.locator('.pair-turn [role=status]')).to_contain_text("Waiting for")
        partner.locator(".pair-actions button").last.click()
        expect(tv.locator("h1")).to_have_text("The brush")
    expect(tv.locator(".pair-actions, .pair-tools, .pair-line, .reading-persona")).to_have_count(0)
    for p in (tv, outsider, partner, phone):
        p.close()
    member.close()
    print(f"{title} screen follows the group without revealing private text or claiming a seat.")


if __name__ == "__main__":
    base = sys.argv[1].rstrip("/") if len(sys.argv) == 2 else ""
    address = urlsplit(base)
    if address.scheme not in {"http", "https"} or address.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass a disposable loopback Numa origin.")
    with sync_playwright() as pw:
        with pw.chromium.launch() as engine:
            check_remote(engine, base)
            for chapter_book in (True, False):
                check_display(engine, base, chapter_book)
